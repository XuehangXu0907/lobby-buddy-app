using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Core.Session;

namespace LobbyBuddy.Core.Tests.Engine;

public class DiagnosticsRecorderTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);

    private static List<ScreenRecord> Run(params (Png Frame, int Count)[] frames)
    {
        var catalog = EngineTests.Catalog();
        var engine = new AdvisorEngine(catalog, EngineTests.ReaderForUp(), new EngineTests.FakeSink(), () => Lang.En, () => true);
        engine.StartGame(new GameSession(firstGameTime: 3), EngineTests.Data());
        var recorder = new DiagnosticsRecorder(catalog);
        var records = new List<ScreenRecord>();
        var t = TimeSpan.Zero;
        foreach (var (frame, count) in frames)
            for (var i = 0; i < count; i++, t += Step)
            {
                var tick = engine.OnFrame(frame.View, t);
                if (recorder.Observe(frame.View, t, tick) is { } record) records.Add(record);
            }
        return records;
    }

    [Fact]
    public void A_picked_screen_is_saved_with_its_strips_reads_and_close_metrics()
    {
        var record = Assert.Single(Run((Png.Load("5695819464_1_up.png"), 7), (Png.Load("5695819464_1_close.png"), 1),
            (Png.Load("5695819464_1_next.png"), 1)));

        Assert.Equal(3, record.Layout);
        Assert.Equal(3, record.Strips.Count);
        Assert.All(record.Strips, s => Assert.Equal(StripImage.OutWidth * StripImage.OutHeight * 4, s?.Length));

        var decision = record.Decision;
        Assert.Equal(2, decision.Pick?.Slot);
        Assert.Equal(3078, decision.Pick?.AugmentId);
        Assert.Equal("The Boom and the Bass", decision.Pick?.Name);
        Assert.Equal(0.7, decision.CloseTime!.Value, 3);
        Assert.Equal([2043, 2077, 3078], Assert.Single(decision.Reads).Ids);
        // The metrics end with the close frame and the frame after it, which decided the slot.
        Assert.Equal(DiagnosticsRecorder.MetricFrames, decision.Metrics.Count);
        Assert.Equal([0.7, 0.8], decision.Metrics.TakeLast(2).Select(m => Math.Round(m.Time, 3)));
        Assert.All(decision.Metrics, m => Assert.Equal(3, m.Slots.Count));
    }

    [Fact]
    public void A_screen_that_goes_away_without_a_pick_is_saved_after_two_seconds()
    {
        var blank = new Png(new byte[1920 * 1080 * 4], 1920, 1080);
        var records = Run((Png.Load("5695819464_1_up.png"), 3), (blank, 25));

        var record = Assert.Single(records);
        Assert.Null(record.Decision.Pick);
        Assert.Null(record.Decision.CloseTime);
        Assert.Equal(3, record.Strips.Count);
    }

    [Fact]
    public void Nothing_is_saved_when_no_card_screen_was_read()
    {
        var blank = new Png(new byte[1920 * 1080 * 4], 1920, 1080);
        Assert.Empty(Run((Png.Load("5694857207_0_up.png"), 10), (blank, 30)));
    }

    /// <summary>The up frame with its name strips inverted: cards stay present, but no name reads (like TAB's scoreboard rows).</summary>
    private static Png TabOver(Png up)
    {
        var bgra = (byte[])up.Bgra.Clone();
        for (var slot = 0; slot < 3; slot++)
        {
            var r = CardGeometry.NameStrip(3, slot);
            for (var y = r.Y; y < r.Bottom; y++)
                for (var x = r.X; x < r.Right; x++)
                {
                    var i = (y * up.Width + x) * 4;
                    for (var c = 0; c < 3; c++) bgra[i + c] = (byte)(255 - bgra[i + c]);
                }
        }
        return new Png(bgra, up.Width, up.Height);
    }

    [Fact]
    public void Strips_come_only_from_frames_where_the_slot_read_a_name()
    {
        // TAB held over the cards keeps the screen visible; then the cards go away and it is saved after two
        // seconds. Its strips must be the cards' names, never the scoreboard rows read while TAB was held.
        var up = Png.Load("5695819464_1_up.png");
        var tab = TabOver(up);
        var blank = new Png(new byte[1920 * 1080 * 4], 1920, 1080);
        var record = Assert.Single(Run((up, 3), (tab, 25), (blank, 25)));

        var map = new ScreenMap(up.Width, up.Height);
        Assert.Equal(3, record.Strips.Count);
        for (var slot = 0; slot < 3; slot++)
        {
            Assert.Equal(StripImage.Prepare(up.View, map, 3, slot, StripVariant.Rgb), record.Strips[slot]);
            Assert.NotEqual(StripImage.Prepare(tab.View, map, 3, slot, StripVariant.Rgb), record.Strips[slot]);
        }
    }

    [Fact]
    public void A_screen_without_any_name_read_is_not_saved()
    {
        var recorder = new DiagnosticsRecorder(EngineTests.Catalog());
        var frame = Png.Load("5695819464_1_up.png");
        var visible = new VisibleCards(3, [2043, 2077, 3078]);
        var noReads = new Dictionary<int, IReadOnlyList<bool>> { [3] = [false, false, false] };
        var t = TimeSpan.Zero;
        for (var i = 0; i < 3; i++, t += Step)
            Assert.Null(recorder.Observe(frame.View, t, new EngineTick(CaptureSchedule.Fast, [], visible, noReads)));
        for (var i = 0; i < 25; i++, t += Step)
            Assert.Null(recorder.Observe(frame.View, t, new EngineTick(CaptureSchedule.Idle, [], null, new Dictionary<int, IReadOnlyList<bool>>())));
    }

    [Fact]
    public void A_slot_never_read_is_left_out_of_the_record()
    {
        var recorder = new DiagnosticsRecorder(EngineTests.Catalog());
        var frame = Png.Load("5695819464_1_up.png");
        var visible = new VisibleCards(3, [2043, null, 3078]);
        var reads = new Dictionary<int, IReadOnlyList<bool>> { [3] = [true, false, true] };
        var t = TimeSpan.Zero;
        ScreenRecord? record = null;
        for (var i = 0; i < 3; i++, t += Step) recorder.Observe(frame.View, t, new EngineTick(CaptureSchedule.Fast, [], visible, reads));
        for (var i = 0; i < 25 && record is null; i++, t += Step)
            record = recorder.Observe(frame.View, t, new EngineTick(CaptureSchedule.Idle, [], null, new Dictionary<int, IReadOnlyList<bool>>()));
        Assert.NotNull(record);
        Assert.NotNull(record.Strips[0]);
        Assert.Null(record.Strips[1]);
        Assert.NotNull(record.Strips[2]);
    }
}
