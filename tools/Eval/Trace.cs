using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Eval;

/// <summary>Prints every 10 fps step of a stretch: what the overlay would show, each layout's reads and the picks.</summary>
public static class Trace
{
    public static int Run(AugmentCatalog catalog, ITextReader ocr, string recording, double start, double duration)
    {
        var pipeline = new FramePipeline(catalog, ocr);
        var i = 0;
        string? lastShown = null;
        var hides = 0;
        foreach (var bgra in FfmpegFrames.Read(recording, start, duration))
        {
            var time = TimeSpan.FromSeconds(start + i / 10.0);
            var frame = new FrameView(bgra, FfmpegFrames.Width, FfmpegFrames.Height, FfmpegFrames.Width * 4);
            var parts = new List<string>();
            foreach (var l in new[] { 3, 4 })
            {
                var cells = new List<string>();
                for (var s = 0; s < l; s++)
                {
                    var m = CardMetrics.Measure(frame, Pipeline.Map, l, s);
                    cells.Add($"{m.Content:F0}/{m.Gold:F2}");
                }
                parts.Add($"L{l}[" + string.Join(",", cells) + "]");
            }
            var metrics = string.Join(" ", parts);
            var r = pipeline.Step(frame, Pipeline.Map, time);
            var shown = r.Visible is { } v ? $"L{v.Layout} " + string.Join(",", v.AugmentIds.Select(id => id is { } x ? catalog.Get(x)?.Name ?? x.ToString() : "?")) : "-";
            if (lastShown is not null && lastShown != "-" && shown == "-") hides++;
            var reads = string.Join(" ", r.GoodReads.Select(kv => $"R{kv.Key}:" + string.Concat(kv.Value.Select(b => b ? '+' : '.'))));
            var picks = string.Join(" ", r.Picks.Select(p => $"PICK {catalog.Get(p.AugmentId)?.Name} L{p.Layout}s{p.Slot}"));
            Console.WriteLine($"{time.TotalSeconds,8:F1} {(shown == lastShown ? "  " : "* ")}{shown,-70} {reads,-14} {metrics} {picks}");
            lastShown = shown;
            i++;
        }
        Console.WriteLine($"steps {i}, shown->hidden transitions {hides}");
        return 0;
    }
}
