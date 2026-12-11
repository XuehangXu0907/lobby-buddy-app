using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Engine;

/// <summary>
/// One card screen for the diagnostics folder: its name strips (640x82 BGRA, one per slot, null for a slot that
/// never read as a name) and what was decided.
/// </summary>
public sealed record ScreenRecord(int Layout, IReadOnlyList<byte[]?> Strips, ScreenDecision Decision);

/// <summary>Reads over the screen's life, slot metrics of its last frames (through the close) and the pick, if any.</summary>
public sealed record ScreenDecision(
    int Layout, double? CloseTime, PickInfo? Pick, IReadOnlyList<ReadSample> Reads, IReadOnlyList<MetricSample> Metrics);

public sealed record PickInfo(int Layout, int Slot, int AugmentId, string? Name);

/// <summary>The augments shown per slot from <see cref="Time"/> on (null where unread).</summary>
public sealed record ReadSample(double Time, IReadOnlyList<int?> Ids, IReadOnlyList<string?> Names);

public sealed record MetricSample(double Time, IReadOnlyList<SlotMetrics> Slots);

/// <summary>
/// Collects, while diagnostics are on, what is needed to turn a live card screen into a test fixture. A screen
/// opens when the engine shows it as visible (so only real card screens are kept, never gameplay) and ends with
/// a pick, or when it has not been visible for <see cref="LostAfter"/> without one. Only name strips are kept, and
/// a slot's strip only from a frame where that slot read as an augment name: a TAB scoreboard (player names) over
/// the cards keeps the screen visible for a frame but reads no names, so it is never saved. A screen without any
/// such read is not saved at all.
/// </summary>
public sealed class DiagnosticsRecorder(AugmentCatalog catalog)
{
    public const int MetricFrames = 8;
    public const int MaxReads = 50;
    public static readonly TimeSpan LostAfter = TimeSpan.FromSeconds(2);

    private readonly List<ReadSample> _reads = [];
    private readonly Queue<MetricSample> _metrics = new();
    private ScreenMap? _map;
    private int _layout; // 0 while no screen is open
    private TimeSpan _lastVisible;
    private byte[]?[] _strips = [];
    private IReadOnlyList<int?> _lastIds = [];

    /// <summary>Feed every frame after the engine; returns a record when a screen ends.</summary>
    public ScreenRecord? Observe(FrameView frame, TimeSpan time, EngineTick tick)
    {
        if (_map is null || _map.Width != frame.Width || _map.Height != frame.Height)
        {
            Reset();
            _map = new ScreenMap(frame.Width, frame.Height);
        }

        ScreenRecord? finished = null;
        if (tick.Visible is { } visible)
        {
            if (_layout != 0 && _layout != visible.Layout) finished = Finish(null);
            if (_layout == 0)
            {
                _layout = visible.Layout;
                _strips = new byte[]?[visible.Layout];
            }
            _lastVisible = time;
            if (tick.GoodReads.TryGetValue(visible.Layout, out var good))
                for (var slot = 0; slot < visible.Layout && slot < good.Count; slot++)
                    if (good[slot]) _strips[slot] = StripImage.Prepare(frame, _map, visible.Layout, slot, StripVariant.Rgb);
            if (!_lastIds.SequenceEqual(visible.AugmentIds) && _reads.Count < MaxReads)
            {
                _lastIds = visible.AugmentIds.ToArray();
                _reads.Add(new ReadSample(time.TotalSeconds, _lastIds, _lastIds.Select(id => id is { } i ? catalog.Get(i)?.Name : null).ToArray()));
            }
        }
        if (_layout == 0) return finished;

        var slots = new SlotMetrics[_layout];
        for (var slot = 0; slot < _layout; slot++) slots[slot] = CardMetrics.Measure(frame, _map, _layout, slot);
        _metrics.Enqueue(new MetricSample(time.TotalSeconds, slots));
        while (_metrics.Count > MetricFrames) _metrics.Dequeue();

        if (tick.Picks.Count > 0) return Finish(tick.Picks[0]);
        if (time - _lastVisible > LostAfter) return Finish(null);
        return finished;
    }

    public void Reset()
    {
        _layout = 0;
        _strips = [];
        _lastIds = [];
        _reads.Clear();
        _metrics.Clear();
    }

    private ScreenRecord? Finish(PickEvent? pick)
    {
        if (_strips.All(s => s is null))
        {
            Reset();
            return null;
        }
        var decision = new ScreenDecision(_layout, pick?.Time.TotalSeconds,
            pick is null ? null : new PickInfo(pick.Layout, pick.Slot, pick.AugmentId, catalog.Get(pick.AugmentId)?.Name),
            _reads.ToList(), _metrics.ToList());
        var record = new ScreenRecord(_layout, _strips, decision);
        Reset();
        return record;
    }
}
