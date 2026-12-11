using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Engine;

public class FramePipelineTests
{
    private sealed class CountingReader : ITextReader
    {
        public int Calls { get; private set; }
        public string LanguageTag => "en-US";
        public string Read(byte[] bgra, int width, int height) { Calls++; return ""; }
    }

    private static readonly ScreenMap Map = new(1920, 1080);

    private static AugmentCatalog Catalog() =>
        AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "catalog", "en_US.json")))!);

    [Fact]
    public void Without_ocr_nothing_is_read_and_cards_are_not_likely()
    {
        // Textured gameplay also passes the presence test, so only a name read makes cards likely.
        var pipeline = new FramePipeline(Catalog(), null);
        var cards = Png.Load("5694857207_0_up.png");
        for (var i = 0; i < 3; i++)
        {
            var result = pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(i * 100));
            Assert.False(result.CardsLikely);
            Assert.Empty(result.Picks);
            Assert.Null(result.Visible);
        }
    }

    [Fact]
    public void Cards_are_likely_while_visible_and_for_one_second_after_the_last_good_read()
    {
        var up = Png.Load("5695819464_1_up.png");
        var pipeline = new FramePipeline(Catalog(), StripReader.For(up, 3, "Nature is Healing", "Ravenous Bind", "The Boom and the Bass"));
        var blank = new byte[1920 * 1080 * 4];
        var empty = new FrameView(blank, 1920, 1080, 1920 * 4);

        Assert.False(pipeline.Step(up.View, Map, TimeSpan.Zero).CardsLikely); // nothing read yet
        var read = pipeline.Step(up.View, Map, TimeSpan.FromMilliseconds(100));
        Assert.NotNull(read.Visible);
        Assert.True(read.CardsLikely);

        for (var ms = 200; ms <= 1100; ms += 100)
        {
            var result = pipeline.Step(empty, Map, TimeSpan.FromMilliseconds(ms));
            Assert.Null(result.Visible);
            Assert.True(result.CardsLikely, $"{ms} ms");
        }
        Assert.False(pipeline.Step(empty, Map, TimeSpan.FromMilliseconds(1200)).CardsLikely);
    }

    [Fact]
    public void A_layout_is_not_read_while_the_other_layout_reads_well()
    {
        var cards = Png.Load("5694857207_0_up.png");
        var ocr = StripReader.For(cards, 4, "Back To Basics", "Nature is Healing", "Ravenous Bind", "The Boom and the Bass");
        var pipeline = new FramePipeline(Catalog(), ocr);

        pipeline.Step(cards.View, Map, TimeSpan.Zero);
        pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(100));
        // Layout 3 read nothing (RGB and darkest channel, 3 slots); layout 4 read all four on RGB.
        Assert.Equal(6 + 4, ocr.Calls);

        pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(200));
        Assert.Equal(10 + 4, ocr.Calls); // layout 4 read well in the last 0.5 s: layout 3 is skipped

        pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(800));
        Assert.Equal(14 + 10, ocr.Calls); // 0.6 s since layout 4's last reads: both layouts are read again
    }

    [Fact]
    public void Names_are_read_only_once_cards_were_seen_on_the_previous_frame()
    {
        var ocr = new CountingReader();
        var pipeline = new FramePipeline(Catalog(), ocr);
        var cards = Png.Load("5694857207_0_up.png");

        pipeline.Step(cards.View, Map, TimeSpan.Zero);
        Assert.Equal(0, ocr.Calls); // the first frame cannot want names yet

        pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(100));
        // This frame's cards also cover the layout-3 slots, so both layouts want names: (3 + 4) slots,
        // each tried as RGB then darkest channel because the fake reads nothing.
        Assert.Equal(14, ocr.Calls);
    }

    [Fact]
    public void An_empty_screen_reads_nothing_and_is_not_likely_to_hold_cards()
    {
        var ocr = new CountingReader();
        var pipeline = new FramePipeline(Catalog(), ocr);
        var blank = new byte[1920 * 1080 * 4];
        for (var i = 0; i < 3; i++)
        {
            var result = pipeline.Step(new FrameView(blank, 1920, 1080, 1920 * 4), Map, TimeSpan.FromMilliseconds(i * 100));
            Assert.False(result.CardsLikely);
        }
        Assert.Equal(0, ocr.Calls);
    }

    [Fact]
    public void Reset_makes_the_next_frame_start_without_wanting_names()
    {
        var ocr = new CountingReader();
        var pipeline = new FramePipeline(Catalog(), ocr);
        var cards = Png.Load("5694857207_0_up.png");
        pipeline.Step(cards.View, Map, TimeSpan.Zero);
        pipeline.Reset();
        pipeline.Step(cards.View, Map, TimeSpan.FromMilliseconds(100));
        Assert.Equal(0, ocr.Calls);
    }
}
