using System.Globalization;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Resg;

public static class ResgDecoder
{
    public static IReadOnlyList<VersionInfo> Versions(JsonNode root)
        => root.AsArray()
            .Select(n => new VersionInfo(
                n!["version"]!.GetValue<string>(),
                DateTimeOffset.Parse(n["collectedAt"]!.GetValue<string>(), CultureInfo.InvariantCulture)))
            .ToList();

    public static IReadOnlyList<ChampionTotal> Champions(JsonNode root)
        => Items(root)
            .Select(n => new ChampionTotal(n!["id"]!.GetValue<int>(), n["alias"]!.GetValue<string>(), n["tm"]!.GetValue<int>()))
            .ToList();

    public static IReadOnlySet<int> AugmentIds(JsonNode root)
        => Items(root).Select(n => n!["id"]!.GetValue<int>()).ToHashSet();

    /// <summary>Decodes one champion: <c>detail.ra</c> augment rows and <c>ac["2"]</c> pair rows.</summary>
    public static ChampionStats Champion(int championId, string version, JsonNode detail, JsonNode ac)
    {
        // ra row: [augmentId, quality, games, wins, wr, pr, awr, delta, ciLow, ciHigh, label]
        var augments = new Dictionary<int, AugmentRow>();
        double baseRate = 0;
        var bestGames = -1;
        foreach (var r in detail["ra"]!.AsArray())
        {
            var a = r!.AsArray();
            var row = new AugmentRow(Int(a[0]), Int(a[2]), Points(a[4]), Points(a[7]));
            augments[row.AugmentId] = row;
            if (row.Games > bestGames)
            {
                bestGames = row.Games;
                baseRate = row.WinRate - row.Delta;
            }
        }

        // ac["2"] row: [rank, [idA, idB], games, wins, wr, delta, ts, builds]
        var pairs = new List<PairRow>();
        if (ac["2"] is JsonArray rows)
        {
            foreach (var r in rows)
            {
                var a = r!.AsArray();
                var ids = a[1]!.AsArray();
                var x = Int(ids[0]);
                var y = Int(ids[1]);
                pairs.Add(new PairRow(Math.Min(x, y), Math.Max(x, y), Int(a[2]), Points(a[4])));
            }
        }

        return new ChampionStats(championId, version, baseRate, augments, pairs);
    }

    private static JsonArray Items(JsonNode root) => root["items"]!.AsArray();
    private static int Int(JsonNode? n) => n!.GetValue<int>();
    private static double Points(JsonNode? n) => n!.GetValue<double>() / 100.0;
}
