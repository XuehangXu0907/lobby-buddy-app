using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Screen;

public class ReplayTests
{
    private sealed record Slot(double Gold, double Content, double Border);
    private sealed record ReplayFrame(double T, Slot[] Slots);
    private sealed record Screen(string Key, int Layout, string Pick, int Slot, double CloseT, string?[] Names, ReplayFrame[] Frames);

    [Fact]
    public void Replay_finds_every_logged_pick()
    {
        var catalog = AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "catalog", "en_US.json")))!);
        var screens = JsonSerializer.Deserialize<Screen[]>(
            File.ReadAllText(Path.Combine(TestPaths.Fixtures, "screens", "replay.json")),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })!;
        Assert.Equal(43, screens.Length);

        var misses = new List<string>();
        foreach (var s in screens)
        {
            var expected = catalog.Match(s.Pick)!.Augment.Id;
            var ids = s.Names.Select((n, i) => i == s.Slot ? s.Pick : n)
                             .Select(n => n == null ? null : catalog.Match(n)).ToArray();
            var tracker = new AugmentScreenTracker();
            var events = new List<PickEvent>();
            foreach (var f in s.Frames)
            {
                var metrics = f.Slots.Select(x => new SlotMetrics(x.Gold, x.Content, x.Border)).ToArray();
                var other = Enumerable.Repeat(new SlotMetrics(0, 0, 0), s.Layout == 3 ? 4 : 3).ToArray();
                var names = new NameRead?[s.Layout];
                for (var i = 0; i < s.Layout; i++)
                    if (metrics[i].Gold < 0.02 && metrics[i].Content > 4 && ids[i] is { } m) names[i] = new NameRead(m.Augment.Id, 1);
                var input = new FrameInput(TimeSpan.FromSeconds(f.T),
                    new Dictionary<int, SlotMetrics[]> { [s.Layout] = metrics, [s.Layout == 3 ? 4 : 3] = other },
                    new Dictionary<int, NameRead?[]> { [s.Layout] = names });
                events.AddRange(tracker.Push(input));
            }
            var hit = events.Any(e => Math.Abs(e.Time.TotalSeconds - s.CloseT) <= 0.05 && e.Layout == s.Layout
                                      && e.Slot == s.Slot && e.AugmentId == expected);
            if (!hit) misses.Add($"{s.Key}: events=[{string.Join("; ", events.Select(e => $"{e.Time.TotalSeconds:0.0}s L{e.Layout} slot {e.Slot} id {e.AugmentId}"))}] expected slot {s.Slot} id {expected}");
        }
        Assert.True(misses.Count == 0, $"{43 - misses.Count} of 43 picks found. Misses:\n" + string.Join("\n", misses));
    }
}
