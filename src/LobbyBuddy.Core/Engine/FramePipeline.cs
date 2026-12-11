using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Engine;

/// <summary>
/// What one frame produced: new picks, the card screen on display, whether cards are likely up (a screen is
/// visible or a card name was read in the last second), which sets the capture rate, and per layout whose names
/// were read this frame, which slots read as a catalog name.
/// </summary>
public sealed record PipelineResult(
    IReadOnlyList<PickEvent> Picks, VisibleCards? Visible, bool CardsLikely, IReadOnlyDictionary<int, IReadOnlyList<bool>> GoodReads);

/// <summary>Per-frame chain: card metrics for both layouts, OCR name reads where cards are present, screen tracker.</summary>
public sealed class FramePipeline(AugmentCatalog catalog, ITextReader? ocr)
{
    /// <summary>A good name read keeps cards likely (fast capture) for this long.</summary>
    public static readonly TimeSpan LikelyAfterRead = TimeSpan.FromSeconds(1);

    /// <summary>A layout that read at least <see cref="SkipOtherReads"/> names in this window stops OCR of the other layout.</summary>
    public static readonly TimeSpan SkipOtherWindow = TimeSpan.FromSeconds(0.5);
    public const int SkipOtherReads = 3;

    private static readonly int[] Layouts = [3, 4];
    private readonly AugmentScreenTracker _tracker = new();
    private readonly Dictionary<int, TimeSpan> _lastStrongRead = new();
    private TimeSpan? _lastGoodRead;

    public PipelineResult Step(FrameView frame, ScreenMap map, TimeSpan time)
    {
        var metrics = new Dictionary<int, SlotMetrics[]>();
        foreach (var layout in Layouts)
        {
            var slots = new SlotMetrics[layout];
            for (var slot = 0; slot < layout; slot++) slots[slot] = CardMetrics.Measure(frame, map, layout, slot);
            metrics[layout] = slots;
        }

        var names = new Dictionary<int, NameRead?[]>();
        if (ocr is not null)
        {
            foreach (var layout in Layouts)
            {
                if (!_tracker.WantsNames(layout) || OtherLayoutReadsWell(layout, time)) continue;
                var reads = new NameRead?[layout];
                for (var slot = 0; slot < layout; slot++) reads[slot] = SlotReader.Read(ocr, catalog, frame, map, layout, slot);
                names[layout] = reads;
            }
            NoteReads(names, time);
        }

        var picks = _tracker.Push(new FrameInput(time, metrics, names));
        var likely = _tracker.Visible is not null || (_lastGoodRead is { } last && time - last <= LikelyAfterRead);
        var good = names.ToDictionary(kv => kv.Key, kv => (IReadOnlyList<bool>)kv.Value.Select(IsGood).ToArray());
        return new PipelineResult(picks, _tracker.Visible, likely, good);
    }

    public void Reset()
    {
        _tracker.Reset();
        _lastStrongRead.Clear();
        _lastGoodRead = null;
    }

    // A 4-card screen also lights up the 3-card slots (and the reverse); reading both costs 14 OCR calls a frame.
    // Skip a layout only while the other one alone has read well, so the two can never block each other.
    private bool OtherLayoutReadsWell(int layout, TimeSpan time)
    {
        var other = layout == 3 ? 4 : 3;
        return ReadWell(other, time) && !ReadWell(layout, time);
    }

    private static bool IsGood(NameRead? read) => read is { } r && r.Ratio >= AugmentScreenTracker.MinRatio;

    private bool ReadWell(int layout, TimeSpan time)
        => _lastStrongRead.TryGetValue(layout, out var t) && time - t <= SkipOtherWindow;

    private void NoteReads(Dictionary<int, NameRead?[]> names, TimeSpan time)
    {
        foreach (var (layout, reads) in names)
        {
            var good = reads.Count(IsGood);
            if (good > 0) _lastGoodRead = time;
            if (good >= SkipOtherReads) _lastStrongRead[layout] = time;
        }
    }
}
