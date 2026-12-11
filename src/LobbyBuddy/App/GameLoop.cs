using System.Globalization;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Mirror;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Core.Session;
using LobbyBuddy.Windows.Diagnostics;
using LobbyBuddy.Windows.League;
using LobbyBuddy.Windows.Ocr;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.App;

/// <summary>What the tray shows about the game, the statistics and text recognition.</summary>
internal sealed record LoopStatus(
    StoreStatus Data,
    bool InGame = false,
    string? Champion = null,
    bool ChampionLookupDone = false,
    bool ChampionLookupFailed = false,
    string? ChampionVersion = null,
    string? ClientLocale = null,
    string? OcrTag = null,
    bool OcrAvailable = false,
    bool Fullscreen = false);

/// <summary>The client's language, its augment names and text recognition for that language, prepared before a game.</summary>
internal sealed record ClientReady(ClientInfo? Info, AugmentCatalog Catalog, string? OcrTag, ITextReader? Ocr);

/// <summary>
/// Background work: refreshes the statistics index at start and the client info at start and between games, polls
/// the Live Client Data API every 2 s to notice games, and hands each ARAM Mayhem game to the capture thread at once
/// with the client info prepared beforehand (other modes are only watched for their end). Statistics follow and
/// are looked up again with backoff while they are missing. Every call to the League client or the statistics mirror is bounded
/// by a timeout, and no failure ends the loop.
/// </summary>
internal sealed class GameLoop
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan ClientTimeout = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan DataTimeout = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan ClientRefreshInterval = TimeSpan.FromMinutes(5);
    private static readonly ClientReady NoClient = new(null, AugmentCatalog.FromLcu(new JsonArray()), null, null);

    private readonly ResgStore _store;
    private readonly MirrorSync _mirror;
    private readonly ClientInfoCache _clientCache;
    private readonly OverlaySink _sink;
    private readonly Func<Settings> _settings;
    private readonly Func<Lang> _lang;
    private readonly CaptureLoop _capture;
    private readonly LiveClientApi _live = new();
    private readonly GameWatcher _watcher = new();
    private readonly CancellationTokenSource _cts = new();
    private readonly object _statusGate = new();
    private LoopStatus _status;
    private Task? _poll;
    // Polling thread only.
    private Task _clientRefresh = Task.CompletedTask;
    private DateTime _clientRefreshedAt;
    private int _recheck; // 1: read the client info again at the next poll without a game
    // Single-flight mirror sync: started and read by the polling thread; the sync task only runs it.
    private Task _mirrorSync = Task.CompletedTask;
    private CancellationTokenSource? _mirrorSyncCts;
    private readonly object _mirrorGate = new(); // the sync task writes what the polling thread reads
    private DateTimeOffset? _lastMirrorSuccess;
    private DateTimeOffset? _lastMirrorFailure;
    private int _mirrorFailures; // in a row; sets the wait before the next attempt (SyncSchedule.RetryDelay)
    // A WMI connect that gave no answer in time keeps running; no second one starts meanwhile (client refresh only).
    private Task<LcuClient?>? _pendingConnect;
    private DateTime _pendingConnectStarted;
    private GameSession? _otherGame;
    // Shared by the polling, client refresh, statistics and capture threads.
    private volatile ClientReady? _client;
    private volatile GameSession? _session;
    private volatile AdvisorEngine? _engine;
    private volatile string? _installDir;

    public GameLoop(ResgStore store, MirrorSync mirror, ClientInfoCache clientCache, OverlaySink sink, DiagnosticsWriter diagnostics,
        Func<Settings> settings, Func<Lang> lang)
    {
        _store = store;
        _mirror = mirror;
        _clientCache = clientCache;
        _sink = sink;
        _settings = settings;
        _lang = lang;
        _status = new LoopStatus(store.Status);
        _capture = new CaptureLoop(sink, diagnostics, settings,
            fullscreen => Update(s => s with { Fullscreen = fullscreen }),
            _ => { }); // the log line in CaptureLoop is the only record of an unknown held list
    }

    /// <summary>Raised on any thread whenever <see cref="Status"/> changes.</summary>
    public event Action<LoopStatus>? StatusChanged;

    public LoopStatus Status
    {
        get { lock (_statusGate) return _status; }
    }

    public void Start()
    {
        _capture.Start();
        _poll = Task.Run(() => PollAsync(_cts.Token));
    }

    public void Stop()
    {
        _cts.Cancel();
        _capture.Stop();
        try { _poll?.Wait(TimeSpan.FromSeconds(3)); }
        catch (AggregateException) { }
    }

    private async Task PollAsync(CancellationToken ct)
    {
        // Start-up refreshes run beside the polling so a game that is already running is noticed at once.
        StartClientRefresh(ct);
        var clientStartup = _clientRefresh;
        _ = Task.Run(() => StartupDataAsync(ct), ct);
        Log.Info("waiting for a game");
        var failures = 0;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var snapshot = await _live.TryGetAsync(ct);
                switch (_watcher.Update(snapshot, DateTimeOffset.UtcNow))
                {
                    case GameEventKind.Started:
                        // First: a running sync must not keep downloading while the client info is awaited.
                        CancelMirrorSync();
                        // Only right after the app started can the client info still be on its way (bounded).
                        if (_client is null) await clientStartup;
                        await FreshClientIfMissingAsync(ct);
                        StartGame(_watcher.Current!, ct);
                        break;
                    case GameEventKind.Ended:
                        EndGame();
                        break;
                }
                // Between games the client info is kept fresh, so the next game starts capture without waiting.
                if (_watcher.Current is null && _clientRefresh.IsCompleted
                    && (Volatile.Read(ref _recheck) == 1 || DateTime.UtcNow - _clientRefreshedAt >= ClientRefreshInterval))
                {
                    Interlocked.Exchange(ref _recheck, 0);
                    StartClientRefresh(ct);
                }
                StartMirrorSyncIfDue(ct);
                failures = 0;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception e)
            {
                failures++;
                Log.Error("game watch failed", e);
            }

            var delay = failures == 0 ? PollInterval : TimeSpan.FromTicks(Math.Min(MaxBackoff.Ticks, PollInterval.Ticks << Math.Min(failures, 4)));
            try { await Task.Delay(delay, ct); }
            catch (OperationCanceledException) { break; }
        }
        EndGame();
    }

    /// <summary>
    /// Reads the client info again at the next poll without a game, so a text recognizer installed meanwhile is picked up
    /// (<see cref="Prepare"/> creates a missing one again). Any thread.
    /// </summary>
    public void RecheckTextRecognition() => Interlocked.Exchange(ref _recheck, 1);

    /// <summary>Reads the client info again in the background unless a refresh is still running (polling thread only).</summary>
    private void StartClientRefresh(CancellationToken ct)
    {
        if (!_clientRefresh.IsCompleted) return;
        _clientRefreshedAt = DateTime.UtcNow;
        _clientRefresh = Task.Run(() => RefreshClientAsync(ct), ct);
    }

    private async Task RefreshClientAsync(CancellationToken ct)
    {
        try
        {
            var info = await LoadClientInfoAsync(ct);
            var previous = _client;
            var ready = Prepare(info, previous);
            _client = ready;
            if (previous is null || ready.Info?.Locale != previous.Info?.Locale || ready.OcrTag != previous.OcrTag
                || ready.Catalog.All.Count != previous.Catalog.All.Count || (ready.Ocr is null) != (previous.Ocr is null))
            {
                Log.Info(ready.Info is not { } shown
                    ? "no client info yet (the League client is not running and nothing is saved)"
                    : $"client info: {shown.Locale}, saved {shown.SavedAt.ToString("u", CultureInfo.InvariantCulture)}, "
                      + $"{ready.Catalog.All.Count} augments, text recognition {ready.OcrTag}: {(ready.Ocr is null ? "missing" : "ok")}");
            }
            if (ready.Info is { } current)
                Update(s => s with { ClientLocale = current.Locale, OcrTag = ready.OcrTag, OcrAvailable = ready.Ocr is not null });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            Log.Error("reading client info failed", e);
        }
        finally
        {
            _client ??= NoClient; // a game may start without client info: it then reads no cards
        }
    }

    /// <summary>
    /// A game starts with no client info at all (the app's last refresh came before the client was up): waits for one
    /// fresh read, bounded, so this game's cards can be read. Polling thread only.
    /// </summary>
    private async Task FreshClientIfMissingAsync(CancellationToken ct)
    {
        if (!ClientRefreshPolicy.FreshAtStart(_client?.Info is not null)) return;
        StartClientRefresh(ct); // does nothing while a refresh is running: that one is awaited
        try { await _clientRefresh.WaitAsync(ClientTimeout, ct); }
        catch (TimeoutException) { Log.Warn("no client info before the game started: the fresh read took too long"); }
    }

    /// <summary>The catalog for <paramref name="info"/>, reusing the previous text recognition while its language is unchanged.</summary>
    private static ClientReady Prepare(ClientInfo? info, ClientReady? previous)
    {
        if (info is null) return previous ?? NoClient;
        var tag = Languages.OcrTag(info.Locale);
        var ocr = previous is { Ocr: { } kept } && previous.OcrTag == tag ? kept : CreateOcr(tag);
        return new ClientReady(info, Catalog(info), tag, ocr);
    }

    /// <summary>Starts a mirror sync when one is due and none is running; never during a game (polling thread only).</summary>
    private void StartMirrorSyncIfDue(CancellationToken ct)
    {
        if (!_mirrorSync.IsCompleted) return;
        var now = DateTimeOffset.UtcNow;
        (DateTimeOffset? Success, DateTimeOffset? Failure) before;
        lock (_mirrorGate)
        {
            if (!SyncSchedule.Due(_lastMirrorSuccess, _lastMirrorFailure, _watcher.Current is not null, now, Math.Max(1, _mirrorFailures))) return;
            before = (_lastMirrorSuccess, _lastMirrorFailure);
            // Until this attempt ends it counts as a failure, so it is never started twice in a row.
            _lastMirrorFailure = now;
        }
        var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        _mirrorSyncCts = cts;
        _mirrorSync = Task.Run(() => SyncMirrorAsync(cts, now, before, ct));
    }

    private async Task SyncMirrorAsync(CancellationTokenSource cts, DateTimeOffset startedAt, (DateTimeOffset? Success, DateTimeOffset? Failure) before, CancellationToken appCt)
    {
        try
        {
            var result = await _mirror.SyncAsync(cts.Token);
            if (!result.Ok)
            {
                Log.Warn($"mirror: failed ({result.Error})");
                RecordMirrorFailure();
                return;
            }
            lock (_mirrorGate) (_lastMirrorSuccess, _lastMirrorFailure, _mirrorFailures) = (startedAt, null, 0);
            var versions = result.Updated.Where(a => a.StartsWith("resg-", StringComparison.Ordinal) && a.EndsWith(".zip", StringComparison.Ordinal))
                .Select(a => a[5..^4]).ToList();
            Log.Info(result.Updated.Count == 0 ? "mirror: up to date" : $"mirror: updated {(versions.Count > 0 ? string.Join(", ", versions) : "versions list")}");
            try
            {
                // The version list and the data date now come from the mirror.
                using var timeout = Timeout(appCt, DataTimeout);
                await _store.RefreshIndexAsync(true, timeout.Token);
                Update(s => s with { Data = _store.Status });
            }
            catch (OperationCanceledException) when (appCt.IsCancellationRequested) { }
            catch (Exception e)
            {
                // The sync itself worked; only reading the new files into the store failed.
                Log.Warn($"mirror: synced, but refreshing the statistics failed ({e.Message})");
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            // A game started or the app is closing. The attempt is no failure: the state from before it is restored
            // (backoff included), so the sync is due again after the game if it was due before.
            if (!appCt.IsCancellationRequested) Log.Info("mirror: sync paused for a game");
            lock (_mirrorGate) (_lastMirrorSuccess, _lastMirrorFailure) = before;
        }
        catch (Exception e)
        {
            Log.Error("mirror sync failed", e);
            RecordMirrorFailure();
        }
        finally
        {
            cts.Dispose();
        }
    }

    private void RecordMirrorFailure()
    {
        lock (_mirrorGate) (_lastMirrorFailure, _mirrorFailures) = (DateTimeOffset.UtcNow, _mirrorFailures + 1);
    }

    private async Task StartupDataAsync(CancellationToken ct)
    {
        try
        {
            await RefreshIndexAsync(ct);
            var data = _store.Status;
            Log.Info($"statistics: {data.Versions.Count} versions, last refresh {data.LastRefresh?.ToString("u", CultureInfo.InvariantCulture) ?? "never"}"
                     + (data.Error is null ? "" : $", error: {data.Error}"));
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            Log.Error("refreshing statistics at start failed", e);
        }
    }

    private void CancelMirrorSync()
    {
        try { _mirrorSyncCts?.Cancel(); }
        catch (ObjectDisposedException) { /* the sync just finished */ }
    }

    private void StartGame(GameSession session, CancellationToken ct)
    {
        CancelMirrorSync();
        var alias = session.ChampionAlias;
        if (!session.IsMayhem)
        {
            // Summoner's Rift, ARAM, Arena and the rest: nothing is captured; only the game's end is watched.
            _otherGame = session;
            Log.Info($"game started in mode {session.GameMode}: not ARAM Mayhem, nothing is captured");
            return;
        }

        _installDir = FindInstall() ?? _installDir; // League may have been installed or moved since the last refresh
        var client = _client ?? NoClient;
        Log.Info($"game started: {alias ?? "unknown champion"}, mode {session.GameMode ?? "not reported"}, "
                 + $"first seen at game time {session.FirstGameTime.ToString("F1", CultureInfo.InvariantCulture)} s, picks known from the start: {session.HeldKnown}");
        Log.Info(client.Info is not { } info
            ? "no client language or augment names: cards cannot be read"
            : $"client {info.Locale}: {client.Catalog.All.Count} augments, text recognition {client.OcrTag}: {(client.Ocr is null ? "missing" : "ok")}");

        // Capture starts at once with what was prepared; the statistics follow when they arrive.
        var engine = new AdvisorEngine(client.Catalog, client.Ocr, _sink, _lang, () => _settings().ShowSynergy);
        engine.StartGame(session, null);
        _session = session;
        _engine = engine;
        var gameCfg = _installDir is { } dir ? Path.Combine(dir, "Config", "game.cfg") : null;
        _capture.Watch(new CaptureGame(engine, session, client.Catalog, gameCfg, DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)));
        Update(s => s with
        {
            InGame = true, Champion = session.ChampionName,
            ChampionLookupDone = false, ChampionLookupFailed = false, ChampionVersion = null,
        });

        _ = LoadStatisticsAsync(engine, session, ct);
        StartClientRefresh(ct); // for the next game
    }

    /// <summary>Looks the champion's statistics up, and again with backoff while there are none and none were ruled out.</summary>
    private async Task LoadStatisticsAsync(AdvisorEngine engine, GameSession session, CancellationToken ct)
    {
        try
        {
            for (var retry = 0; ; retry++)
            {
                var alias = session.ChampionAlias; // read on every try: Viego's most observed alias, or one known only now
                var lookup = await LookUpAsync(alias, ct);
                if (!ReferenceEquals(engine, _engine)) return; // the game ended meanwhile
                engine.SetData(lookup.Data);
                Update(s => s with
                {
                    Data = _store.Status, Champion = session.ChampionName, ChampionLookupDone = true,
                    ChampionLookupFailed = lookup.Error is not null, ChampionVersion = lookup.Data?.Version,
                });

                if (lookup.Data is { } data)
                {
                    Log.Info($"statistics for {alias}: version {data.Version}, {data.Stats.Augments.Count} augments, {data.NewAugments.Count} new");
                    return;
                }
                if (!LookupRetry.ShouldRetry(alias, lookup))
                {
                    Log.Info($"no statistics for {alias}: the mirror has none for this champion");
                    return;
                }
                if (!LookupRetry.MayTryAgain(retry + 1))
                {
                    Log.Info($"no statistics for {alias ?? "unknown champion"} after {LookupRetry.MaxTries} tries: giving up for this game");
                    return;
                }
                var wait = LookupRetry.Delay(retry);
                Log.Info($"no statistics for {alias ?? "unknown champion"} ({lookup.Error ?? "champion not known yet"}); "
                         + $"trying again in {wait.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)} s");
                await Task.Delay(wait, ct);
                if (!ReferenceEquals(engine, _engine)) return;
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception e)
        {
            Log.Error("loading statistics failed", e);
            if (ReferenceEquals(engine, _engine)) Update(s => s with { Data = _store.Status, ChampionLookupDone = true, ChampionLookupFailed = true });
        }
    }

    /// <summary>One try: the index (nothing to do within a day of the last refresh), then the champion, each bounded.</summary>
    private async Task<ChampionLookup> LookUpAsync(string? alias, CancellationToken ct)
    {
        await RefreshIndexAsync(ct);
        if (alias is null) return new ChampionLookup(null, null);
        using var timeout = Timeout(ct, DataTimeout);
        try
        {
            return await _store.LookupChampionAsync(alias, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new ChampionLookup(null, $"no answer within {DataTimeout.TotalMinutes.ToString("F0", CultureInfo.InvariantCulture)} min");
        }
    }

    private void EndGame()
    {
        if (_otherGame is { } other)
        {
            _otherGame = null;
            Log.Info($"game in mode {other.GameMode} ended");
            Log.Info("waiting for a game");
        }
        var engine = _engine;
        if (engine is null) return;
        _engine = null;
        _capture.Watch(null);
        engine.EndGame();
        var held = _session?.Held is { } list ? string.Join(", ", list) : "unknown";
        _session = null;
        Log.Info($"game ended; picks: {held}");
        Log.Info("waiting for a game");
        Update(s => s with
        {
            InGame = false, Champion = null, ChampionLookupDone = false, ChampionLookupFailed = false,
            ChampionVersion = null, Fullscreen = false,
        });
    }

    private async Task RefreshIndexAsync(CancellationToken ct)
    {
        using var timeout = Timeout(ct, DataTimeout);
        try
        {
            await _store.RefreshIndexAsync(false, timeout.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Log.Warn("refreshing the statistics index timed out");
        }
        Update(s => s with { Data = _store.Status });
    }

    /// <summary>Client language and augment table from the League client, else the saved copy; null when neither exists.</summary>
    private async Task<ClientInfo?> LoadClientInfoAsync(CancellationToken ct)
    {
        _installDir = FindInstall() ?? _installDir;
        LcuClient? lcu = null;
        // The WMI query behind Connect can hang on a busy machine: one at a time, bounded, and a late connection is disposed.
        Task<LcuClient?>? connect = null;
        if (_pendingConnect is { IsCompleted: false } && ClientRefreshPolicy.GiveUpPendingConnect(DateTime.UtcNow - _pendingConnectStarted))
        {
            // Never completed: drop it (a late result is disposed by its continuation) so live client reads can return.
            Log.Warn("an earlier League client lookup never finished: giving it up");
            _pendingConnect = null;
        }
        if (_pendingConnect is { IsCompleted: false })
        {
            Log.Warn("an earlier League client lookup is still running: using the saved client info");
        }
        else
        {
            connect = Task.Run(LcuClient.Connect, ct);
            _pendingConnect = connect;
            _pendingConnectStarted = DateTime.UtcNow;
        }
        try
        {
            if (connect is not null) lcu = await connect.WaitAsync(ClientTimeout, ct);
        }
        catch (TimeoutException)
        {
            Log.Warn($"League client lookup gave no answer within {ClientTimeout.TotalSeconds.ToString("F0", CultureInfo.InvariantCulture)} s");
            _ = connect!.ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) t.Result?.Dispose();
                else _ = t.Exception; // observed: a late failure is not news
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Log.Warn($"League client connection failed: {e.GetType().Name}");
        }

        try
        {
            using var timeout = Timeout(ct, ClientTimeout);
            return await _clientCache.RefreshAsync(lcu, _installDir, timeout.Token);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // A hung or closing client: fall back to the saved copy.
            Log.Warn($"League client did not answer ({e.GetType().Name}); using the saved client info");
            try { return await _clientCache.RefreshAsync(null, _installDir, ct); }
            catch (Exception inner) when (inner is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                Log.Error("reading the saved client info failed", inner);
                return null;
            }
        }
        finally
        {
            lcu?.Dispose();
        }
    }

    private static ITextReader? CreateOcr(string tag)
    {
        try { return WindowsTextReader.TryCreate(tag); }
        catch (Exception e)
        {
            Log.Error($"text recognition for {tag} could not start", e);
            return null;
        }
    }

    private static AugmentCatalog Catalog(ClientInfo? info)
    {
        if (info is not null)
        {
            try { return AugmentCatalog.FromLcu(info.AugmentTable); }
            catch (Exception e) when (e is InvalidOperationException or FormatException or System.Text.Json.JsonException)
            {
                Log.Error("the client's augment table could not be read", e);
            }
        }
        return AugmentCatalog.FromLcu(new JsonArray());
    }

    private static string? FindInstall()
    {
        try { return LeagueInstall.Find(); }
        catch (Exception e)
        {
            Log.Warn($"League install lookup failed: {e.GetType().Name}");
            return null;
        }
    }

    private static CancellationTokenSource Timeout(CancellationToken ct, TimeSpan after)
    {
        var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(after);
        return timeout;
    }

    private void Update(Func<LoopStatus, LoopStatus> change)
    {
        LoopStatus next;
        lock (_statusGate)
        {
            next = change(_status);
            if (next == _status) return;
            _status = next;
        }
        try { StatusChanged?.Invoke(next); }
        catch (Exception e) { Log.Error("status update failed", e); }
    }
}
