using System.Globalization;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Lobby;

/// <summary>The auto switch's note: moved to a side, waiting for a seat, or the move failed.</summary>
public enum AutoStatus { MovedBlue, MovedRed, Waiting, Failed }

/// <summary>The plan read from the lobby chat, with the lobby's key and the puuid of the player who posted it.</summary>
public sealed record PlanState(string? LobbyKey, TeamPlan Plan, string? Sender);

/// <summary>
/// Moves the local player to the side the newest verified team post in the lobby chat gives them, while the
/// switch is on, with at least <see cref="TeamPosts.AttemptGapMs"/> between moves (autoswitch.js createAutoSwitch).
/// It also reads the plan, the ignored-line flag and the start of each team post for the shuffle lock, whatever
/// the switch. Runs on the lobby's one synchronization context; its public async methods never throw. Once
/// disposed it sends nothing, raises nothing and ignores every call.
/// </summary>
public sealed class AutoSwitch(ILcuApi lcu, TimeProvider time, Action<string>? log = null) : IDisposable
{
    private const int DefaultSpectatorSeats = 4;
    private const string CustomGame = "customGame";

    private sealed record Summoner(string Puuid, string? GameName, string? TagLine);

    private bool _enabled;
    private long _enabledAt;
    private Roster? _roster;
    private JsonNode? _lobby;
    private long _enteredAt;
    private Side? _target;
    // Time of the newest team line that set a target; older lines never re-arm it.
    private long _armedAt;
    private AutoStatus? _status;
    private bool _moved;
    private long? _lastAttemptAt;
    private CancellationTokenSource? _retry;
    private Task? _retryTask;
    private bool _busy;
    private bool _dirty;
    private int _generation;
    private int _refreshSeq;
    private string? _conversationId;
    private Summoner? _me;
    private PlanState? _plan;
    private bool _ignored;
    private string? _ignoredKey;
    // Messages already counted for the shuffle lock, and whether the chat was read yet.
    private HashSet<string> _seenPosts = new(StringComparer.Ordinal);
    private bool _chatRead;
    private bool _disposed;

    public AutoStatus? Status => _status;

    public event Action<AutoStatus?>? StatusChanged;

    /// <summary>Raised when the plan, its lobby key or its sender changes, compared by value; null without a plan.</summary>
    public event Action<PlanState?>? PlanChanged;

    /// <summary>The start (<see cref="ShuffleLock.PostStart"/>, in ms) of each verified team post not seen before in this lobby.</summary>
    public event Action<long>? TeamPostSeen;

    /// <summary>Whether the newest team-looking line was ignored for its code, with that message's key.</summary>
    public event Action<bool, string?>? IgnoredChanged;

    /// <summary>The pending held-back attempt, for tests; null when no retry is pending.</summary>
    internal Task? RetryTask => _retryTask;

    /// <summary>
    /// Stops for good, as when the client link goes: drops a pending retry and discards whatever is in flight, so
    /// no move goes out through this client and no event is raised. Calling it again does nothing.
    /// </summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _generation++;
        CancelRetry();
    }

    public void SetEnabled(bool on)
    {
        if (_disposed || on == _enabled) return;
        _enabled = on;
        _generation++;
        ResetTarget();
        if (on) _enabledAt = Now();
    }

    /// <summary>The lobby changed: <paramref name="roster"/> is <see cref="Roster.Read"/> of it, null outside a custom lobby.</summary>
    public async Task OnLobbyAsync(Roster? roster, JsonNode? lobby)
    {
        try
        {
            if (_disposed) return;
            var changed = roster is null || _roster is null || roster.LobbyKey != _roster.LobbyKey;
            _roster = roster;
            _lobby = lobby;
            if (changed)
            {
                _generation++;
                _conversationId = null;
                _seenPosts = new HashSet<string>(StringComparer.Ordinal);
                _chatRead = false;
                ResetTarget();
                SetPlan(null);
                SetIgnored(false);
                if (roster is not null) _enteredAt = Now();
            }
            await AttemptAsync();
        }
        catch (Exception e)
        {
            LogFailure("lobby", e);
        }
    }

    /// <summary>Reads the lobby chat once now: a lobby joined later already holds team lines.</summary>
    public async Task ReadPlanAsync()
    {
        try
        {
            if (_disposed || _roster is null) return;
            var g = _generation;
            var id = await LobbyConversationIdAsync(g);
            if (g != _generation || id is null) return;
            await RefreshAssignmentAsync(id, g);
            if (g == _generation) await AttemptAsync();
        }
        catch (Exception e)
        {
            LogFailure("plan read", e);
        }
    }

    /// <summary>A chat event: a new message of the lobby conversation reads the chat again.</summary>
    public async Task OnChatEventAsync(string uri)
    {
        try
        {
            if (_disposed || _roster is null || uri is null) return;
            if (!uri.StartsWith(LcuPaths.Conversations + "/", StringComparison.Ordinal) || !uri.Contains("/messages", StringComparison.Ordinal)) return;
            var g = _generation;
            var id = await LobbyConversationIdAsync(g);
            if (g != _generation || id is null || !TeamPosts.IsConversationMessageUri(uri, id)) return;
            await RefreshAssignmentAsync(id, g);
            if (g == _generation) await AttemptAsync();
        }
        catch (Exception e)
        {
            LogFailure("chat", e);
        }
    }

    private long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

    // A log that throws must not turn a move into a failure or escape an entry point.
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

    private void LogFailure(string what, Exception e) => Log($"auto switch: {what} failed ({e.GetType().Name})");

    // A failing listener must not break the switch, as the plugin's try/catch around each callback.
    // Nothing is raised once disposed.
    private void Raise(string what, Action raise)
    {
        if (_disposed) return;
        try
        {
            raise();
        }
        catch (Exception e)
        {
            LogFailure(what + " listener", e);
        }
    }

    // Reports the start time of every team post not seen before. The first read of a lobby's chat
    // is history (see ShuffleLock.PostStart); later ones arrived while we watched.
    private void ReportPosts(List<ChatMessage> list, string? partyId)
    {
        var firstSeen = Now();
        var live = _chatRead;
        _chatRead = true;
        foreach (var message in list)
        {
            if (TeamPosts.TeamPostOf(message, partyId) is null) continue;
            if (!_seenPosts.Add(TeamPosts.MessageKey(message))) continue;
            var start = ShuffleLock.PostStart(firstSeen, JsText.ParseTimeMs(message.Timestamp), live);
            Raise("team post", () => TeamPostSeen?.Invoke(start));
        }
    }

    // Reports the plan read from the chat (with the lobby's key and the puuid of the player who
    // posted it), or null.
    private void SetPlan(TeamPlan? plan, string? sender = null)
    {
        var next = plan is not null && _roster is not null ? new PlanState(_roster.LobbyKey, plan, sender) : null;
        if (SamePlan(next, _plan)) return;
        _plan = next;
        Raise("plan", () => PlanChanged?.Invoke(next));
    }

    // By value, as the plugin compares the JSON of { lobbyKey, team1, team2, sender }: the same teams
    // posted again by another player are a change.
    private static bool SamePlan(PlanState? a, PlanState? b)
    {
        if (a is null || b is null) return a is null && b is null;
        return a.LobbyKey == b.LobbyKey && a.Sender == b.Sender
            && a.Plan.Team1.SequenceEqual(b.Plan.Team1, StringComparer.Ordinal)
            && a.Plan.Team2.SequenceEqual(b.Plan.Team2, StringComparer.Ordinal);
    }

    // Reports whether the newest team-looking line was ignored for its code, with that message's
    // key; a newer ignored line reports again.
    private void SetIgnored(bool value, string? key = null)
    {
        if (value == _ignored && key == _ignoredKey) return;
        _ignored = value;
        _ignoredKey = key;
        Raise("notice", () => IgnoredChanged?.Invoke(value, key));
    }

    private void SetStatus(AutoStatus? value)
    {
        if (value == _status) return;
        _status = value;
        Raise("status", () => StatusChanged?.Invoke(value));
    }

    private void CancelRetry()
    {
        if (_retry is not { } retry) return;
        _retry = null;
        _retryTask = null;
        retry.Cancel();
        retry.Dispose();
    }

    // One deferred attempt for a move the gap held back, so a seat that opens just after our last
    // move is still taken without another lobby update.
    private void ScheduleRetry(long delayMs)
    {
        if (_retry is not null) return;
        var g = _generation;
        var retry = new CancellationTokenSource();
        _retry = retry;
        // At least 1 ms: a zero delay would complete inline and attempt again inside this attempt, where the
        // plugin's setTimeout(fn, 0) runs later. The gap only holds a move back with 1 ms or more to go anyway.
        _retryTask = RetryAsync(Math.Max(1, delayMs), g, retry);
    }

    // Never faults: tests await it.
    private async Task RetryAsync(long delayMs, int g, CancellationTokenSource retry)
    {
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(delayMs), time, retry.Token);
            // A cancel after the timer fired, before this ran on the context, still drops it.
            if (_retry != retry) return;
            _retry = null;
            _retryTask = null;
            retry.Dispose();
            if (g == _generation) await AttemptAsync();
        }
        catch (OperationCanceledException) when (retry.IsCancellationRequested)
        {
            // Dropped by CancelRetry.
        }
        catch (Exception e)
        {
            LogFailure("retry", e);
        }
    }

    private void ResetTarget()
    {
        CancelRetry();
        _target = null;
        _armedAt = 0;
        _moved = false;
        _lastAttemptAt = null;
        SetStatus(null);
    }

    // Read once and kept, as the plugin keeps `me`.
    private async Task<Summoner?> CurrentSummonerAsync()
    {
        if (_me is not null) return _me;
        var response = await lcu.SendAsync(HttpMethod.Get, LcuPaths.CurrentSummoner, null, CancellationToken.None);
        if (!response.Ok) return null;
        var data = JsonOf(response);
        if (JsValue.Text(JsValue.Get(data, "puuid")) is { Length: > 0 } puuid)
            _me = new Summoner(puuid, JsValue.Text(JsValue.Get(data, "gameName")), JsValue.Text(JsValue.Get(data, "tagLine")));
        return _me;
    }

    // Kept for the lobby; a lookup that crosses a lobby change is not kept.
    private async Task<string?> LobbyConversationIdAsync(int g)
    {
        if (_conversationId is not null) return _conversationId;
        var response = await lcu.SendAsync(HttpMethod.Get, LcuPaths.Conversations, null, CancellationToken.None);
        var list = response.Ok ? JsonOf(response) : null;
        if (g != _generation) return null;
        var found = list is JsonArray array ? array.FirstOrDefault(c => JsValue.Text(JsValue.Get(c, "type")) == CustomGame) : null;
        _conversationId = JsValue.Text(JsValue.Get(found, "id")) is { Length: > 0 } id ? id : null;
        return _conversationId;
    }

    // res.json(): throws on a body that is not JSON.
    private static JsonNode? JsonOf(LcuResponse response) => JsonNode.Parse(response.Body);

    private static Spot? SpotOf(Roster roster, string puuid)
    {
        foreach (var player in roster.Players)
        {
            if (player.Puuid == puuid) return player.Spot;
        }
        foreach (var spectator in roster.Spectators)
        {
            if (spectator.Puuid == puuid) return Spot.Spectator;
        }
        return null;
    }

    // A lobby whose spectator policy is NotAllowed has no spectator seats at all.
    private static int SpectatorSeatsOf(JsonNode? lobby)
    {
        var config = JsValue.Get(lobby, "gameConfig");
        if (JsValue.Text(JsValue.Get(config, "spectatorPolicy")) == "NotAllowed") return 0;
        var seats = JsValue.Number(JsValue.Get(config, "maxLobbySpectatorCount"));
        if (!double.IsFinite(seats)) return DefaultSpectatorSeats;
        // A whole count is below seats exactly when it is below ceil(seats).
        return (int)Math.Clamp(Math.Ceiling(seats), int.MinValue, int.MaxValue);
    }

    // The game name and name#tag, without empty ones, as the plugin's filter(Boolean).
    private static List<string> LabelsOf(Summoner summoner)
    {
        var labels = new List<string>(2);
        if (!string.IsNullOrEmpty(summoner.GameName)) labels.Add(summoner.GameName);
        if (!string.IsNullOrEmpty(summoner.TagLine)) labels.Add($"{summoner.GameName}#{summoner.TagLine}");
        return labels;
    }

    private async Task AttemptAsync()
    {
        if (_disposed || !_enabled || _roster is null || _target is null) return;
        if (_busy)
        {
            _dirty = true;
            return;
        }
        var g = _generation;
        var summoner = await CurrentSummonerAsync();
        if (g != _generation || summoner is null) return;
        if (_busy)
        {
            _dirty = true;
            return;
        }
        // NextMove takes a non-null Side, so return without a target (the plugin would go on with null).
        if (_roster is not { } roster || _target is not { } target) return;
        if (SpotOf(roster, summoner.Puuid) is not { } spot) return;
        var blue = roster.BotsBlue;
        var red = roster.BotsRed;
        foreach (var player in roster.Players)
        {
            if (player.Spot == Spot.Blue) blue++;
            else if (player.Spot == Spot.Red) red++;
        }
        var move = TeamPosts.NextMove(spot, target, blue, red, roster.Spectators.Count, roster.TeamSize, SpectatorSeatsOf(_lobby));
        if (move == Move.Arrived)
        {
            if (_moved) SetStatus(MovedTo(target));
            else if (_status is AutoStatus.Failed or AutoStatus.Waiting) SetStatus(null);
            // Arrived: let go of the target so the player's own later moves are not fought.
            // The note stays; a newly posted line arms the switch again.
            _target = null;
            _moved = false;
            CancelRetry();
            return;
        }
        if (move == Move.Wait)
        {
            SetStatus(AutoStatus.Waiting);
            return;
        }
        var at = Now();
        if (!TeamPosts.ShouldAttempt(_lastAttemptAt, at))
        {
            ScheduleRetry(_lastAttemptAt!.Value + TeamPosts.AttemptGapMs - at);
            return;
        }
        CancelRetry();
        _lastAttemptAt = at;
        _busy = true;
        try
        {
            var response = await lcu.PostAsync(TeamPosts.MovePath(move), CancellationToken.None);
            Log(response.Ok
                ? $"auto switch: moved to {MoveName(move)}"
                : string.Create(CultureInfo.InvariantCulture, $"auto switch: move failed ({response.Status})"));
            if (g != _generation) return;
            if (response.Ok)
            {
                _moved = true;
                SetStatus(move == Move.Spectator ? AutoStatus.Waiting : MovedTo(target));
                return;
            }
            SetStatus(response.Status == 400 && response.Text.Contains("TEAM_SIZE_LIMIT", StringComparison.Ordinal) ? AutoStatus.Waiting : AutoStatus.Failed);
        }
        catch (Exception e)
        {
            LogFailure("move", e);
            if (g == _generation) SetStatus(AutoStatus.Failed);
        }
        finally
        {
            _busy = false;
            if (_dirty)
            {
                _dirty = false;
                if (g == _generation) await AttemptAsync();
            }
        }
    }

    private static AutoStatus MovedTo(Side side) => side == Side.Blue ? AutoStatus.MovedBlue : AutoStatus.MovedRed;

    private static string MoveName(Move move) => move switch
    {
        Move.Team1 => "TEAM1",
        Move.Team2 => "TEAM2",
        _ => "SPECTATOR",
    };

    private async Task RefreshAssignmentAsync(string id, int g)
    {
        var seq = ++_refreshSeq;
        var summonerRead = CurrentSummonerAsync();
        var messagesRead = lcu.SendAsync(HttpMethod.Get, LcuPaths.Messages(id), null, CancellationToken.None);
        await Task.WhenAll(summonerRead, messagesRead);
        var summoner = await summonerRead;
        var response = await messagesRead;
        if (!response.Ok) return;
        var messages = JsonOf(response);
        // Apply only the newest read, and only if nothing was reset meanwhile.
        if (g != _generation || seq != _refreshSeq) return;
        List<ChatMessage> list = messages is JsonArray array ? [.. array.Select(ChatMessage.FromJson)] : [];
        var partyId = _roster?.LobbyKey;
        ReportPosts(list, partyId);
        var ignoredLine = TeamPosts.NewestIgnoredLine(list, partyId);
        SetIgnored(ignoredLine is not null, ignoredLine is null ? null : TeamPosts.MessageKey(ignoredLine));
        if (summoner is null) return;
        // The plan is read whatever the auto switch setting is.
        var newest = TeamPosts.NewestPlan(list, partyId);
        SetPlan(newest?.Plan, newest?.Sender);
        if (!_enabled) return;
        var since = Math.Max(Math.Max(_enabledAt, _enteredAt), _armedAt);
        var found = TeamPosts.LatestAssignment(list, LabelsOf(summoner), since, partyId);
        if (found is null) return;
        _armedAt = found.AtMs;
        if (found.Team == _target) return;
        _target = found.Team;
        _moved = false;
        _lastAttemptAt = null;
        CancelRetry();
        SetStatus(null);
    }
}
