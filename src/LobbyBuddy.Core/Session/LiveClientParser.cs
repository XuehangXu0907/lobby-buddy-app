using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Session;

/// <summary>Reads the Live Client Data allgamedata document. Optional fields may be missing.</summary>
public static class LiveClientParser
{
    private const string RawPrefix = "game_character_displayname_";

    /// <exception cref="FormatException">gameData.gameTime is missing.</exception>
    public static LiveSnapshot Parse(JsonNode allGameData)
    {
        var time = allGameData["gameData"]?["gameTime"]?.GetValue<double>()
            ?? throw new FormatException("gameData.gameTime is missing");
        var mode = Str(allGameData["gameData"]?["gameMode"]);
        var active = allGameData["activePlayer"];
        var players = new List<LivePlayer>();
        if (allGameData["allPlayers"] is JsonArray all)
        {
            foreach (var p in all)
            {
                if (p == null) continue;
                var raw = Str(p["rawChampionName"]);
                var alias = raw != null && raw.StartsWith(RawPrefix, StringComparison.Ordinal)
                    ? raw[RawPrefix.Length..]
                    : Str(p["championName"]) ?? "";
                players.Add(new LivePlayer(RiotIdOf(p), alias, Str(p["championName"])));
            }
        }
        return new LiveSnapshot(time, active == null ? null : RiotIdOf(active), players, mode);
    }

    /// <summary>The active player's entry, when it names a champion.</summary>
    public static LivePlayer? Me(LiveSnapshot s)
    {
        if (s.ActiveRiotId == null) return null;
        foreach (var p in s.Players)
            if (string.Equals(p.RiotId, s.ActiveRiotId, StringComparison.OrdinalIgnoreCase) && p.ChampionAlias.Length > 0)
                return p;
        return null;
    }

    public static string? MyChampion(LiveSnapshot s) => Me(s)?.ChampionAlias;

    private static string? RiotIdOf(JsonNode n)
    {
        var id = Str(n["riotId"]);
        if (id != null) return id;
        var name = Str(n["riotIdGameName"]);
        var tag = Str(n["riotIdTagLine"]);
        if (name != null && tag != null) return name + "#" + tag;
        return Str(n["summonerName"]);
    }

    private static string? Str(JsonNode? n)
    {
        if (n is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0) return s;
        return null;
    }
}
