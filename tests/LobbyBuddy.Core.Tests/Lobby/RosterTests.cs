using System.Text.Json.Nodes;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class RosterTests
{
    private static JsonNode RosterVectors() => Section("roster");

    private static Spot SpotOf(string? team) => team switch
    {
        "blue" => Spot.Blue,
        "red" => Spot.Red,
        "spectator" => Spot.Spectator,
        _ => throw new ArgumentOutOfRangeException(nameof(team), team, "Not a plugin team."),
    };

    private static Side SideOf(string? team) => team switch
    {
        "blue" => Side.Blue,
        "red" => Side.Red,
        _ => throw new ArgumentOutOfRangeException(nameof(team), team, "Not a plugin side."),
    };

    private static string Describe(Member m) => $"{m.Puuid} {m.SummonerId} {m.Spot} '{m.FallbackName}'";

    private static string Describe(JsonNode? m) =>
        $"{Text(m!["puuid"])} {m["summonerId"]?.GetValue<long>()} {SpotOf(Text(m["team"]))} '{Text(m["fallbackName"])}'";

    // { blue, red } holds puuids (a local result); { team1, team2 } holds names as posted (a chat plan).
    private static SplitRef? SplitOf(JsonNode? split)
    {
        if (split is null) return null;
        var byName = split["team1"] is not null;
        return byName ? new SplitRef(Texts(split["team1"]), Texts(split["team2"]), true) : new SplitRef(Texts(split["blue"]), Texts(split["red"]), false);
    }

    private static Func<string, string> NamesOf(JsonNode? names)
    {
        var map = names!.AsObject().ToDictionary(kv => kv.Key, kv => kv.Value!.GetValue<string>(), StringComparer.Ordinal);
        return id => map[id];
    }

    [Fact]
    public void Roster_read_matches_the_plugin()
    {
        var cases = RosterVectors()["read"]!.AsArray();
        Assert.True(cases.Count >= 10);
        foreach (var c in cases)
        {
            var name = Text(c!["name"]);
            Assert.Equal($"{name}: {Text(c["localPuuid"])}", $"{name}: {Roster.LocalPuuid(c["lobby"])}");
            var roster = Roster.Read(c["lobby"]);
            if (c["roster"] is not { } expected)
            {
                Assert.True(roster is null, $"{name}: read as a custom lobby, but not by the plugin");
                continue;
            }
            Assert.True(roster is not null, $"{name}: not read as a custom lobby, but is by the plugin");
            Assert.Equal($"{name}: {Text(expected["lobbyKey"])}", $"{name}: {roster.LobbyKey}");
            Assert.Equal(expected["players"]!.AsArray().Select(Describe), roster.Players.Select(Describe));
            Assert.Equal(expected["spectators"]!.AsArray().Select(Describe), roster.Spectators.Select(Describe));
            Assert.Equal(expected["bots"]!["blue"]!.GetValue<int>(), roster.BotsBlue);
            Assert.Equal(expected["bots"]!["red"]!.GetValue<int>(), roster.BotsRed);
            Assert.Equal(expected["teamSize"]!.GetValue<int>(), roster.TeamSize);
            Assert.Equal(roster.Players.Concat(roster.Spectators), roster.All);
        }
    }

    [Fact]
    public void Outdated_matches_the_plugin()
    {
        var cases = RosterVectors()["outdated"]!.AsArray();
        Assert.True(cases.Count >= 10);
        foreach (var c in cases)
        {
            var roster = Roster.Read(c!["lobby"])!;
            var blue = Texts(c["blue"]);
            var red = Texts(c["red"]);
            var label = $"{string.Join(',', blue)} / {string.Join(',', red)} of {roster.Players.Count}";
            Assert.Equal($"{label}: {c["outdated"]!.GetValue<bool>()}", $"{label}: {Placement.Outdated(roster, blue, red)}");
        }
    }

    [Fact]
    public void PendingMoves_match_the_plugin()
    {
        var cases = RosterVectors()["pendingMoves"]!.AsArray();
        Assert.True(cases.Count >= 12);
        foreach (var c in cases)
        {
            var name = Text(c!["name"]);
            var roster = Roster.Read(c["lobby"]);
            var moves = Placement.PendingMoves(SplitOf(c["split"]), roster, NamesOf(c["names"]));

            Assert.Equal(
                c["moves"]!.AsArray().Select(m => $"{name}: {Text(m!["name"])} -> {SideOf(Text(m["team"]))}"),
                moves.Select(m => $"{name}: {m.Name} -> {m.Team}"));
            // The seated ones, by puuid, are the plugin's wrongTeamPlayers.
            Assert.Equal(
                c["wrongTeam"]!.AsArray().Select(m => $"{name}: {Text(m!["puuid"])} -> {SideOf(Text(m["team"]))}"),
                moves.Where(m => m.From != Spot.Spectator).Select(m => $"{name}: {m.Puuid} -> {m.Team}"));
            foreach (var move in moves) Assert.Equal(roster!.All.First(m => m.Puuid == move.Puuid).Spot, move.From);
        }
        Assert.Empty(Placement.PendingMoves(null, null, id => id));
    }

    [Fact]
    public void Label_matches_the_plugin()
    {
        var labelled = 0;
        foreach (var c in RosterVectors()["pendingMoves"]!.AsArray())
        {
            if (c!["labels"] is not { } labels) continue;
            var roster = Roster.Read(c["lobby"])!;
            var nameOf = NamesOf(c["names"]);
            Assert.Equal(Texts(labels), roster.All.Select(m => Placement.Label(m.Puuid, roster, nameOf)));
            labelled++;
        }
        Assert.True(labelled >= 10);
    }

    [Fact]
    public void DisplayName_uses_name_and_tag_else_fallback_else_unknown()
    {
        var section = RosterVectors()["displayName"]!;
        var unknown = Text(section["unknown"])!;
        Assert.Equal(TeamLines.UnknownPlayer(Lang.En), unknown);
        var cases = section["cases"]!.AsArray();
        Assert.True(cases.Count >= 8);
        foreach (var c in cases)
            Assert.Equal(Text(c!["name"]), Placement.DisplayName(Text(c["gameName"]), Text(c["tagLine"]), Text(c["fallback"]), unknown));

        Assert.Equal("Ann#NA1", Placement.DisplayName("Ann", "NA1", "Fallback", "?"));
        Assert.Equal("Ann", Placement.DisplayName("Ann", null, "Fallback", "?"));
        Assert.Equal("Fallback", Placement.DisplayName("", "NA1", "Fallback", "?"));
        Assert.Equal("?", Placement.DisplayName(null, null, "", "?"));
    }
}
