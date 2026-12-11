using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Eval;

/// <summary>One decoded stretch run through the real <see cref="FramePipeline"/>, keeping what the reports need.</summary>
public sealed record StepRecord(TimeSpan Time, VisibleCards? Visible, IReadOnlyList<PickEvent> Picks, double Ms);

public static class Pipeline
{
    public static readonly ScreenMap Map = new(FfmpegFrames.Width, FfmpegFrames.Height);

    /// <summary>Runs frames of [start, start+duration) at 10 fps; <paramref name="onStep"/> sees every step.</summary>
    public static int Run(AugmentCatalog catalog, ITextReader ocr, string recording, double start, double duration,
        Action<StepRecord> onStep)
    {
        var pipeline = new FramePipeline(catalog, ocr);
        var i = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        foreach (var bgra in FfmpegFrames.Read(recording, start, duration))
        {
            var time = TimeSpan.FromSeconds(start + i / 10.0);
            var t0 = clock.Elapsed;
            var result = pipeline.Step(new FrameView(bgra, FfmpegFrames.Width, FfmpegFrames.Height, FfmpegFrames.Width * 4), Map, time);
            onStep(new StepRecord(time, result.Visible, result.Picks, (clock.Elapsed - t0).TotalMilliseconds));
            i++;
        }
        return i;
    }
}
