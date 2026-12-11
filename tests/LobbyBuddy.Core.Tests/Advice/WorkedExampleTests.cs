using System.Text.Json.Nodes;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Advice;

public class WorkedExampleTests
{
    private static JsonNode Load(string name)
        => ResgModule.Parse(File.ReadAllText(Path.Combine(TestPaths.TestData, "resg", "16.23", "champions", name)));

    [LocalDataFact("resg/16.23/champions/39.js", "resg/16.23/champions/39.ac.js")]
    public void Irelia_16_23_matches_the_spec_table()
    {
        var s = ResgDecoder.Champion(39, "16.23", Load("39.js"), Load("39.ac.js"));
        Assert.Equal(49.9, s.BaseRate, 1);

        // Ten tiers ranked among Irelia's 140 ranked augments; 2077 sits exactly on the C line.
        var first = Advisor.Advise(s, TierLines.From(s), [2043, 2077, 3078], held: [1004], new HashSet<int>(), _ => true);
        Assert.Equal([Badge.D, Badge.C, Badge.SSS], first.Select(c => c!.Badge));
        Assert.True(first[2]!.Recommended);
        Assert.Equal(new SynergyLine(LineKind.BestPartner, 1058), first[2]!.Line);
        Assert.Null(first[0]!.Line);
        Assert.Null(first[1]!.Line);

        var second = Advisor.Advise(s, TierLines.From(s), [1058, 1329, 1225], held: [1004, 3078], new HashSet<int>(), _ => true);
        Assert.Equal([Badge.SSS, Badge.D, Badge.D], second.Select(c => c!.Badge));
        Assert.True(second[0]!.Recommended);
        Assert.Equal(new SynergyLine(LineKind.StrongSynergy, 3078), second[0]!.Line);
        Assert.Null(second[1]!.Line);
        Assert.Equal(new SynergyLine(LineKind.Conflict, 3078), second[2]!.Line);
    }
}
