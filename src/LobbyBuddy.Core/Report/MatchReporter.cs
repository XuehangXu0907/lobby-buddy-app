using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Report;

/// <summary>What the window shows: the latest binding check and the latest game's report (null before any).</summary>
public sealed record ReportState(BindingCheck Binding, ReportStatus? Last)
{
    public static readonly ReportState Initial = new(new BindingCheck(BindingStatus.Unknown, 0), null);
}

/// <summary>
/// Reports each game that ends while it runs to Tuoz1 Bot, as Tuoz1 Companion does: it reads the game id while the game
/// runs, then from the first end phase collects the end-of-game stats and the finished game, sends them, and retries
/// what the bot could not announce yet. Works only while <paramref name="enabled"/> and with a <paramref name="token"/>.
/// Runs on <paramref name="context"/> (default: the creating thread's), the window's like the lobby tools; nothing public
/// throws.
/// Logs only statuses and counts.
/// </summary>
public sealed class MatchReporter(Tuoz1Client bot, TimeProvider time, Func<bool> enabled, Func<string?> token,
    Action<string>? log = null, SynchronizationContext? context = null) : IDisposable
{
    public static readonly TimeSpan Tick = TimeSpan.FromSeconds(5), EogWait = TimeSpan.FromSeconds(150),
        CollectLimit = TimeSpan.FromMinutes(15), RetryEvery = TimeSpan.FromSeconds(60),
        VoiceWindow = TimeSpan.FromMinutes(30), FailWindow = TimeSpan.FromHours(2);

    private static readonly HashSet<string> EndPhases = ["WaitingForStats", "PreEndOfGame", "EndOfGame"];

    // Timer callbacks come on a pool thread; they post their step back to the context the reporter was made on.
    private readonly SynchronizationContext? _context = context ?? SynchronizationContext.Current;
    private readonly CancellationTokenSource _stop = new();
    private readonly HashSet<long> _reported = [];
    private readonly Action<string> _log = log ?? (_ => { });
    private ILcuApi? _api;
    private long? _gameId;
    private Collect? _collect;
    // Built reports, oldest first; each keeps its own retry window, so a later game never drops an earlier one's retries.
    private readonly List<Pending> _pending = [];
    private ITimer? _timer;
    private Task _work = Task.CompletedTask, _check = Task.CompletedTask, _session = Task.CompletedTask;
    private bool _disposed;

    public ReportState State { get; private set; } = ReportState.Initial;

    /// <summary>Raised when <see cref="State"/> changes.</summary>
    public event Action? Changed;

    /// <summary>The link's state: a new connection's API is used from now on and checks the binding.</summary>
    public void OnLinkState(LinkState state, ILcuApi? api)
    {
        if (_disposed) return;
        if (state == LinkState.Disconnected || api is null)
        {
            _api = null;
            return;
        }
        if (ReferenceEquals(api, _api)) return;
        _api = api;
        CheckBinding();
    }

    /// <summary>A client event; only the gameflow phase counts.</summary>
    public void OnEvent(LcuEvent e)
    {
        if (_disposed || e.Uri != LcuPaths.Phase) return;
        var phase = e.Data is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        if (phase == "InProgress")
        {
            _gameId = null;
            if (_api is { } api && _session.IsCompleted) _session = ReadGameIdAsync(api);
        }
        else if (phase is not null && EndPhases.Contains(phase)) StartCollect();
    }

    /// <summary>
    /// The switch changed: on, the binding is checked; off, nothing more is collected or sent, and a line about work that
    /// was dropped (waiting, a promised retry) is cleared.
    /// </summary>
    public void SettingsChanged()
    {
        if (_disposed) return;
        if (enabled())
        {
            CheckBinding();
            return;
        }
        var dropped = _collect is not null || _pending.Count > 0;
        _collect = null;
        _pending.Clear();
        StopTimer();
        if (dropped) SetLast(null);
    }

    /// <summary>
    /// The token was saved or deleted. A new token is checked, and the card shows that check instead of the last game's
    /// outcome (unless a game is being collected); reports waiting for a token are sent now.
    /// </summary>
    public void TokenChanged()
    {
        if (_disposed) return;
        if (token() is null)
        {
            SetBinding(new BindingCheck(BindingStatus.Unknown, 0));
            return;
        }
        if (State.Last is not ReportStatus.Waiting) SetLast(null);
        CheckBinding();
        var now = time.GetUtcNow();
        var resumed = false;
        foreach (var p in _pending.Where(p => p.WaitingForToken).ToList())
        {
            if (now > p.Deadline)
            {
                _pending.Remove(p);
                continue;
            }
            p.WaitingForToken = false;
            p.NextAt = now;
            resumed = true;
        }
        if (!resumed) return;
        StartTimer();
        Step();
    }

    /// <summary>Completes when no read, check or send is running (timers may still be waiting). For tests.</summary>
    internal async Task Idle()
    {
        while (true)
        {
            Task[] running = [_work, _check, _session];
            if (running.All(t => t.IsCompleted)) return;
            await Task.WhenAll(running);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        StopTimer();
        _stop.Cancel();
    }

    private bool Ready => enabled() && token() is not null;

    private async Task ReadGameIdAsync(ILcuApi api)
    {
        try
        {
            var session = await api.GetJsonAsync(LcuPaths.GameflowSession, _stop.Token);
            _gameId = session?["gameData"]?["gameId"] is JsonValue id && id.TryGetValue<long>(out var value) ? value : null;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or InvalidOperationException)
        {
            _log($"bot report: game id not read ({e.GetType().Name})");
        }
    }

    private void StartCollect()
    {
        if (!Ready || _gameId is not { } id || !_reported.Add(id)) return;
        _collect = new Collect(id, time.GetUtcNow());
        SetLast(ReportStatus.Waiting);
        StartTimer();
        Step();
    }

    private void CheckBinding()
    {
        if (!Ready || !_check.IsCompleted) return;
        SetBinding(new BindingCheck(BindingStatus.Checking, State.Binding.Bindings));
        _check = CheckAsync(token()!);
    }

    private async Task CheckAsync(string currentToken)
    {
        try
        {
            string? name = null, tag = null;
            if (_api is { } api)
            {
                try
                {
                    var summoner = await api.GetJsonAsync(LcuPaths.CurrentSummoner, _stop.Token);
                    name = Text(summoner?["gameName"]);
                    tag = Text(summoner?["tagLine"]);
                }
                // Without the Riot ID the bot still answers for the token's bindings.
                catch (Exception e) when (e is HttpRequestException or InvalidOperationException
                    || e is OperationCanceledException && !_stop.IsCancellationRequested) { }
            }
            var check = await bot.PingAsync(currentToken, name, tag, _stop.Token);
            _log($"bot check: {check.Status} ({check.Bindings} bindings)");
            SetBinding(check);
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception e)
        {
            _log($"bot check failed ({e.GetType().Name})");
        }
    }

    private void StartTimer() => _timer ??= time.CreateTimer(_ => OnContext(Step), null, Tick, Tick);

    private void OnContext(Action action)
    {
        if (_context is null) action();
        else _context.Post(_ => action(), null);
    }

    private void StopTimer()
    {
        _timer?.Dispose();
        _timer = null;
    }

    // Runs one step unless one runs; the timer brings the next.
    private void Step()
    {
        if (_disposed || !_work.IsCompleted) return;
        _work = StepAsync();
    }

    private async Task StepAsync()
    {
        try
        {
            if (!Ready) return;
            if (_collect is { } c) await CollectAsync(c, time.GetUtcNow());
            // Oldest first; each send re-checks the switch and the token, which may change while another one runs.
            foreach (var p in _pending.ToList())
            {
                if (!Ready) break;
                var now = time.GetUtcNow();
                if (_pending.Contains(p) && !p.WaitingForToken && now >= p.NextAt) await SendAsync(p, now);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested) { }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or OperationCanceledException)
        {
            _log($"bot report: client not read ({e.GetType().Name})");
        }
        catch (Exception e)
        {
            _log($"bot report: step failed ({e.GetType().Name})");
        }
        finally
        {
            if (_collect is null && !_pending.Any(p => !p.WaitingForToken)) StopTimer();
        }
    }

    private async Task CollectAsync(Collect c, DateTimeOffset now)
    {
        if (now - c.Ended >= CollectLimit)
        {
            _collect = null;
            _log($"bot report: {ReportStatus.GaveUp}");
            SetLast(ReportStatus.GaveUp);
            return;
        }
        if (_api is not { } api) return;

        // After each read: the switch may have been turned off (or the collect dropped) while it ran.
        bool Dropped() => !ReferenceEquals(_collect, c) || !Ready;

        if (c.Eog is null)
        {
            var eog = await api.GetJsonAsync(LcuPaths.EndOfGameStats, _stop.Token);
            if (Dropped()) return;
            var (gameId, stats) = BotProtocol.EogStats(eog);
            if (gameId == c.Id) c.Eog = stats;
        }
        var read = await api.GetJsonAsync(LcuPaths.MatchGame(c.Id), _stop.Token);
        if (Dropped() || read is not JsonObject game
            || game["participantIdentities"] is not JsonArray { Count: > 0 }
            || c.Eog is null && now - c.Ended < EogWait)
            return;

        var puuid = Text((await api.GetJsonAsync(LcuPaths.CurrentSummoner, _stop.Token))?["puuid"]);
        if (Dropped() || string.IsNullOrEmpty(puuid)) return;
        var champions = BotProtocol.ChampionAliases(await api.GetJsonAsync(LcuPaths.ChampionSummary, _stop.Token));
        if (Dropped()) return;
        var platform = (Text(game["platformId"]) ?? "").ToUpperInvariant();

        _collect = null;
        _pending.Add(new Pending(BotProtocol.MatchPayload(puuid, platform, game, champions, c.Eog ?? []), now));
    }

    // Sends one report and books its outcome before raising it, so a failure after the send never repeats it at once.
    private async Task SendAsync(Pending p, DateTimeOffset now)
    {
        if (token() is not { } currentToken) return;
        p.First ??= now;
        p.NextAt = now + RetryEvery;
        var status = await bot.PostMatchAsync(currentToken, p.Payload, _stop.Token);
        if (!_pending.Contains(p)) return;   // dropped while it ran (the switch was turned off)
        _log($"bot report: {status}");

        DateTimeOffset? deadline = status switch
        {
            ReportStatus.NotInVoice or ReportStatus.RetryLater => p.First + VoiceWindow,
            ReportStatus.Failed or ReportStatus.BadToken => p.First + FailWindow,
            _ => null,
        };
        if (deadline is null || p.NextAt > deadline && status != ReportStatus.BadToken)
        {
            _pending.Remove(p);
        }
        else
        {
            p.Deadline = deadline.Value;
            p.WaitingForToken = status == ReportStatus.BadToken;
        }
        SetLast(status);
    }

    private void SetLast(ReportStatus? status)
    {
        if (State.Last == status) return;
        State = State with { Last = status };
        Changed?.Invoke();
    }

    private void SetBinding(BindingCheck check)
    {
        if (State.Binding == check) return;
        State = State with { Binding = check };
        Changed?.Invoke();
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    /// <summary>A finished game whose stats are being collected; <see cref="Eog"/> once the end-of-game block matched.</summary>
    private sealed class Collect(long id, DateTimeOffset ended)
    {
        public long Id { get; } = id;
        public DateTimeOffset Ended { get; } = ended;
        public JsonObject? Eog { get; set; }
    }

    /// <summary>A built report: sent at <see cref="NextAt"/>, retried until <see cref="Deadline"/>.</summary>
    private sealed class Pending(JsonObject payload, DateTimeOffset nextAt)
    {
        public JsonObject Payload { get; } = payload;
        public DateTimeOffset NextAt { get; set; } = nextAt;
        public DateTimeOffset? First { get; set; }
        public DateTimeOffset Deadline { get; set; } = DateTimeOffset.MaxValue;
        public bool WaitingForToken { get; set; }
    }
}
