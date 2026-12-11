using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Screen;

public class TrackerTests
{
    private static readonly SlotMetrics Card = new(0, 9, 100);
    private static readonly SlotMetrics Empty = new(0, 0.5, 20);
    private static readonly SlotMetrics[] Gone4 = [Empty, Empty, Empty, Empty];

    private static TimeSpan T(int frame) => TimeSpan.FromMilliseconds(frame * 100);

    private static FrameInput Frame(int n, SlotMetrics[] l3, NameRead?[]? names3 = null, SlotMetrics[]? l4 = null)
    {
        var names = new Dictionary<int, NameRead?[]>();
        if (names3 != null) names[3] = names3;
        return new FrameInput(T(n), new Dictionary<int, SlotMetrics[]> { [3] = l3, [4] = l4 ?? Gone4 }, names);
    }

    private static NameRead[] Reads(int a, int b, int c) => [new(a, 1), new(b, 1), new(c, 1)];
    private static SlotMetrics[] Cards3 => [Card, Card, Card];
    private static SlotMetrics[] Gone3 => [Empty, Empty, Empty];
    // Picked slot 1 keeps a bright border as the cards close.
    private static SlotMetrics[] Closing => [new(0, 1, 30), new(0, 3, 200), new(0, 1, 30)];

    private static List<PickEvent> Run(AugmentScreenTracker t, IEnumerable<FrameInput> frames)
        => frames.SelectMany(t.Push).ToList();

    [Fact]
    public void Reroll_emptying_one_card_is_not_a_close()
    {
        var t = new AugmentScreenTracker();
        var frames = new List<FrameInput>();
        for (var i = 0; i < 10; i++) frames.Add(Frame(i, Cards3, Reads(1, 2, 3)));
        for (var i = 10; i < 13; i++) frames.Add(Frame(i, [Card, new(0, 1, 100), Card], Reads(1, 2, 3)));
        for (var i = 13; i < 18; i++) frames.Add(Frame(i, Cards3, Reads(1, 4, 3)));
        Assert.Empty(Run(t, frames));
        Assert.NotNull(t.Visible);
        Assert.Equal(new int?[] { 1, 4, 3 }, t.Visible!.AugmentIds);
    }

    [Fact]
    public void Close_without_gate_reads_is_ignored()
    {
        var t = new AugmentScreenTracker();
        var frames = Enumerable.Range(0, 10).Select(i => Frame(i, Cards3)).ToList();
        frames.Add(Frame(10, Closing));
        frames.Add(Frame(11, Gone3));
        Assert.Empty(Run(t, frames));
        Assert.Null(t.Visible);
    }

    [Fact]
    public void Close_with_reads_picks_the_brightest_border_slot()
    {
        var t = new AugmentScreenTracker();
        var frames = Enumerable.Range(0, 10).Select(i => Frame(i, Cards3, Reads(1, 2, 3))).ToList();
        frames.Add(Frame(10, Closing));
        frames.Add(Frame(11, Gone3));
        var events = Run(t, frames);
        var e = Assert.Single(events);
        Assert.Equal(new PickEvent(T(10), 3, 1, 2), e);
        Assert.Null(t.Visible);
    }

    [Fact]
    public void Pick_uses_newest_read_before_close()
    {
        var t = new AugmentScreenTracker();
        var frames = new List<FrameInput>();
        for (var i = 0; i < 20; i++)
        {
            // Close at 2.0 s: slot 1 reads A (10) at -1.5 s and B (20) at -0.3 s.
            var id = i == 5 ? 10 : i == 17 ? 20 : 0;
            NameRead?[] names = [new(1, 1), id == 0 ? null : new(id, 1), new(3, 1)];
            frames.Add(Frame(i, Cards3, names));
        }
        frames.Add(Frame(20, Closing));
        frames.Add(Frame(21, Gone3));
        var e = Assert.Single(Run(t, frames));
        Assert.Equal(20, e.AugmentId);
    }

    [Fact]
    public void Gold_frames_do_not_supply_names()
    {
        var t = new AugmentScreenTracker();
        var frames = new List<FrameInput>();
        for (var i = 0; i < 12; i++) frames.Add(Frame(i, Cards3, Reads(1, 2, 3)));
        // At -0.2 s the picked slot shows a gold animation and reads a different name.
        frames.Add(Frame(12, [Card, new(0.3, 9, 100), Card], Reads(1, 99, 3)));
        frames.Add(Frame(13, Cards3, [new NameRead(1, 1), null, new NameRead(3, 1)]));
        frames.Add(Frame(14, Closing));
        frames.Add(Frame(15, Gone3));
        var e = Assert.Single(Run(t, frames));
        Assert.Equal(2, e.AugmentId);
    }

    // The TAB scoreboard (or a tooltip) over every name: no name reads, but something is drawn where the cards are.
    private static readonly SlotMetrics Board = new(0, 12, 60);
    private static SlotMetrics[] Covered3 => [Board, Board, Board];

    [Fact]
    public void Tab_over_cards_keeps_the_labels()
    {
        // The user chose to keep the labels while TAB is held (2026-12-11); one player held it for 13 s.
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        NameRead?[] none = [null, null, null];
        for (var i = 4; i < 4 + 140; i++)
        {
            t.Push(Frame(i, Covered3, none));
            Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible?.AugmentIds);
        }
        t.Push(Frame(144, Cards3, Reads(1, 2, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible?.AugmentIds);
    }

    [Fact]
    public void Labels_kept_under_a_cover_go_after_the_cover_hold()
    {
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        var last = 3 + (int)(AugmentScreenTracker.CoverHold.TotalMilliseconds / 100);
        NameRead?[] none = [null, null, null];
        for (var i = 4; i <= last; i++) t.Push(Frame(i, Covered3, none));
        Assert.NotNull(t.Visible);
        t.Push(Frame(last + 1, Covered3, none));
        Assert.Null(t.Visible);
    }

    [Fact]
    public void A_gap_in_frames_needs_a_new_read()
    {
        // No frames while the game was not in front: the player may have picked meanwhile.
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        t.Push(Frame(30, Covered3, [null, null, null]));
        Assert.Null(t.Visible);
        t.Push(Frame(31, Cards3, Reads(1, 2, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible?.AugmentIds);
    }

    [Fact]
    public void A_layout_that_never_showed_is_not_kept()
    {
        // A 4-card screen also lights up the 3-card slots: a layout read once but not shown must not take over.
        var t = new AugmentScreenTracker();
        NameRead[] four = [new(1, 1), new(2, 1), new(3, 1), new(4, 1)];
        var cards4 = new[] { Card, Card, Card, Card };
        t.Push(new FrameInput(T(0), new Dictionary<int, SlotMetrics[]> { [3] = Cards3, [4] = cards4 },
            new Dictionary<int, NameRead?[]> { [3] = [new(7, 1), new(8, 1), null], [4] = four }));
        Assert.Equal(4, t.Visible?.Layout);
        for (var i = 1; i < 20; i++)
            t.Push(new FrameInput(T(i), new Dictionary<int, SlotMetrics[]> { [3] = Covered3, [4] = [Board, Board, Board, Board] },
                new Dictionary<int, NameRead?[]> { [3] = [null, null, null], [4] = [null, null, null, null] }));
        Assert.Equal(4, t.Visible?.Layout);
        Assert.Equal(new int?[] { 1, 2, 3, 4 }, t.Visible?.AugmentIds);
    }

    [Fact]
    public void Names_washed_out_on_some_cards_keep_the_labels()
    {
        // The hovered card's glow or a tooltip hides some names for longer than the lookback; one card still reads.
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        for (var i = 4; i < 14; i++)
        {
            t.Push(Frame(i, Cards3, [new NameRead(1, 1), null, null]));
            Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible?.AugmentIds);
        }
    }

    [Fact]
    public void Reroll_animation_drops_only_that_cards_label()
    {
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        // Slot 1 empties for two frames while it rerolls (no names are read then: the cards are not all present).
        for (var i = 4; i < 6; i++)
        {
            t.Push(Frame(i, [Card, new(0, 1, 100), Card]));
            Assert.Equal(new int?[] { 1, null, 3 }, t.Visible?.AugmentIds);
        }
        t.Push(Frame(6, Cards3));
        Assert.Equal(new int?[] { 1, null, 3 }, t.Visible?.AugmentIds);
        // The new card's first read shows at once.
        t.Push(Frame(7, Cards3, Reads(1, 4, 3)));
        Assert.Equal(new int?[] { 1, 4, 3 }, t.Visible?.AugmentIds);
    }

    [Fact]
    public void Cards_emptying_hide_the_labels_at_once()
    {
        var t = new AugmentScreenTracker();
        for (var i = 0; i < 4; i++) t.Push(Frame(i, Cards3, Reads(1, 2, 3)));
        t.Push(Frame(4, [Empty, Empty, Card]));
        Assert.Null(t.Visible);
    }

    [Fact]
    public void A_slot_shows_a_new_name_only_after_two_agreeing_reads()
    {
        var t = new AugmentScreenTracker();
        var n = 0;
        for (; n < 3; n++) t.Push(Frame(n, Cards3, Reads(1, 2, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible!.AugmentIds);

        // One transient misread of slot 1 is not shown.
        t.Push(Frame(n++, Cards3, Reads(1, 9, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible!.AugmentIds);
        t.Push(Frame(n++, Cards3, Reads(1, 2, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible!.AugmentIds);

        // Two disagreeing reads in a row are not enough either; two agreeing ones are (a reroll).
        t.Push(Frame(n++, Cards3, Reads(1, 8, 3)));
        t.Push(Frame(n++, Cards3, Reads(1, 9, 3)));
        Assert.Equal(new int?[] { 1, 2, 3 }, t.Visible!.AugmentIds);
        t.Push(Frame(n++, Cards3, Reads(1, 9, 3)));
        Assert.Equal(new int?[] { 1, 9, 3 }, t.Visible!.AugmentIds);

        // An unread slot in between breaks the run.
        t.Push(Frame(n++, Cards3, Reads(1, 7, 3)));
        t.Push(Frame(n++, Cards3, [new NameRead(1, 1), null, new NameRead(3, 1)]));
        t.Push(Frame(n++, Cards3, Reads(1, 7, 3)));
        Assert.Equal(new int?[] { 1, 9, 3 }, t.Visible!.AugmentIds);
    }

    [Fact]
    public void Visible_needs_all_but_one_slot_read()
    {
        var t = new AugmentScreenTracker();
        t.Push(Frame(0, Cards3, [new NameRead(1, 1), null, new NameRead(3, 1)]));
        Assert.Equal(new int?[] { 1, null, 3 }, t.Visible!.AugmentIds);
        var t2 = new AugmentScreenTracker();
        t2.Push(Frame(0, Cards3, [new NameRead(1, 1), null, null]));
        Assert.Null(t2.Visible);
        var t3 = new AugmentScreenTracker();
        t3.Push(Frame(0, Cards3, [new NameRead(1, 0.7), new NameRead(2, 1), new NameRead(3, 1)]));
        Assert.Equal(new int?[] { null, 2, 3 }, t3.Visible!.AugmentIds);
    }

    [Fact]
    public void WantsNames_follows_cards_present()
    {
        var t = new AugmentScreenTracker();
        t.Push(Frame(0, Cards3));
        Assert.True(t.WantsNames(3));
        Assert.False(t.WantsNames(4));
        t.Push(Frame(1, Gone3));
        Assert.False(t.WantsNames(3));
    }

    [Fact]
    public void Same_frame_close_in_both_layouts_keeps_better_read_layout()
    {
        var t = new AugmentScreenTracker();
        SlotMetrics[] cards4 = [Card, Card, Card, Card];
        SlotMetrics[] closing4 = [new(0, 1, 30), new(0, 1, 30), new(0, 3, 200), new(0, 1, 30)];
        var events = new List<PickEvent>();
        for (var i = 0; i < 10; i++)
            events.AddRange(t.Push(new FrameInput(T(i), new Dictionary<int, SlotMetrics[]> { [3] = Cards3, [4] = cards4 },
                new Dictionary<int, NameRead?[]>
                {
                    [3] = [new NameRead(1, 1), new NameRead(2, 1), null],              // 2 of 3
                    [4] = [new NameRead(11, 1), new NameRead(12, 1), new NameRead(13, 1), new NameRead(14, 1)], // 4 of 4
                })));
        events.AddRange(t.Push(new FrameInput(T(10), new Dictionary<int, SlotMetrics[]> { [3] = Closing, [4] = closing4 }, new Dictionary<int, NameRead?[]>())));
        events.AddRange(t.Push(new FrameInput(T(11), new Dictionary<int, SlotMetrics[]> { [3] = Gone3, [4] = Gone4 }, new Dictionary<int, NameRead?[]>())));
        var e = Assert.Single(events);
        Assert.Equal(4, e.Layout);
        Assert.Equal(2, e.Slot);
        Assert.Equal(13, e.AugmentId);
    }

    [Fact]
    public void CardsPresent_accepts_gold_animation_and_rejects_empty_card()
    {
        Assert.True(AugmentScreenTracker.CardsPresent([new(0.5, 0, 0), Card]));
        Assert.False(AugmentScreenTracker.CardsPresent([Empty, Card]));
    }

    [Fact]
    public void Reset_clears_state()
    {
        var t = new AugmentScreenTracker();
        t.Push(Frame(0, Cards3, Reads(1, 2, 3)));
        t.Reset();
        Assert.Null(t.Visible);
        Assert.False(t.WantsNames(3));
    }
}
