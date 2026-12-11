using System.Text.Json.Nodes;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Resg;

public class ResgDecoderTests
{
    private static JsonNode Load(string name)
        => ResgModule.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "resg-synthetic", name)));

    [Fact] public void Parse_strips_export_default()
        => Assert.Equal(2, ResgModule.Parse("export default [1,2];").AsArray().Count);

    [Fact] public void Parse_rejects_plain_json()
        => Assert.Throws<FormatException>(() => ResgModule.Parse("[1,2]"));

    [Fact] public void Versions_keep_order_and_times()
    {
        var v = ResgDecoder.Versions(Load("versions.js"));
        Assert.Equal(["16.24", "16.23"], v.Select(x => x.Version));
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 10, 35, 7, 148, TimeSpan.Zero), v[0].CollectedAt);
    }

    [Fact] public void Champion_rows_are_in_points_and_pairs_sorted()
    {
        var s = ResgDecoder.Champion(39, "16.24", Load("39.js"), Load("39.ac.js"));
        Assert.Equal(new AugmentRow(1, 600, 55.0, 5.0), s.Augments[1]);
        Assert.Equal(50.0, s.BaseRate, 6);
        Assert.Equal(new PairRow(1, 2, 120, 58.33), s.Pairs.Single());
    }

    [Fact] public void Champions_and_augment_ids_read_items()
    {
        Assert.Equal([new ChampionTotal(39, "Irelia", 1000), new ChampionTotal(157, "Yasuo", 500)],
            ResgDecoder.Champions(Load("champions.js")));
        Assert.Equal(new HashSet<int> { 1, 2 }, ResgDecoder.AugmentIds(Load("augments.js")));
    }
}
