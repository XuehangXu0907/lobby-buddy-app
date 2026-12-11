using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Lobby;

/// <summary>
/// The shuffle candidate as the window shows it: each team's names as a team line posts them, and how many past games
/// it was checked against. <paramref name="Me"/> is the player's own name as those lists show it, once the player's
/// Riot ID is read; null before.
/// </summary>
public sealed record TeamPreview(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2, int History, string? Me = null);

/// <summary>What the last Confirm did: nothing yet, sent, no lobby chat, no signature (no puuid or partyId), or a failed send.</summary>
public enum SendNote { None, Sent, NoChat, NoSignature, Failed }

/// <summary>
/// What the window shows of a custom lobby. LockSeconds is the shuffle lock's countdown, Busy a Confirm in progress,
/// BelongIn the team the current split puts the user on while they sit elsewhere, TeamFull a switch refused for a full
/// team, and NoteDetail the HTTP status or exception type of a failed send.
/// </summary>
public sealed record LobbyState(bool InCustomLobby, TeamPreview? Preview, int LockSeconds, bool Busy, Side? BelongIn,
    bool TeamFull, AutoStatus? Auto, bool IgnoredPost, SendNote Note, string? NoteDetail)
{ public static readonly LobbyState None = new(false, null, 0, false, null, false, null, false, SendNote.None, null); }

/// <summary>
/// The custom lobby's team tools (index.js onLobby, shuffleNow, doConfirm, postSplit, postToLobbyChat, afterNewPlan and
/// reminderSplit). A shuffle is a candidate only, until Confirm posts it to the lobby chat as signed team lines. The
/// user's own current result, else the newest team post, says which team the user belongs on, with a prompt and a
/// one-click switch. Runs on the lobby's one synchronization context; its public async methods never throw. It listens
/// to the auto switch but does not own it, so it never disposes it.
/// </summary>
public sealed class LobbySession
{
    private const string LobbyPhase = "Lobby", CustomGame = "customGame";
    private const int MaxSentSplits = 10;
    private static readonly TimeSpan HistoryWait = TimeSpan.FromMilliseconds(2500);

    // Keeps non-ASCII text as it is, as the plugin's JSON.stringify does. The body goes to the client's local API, never into HTML.
    private static readonly JsonSerializerOptions ChatJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    // A split of puuids; Blue is Team 1.
    private sealed record Teams(IReadOnlyList<string> Blue, IReadOnlyList<string> Red);

    // The shuffle shown in the preview, and how many past games it was checked against.
    private sealed record Candidate(Teams Teams, int History);

    private readonly ILcuApi _lcu;
    private readonly AutoSwitch _autoSwitch;
    private readonly ShuffleLock _lock;
    private readonly RatingBook _ratings;
    private readonly MatchHistory _history;
    private readonly TimeProvider _time;
    private readonly Func<double> _random;
    private readonly Func<Lang> _postLang;
    private readonly Func<bool> _autoSwitchOn;
    private readonly Func<bool> _promptOn;
    private readonly Action<string>? _log;

    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);
    private readonly HashSet<string> _pendingNames = new(StringComparer.Ordinal);
    // The splits this app sent, newest last; with the custom games read from the client they steer the variety.
    private readonly List<PastGame> _sentSplits = [];
    // (lobby, plan content, sender) of every plan already prompted for.
    private readonly HashSet<string> _prompted = new(StringComparer.Ordinal);
    private string? _phase;
    private Roster? _roster;
    // In a lobby, with its key (the plugin's lobbyKey, NO_LOBBY outside one); a key may be null.
    private bool _inLobby;
    private string? _lobbyKey;
    private string? _myPuuid;
    // The seated players whose ratings were last asked for, sorted.
    private string[]? _ratingsKey;
    private IReadOnlyList<PastGame> _historyGames = [];
    private Candidate? _candidate;
    private Teams? _result;
    private PlanState? _plan;
    private bool _shuffling;
    private bool _sending;
    private bool _teamFull;
    private bool _ignored;
    private AutoStatus? _auto;
    private SendNote _note;
    private string? _noteDetail;

    public LobbySession(ILcuApi lcu, AutoSwitch autoSwitch, ShuffleLock shuffleLock, RatingBook ratings, MatchHistory history,
        TimeProvider time, Func<double> random, Func<Lang> postLang, Func<bool> autoSwitchOn, Func<bool> promptOn, Action<string>? log = null)
    {
        _lcu = lcu;
        _autoSwitch = autoSwitch;
        _lock = shuffleLock;
        _ratings = ratings;
        _history = history;
        _time = time;
        _random = random;
        _postLang = postLang;
        _autoSwitchOn = autoSwitchOn;
        _promptOn = promptOn;
        _log = log;
        _auto = autoSwitch.Status;
        autoSwitch.StatusChanged += OnAutoStatus;
        autoSwitch.IgnoredChanged += OnIgnored;
        autoSwitch.TeamPostSeen += shuffleLock.PostedAt;
        autoSwitch.PlanChanged += OnPlan;
        shuffleLock.Changed += RaiseChanged;
    }

    /// <summary>The lobby as the window shows it; LockSeconds is read from the lock at each get.</summary>
    public LobbyState State => new(InCustomLobby, PreviewOf(), _lock.Remaining(), _sending, BelongIn(), _teamFull, _auto, _ignored, _note, _noteDetail);

    /// <summary>Raised when anything in <see cref="State"/> may have changed, a finished rating or name included.</summary>
    public event Action? Changed;

    /// <summary>
    /// A plan just arrived, the user's own post included, that puts the user on this team while auto switch is off and
    /// the prompt is on; once per lobby, plan content and sender.
    /// </summary>
    public event Action<Side>? Prompt;

    // In a custom lobby while its view is up: the phase is Lobby or not known yet.
    private bool InCustomLobby => _roster is not null && (_phase is null || _phase == LobbyPhase);

    public void OnPhase(string? phase)
    {
        if (phase == _phase) return;
        _phase = phase;
        // A candidate is stale once the lobby view is gone (index.js render).
        if (!InCustomLobby) _candidate = null;
        RaiseChanged();
    }

    /// <summary>The lobby resource changed (null when deleted).</summary>
    public async Task OnLobbyAsync(JsonNode? lobby)
    {
        try
        {
            var roster = Roster.Read(lobby);
            _myPuuid = Roster.LocalPuuid(lobby) ?? _myPuuid;
            _roster = roster;
            _teamFull = false;
            // Its synchronous part runs now, as the plugin calls it first; a move it may post is awaited below.
            var autoSwitchDone = _autoSwitch.OnLobbyAsync(roster, lobby);
            var newLobby = roster is not null && (!_inLobby || roster.LobbyKey != _lobbyKey);
            if (roster is null)
            {
                ClearLobby();
                _inLobby = false;
                _lobbyKey = null;
                _ratingsKey = null;
            }
            else
            {
                if (newLobby)
                {
                    ClearLobby();
                    _inLobby = true;
                    _lobbyKey = roster.LobbyKey;
                    _ = LoadHistoryAsync();
                }
                foreach (var member in roster.All) _ = ResolveNameAsync(member);
                LoadRatings(roster);
                if (_candidate is { } candidate && Placement.Outdated(roster, candidate.Teams.Blue, candidate.Teams.Red)) _candidate = null;
            }
            RaiseChanged();
            await autoSwitchDone;
            // After the lock was cleared: a post already in the chat locks this lobby again.
            if (newLobby) await _autoSwitch.ReadPlanAsync();
        }
        catch (Exception e)
        {
            LogFailure("lobby", e);
        }
    }

    /// <summary>Shuffles the seated players into a new candidate; nothing is posted. Refused while locked, shuffling or sending.</summary>
    public async Task ShuffleAsync()
    {
        try
        {
            if (!InCustomLobby || _shuffling || _sending || _lock.Locked) return;
            _shuffling = true;
            try
            {
                await WaitForHistoryAsync();
                // A post read during the wait locks the shuffle too.
                if (!InCustomLobby || _lock.Locked || _roster is not { } roster) return;
                List<string> ids = [.. roster.Players.Select(p => p.Puuid)];
                var anyReady = ids.Any(id => _ratings.Get(id) is { State: RatingState.Ready, Rating: not null });
                var past = Variety.WithSentSplits(_historyGames, _sentSplits);
                var split = Variety.VariedSplit(ids, id => _ratings.Get(id)?.Rating ?? Rating.Neutral, Variety.PairWeights(past), _random,
                    new Seats(roster.BotsBlue, roster.BotsRed, roster.TeamSize), balance: anyReady);
                _candidate = new Candidate(new Teams(split.Blue, split.Red), past.Count);
                SetNote(SendNote.None, null);
                Log(string.Create(CultureInfo.InvariantCulture, $"teams shuffled ({ids.Count} players, {past.Count} past games)"));
            }
            finally
            {
                _shuffling = false;
                RaiseChanged();
            }
        }
        catch (Exception e)
        {
            LogFailure("shuffle", e);
        }
    }

    /// <summary>
    /// Posts the candidate to the lobby chat as signed team lines; it becomes the result first. Runs at most once at a
    /// time: None when it did not run (no candidate, or a confirm in progress) or the lobby changed before it finished.
    /// </summary>
    public async Task<SendNote> ConfirmAsync()
    {
        if (_sending || _roster is not { } roster || _candidate is not { } candidate) return SendNote.None;
        _sending = true;
        try
        {
            var split = new Teams([.. candidate.Teams.Blue], [.. candidate.Teams.Red]);
            _result = split;
            SetNote(SendNote.None, null);
            RaiseChanged();
            var (note, detail, lines) = await PostSplitAsync(roster, split);
            if (LobbyChanged(roster.LobbyKey))
            {
                // No lock, sent split or note for the lobby we are in now; leaving or a new lobby cleared the old ones.
                Log("team post stopped: the lobby changed");
                return SendNote.None;
            }
            if (note == SendNote.Sent)
            {
                // Our own post locks at once, before the chat echo arrives.
                var now = Now();
                _lock.PostedAt(now);
                _sentSplits.Add(new PastGame(now, [split.Blue, split.Red]));
                if (_sentSplits.Count > MaxSentSplits) _sentSplits.RemoveAt(0);
                if (ReferenceEquals(_candidate, candidate)) _candidate = null;
                Log(string.Create(CultureInfo.InvariantCulture, $"teams posted ({lines} lines)"));
            }
            else if (note != SendNote.None)
            {
                Log(detail is null ? $"team post failed: {note}" : $"team post failed: {note} {detail}");
            }
            SetNote(note, detail);
            return note;
        }
        catch (Exception e)
        {
            LogFailure("confirm", e);
            SetNote(SendNote.Failed, e.GetType().Name);
            return SendNote.Failed;
        }
        finally
        {
            _sending = false;
            RaiseChanged();
        }
    }

    /// <summary>Drops the candidate.</summary>
    public void Cancel()
    {
        if (_candidate is null) return;
        _candidate = null;
        RaiseChanged();
    }

    /// <summary>Moves the user to the team <see cref="LobbyState.BelongIn"/> names; false without one or when the client refuses.</summary>
    public async Task<bool> SwitchAsync()
    {
        try
        {
            return BelongIn() is { } side && await MoveAsync(side);
        }
        catch (Exception e)
        {
            LogFailure("switch", e);
            return false;
        }
    }

    private long Now() => _time.GetUtcNow().ToUnixTimeMilliseconds();

    // A log that throws must not break the session or escape an entry point.
    private void Log(string line)
    {
        try
        {
            _log?.Invoke(line);
        }
        catch (Exception)
        {
            // Nowhere left to report it.
        }
    }

    private void LogFailure(string what, Exception e) => Log($"lobby: {what} failed ({e.GetType().Name})");

    // A failing listener must not break the session, as the plugin's try/catch around render.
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

    private void SetNote(SendNote note, string? detail)
    {
        _note = note;
        _noteDetail = detail;
    }

    // Leaving a lobby or entering another: nothing of the last one's sends stays.
    private void ClearLobby()
    {
        _lock.Clear();
        _result = null;
        _candidate = null;
        SetNote(SendNote.None, null);
    }

    private void OnAutoStatus(AutoStatus? status)
    {
        _auto = status;
        RaiseChanged();
    }

    private void OnIgnored(bool ignored, string? key)
    {
        _ignored = ignored;
        RaiseChanged();
    }

    private void OnPlan(PlanState? plan)
    {
        _plan = plan;
        // afterNewPlan: the newest post is the plan for everyone, so a post by anyone else (the same teams included)
        // drops my result and candidate. My own post says what my result says and keeps both.
        if (plan is not null && (_myPuuid is null || plan.Sender != _myPuuid))
        {
            _result = null;
            _candidate = null;
        }
        if (plan is not null) PromptFor(plan);
        RaiseChanged();
    }

    private void PromptFor(PlanState plan)
    {
        if (_autoSwitchOn() || !_promptOn() || BelongIn() is not { } side || !_prompted.Add(PlanKey(plan))) return;
        try
        {
            Prompt?.Invoke(side);
        }
        catch (Exception e)
        {
            LogFailure("prompt listener", e);
        }
    }

    // (lobby, plan content, sender) as JSON text, so different plans never share a key.
    private static string PlanKey(PlanState plan)
    {
        static JsonArray Names(IReadOnlyList<string> names) => new([.. names.Select(name => JsonValue.Create(name))]);
        return new JsonArray(JsonValue.Create(plan.LobbyKey), Names(plan.Plan.Team1), Names(plan.Plan.Team2), JsonValue.Create(plan.Sender))
            .ToJsonString();
    }

    // The member's name (Riot ID), else their name in the lobby data, else the unknown player in the app's language.
    private string NameOf(string puuid)
    {
        if (_names.TryGetValue(puuid, out var name)) return name;
        var member = _roster?.All.FirstOrDefault(m => m.Puuid == puuid);
        return Placement.DisplayName(null, null, member?.FallbackName, TeamLines.UnknownPlayer(_postLang()));
    }

    // Once per member; only a real name is kept, so a later lobby update asks again for a member without one.
    private async Task ResolveNameAsync(Member member)
    {
        var puuid = member.Puuid;
        if (puuid.Length == 0 || _names.ContainsKey(puuid) || !_pendingNames.Add(puuid)) return;
        try
        {
            var summoner = await _lcu.GetJsonAsync(LcuPaths.SummonerByPuuid(puuid), CancellationToken.None);
            if (JsValue.Text(JsValue.Get(summoner, "gameName")) is not { Length: > 0 } gameName) return;
            _names[puuid] = Placement.DisplayName(gameName, JsValue.Text(JsValue.Get(summoner, "tagLine")), member.FallbackName,
                TeamLines.UnknownPlayer(_postLang()));
            // A plan is matched by name: it may place me only now. The prompt key keeps it to once per plan.
            if (_plan is { } plan) PromptFor(plan);
            RaiseChanged();
        }
        catch (Exception e)
        {
            LogFailure("name lookup", e);
        }
        finally
        {
            _pendingNames.Remove(puuid);
        }
    }

    // When the set of seated players changed. A load is never cancelled (the plugin never cancels one); the book skips
    // players a load already runs for.
    private void LoadRatings(Roster roster)
    {
        List<string> ids = [.. roster.Players.Select(p => p.Puuid)];
        string[] key = [.. ids.Order(StringComparer.Ordinal)];
        if (_ratingsKey is not null && key.SequenceEqual(_ratingsKey, StringComparer.Ordinal)) return;
        _ratingsKey = key;
        _ = LoadRatingsAsync(ids);
    }

    private async Task LoadRatingsAsync(List<string> ids)
    {
        try
        {
            await _ratings.LoadAsync(ids, RaiseChanged, CancellationToken.None);
        }
        catch (Exception e)
        {
            LogFailure("ratings", e);
        }
    }

    // My recent custom games (the history caches them for 5 minutes); never throws.
    private async Task LoadHistoryAsync()
    {
        try
        {
            var puuid = await CurrentPuuidAsync();
            if (puuid is null) return;
            _myPuuid = puuid;
            _historyGames = await _history.RecentCustomTeamsAsync(puuid, CancellationToken.None);
        }
        catch (Exception e)
        {
            LogFailure("history", e);
        }
    }

    // Waits at most 2.5 s for my history (index.js withTimeout(loadHistory(), 2500)); a slower read still lands later.
    private async Task WaitForHistoryAsync()
    {
        var load = LoadHistoryAsync();
        if (load.IsCompleted) return;
        using var timeout = new CancellationTokenSource();
        await Task.WhenAny(load, Task.Delay(HistoryWait, _time, timeout.Token));
        timeout.Cancel();
    }

    // The current summoner's puuid, or null when it cannot be read.
    private async Task<string?> CurrentPuuidAsync()
    {
        try
        {
            var data = await _lcu.GetJsonAsync(LcuPaths.CurrentSummoner, CancellationToken.None);
            return JsValue.Text(JsValue.Get(data, "puuid")) is { Length: > 0 } puuid ? puuid : null;
        }
        catch (Exception e)
        {
            LogFailure("summoner read", e);
            return null;
        }
    }

    private TeamPreview? PreviewOf()
    {
        if (_candidate is not { } candidate || _roster is not { } roster) return null;
        // My name as the lists show it (short, or full when another member shares it); only once my own name is read.
        var me = _myPuuid is { } puuid && _names.ContainsKey(puuid) ? Placement.Label(puuid, roster, NameOf) : null;
        return new TeamPreview(LabelsOf(candidate.Teams.Blue, roster), LabelsOf(candidate.Teams.Red, roster), candidate.History, me);
    }

    private List<string> LabelsOf(IReadOnlyList<string> ids, Roster roster) => [.. ids.Select(id => Placement.Label(id, roster, NameOf))];

    // My entry among the pending moves of the current split, else null; none outside the lobby view (index.js builds its
    // action state only while inLobby), so Switch posts no move the client refuses in champion select.
    private Side? BelongIn()
    {
        if (!InCustomLobby || _roster is not { } roster || _myPuuid is not { } me) return null;
        foreach (var move in Placement.PendingMoves(SplitOf(roster), roster, NameOf))
        {
            if (move.Puuid == me) return move.Team;
        }
        return null;
    }

    // reminderSplit: the local result while it is about the players seated now, else the plan read for this lobby.
    private SplitRef? SplitOf(Roster roster)
    {
        if (_result is { } result && !Placement.Outdated(roster, result.Blue, result.Red)) return new SplitRef(result.Blue, result.Red, ByName: false);
        return _plan is { } plan && plan.LobbyKey == roster.LobbyKey ? new SplitRef(plan.Plan.Team1, plan.Plan.Team2, ByName: true) : null;
    }

    // postSplit: one signed line per team. The lines and the lobby are fixed before any await, so nothing that happens
    // meanwhile changes what is posted. Everyone else in the lobby, spectators included, counts for name clashes.
    private async Task<(SendNote Note, string? Detail, int Lines)> PostSplitAsync(Roster roster, Teams split)
    {
        var inSplit = new HashSet<string>(split.Blue.Concat(split.Red), StringComparer.Ordinal);
        List<string> others = [.. roster.All.Where(m => !inSplit.Contains(m.Puuid)).Select(m => NameOf(m.Puuid))];
        var lines = TeamLines.Format(split.Blue, split.Red, NameOf, others, _postLang());
        if (lines.Count == 0) return (SendNote.None, null, 0);
        var partyId = roster.LobbyKey;
        var puuid = await CurrentPuuidAsync();
        if (puuid is not null) _myPuuid = puuid;
        var signed = TeamLines.Sign(lines, puuid, partyId, _random);
        if (signed is null) return (SendNote.NoSignature, null, 0);
        var (note, detail) = await PostToLobbyChatAsync(signed, partyId);
        return (note, detail, signed.Count);
    }

    // postToLobbyChat: the lines in order to the custom game's conversation, stopping at the first failure and before
    // any line once the lobby they were signed for is gone (the caller sees the change).
    private async Task<(SendNote Note, string? Detail)> PostToLobbyChatAsync(IReadOnlyList<string> lines, string? partyId)
    {
        try
        {
            var list = await _lcu.GetJsonAsync(LcuPaths.Conversations, CancellationToken.None);
            var conversation = list is JsonArray array ? array.FirstOrDefault(c => JsValue.Text(JsValue.Get(c, "type")) == CustomGame) : null;
            if (JsValue.Text(JsValue.Get(conversation, "id")) is not { Length: > 0 } id) return (SendNote.NoChat, null);
            foreach (var line in lines)
            {
                if (LobbyChanged(partyId)) return (SendNote.None, null);
                var body = new JsonObject { ["type"] = "chat", ["body"] = line }.ToJsonString(ChatJson);
                var post = await _lcu.PostAsync(LcuPaths.Messages(id), CancellationToken.None, body);
                if (!post.Ok) return (SendNote.Failed, post.Status.ToString(CultureInfo.InvariantCulture));
            }
            return (SendNote.Sent, null);
        }
        catch (Exception e)
        {
            return (SendNote.Failed, e.GetType().Name);
        }
    }

    // True when the user left the lobby with this key or is in another one now.
    private bool LobbyChanged(string? lobbyKey) => _roster is not { } roster || roster.LobbyKey != lobbyKey;

    private async Task<bool> MoveAsync(Side side)
    {
        var name = side == Side.Blue ? "TEAM1" : "TEAM2";
        LcuResponse response;
        try
        {
            response = await _lcu.PostAsync(TeamPosts.MovePath(side == Side.Blue ? Move.Team1 : Move.Team2), CancellationToken.None);
        }
        catch (Exception e)
        {
            Log($"switch: {name} {e.GetType().Name}");
            return false;
        }
        Log(string.Create(CultureInfo.InvariantCulture, $"switch: {name} {response.Status}"));
        if (response.Status == 400 && response.Text.Contains("TEAM_SIZE_LIMIT", StringComparison.Ordinal) && !_teamFull)
        {
            _teamFull = true;
            RaiseChanged();
        }
        return response.Ok;
    }
}
