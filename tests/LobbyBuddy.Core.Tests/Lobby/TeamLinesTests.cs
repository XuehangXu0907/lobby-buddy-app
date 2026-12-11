using System.Text.Json;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class TeamLinesTests
{
    [Fact]
    public void Parse_matches_the_plugin()
    {
        var vectors = Section("teamLines")["parse"]!.AsArray();
        var expected = vectors.Select(v =>
        {
            var parsed = v!["parsed"];
            return parsed is null ? null : Describe(Text(parsed["team"]) == "blue" ? Side.Blue : Side.Red, Texts(parsed["names"]));
        }).ToList();
        Assert.Contains(expected, e => e is null);
        Assert.Equal(
            expected,
            vectors.Select(v => TeamLines.Parse(Text(v!["body"])) is { } line ? Describe(line.Team, line.Names) : null));
    }

    [Fact]
    public void Format_matches_the_plugin_in_every_language()
    {
        var vectors = Section("teamLines")["format"]!.AsArray();
        Assert.Equal(4, vectors.Select(v => Text(v!["lang"])).Distinct().Count());
        foreach (var v in vectors)
        {
            var names = v!["names"]!.AsObject().ToDictionary(p => p.Key, p => p.Value!.GetValue<string>());
            var others = v["others"] is null ? null : Texts(v["others"]);
            var lines = TeamLines.Format(Texts(v["blue"]), Texts(v["red"]), id => names[id], others, LangOf(Text(v["lang"])!));
            Assert.Equal(Texts(v["lines"]), lines);
        }
    }

    [Fact]
    public void UnknownPlayer_matches_the_plugin()
    {
        var vectors = Section("teamLines")["unknownPlayer"]!.AsObject();
        Assert.Equal(4, vectors.Count);
        foreach (var (code, text) in vectors)
            Assert.Equal(Text(text), TeamLines.UnknownPlayer(LangOf(code)));
    }

    [Fact]
    public void Sign_matches_the_plugin()
    {
        foreach (var v in Section("teamLines")["sign"]!.AsArray())
        {
            var signed = TeamLines.Sign(Texts(v!["lines"]), Text(v["puuid"]), Text(v["partyId"]), Sequence(v["randoms"]));
            if (v["signed"] is null)
                Assert.Null(signed);
            else
                Assert.Equal(Texts(v["signed"]), signed);
        }
    }

    private static string Describe(Side team, IEnumerable<string> names) => $"{team} {JsonSerializer.Serialize(names)}";
}
