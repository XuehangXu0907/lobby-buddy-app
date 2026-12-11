using System.Text.Json.Nodes;
using LobbyBuddy.Core.Session;

namespace LobbyBuddy.Core.Tests.Session;

public class SessionTests
{
    private static JsonNode Load(string name)
        => JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "live", name)))!;

    private static LiveSnapshot Snap(double t, string champ, string? name = null, string? mode = "KIWI")
        => new(t, "Player One#NA1", [new LivePlayer("Player One#NA1", champ, name)], mode);

    private static readonly DateTimeOffset T0 = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);

    [Fact] public void Parse_reads_my_champion_from_raw_name()
        => Assert.Equal("Irelia", LiveClientParser.MyChampion(LiveClientParser.Parse(Load("allgamedata.json"))));

    [Fact] public void Parse_reads_time_and_players()
    {
        var s = LiveClientParser.Parse(Load("allgamedata.json"));
        Assert.Equal(12.34, s.GameTime);
        Assert.Equal("Player One#NA1", s.ActiveRiotId);
        Assert.Equal(["Irelia", "Garen"], s.Players.Select(p => p.ChampionAlias));
    }

    [Fact] public void Parse_reads_the_game_mode_and_the_shown_champion_name()
    {
        var s = LiveClientParser.Parse(Load("allgamedata.json"));
        Assert.Equal("KIWI", s.GameMode);
        Assert.Equal("刀锋舞者", LiveClientParser.Me(s)!.ChampionName);
        Assert.Null(LiveClientParser.Parse(JsonNode.Parse("""{"gameData":{"gameTime":5}}""")!).GameMode);
    }

    [Theory]
    [InlineData("KIWI", true)]
    [InlineData(null, true)]
    [InlineData("CLASSIC", false)]
    [InlineData("ARAM", false)]
    [InlineData("CHERRY", false)]
    public void Only_Mayhem_or_an_unreported_mode_counts_as_Mayhem(string? mode, bool mayhem)
    {
        Assert.Equal(mayhem, GameModes.IsMayhem(mode));
        var w = new GameWatcher();
        w.Update(Snap(3, "Irelia", mode: mode), T0);
        Assert.Equal(mode, w.Current!.GameMode);
        Assert.Equal(mayhem, w.Current.IsMayhem);
    }

    [Fact] public void Frames_after_more_than_ten_seconds_in_front_without_frames_make_held_unknown()
    {
        var w = new GameWatcher();
        w.Update(Snap(3, "Irelia"), T0);
        var early = w.Current!;
        Assert.Equal(8, early.BeginFrames(T0.AddSeconds(5), TimeSpan.FromSeconds(5)));
        Assert.True(early.HeldKnown);

        var w2 = new GameWatcher();
        w2.Update(Snap(3, "Irelia"), T0);
        var edge = w2.Current!;
        edge.BeginFrames(T0.AddSeconds(8), TimeSpan.FromSeconds(10)); // exactly the limit is still known (> like before)
        Assert.True(edge.HeldKnown);

        var w3 = new GameWatcher();
        w3.Update(Snap(3, "Irelia"), T0);
        var late = w3.Current!;
        late.OnPick(1004);
        Assert.Equal(11, late.BeginFrames(T0.AddSeconds(8), TimeSpan.FromSeconds(10.5)));
        Assert.False(late.HeldKnown);
        Assert.Null(late.Held);
    }

    [Theory]
    [InlineData(5, false)]    // in front without frames mid-game for 5 s: a pick may have been missed
    [InlineData(2, false)]    // the null-run threshold itself counts
    [InlineData(1.5, true)]
    [InlineData(20, false)]
    public void A_mid_game_gap_in_front_of_two_seconds_makes_held_unknown(double inFrontSeconds, bool known)
    {
        // Frames from the start, then exclusive fullscreen; frames resume at game time 300 s.
        var w = new GameWatcher();
        w.Update(Snap(2, "Irelia"), T0);
        var session = w.Current!;
        session.BeginFrames(T0.AddSeconds(1), TimeSpan.Zero);
        session.OnPick(1004);
        Assert.Equal([1004], session.Held);
        w.Update(Snap(299, "Irelia"), T0.AddSeconds(297));
        Assert.Equal(300, session.BeginFrames(T0.AddSeconds(298), TimeSpan.FromSeconds(inFrontSeconds)));
        Assert.Equal(known, session.HeldKnown);
    }

    [Fact] public void A_mid_game_gap_while_not_in_front_keeps_held_known()
    {
        // The window was behind another one for 20 s: nothing counted, so no pick can have been missed.
        var w = new GameWatcher();
        w.Update(Snap(2, "Irelia"), T0);
        var session = w.Current!;
        session.BeginFrames(T0.AddSeconds(1), TimeSpan.Zero);
        var clock = new FrontGapClock();
        clock.Reset(S(1));
        clock.Observe(S(1), inFront: false);
        clock.Observe(S(22), inFront: true);
        Assert.Equal(TimeSpan.Zero, clock.Counted);
        session.BeginFrames(T0.AddSeconds(22), clock.Counted);
        Assert.True(session.HeldKnown);
    }

    // The user's game: first seen at 1.1 s, the window came to the front at 21.1 s; no pick was missed.
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(GameSession.HeldKnownLimit);

    private static TimeSpan S(double seconds) => TimeSpan.FromSeconds(seconds);

    [Fact] public void Held_known_counts_from_first_frame_in_front()
    {
        // (a) not in front from 1 s to 21 s, then frames: nothing counted, known.
        var a = new FrontGapClock();
        a.Observe(S(1), inFront: false);
        a.Observe(S(11), inFront: false);
        a.Observe(S(21), inFront: true);
        Assert.Equal(TimeSpan.Zero, a.Counted);
        var sessionA = new GameSession(1.1);
        sessionA.BeginFrames(T0.AddSeconds(20), a.Counted);
        Assert.True(sessionA.HeldKnown);

        // (b) in front from 1 s, no frames until 15 s: 14 s counted, unknown.
        var b = new FrontGapClock();
        b.Observe(S(1), inFront: true);
        b.Observe(S(8), inFront: true);
        b.Observe(S(15), inFront: true);
        Assert.Equal(S(14), b.Counted);
        var sessionB = new GameSession(1.1);
        sessionB.BeginFrames(T0.AddSeconds(14), b.Counted);
        Assert.False(sessionB.HeldKnown);

        // (c) in front 1-5 s, not in front 5-20 s, in front 20-26 s: 10 s counted. The limit is `>` as before,
        // so exactly 10 s is still known and 10.5 s is unknown.
        var c = new FrontGapClock();
        c.Observe(S(1), inFront: true);
        c.Observe(S(5), inFront: false);
        c.Observe(S(20), inFront: true);
        c.Observe(S(26), inFront: true);
        Assert.Equal(Limit, c.Counted);
        var sessionC = new GameSession(1.1);
        sessionC.BeginFrames(T0.AddSeconds(25), c.Counted);
        Assert.True(sessionC.HeldKnown);
        c.Observe(S(26.5), inFront: true);
        var sessionC2 = new GameSession(1.1);
        sessionC2.BeginFrames(T0.AddSeconds(25.5), c.Counted);
        Assert.False(sessionC2.HeldKnown);

        // A frame resets the count: a later gap starts from zero.
        c.Reset(S(27));
        c.Observe(S(30), inFront: true);
        Assert.Equal(S(3), c.Counted);
    }

    [Theory]
    [InlineData(true, 14, false)]  // first sight 1 s, in front throughout, first frame at 14 s: 13 s counted
    [InlineData(false, 21, true)]  // not in front until 21 s, then frames: nothing counted
    [InlineData(true, 9, true)]    // in front, first frame at 9 s: 8 s counted
    public void The_first_look_counts_the_time_since_first_sight_when_in_front(bool inFrontAtFirstLook, double frameAt, bool known)
    {
        // First sight at game time 1; the first capture iteration comes 4 s later (a client info wait), clock = game time.
        var first = Math.Min(5, frameAt);
        var clock = new FrontGapClock();
        clock.Start(S(first), inFrontAtFirstLook, S(first - 1));
        clock.Observe(S(frameAt), inFront: true); // the window is in front when the frame arrives
        var session = new GameSession(1);
        session.BeginFrames(T0, clock.Counted);
        Assert.Equal(known, session.HeldKnown);
    }

    [Fact] public void Null_run_resets_when_not_capturing()
    {
        var run = new NullRun(S(2));
        Assert.False(run.NoFrame(S(10)));
        Assert.False(run.NoFrame(S(11.5)));
        run.NotCapturing(); // minimized or hidden: the run is over
        Assert.False(run.NoFrame(S(30))); // a new run starts here, not at 10 s
        Assert.True(run.NoFrame(S(32)));
        run.Frame();
        Assert.False(run.NoFrame(S(40)));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public void Client_refresh_at_start_only_when_info_missing(bool hasInfo, bool refresh)
        => Assert.Equal(refresh, ClientRefreshPolicy.FreshAtStart(hasInfo));

    [Theory]
    [InlineData(0, false)]
    [InlineData(299, false)]
    [InlineData(300, true)]
    [InlineData(3600, true)]
    public void A_pending_connect_is_given_up_after_five_minutes(double ageSeconds, bool giveUp)
        => Assert.Equal(giveUp, ClientRefreshPolicy.GiveUpPendingConnect(S(ageSeconds)));

    [Fact] public void Game_time_follows_the_latest_snapshot()
    {
        var s = new GameSession(3);
        Assert.Null(s.GameTimeAt(T0));
        Assert.Null(s.BeginFrames(T0, TimeSpan.Zero));
        Assert.True(s.HeldKnown); // no clock: nothing to decide from
        s.Observe(Snap(3, "Irelia"), T0);
        s.Observe(Snap(20, "Irelia"), T0.AddSeconds(16)); // the game clock ran a second ahead of the wall clock
        Assert.Equal(20.5, s.GameTimeAt(T0.AddSeconds(16.5)));
    }

    [Fact] public void Champion_name_is_the_shown_name_of_the_most_observed_alias()
    {
        var s = new GameSession(1);
        Assert.Null(s.ChampionName);
        s.Observe(Snap(1, "MonkeyKing", "Wukong"), T0);
        Assert.Equal("Wukong", s.ChampionName);
        Assert.Equal("MonkeyKing", s.ChampionAlias);
        var noName = new GameSession(1);
        noName.Observe(Snap(1, "Irelia"), T0);
        Assert.Equal("Irelia", noName.ChampionName);
    }

    [Fact] public void Session_held_can_be_marked_unknown()
    {
        var s = new GameSession(3);
        s.OnPick(1004);
        s.MarkHeldUnknown();
        Assert.False(s.HeldKnown);
        Assert.Null(s.Held);
    }

    [Fact] public void Parse_falls_back_to_game_name_tag_and_champion_name()
    {
        var s = LiveClientParser.Parse(JsonNode.Parse("""
            {"activePlayer":{"riotIdGameName":"A","riotIdTagLine":"X"},
             "allPlayers":[{"championName":"Ahri","riotIdGameName":"A","riotIdTagLine":"X"}],
             "gameData":{"gameTime":1}}
            """)!);
        Assert.Equal("A#X", s.ActiveRiotId);
        Assert.Equal("Ahri", LiveClientParser.MyChampion(s));
    }

    [Fact] public void Parse_tolerates_missing_optional_fields_but_needs_game_time()
    {
        var s = LiveClientParser.Parse(JsonNode.Parse("""{"gameData":{"gameTime":5}}""")!);
        Assert.Null(s.ActiveRiotId);
        Assert.Empty(s.Players);
        Assert.Null(LiveClientParser.MyChampion(s));
        Assert.Throws<FormatException>(() => LiveClientParser.Parse(JsonNode.Parse("{}")!));
    }

    [Fact] public void Session_started_late_has_unknown_held()
    {   var s = new GameSession(firstGameTime: 95); s.OnPick(1058); Assert.False(s.HeldKnown); Assert.Null(s.Held); }

    [Fact] public void Session_from_start_collects_picks()
    {   var s = new GameSession(3); s.OnPick(1004); s.OnPick(3078); Assert.Equal([1004, 3078], s.Held); }

    [Fact] public void Champion_is_the_most_observed()
    {
        var s = new GameSession(1);
        for (var i = 0; i < 2; i++) s.Observe(Snap(i, "Irelia"), T0);
        for (var i = 0; i < 5; i++) s.Observe(Snap(i, "Viego"), T0);
        Assert.Equal("Viego", s.ChampionAlias);
    }

    [Fact] public void Champion_tie_goes_to_the_first_seen()
    {
        var s = new GameSession(1);
        s.Observe(Snap(1, "Viego"), T0); s.Observe(Snap(2, "Irelia"), T0);
        Assert.Equal("Viego", s.ChampionAlias);
    }

    [Fact] public void Watcher_starts_on_first_snapshot_and_observes()
    {
        var w = new GameWatcher();
        Assert.Equal(GameEventKind.Started, w.Update(Snap(3, "Irelia"), T0));
        Assert.True(w.Current!.HeldKnown);
        Assert.Equal("Irelia", w.Current.ChampionAlias);
        Assert.Equal(GameEventKind.None, w.Update(Snap(4, "Irelia"), T0.AddSeconds(1)));
    }

    [Fact] public void Watcher_ends_after_ten_silent_seconds()
    {
        var w = new GameWatcher();
        w.Update(Snap(100, "Irelia"), T0);
        Assert.Equal(GameEventKind.None, w.Update(null, T0.AddSeconds(9)));
        Assert.Equal(GameEventKind.Ended, w.Update(null, T0.AddSeconds(10)));
        Assert.Null(w.Current);
        Assert.Equal(GameEventKind.None, w.Update(null, T0.AddSeconds(11)));
    }

    [Fact] public void Watcher_splits_back_to_back_games()
    {
        var w = new GameWatcher();
        w.Update(Snap(1500, "Irelia"), T0);
        Assert.Equal(GameEventKind.Ended, w.Update(Snap(4, "Irelia"), T0.AddSeconds(1)));
        Assert.Null(w.Current);
        Assert.Equal(GameEventKind.Started, w.Update(Snap(5, "Irelia"), T0.AddSeconds(2)));
        Assert.True(w.Current!.HeldKnown);
    }
}
