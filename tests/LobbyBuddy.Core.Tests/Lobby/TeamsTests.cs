using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class TeamsTests
{
    private static JsonNode Teams() => Section("teams");

    // The plugin's seats object: { bots: { blue, red }, teamSize } with teamSize null or absent for no limit.
    private static Seats SeatsOf(JsonNode? seats) =>
        new(seats?["bots"]?["blue"]?.GetValue<int>() ?? 0, seats?["bots"]?["red"]?.GetValue<int>() ?? 0, seats?["teamSize"]?.GetValue<int>() ?? 0);

    private static List<PastGame>? GamesOf(JsonNode? games) =>
        games is null ? null : [.. games.AsArray().Select(g => new PastGame(g!["at"]!.GetValue<long>(), [.. g["teams"]!.AsArray().Select(t => (IReadOnlyList<string>)Texts(t))]))];

    private static Dictionary<string, double> WeightsOf(JsonNode? entries) =>
        entries!.AsArray().ToDictionary(e => e![0]!.GetValue<string>(), e => e![1]!.GetValue<double>(), StringComparer.Ordinal);

    private static string Join(IEnumerable<string> ids) => string.Join(',', ids);

    private static string Describe(IEnumerable<PastGame> games) =>
        string.Join(" ", games.Select(g => $"{g.At}:{string.Join('/', g.Teams.Select(Join))}"));

    [Fact]
    public void BlueCountOptions_match_the_plugin()
    {
        var cases = Teams()["blueCountOptions"]!.AsArray();
        Assert.Equal(11 * 3 * 3 * 2, cases.Count);
        foreach (var c in cases)
        {
            var humans = c!["humans"]!.GetValue<int>();
            var seats = new Seats(c["botsBlue"]!.GetValue<int>(), c["botsRed"]!.GetValue<int>(), c["teamSize"]?.GetValue<int>() ?? 0);
            var expected = string.Join(',', c["options"]!.AsArray().Select(n => n!.GetValue<int>()));
            Assert.Equal($"{humans} {seats}: {expected}", $"{humans} {seats}: {string.Join(',', Balance.BlueCountOptions(humans, seats))}");
        }
    }

    [Fact]
    public void Combinations_match_the_plugin()
    {
        var cases = Teams()["combinations"]!.AsArray();
        Assert.True(cases.Count >= 30);
        foreach (var c in cases)
        {
            var size = c!["size"]!.GetValue<int>();
            var count = c["count"]!.GetValue<int>();
            var expected = c["picked"]!.AsArray().Select(p => $"[{string.Join(',', p!.AsArray().Select(i => i!.GetValue<int>()))}]");
            Assert.Equal($"{size} {count}: {string.Concat(expected)}", $"{size} {count}: {string.Concat(Balance.Combinations(size, count).Select(p => $"[{string.Join(',', p)}]"))}");
        }
    }

    [Fact]
    public void Pair_weights_repeat_cost_and_sent_splits_match_the_plugin()
    {
        var teams = Teams();
        Assert.Equal(Variety.RecentCustomGames, teams["recentCustomGames"]!.GetValue<int>());

        foreach (var c in teams["pairKeys"]!.AsArray())
            Assert.Equal(Text(c!["key"]), Variety.PairKey(Text(c["a"])!, Text(c["b"])!));

        var weightCases = teams["pairWeights"]!.AsArray();
        Assert.True(weightCases.Count >= 7);
        foreach (var c in weightCases)
        {
            var games = GamesOf(c!["games"]);
            var weights = c["decay"] is { } decay ? Variety.PairWeights(games, decay.GetValue<double>()) : Variety.PairWeights(games);
            var expected = WeightsOf(c["weights"]);
            Assert.Equal(expected.Keys.Order(StringComparer.Ordinal), weights.Keys.Order(StringComparer.Ordinal));
            foreach (var (key, value) in expected) Assert.Equal(value, weights[key], 1e-12);
        }

        var costCases = teams["repeatCost"]!.AsArray();
        Assert.True(costCases.Count >= 9);
        foreach (var c in costCases)
            Assert.Equal(c!["cost"]!.GetValue<double>(), Variety.RepeatCost(Texts(c["blue"]), Texts(c["red"]), WeightsOf(c["weights"])), 1e-12);

        var sentCases = teams["withSentSplits"]!.AsArray();
        Assert.True(sentCases.Count >= 8);
        foreach (var c in sentCases)
        {
            var games = GamesOf(c!["games"]);
            var sent = GamesOf(c["sent"]);
            var result = c["limit"] is { } limit ? Variety.WithSentSplits(games, sent, limit.GetValue<int>()) : Variety.WithSentSplits(games, sent);
            Assert.Equal(Describe(GamesOf(c["result"])!), Describe(result));
        }
    }

    [Fact]
    public void VariedSplit_matches_the_plugin()
    {
        var cases = Teams()["variedSplit"]!.AsArray();
        Assert.True(cases.Count >= 12);
        foreach (var c in cases)
        {
            var name = Text(c!["name"]);
            var ids = Texts(c["ids"]);
            var ratings = c["ratings"]!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
            var weights = Variety.PairWeights(Variety.WithSentSplits(GamesOf(c["games"]), GamesOf(c["sent"])));
            var next = Sequence(c["randoms"]);
            var draws = 0;
            var split = Variety.VariedSplit(ids, id => ratings[ids.IndexOf(id)], weights, () =>
            {
                draws++;
                return next();
            }, SeatsOf(c["seats"]), c["balance"]!.GetValue<bool>(), c["tolerance"]!.GetValue<double>());

            var expected = c["split"]!;
            Assert.Equal(
                $"{name}: {Join(Texts(expected["blue"]))} / {Join(Texts(expected["red"]))} after {c["draws"]!.GetValue<int>()} draws",
                $"{name}: {Join(split.Blue)} / {Join(split.Red)} after {draws} draws");
            Assert.Equal(expected["gap"]!.GetValue<double>(), split.Gap, 1e-9);
            Assert.Equal(expected["repeat"]!.GetValue<double>(), split.Repeat, 1e-9);
        }
    }
}
