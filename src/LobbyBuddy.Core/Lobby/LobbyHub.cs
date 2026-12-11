using System.Text.Json.Nodes;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Lobby;

/// <summary>What the window shows: the link to the client, the client's phase and each lobby tool's state.</summary>
/// <param name="Mayhem">This champion select is ARAM Mayhem (the gameflow session's mode is KIWI); false elsewhere.</param>
public sealed record HubSnapshot(LinkState Link, string? Phase, LobbyState Lobby, ReadyState Ready, BenchState Bench,
    IReadOnlyDictionary<int, string> ChampionNames, bool Mayhem = false)
{
    public static readonly HubSnapshot Disconnected =
        new(LinkState.Disconnected, null, LobbyState.None, ReadyState.None, BenchState.None, new Dictionary<int, string>());
}

/// <summary>
/// Owns one set of lobby tools per client connection and routes the client's events to them, as the plugin's
/// socket.observe handlers in index.js and tools.js do. A set is built on a connection's first Polling or Socket state,
/// kept while the link switches between the two, and disposed on Disconnected or when another connection arrives.
/// Every set shares <paramref name="sgpHandler"/> and never disposes it. Runs on the lobby's one synchronization
/// context; nothing public throws.
/// </summary>
public sealed class LobbyHub(TimeProvider time, Func<double> random, Func<Settings> settings, Func<Lang> postLang,
    Action<string>? log = null, HttpMessageHandler? sgpHandler = null) : IDisposable
{
    private const string ChampSelectPhase = "ChampSelect", DeleteEvent = "Delete", ChatPrefix = LcuPaths.Conversations + "/";

    private ToolSet? _set;
    private LinkState _link = LinkState.Disconnected;
    private bool _disposed;

    /// <summary>The current state; <see cref="HubSnapshot.Disconnected"/> without a connection. LockSeconds is read at each get.</summary>
    public HubSnapshot Snapshot => _set is { } set
        ? new HubSnapshot(_link, set.Phase, set.Session.State, set.Ready.State, set.Bench.State, set.Catalog.Names, set.Mayhem)
        : HubSnapshot.Disconnected;

    /// <summary>Raised when <see cref="Snapshot"/> may have changed: a tool's change, the link, or loaded champion names.</summary>
    public event Action? Changed;

    /// <summary>The lobby session's prompt: a new plan puts the user on this team (see <see cref="LobbySession.Prompt"/>).</summary>
    public event Action<Side>? Prompt;

    /// <summary>The client link's state, with the connection's API (null when disconnected).</summary>
    public void OnLinkState(LinkState state, ILcuApi? api)
    {
        try
        {
            if (_disposed) return;
            if (state == LinkState.Disconnected || api is null)
            {
                if (_set is null && _link == LinkState.Disconnected) return;
                DropSet();
                _link = LinkState.Disconnected;
                RaiseChanged();
                return;
            }
            var changed = state != _link;
            _link = state;
            if (_set is null || !ReferenceEquals(_set.Api, api))
            {
                DropSet();
                var set = new ToolSet(api, time, random, settings, postLang, Log, sgpHandler);
                set.Session.Changed += () => ChangedBy(set);
                set.Session.Prompt += side => PromptBy(set, side);
                set.Ready.Changed += () => ChangedBy(set);
                set.Bench.Changed += () => ChangedBy(set);
                _set = set;
                ApplySettings(set);
                changed = true;
            }
            if (changed) RaiseChanged();
        }
        catch (Exception e)
        {
            LogFailure("link", e);
        }
    }

    /// <summary>
    /// A client event. Only the watched paths themselves count, as the plugin's eventPayload; the one exception is a
    /// lobby chat message, which arrives under /lol-chat/v1/conversations/&lt;id&gt;/messages. A Delete carries null data.
    /// </summary>
    public void OnEvent(LcuEvent e)
    {
        try
        {
            if (_set is not { } set || e?.Uri is not { } uri) return;
            var data = e.EventType == DeleteEvent ? null : e.Data;
            switch (uri)
            {
                case LcuPaths.Phase:
                    OnPhase(set, data);
                    return;
                case LcuPaths.Lobby:
                    _ = set.Session.OnLobbyAsync(data);
                    return;
                case LcuPaths.ChatPoll:
                    _ = set.Auto.ReadPlanAsync();
                    return;
                case LcuPaths.ReadyCheck:
                    set.Ready.OnReadyCheck(data);
                    return;
                case LcuPaths.ChampSelectSession:
                    set.Bench.OnSession(data);
                    return;
            }
            if (uri.StartsWith(ChatPrefix, StringComparison.Ordinal) && uri.Contains("/messages", StringComparison.Ordinal))
                _ = set.Auto.OnChatEventAsync(uri);
        }
        catch (Exception ex)
        {
            LogFailure("event", ex);
        }
    }

    /// <summary>The user changed a setting: the auto switch follows its switch, and auto accept arms or disarms.</summary>
    public void SettingsChanged()
    {
        try
        {
            if (_set is { } set) ApplySettings(set);
        }
        catch (Exception e)
        {
            LogFailure("settings", e);
        }
    }

    public async Task ShuffleAsync()
    {
        try
        {
            if (_set is { } set) await set.Session.ShuffleAsync();
        }
        catch (Exception e)
        {
            LogFailure("shuffle", e);
        }
    }

    /// <summary>Posts the shuffle candidate; <see cref="SendNote.None"/> without a connection.</summary>
    public async Task<SendNote> ConfirmAsync()
    {
        try
        {
            return _set is { } set ? await set.Session.ConfirmAsync() : SendNote.None;
        }
        catch (Exception e)
        {
            LogFailure("confirm", e);
            return SendNote.Failed;
        }
    }

    public void Cancel()
    {
        try
        {
            _set?.Session.Cancel();
        }
        catch (Exception e)
        {
            LogFailure("cancel", e);
        }
    }

    /// <summary>Moves the user to the team the split gives them; false without a connection.</summary>
    public async Task<bool> SwitchAsync()
    {
        try
        {
            return _set is { } set && await set.Session.SwitchAsync();
        }
        catch (Exception e)
        {
            LogFailure("switch", e);
            return false;
        }
    }

    /// <summary>Declines the ready check; false without a connection.</summary>
    public async Task<bool> DeclineAsync()
    {
        try
        {
            return _set is { } set && await set.Ready.DeclineAsync(set.Token);
        }
        catch (Exception e)
        {
            LogFailure("decline", e);
            return false;
        }
    }

    /// <summary>Swaps with a bench champion; false without a connection.</summary>
    public async Task<bool> SwapAsync(int championId)
    {
        try
        {
            return _set is { } set && await set.Bench.SwapAsync(championId, set.Token);
        }
        catch (Exception e)
        {
            LogFailure("bench swap", e);
            return false;
        }
    }

    /// <summary>A champion's icon (PNG bytes); null without a connection or when the client has none.</summary>
    public async Task<byte[]?> IconAsync(int championId)
    {
        try
        {
            return _set is { } set ? await set.Catalog.IconAsync(championId, set.Token) : null;
        }
        catch (Exception e)
        {
            LogFailure("icon", e);
            return null;
        }
    }

    /// <summary>Disposes the tool set; later calls do nothing.</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DropSet();
        _link = LinkState.Disconnected;
    }

    private void OnPhase(ToolSet set, JsonNode? data)
    {
        var phase = data is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;
        set.Phase = phase;
        // The bench first: every change raised for this phase then shows the bench that belongs to it.
        set.Bench.OnPhase(phase);
        set.Session.OnPhase(phase);
        set.Ready.OnPhase(phase);
        if (phase != ChampSelectPhase)
        {
            set.ModeRequested = false;
            if (set.Mayhem)
            {
                set.Mayhem = false;
                ChangedBy(set);
            }
            return;
        }
        if (!set.ModeRequested)
        {
            set.ModeRequested = true;
            _ = LoadModeAsync(set, ++set.ChampSelects);
        }
        if (set.CatalogRequested) return;
        set.CatalogRequested = true;
        _ = LoadCatalogAsync(set);
    }

    // One read of the gameflow session per champion select: Mayhem shows champion win rates. An answer for a champion
    // select that ended, or for a connection that is gone, is dropped; a failed read means no Mayhem.
    private async Task LoadModeAsync(ToolSet set, int champSelect)
    {
        try
        {
            var session = await set.Api.GetJsonAsync(LcuPaths.GameflowSession, set.Token);
            if (!ReferenceEquals(_set, set) || set.ChampSelects != champSelect || set.Phase != ChampSelectPhase) return;
            var mayhem = GameMode.IsMayhem(session);
            if (mayhem == set.Mayhem) return;
            set.Mayhem = mayhem;
            ChangedBy(set);
        }
        catch (Exception e)
        {
            LogFailure("game mode", e);
        }
    }

    // One load per set that brings names: the bench shows names instead of ids as soon as they arrive. A load without
    // names (the client not ready, a failed read) is tried again at the next ChampSelect.
    private async Task LoadCatalogAsync(ToolSet set)
    {
        try
        {
            await set.Catalog.LoadAsync(set.Token);
            ChangedBy(set);
        }
        catch (Exception e)
        {
            LogFailure("champion names", e);
        }
        finally
        {
            if (set.Catalog.Names.Count == 0) set.CatalogRequested = false;
        }
    }

    private void ApplySettings(ToolSet set)
    {
        set.Auto.SetEnabled(settings().AutoSwitch);
        set.Ready.SettingChanged();
    }

    private void DropSet()
    {
        if (_set is not { } set) return;
        _set = null;
        set.Dispose();
    }

    // A set that is gone raises nothing.
    private void ChangedBy(ToolSet set)
    {
        if (ReferenceEquals(_set, set)) RaiseChanged();
    }

    private void PromptBy(ToolSet set, Side side)
    {
        if (!ReferenceEquals(_set, set)) return;
        try
        {
            Prompt?.Invoke(side);
        }
        catch (Exception e)
        {
            LogFailure("prompt listener", e);
        }
    }

    // A failing listener must not break the routing or reach the client link.
    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            LogFailure("change listener", e);
        }
    }

    // Also the tools' log: one that throws must not break a tool.
    private void Log(string line)
    {
        try
        {
            log?.Invoke(line);
        }
        catch (Exception)
        {
            // Nowhere left to report it.
        }
    }

    private void LogFailure(string what, Exception e) => Log($"lobby hub: {what} failed ({e.GetType().Name})");

    /// <summary>The tools of one connection. Disposing it stops the auto switch and cancels the set's requests.</summary>
    private sealed class ToolSet : IDisposable
    {
        private readonly CancellationTokenSource _life = new();

        public ToolSet(ILcuApi api, TimeProvider time, Func<double> random, Func<Settings> settings, Func<Lang> postLang,
            Action<string> log, HttpMessageHandler? sgpHandler)
        {
            Api = api;
            Token = _life.Token;
            Auto = new AutoSwitch(api, time, log);
            History = new MatchHistory(api, sgpHandler, time, log);
            Session = new LobbySession(api, Auto, new ShuffleLock(time), new RatingBook(History, time, log), History, time, random,
                postLang, () => settings().AutoSwitch, () => settings().SwitchPrompt, log);
            Ready = new ReadyCheckTool(api, time, random, () => settings().AutoAccept, log);
            Bench = new BenchTool(api, log);
            Catalog = new ChampionCatalog(api);
        }

        public ILcuApi Api { get; }

        /// <summary>Cancelled when the set is disposed; rating loads do not use it (they are never cancelled).</summary>
        public CancellationToken Token { get; }

        public AutoSwitch Auto { get; }

        public MatchHistory History { get; }

        public LobbySession Session { get; }

        public ReadyCheckTool Ready { get; }

        public BenchTool Bench { get; }

        public ChampionCatalog Catalog { get; }

        public string? Phase { get; set; }

        /// <summary>A champion-name load runs or brought names.</summary>
        public bool CatalogRequested { get; set; }

        /// <summary>This champion select's mode was asked for; cleared at each phase outside champion select.</summary>
        public bool ModeRequested { get; set; }

        /// <summary>Counts champion selects, so a late mode answer is matched to its own.</summary>
        public int ChampSelects { get; set; }

        /// <summary>This champion select is ARAM Mayhem.</summary>
        public bool Mayhem { get; set; }

        public void Dispose()
        {
            // First: a pending retry or read must not move the user, nor a pending auto accept answer, through a client
            // that is gone. Leaving the ReadyCheck phase cancels the accept; the set is no longer current, so the
            // change it raises goes nowhere.
            Auto.Dispose();
            Ready.OnPhase(null);
            // Its own HTTP client only; a handler passed in is not disposed (MatchHistory: disposeHandler false).
            History.Dispose();
            _life.Cancel();
            _life.Dispose();
        }
    }
}
