using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lobby;

/// <summary>A human in a custom lobby: puuid, summoner id, seat, and the name the lobby data carries ("" without one).</summary>
public sealed record Member(string Puuid, long? SummonerId, Spot Spot, string FallbackName);

/// <summary>
/// A custom lobby as the plugin reads it (index.js readRoster): the humans on team 100 (blue) then
/// team 200 (red), the human spectators, the bots on each side and the seats per team.
/// </summary>
public sealed record Roster(string? LobbyKey, IReadOnlyList<Member> Players, IReadOnlyList<Member> Spectators, int BotsBlue, int BotsRed, int TeamSize)
{
    private const int DefaultTeamSize = 5;

    /// <summary>Everyone in the lobby: the players, then the spectators.</summary>
    public IEnumerable<Member> All => Players.Concat(Spectators);

    /// <summary>
    /// The roster of a custom lobby, else null (gameConfig.isCustom must be true). TeamSize is
    /// maxTeamSize, or 5 when it is absent or 0. A team list that is not an array reads as empty and a
    /// member that is not an object is left out (the plugin would throw); a name or puuid that is not
    /// a string reads as absent.
    /// </summary>
    public static Roster? Read(JsonNode? lobby)
    {
        var config = JsValue.Get(lobby, "gameConfig");
        if (config is not JsonObject || JsValue.Get(config, "isCustom")?.GetValueKind() != JsonValueKind.True) return null;
        var team100 = JsValue.Get(config, "customTeam100");
        var team200 = JsValue.Get(config, "customTeam200");
        return new Roster(
            JsValue.Text(JsValue.Get(lobby, "partyId")),
            [.. Humans(team100, Spot.Blue), .. Humans(team200, Spot.Red)],
            [.. Humans(JsValue.Get(config, "customSpectators"), Spot.Spectator)],
            MembersOf(team100).Count(IsBot),
            MembersOf(team200).Count(IsBot),
            TeamSizeOf(JsValue.Get(config, "maxTeamSize")));
    }

    /// <summary>The local player's puuid (lobby.localMember.puuid), or null.</summary>
    public static string? LocalPuuid(JsonNode? lobby) =>
        JsValue.Text(JsValue.Get(JsValue.Get(lobby, "localMember"), "puuid")) is { Length: > 0 } puuid ? puuid : null;

    private static IEnumerable<JsonObject> MembersOf(JsonNode? list) => list is JsonArray array ? array.OfType<JsonObject>() : [];

    private static bool IsBot(JsonObject member) => JsValue.IsTruthy(member["isBot"]);

    private static IEnumerable<Member> Humans(JsonNode? list, Spot spot) =>
        MembersOf(list).Where(m => !IsBot(m)).Select(m => new Member(
            JsValue.Text(m["puuid"]) ?? "",
            m["summonerId"] is JsonValue id && id.TryGetValue<long>(out var summonerId) ? summonerId : null,
            spot,
            NonEmpty(m["summonerName"]) ?? NonEmpty(m["summonerInternalName"]) ?? ""));

    private static string? NonEmpty(JsonNode? node) => JsValue.Text(node) is { Length: > 0 } text ? text : null;

    // maxTeamSize || 5, for a whole number.
    private static int TeamSizeOf(JsonNode? node)
    {
        var size = JsValue.Number(node);
        return size != 0 && size == Math.Floor(size) && size is >= int.MinValue and <= int.MaxValue ? (int)size : DefaultTeamSize;
    }
}

/// <summary>A split to check the lobby against: puuids (a local result) or, ByName, the names as posted (a plan read from the chat).</summary>
public sealed record SplitRef(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2, bool ByName);

/// <summary>A lobby member the split puts on the other side: the name as a team line posts it, the side to go to, and where they sit now.</summary>
public sealed record Misplaced(string Puuid, string Name, Side Team, Spot From);

/// <summary>Where the lobby's members sit against a split (index.js displayName, comparePlacement, pendingMoves).</summary>
public static class Placement
{
    /// <summary>Riot ID name#tag (the name alone without a tag), else the fallback name, else <paramref name="unknown"/>.</summary>
    public static string DisplayName(string? gameName, string? tagLine, string? fallback, string unknown)
    {
        if (!string.IsNullOrEmpty(gameName)) return string.IsNullOrEmpty(tagLine) ? gameName : $"{gameName}#{tagLine}";
        return string.IsNullOrEmpty(fallback) ? unknown : fallback;
    }

    /// <summary>True when the split is not about the players seated now: someone left, joined or is not seated.</summary>
    public static bool Outdated(Roster roster, IReadOnlyList<string> blue, IReadOnlyList<string> red)
    {
        var current = new HashSet<string>(StringComparer.Ordinal);
        foreach (var player in roster.Players)
        {
            if (player.Spot is Spot.Blue or Spot.Red) current.Add(player.Puuid);
        }
        var wanted = new HashSet<string>(blue.Concat(red), StringComparer.Ordinal);
        return current.Count != wanted.Count || wanted.Any(id => !current.Contains(id));
    }

    /// <summary>
    /// The members of the split who are in the lobby (seated or spectating) but not on the side the
    /// split gives them, in split order, each once. A split of puuids matches by puuid and names a
    /// member as a team line would (short, with #tag when two members share the game name); a split
    /// by name matches the full name first, then a short name only one member has, and keeps the
    /// name as posted.
    /// </summary>
    public static IReadOnlyList<Misplaced> PendingMoves(SplitRef? split, Roster? roster, Func<string, string> nameOf)
    {
        if (split is null || roster is null) return [];
        var members = roster.All.ToList();
        var fulls = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var member in members) fulls[member.Puuid] = nameOf(member.Puuid);
        // Counted once per puuid, as the plugin's Map of full names.
        var shortCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var full in fulls.Values)
        {
            var name = TeamLines.ShortName(full);
            shortCounts[name] = shortCounts.GetValueOrDefault(name) + 1;
        }

        string LabelOf(Member member)
        {
            var full = fulls[member.Puuid];
            var name = TeamLines.ShortName(full);
            return shortCounts[name] > 1 ? full : name;
        }

        Member? FindByName(string name)
        {
            var exact = members.Where(m => fulls[m.Puuid] == name).ToList();
            if (exact.Count == 1) return exact[0];
            if (exact.Count > 1) return null;
            var byShortName = members.Where(m => TeamLines.ShortName(fulls[m.Puuid]) == name).ToList();
            return byShortName.Count == 1 ? byShortName[0] : null;
        }

        var moves = new List<Misplaced>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (side, refs) in new[] { (Side.Blue, split.Team1), (Side.Red, split.Team2) })
        {
            foreach (var reference in refs)
            {
                var member = split.ByName ? FindByName(reference) : members.FirstOrDefault(m => m.Puuid == reference);
                if (member is null || member.Spot == (side == Side.Blue ? Spot.Blue : Spot.Red) || !seen.Add(member.Puuid)) continue;
                moves.Add(new Misplaced(member.Puuid, split.ByName ? reference : LabelOf(member), side, member.Spot));
            }
        }
        return moves;
    }

    /// <summary>
    /// The name a team line posts for <paramref name="puuid"/>: the short name, or the full name when
    /// two lobby members share that short name (index.js splitNames).
    /// </summary>
    public static string Label(string puuid, Roster roster, Func<string, string> nameOf)
    {
        var full = nameOf(puuid);
        var name = TeamLines.ShortName(full);
        var count = 0;
        foreach (var member in roster.All)
        {
            if (TeamLines.ShortName(nameOf(member.Puuid)) == name) count++;
        }
        return count > 1 ? full : name;
    }
}
