using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Lobby;

/// <summary>The ARAM bench: whether champion select has one and which champions sit on it.</summary>
/// <param name="SessionRead">
/// The state comes from a champion-select session. <see cref="None"/> has none: the session is not read yet in this
/// champion select, or there is no champion select, so whether it is ARAM is not known.
/// </param>
/// <param name="OwnChampionId">The player's own champion (<c>myTeam</c> at <c>localPlayerCellId</c>); 0 when none or unknown.</param>
public sealed record BenchState(bool Aram, IReadOnlyList<int> ChampionIds, bool SwapFailed, bool SessionRead = true,
    int OwnChampionId = 0)
{
    public static readonly BenchState None = new(false, [], false, SessionRead: false);

    /// <summary>A session read that has no bench.</summary>
    public static readonly BenchState NotAram = new(false, [], false);
}

/// <summary>The instant bench swap of tools.js, on a click of the user's. Runs on the lobby's one synchronization context.</summary>
public sealed class BenchTool(ILcuApi lcu, Action<string>? log = null)
{
    /// <summary>ARAM champion select is a session with <c>benchEnabled: true</c>; ids come from <c>benchChampions</c>, else <c>benchChampionIds</c>.</summary>
    public static BenchState Read(JsonNode? session)
    {
        if (session is not JsonObject obj) return BenchState.None;
        var own = OwnChampion(obj);
        if (obj["benchEnabled"] is not JsonValue enabled || !enabled.TryGetValue<bool>(out var on) || !on)
        {
            return own == 0 ? BenchState.NotAram : BenchState.NotAram with { OwnChampionId = own };
        }
        List<int> ids = [];
        if (obj["benchChampions"] is JsonArray champions)
        {
            foreach (var item in champions) Add(ids, (item as JsonObject)?["championId"]);
        }
        else if (obj["benchChampionIds"] is JsonArray plain)
        {
            foreach (var item in plain) Add(ids, item);
        }
        return new BenchState(true, ids, false, OwnChampionId: own);
    }

    // The champion of the myTeam entry whose cellId is localPlayerCellId; 0 when there is none yet.
    private static int OwnChampion(JsonObject session)
    {
        if (!TryId(session["localPlayerCellId"], allowZero: true, out var cell) || session["myTeam"] is not JsonArray team) return 0;
        foreach (var item in team)
        {
            if (item is JsonObject member && TryId(member["cellId"], allowZero: true, out var memberCell) && memberCell == cell)
                return TryId(member["championId"], allowZero: false, out var champion) ? champion : 0;
        }
        return 0;
    }

    private static bool TryId(JsonNode? node, bool allowZero, out int id)
    {
        id = 0;
        if (node is not JsonValue value || !value.TryGetValue<double>(out var number) || Math.Floor(number) != number
            || number > int.MaxValue || number < (allowZero ? 0 : 1)) return false;
        id = (int)number;
        return true;
    }

    private static void Add(List<int> ids, JsonNode? node)
    {
        if (TryId(node, allowZero: false, out var id)) ids.Add(id);
    }

    public BenchState State { get; private set; } = BenchState.None;

    private string? _phase;

    /// <summary>
    /// The gameflow phase. A session belongs to one champion select, so each change to a phase outside it clears the
    /// bench: a session whose Delete never came never counts for the next champion select. A session read before its
    /// phase (the socket may bring it during the ready check) stays for the champion select that follows.
    /// </summary>
    public void OnPhase(string? phase)
    {
        if (phase == _phase) return;
        _phase = phase;
        if (phase == "ChampSelect" || State.Equals(BenchState.None)) return;
        State = BenchState.None;
        Changed?.Invoke();
    }

    /// <summary>Raised when the bench, the swap flag or the own champion changes.</summary>
    public event Action? Changed;

    /// <summary>The champion-select session, or null when there is none. A swap failure stays until the bench changes or the session ends.</summary>
    public void OnSession(JsonNode? session)
    {
        var next = Read(session);
        var sameBench = next.Aram && State.Aram && next.ChampionIds.SequenceEqual(State.ChampionIds);
        if (sameBench) next = next with { SwapFailed = State.SwapFailed };
        var same = sameBench && next.SwapFailed == State.SwapFailed && next.OwnChampionId == State.OwnChampionId;
        State = next;
        if (!same) Changed?.Invoke();
    }

    /// <summary>Swaps with a champion on the bench. False when it is not there or the client refuses.</summary>
    public async Task<bool> SwapAsync(int championId, CancellationToken ct)
    {
        if (!State.Aram || !State.ChampionIds.Contains(championId)) return false;
        var ok = false;
        try
        {
            var response = await lcu.PostAsync(LcuPaths.BenchSwap(championId), ct);
            ok = response.Ok;
            log?.Invoke(ok ? $"bench swap {championId}" : $"bench swap {championId} failed: status {response.Status}");
        }
        catch (Exception e)
        {
            log?.Invoke($"bench swap {championId} failed: {e.GetType().Name}");
        }
        if (!State.Aram || State.SwapFailed == !ok) return ok; // the session ended during the swap
        State = State with { SwapFailed = !ok };
        Changed?.Invoke();
        return ok;
    }
}
