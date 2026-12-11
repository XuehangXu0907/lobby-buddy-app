using System.Text.Json.Nodes;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Resg;
using LobbyBuddy.Core.Session;

namespace LobbyBuddy.Core.Tests.Engine;

public class EngineTests
{
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(100);
    private static readonly Png Up = Png.Load("5695819464_1_up.png");
    private static readonly Png Close = Png.Load("5695819464_1_close.png");
    private static readonly Png Next = Png.Load("5695819464_1_next.png");

    internal sealed class FakeSink : ILabelSink
    {
        public List<string> Calls { get; } = [];
        public List<(int Layout, IReadOnlyList<LabelTexts?> Labels)> Shows { get; } = [];

        public void Show(int layout, IReadOnlyList<LabelTexts?> labels)
        {
            Calls.Add("show");
            Shows.Add((layout, labels));
        }

        public void Hide() => Calls.Add("hide");
    }

    internal static AugmentCatalog Catalog() =>
        AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "catalog", "en_US.json")))!);

    internal static StripReader ReaderForUp() =>
        StripReader.For(Up, 3, "Nature is Healing", "Ravenous Bind", "The Boom and the Bass");

    // Invented rows: 2043 SSS, 2077 ZZ, 3078 SSS with a strong synergy with the held Back To Basics (1004). Twenty
    // filler augments at score 0 make a ranked set of 24, enough for tiers.
    internal static ChampionData Data()
    {
        var rows = new Dictionary<int, AugmentRow>
        {
            [1004] = new(1004, 12000, 51, 1),
            [2043] = new(2043, 9000, 55, 5),
            [2077] = new(2077, 4000, 47, -3),
            [3078] = new(3078, 20000, 52.5, 2.5),
        };
        for (var i = 0; i < 20; i++) rows[9001 + i] = new AugmentRow(9001 + i, 1000, 50, 0);
        return new ChampionData(new ChampionStats(1, "16.24", 50, rows, [new PairRow(1004, 3078, 500, 60)]),
            new HashSet<int>(), "16.24");
    }

    private static GameSession SessionWithBackToBasics()
    {
        var session = new GameSession(firstGameTime: 3);
        session.OnPick(1004);
        return session;
    }

    /// <summary>Feeds <paramref name="frame"/> <paramref name="count"/> times at 100 ms steps from <paramref name="t"/>.</summary>
    private static EngineTick Feed(AdvisorEngine engine, Png frame, int count, ref TimeSpan t)
    {
        EngineTick tick = null!;
        for (var i = 0; i < count; i++, t += Step) tick = engine.OnFrame(frame.View, t);
        return tick;
    }

    [Fact]
    public void Statistics_that_arrive_after_the_start_give_tiers()
    {
        var sink = new FakeSink();
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => Lang.En, () => true);
        engine.StartGame(SessionWithBackToBasics(), null);
        engine.SetData(Data());

        var t = TimeSpan.Zero;
        Feed(engine, Up, 7, ref t);
        Assert.Equal(["SSS", "ZZ", "SSS"], sink.Shows[^1].Labels.Select(l => l!.BadgeText));
    }

    [Fact]
    public void Engine_shows_labels_then_records_the_pick()
    {
        var sink = new FakeSink();
        var session = SessionWithBackToBasics();
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => Lang.En, () => true);
        engine.StartGame(session, Data());

        var t = TimeSpan.Zero;
        var tick = Feed(engine, Up, 7, ref t); // 0.0 .. 0.6 s
        Assert.Equal(3, tick.Visible?.Layout);
        Assert.Equal(TimeSpan.FromMilliseconds(100), tick.NextDelay);
        Assert.Equal("show", sink.Calls[^1]);
        var (layout, labels) = sink.Shows[^1];
        Assert.Equal(3, layout);
        Assert.Equal(3, labels.Count(l => l is not null));
        Assert.Equal(["SSS", "ZZ", "SSS"], labels.Select(l => l!.BadgeText));
        Assert.Equal("Strong synergy Back To Basics", labels[2]!.Line);
        Assert.True(labels[2]!.Recommended);

        Assert.Empty(Feed(engine, Close, 1, ref t).Picks);
        var picked = Feed(engine, Next, 1, ref t);
        Assert.Equal(3078, Assert.Single(picked.Picks).AugmentId);
        Assert.Equal([1004, 3078], session.Held!);
        Assert.Equal("hide", sink.Calls[^1]);
    }

    [Fact]
    public void Engine_without_ocr_never_shows()
    {
        var sink = new FakeSink();
        var session = SessionWithBackToBasics();
        var engine = new AdvisorEngine(Catalog(), null, sink, () => Lang.En, () => true);
        engine.StartGame(session, Data());

        var t = TimeSpan.Zero;
        Feed(engine, Up, 7, ref t);
        Feed(engine, Close, 1, ref t);
        Assert.Empty(Feed(engine, Next, 1, ref t).Picks);
        Assert.DoesNotContain("show", sink.Calls);
        Assert.Equal([1004], session.Held!);
    }

    [Fact]
    public void Engine_without_data_tracks_picks_but_never_shows()
    {
        var sink = new FakeSink();
        var session = SessionWithBackToBasics();
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => Lang.En, () => true);
        engine.StartGame(session, null);

        var t = TimeSpan.Zero;
        Assert.NotNull(Feed(engine, Up, 7, ref t).Visible);
        Feed(engine, Close, 1, ref t);
        Assert.Single(Feed(engine, Next, 1, ref t).Picks);
        Assert.DoesNotContain("show", sink.Calls);
        Assert.Equal([1004, 3078], session.Held!);
    }

    [Fact]
    public void Engine_end_game_hides_and_resets()
    {
        var sink = new FakeSink();
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => Lang.En, () => true);
        engine.StartGame(SessionWithBackToBasics(), Data());
        var t = TimeSpan.Zero;
        Feed(engine, Up, 7, ref t);
        Assert.NotEmpty(sink.Shows);

        engine.EndGame();
        Assert.Equal("hide", sink.Calls[^1]);
        var shows = sink.Shows.Count;

        // Without a game nothing is processed.
        var idle = Feed(engine, Up, 3, ref t);
        Assert.Null(idle.Visible);
        Assert.Equal(shows, sink.Shows.Count);

        // A new game starts from an empty history: a close right away has no reads behind it, and the
        // first card frame cannot show labels (names are read from the frame after cards were seen).
        var session = new GameSession(firstGameTime: 3);
        engine.StartGame(session, Data());
        Feed(engine, Close, 1, ref t);
        Assert.Empty(Feed(engine, Next, 1, ref t).Picks);
        Assert.Null(Feed(engine, Up, 1, ref t).Visible);
        Assert.Equal(shows, sink.Shows.Count);
        Assert.NotNull(Feed(engine, Up, 1, ref t).Visible);
        Assert.Equal(shows + 1, sink.Shows.Count);
        Assert.Empty(session.Held!);
    }

    [Fact]
    public void Engine_resets_tracker_on_frame_size_change()
    {
        var sink = new FakeSink();
        var session = SessionWithBackToBasics();
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => Lang.En, () => true);
        engine.StartGame(session, Data());

        var t = TimeSpan.Zero;
        Assert.NotNull(Feed(engine, Up, 7, ref t).Visible);
        // The same close at another size would fire if the history from 1920x1080 were kept.
        var closeBig = Close.Resize(2560, 1440);
        var nextBig = Next.Resize(2560, 1440);
        Assert.Empty(Feed(engine, closeBig, 1, ref t).Picks);
        Assert.Empty(Feed(engine, nextBig, 1, ref t).Picks);
        Assert.Equal([1004], session.Held!);
        Assert.Equal("hide", sink.Calls[^1]);
    }

    [Fact]
    public void Engine_builds_labels_in_the_current_language_and_synergy_setting()
    {
        var sink = new FakeSink();
        var lang = Lang.En;
        var synergy = true;
        var engine = new AdvisorEngine(Catalog(), ReaderForUp(), sink, () => lang, () => synergy);
        engine.StartGame(SessionWithBackToBasics(), Data());

        var t = TimeSpan.Zero;
        Feed(engine, Up, 2, ref t);
        Assert.Equal("★ Best", sink.Shows[^1].Labels[2]!.RecommendedText);
        lang = Lang.ZhHans;
        synergy = false;
        Feed(engine, Up, 1, ref t);
        Assert.Equal("★ 推荐", sink.Shows[^1].Labels[2]!.RecommendedText);
        Assert.Null(sink.Shows[^1].Labels[2]!.Line);
    }

    [Fact]
    public void Schedule_is_ten_fps_with_cards() => Assert.Equal(TimeSpan.FromMilliseconds(100), CaptureSchedule.Next(true));

    [Fact]
    public void Schedule_is_three_fps_without_cards() => Assert.Equal(TimeSpan.FromMilliseconds(333), CaptureSchedule.Next(false));
}
