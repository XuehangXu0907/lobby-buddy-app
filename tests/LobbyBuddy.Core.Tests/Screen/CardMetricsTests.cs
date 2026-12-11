using System.Text.Json;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Screen;

public class CardMetricsTests
{
    public static IEnumerable<object[]> FrameFixtures()
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "frames", "frames.json")));
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            var slots = e.GetProperty("slots");
            for (var i = 0; i < slots.GetArrayLength(); i++)
                yield return [e.GetProperty("file").GetString()!, e.GetProperty("layout").GetInt32(), i,
                    slots[i].GetProperty("gold").GetDouble(), slots[i].GetProperty("content").GetDouble(), slots[i].GetProperty("border").GetDouble()];
        }
    }

    [Theory]
    [MemberData(nameof(FrameFixtures))]
    public void Metrics_match_the_spike(string file, int layout, int slot, double gold, double content, double border)
    {
        var m = CardMetrics.Measure(Png.Load(file).View, new ScreenMap(1920, 1080), layout, slot);
        Assert.Equal(gold, m.Gold, 0.003);
        Assert.Equal(content, m.Content, 0.15);
        Assert.Equal(border, m.Border, 0.5);
    }

    [Fact]
    public void Metrics_are_scale_invariant()
    {
        var small = Png.Load("5694857207_0_up.png");
        var big = small.Resize(2560, 1440);
        for (var slot = 0; slot < 4; slot++)
        {
            var a = CardMetrics.Measure(small.View, new ScreenMap(1920, 1080), 4, slot);
            var b = CardMetrics.Measure(big.View, new ScreenMap(2560, 1440), 4, slot);
            Assert.InRange(b.Content, a.Content * 0.9, a.Content * 1.1);
            Assert.Equal(a.Border, b.Border, 2.0);
        }
    }
}
