using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;
using static LobbyBuddy.Core.Tests.Lobby.HistoryData;

namespace LobbyBuddy.Core.Tests.Lobby;

/// <summary>
/// The lobby session over a fake client with the real auto switch, lock, history and ratings. Responses answer at once
/// unless a test holds them, so each step runs to its end on the test's thread, like the plugin's single JS thread.
/// Plans reach the session as in the app: the auto switch reads the lobby chat and reports them.
/// </summary>
public class LobbySessionTests
{
    private const string Party = "party", ConversationId = "c1", ChatUri = "/lol-chat/v1/conversations/c1/messages/1";
    private const string Team1Path = "/lol-lobby/v2/lobby/team/TEAM1", Team2Path = "/lol-lobby/v2/lobby/team/TEAM2";

    // The Riot IDs of the players. "me" is the local player; "twin" shares my game name.
    private static readonly Dictionary<string, (string GameName, string TagLine)> RiotIds = new(StringComparer.Ordinal)
    {
        ["me"] = ("Me", "NA1"),
        ["b1"] = ("Ann", "NA1"),
        ["r1"] = ("Bo", "NA1"),
        ["r2"] = ("Cy", "NA1"),
        ["p5"] = ("Dee", "NA1"),
        ["twin"] = ("Me", "EUW"),
    };

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Iso(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // A team line as the plugin signs it: for its sender, the lobby and one send's nonce.
    private static string Signed(string text, string from, string nonce, string party = Party) =>
        PostCode.SignLine(text, from, party, nonce, TeamLines.Parse(text)!.Team == Side.Blue ? 1 : 2)!;

    /// <summary>A custom lobby as the client sends it; the members carry no name of their own.</summary>
    private static JsonObject LobbyOf(string[] blue, string[] red, string[]? spectators = null, string party = Party)
    {
        static JsonArray Members(string[] ids) => new([.. ids.Select(id => new JsonObject { ["puuid"] = id, ["summonerName"] = "" })]);
        return new JsonObject
        {
            ["partyId"] = party,
            ["localMember"] = new JsonObject { ["puuid"] = "me" },
            ["gameConfig"] = new JsonObject
            {
                ["isCustom"] = true,
                ["maxTeamSize"] = 5,
                ["customTeam100"] = Members(blue),
                ["customTeam200"] = Members(red),
                ["customSpectators"] = Members(spectators ?? []),
            },
        };
    }

    /// <summary>A custom game as the client's /lol-match-history/v1/games/&lt;id&gt; sends it.</summary>
    private static JsonObject CustomGame(long id, long at, string[] team100, string[] team200)
    {
        var participants = new JsonArray();
        var identities = new JsonArray();
        var n = 0;
        foreach (var (team, ids) in new[] { (100, team100), (200, team200) })
        {
            foreach (var puuid in ids)
            {
                n++;
                participants.Add(new JsonObject { ["participantId"] = n, ["teamId"] = team, ["stats"] = new JsonObject() });
                identities.Add(new JsonObject { ["participantId"] = n, ["player"] = new JsonObject { ["puuid"] = puuid } });
            }
        }
        return new JsonObject
        {
            ["gameId"] = id, ["gameMode"] = Rating.MayhemMode, ["gameType"] = Custom, ["gameCreation"] = at,
            ["participants"] = participants, ["participantIdentities"] = identities,
        };
    }

    /// <summary>Five matchmade Mayhem games in the SGP shape that the player won (a rating of 55) or lost (45).</summary>
    private static IEnumerable<JsonObject> MayhemGames(string puuid, bool won) => Enumerable.Range(1, 5).Select(i =>
    {
        var game = SgpGame(i, Rating.MayhemMode);
        game["json"]!["participants"] = new JsonArray(new JsonObject { ["puuid"] = puuid, ["teamId"] = 100, ["win"] = won });
        return game;
    });

    /// <summary>A session over a fake client that knows me (Me#NA1), the players' names and the lobby conversation.</summary>
    private sealed class Harness : IDisposable
    {
        private int _nextId = 1;

        public Harness(FakeLcu? lcu = null, FakeSgp? sgp = null)
        {
            Lcu = lcu ?? new FakeLcu();
            Lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "me", gameName = "Me", tagLine = "NA1" });
            foreach (var (puuid, id) in RiotIds) Lcu.Get(LcuPaths.SummonerByPuuid(puuid), new { puuid, gameName = id.GameName, tagLine = id.TagLine });
            Lcu.Get(LcuPaths.Conversations, new object[] { new { id = "x", type = "club" }, new { id = ConversationId, type = "customGame" } });
            Lcu.Route(HttpMethod.Get, LcuPaths.Messages(ConversationId), _ => Task.FromResult(new LcuResponse(200, FakeLcu.Json(Chat))));
            Lcu.Post(LcuPaths.Messages(ConversationId));
            Lcu.Post(Team1Path);
            Lcu.Post(Team2Path);
            Lcu.Get(LcuPaths.MatchList("me"), Listing());
            // Never the network: without a match server answer, ratings come from the fake client's history.
            Sgp = sgp ?? FakeSgp.Answering(_ => Status(HttpStatusCode.InternalServerError));
            History = new MatchHistory(Lcu, Sgp, Clock);
            Ratings = new RatingBook(History, Clock);
            Auto = new AutoSwitch(Lcu, Clock);
            Lock = new ShuffleLock(Clock);
            Session = new LobbySession(Lcu, Auto, Lock, Ratings, History, Clock, NextRandom, () => PostLang, () => AutoSwitchOn, () => PromptOn, Logs.Add);
            Session.Changed += () => Changes++;
            Session.Prompt += Prompts.Add;
        }

        public FakeTimeProvider Clock { get; } = new(Now);
        public FakeLcu Lcu { get; }
        public FakeSgp Sgp { get; }
        public MatchHistory History { get; }
        public RatingBook Ratings { get; }
        public AutoSwitch Auto { get; }
        public ShuffleLock Lock { get; }
        public LobbySession Session { get; }

        /// <summary>What random() returns, in turn; 0 once they are used up.</summary>
        public Queue<double> Randoms { get; } = new();
        public List<string> Logs { get; } = [];
        public List<Side> Prompts { get; } = [];
        public int Changes { get; set; }

        /// <summary>The lobby chat as the client sends it.</summary>
        public List<object> Chat { get; } = [];
        public Lang PostLang { get; set; } = Lang.En;
        public bool AutoSwitchOn { get; set; }
        public bool PromptOn { get; set; } = true;

        private double NextRandom() => Randoms.TryDequeue(out var value) ? value : 0;

        /// <summary>The JSON bodies posted to the lobby conversation, in order.</summary>
        public List<JsonObject> SentJson =>
            [.. Lcu.Calls.Where(c => c.Method == HttpMethod.Post && c.Path == LcuPaths.Messages(ConversationId)).Select(c => JsonNode.Parse(c.Body!)!.AsObject())];

        /// <summary>The chat lines posted to the lobby conversation, in order.</summary>
        public List<string> Sent => [.. SentJson.Select(json => json["body"]!.GetValue<string>())];

        /// <summary>The seat moves posted, in order.</summary>
        public List<string> Moves => [.. Lcu.Calls.Where(c => c.Method == HttpMethod.Post && c.Path.StartsWith("/lol-lobby/", StringComparison.Ordinal)).Select(c => c.Path)];

        public Task EnterAsync(string[] blue, string[] red, string[]? spectators = null, string party = Party) =>
            Session.OnLobbyAsync(LobbyOf(blue, red, spectators, party));

        public Task ShuffleAsync(double pick)
        {
            Randoms.Enqueue(pick);
            return Session.ShuffleAsync();
        }

        /// <summary>Puts one send of team lines by <paramref name="from"/> in the chat, at the clock's time.</summary>
        public void Say(string from, string nonce, string[] lines, string party = Party)
        {
            foreach (var line in lines) Chat.Add(Message(Signed(line, from, nonce, party), from));
        }

        /// <summary>One send of team lines by <paramref name="from"/> arrives while the app watches the chat.</summary>
        public Task ChatPostAsync(string from, string nonce, string[] lines)
        {
            Say(from, nonce, lines);
            return Auto.OnChatEventAsync(ChatUri);
        }

        /// <summary>My own posted lines arrive back from the chat.</summary>
        public Task EchoAsync(IEnumerable<string> bodies)
        {
            foreach (var body in bodies) Chat.Add(Message(body, "me"));
            return Auto.OnChatEventAsync(ChatUri);
        }

        private object Message(string body, string from) =>
            new { id = _nextId++, body, fromPuuid = from, timestamp = Iso(Clock.GetUtcNow().ToUnixTimeMilliseconds()) };

        public void Dispose()
        {
            Auto.Dispose();
            History.Dispose();
            Sgp.Dispose();
        }
    }

    [Fact]
    public async Task Shuffle_shows_a_candidate_and_posts_nothing()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        var changes = h.Changes;
        // Four players sit six ways; 0.99 picks the last: r1 and r2 on Team 1.
        await h.ShuffleAsync(0.99);

        var state = h.Session.State;
        Assert.True(state.InCustomLobby);
        Assert.NotNull(state.Preview);
        Assert.Equal(["Bo", "Cy"], state.Preview.Team1);
        Assert.Equal(["Me", "Ann"], state.Preview.Team2);
        Assert.Equal("Me", state.Preview.Me);
        Assert.Equal(0, state.Preview.History);
        Assert.Null(state.BelongIn);
        Assert.Equal(SendNote.None, state.Note);
        Assert.Equal(0, state.LockSeconds);
        Assert.True(h.Changes > changes);
        Assert.DoesNotContain(h.Lcu.Calls, c => c.Method == HttpMethod.Post);
        Assert.Equal(["teams shuffled (4 players, 0 past games)"], h.Logs);
    }

    [Fact]
    public async Task Confirm_posts_signed_lines_in_the_app_language_and_locks_for_20_s()
    {
        using var h = new Harness { PostLang = Lang.ZhHans };
        // Me#EUW watches, so my game name is not unique in the lobby and my line keeps my tag.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], ["twin"]);
        await h.ShuffleAsync(0); // me and b1 on Team 1
        Assert.Equal(SendNote.Sent, await h.Session.ConfirmAsync());

        var posts = h.SentJson;
        Assert.Equal(2, posts.Count);
        Assert.All(posts, post => Assert.Equal(["body", "type"], post.Select(p => p.Key).Order(StringComparer.Ordinal)));
        Assert.All(posts, post => Assert.Equal("chat", post["type"]!.GetValue<string>()));
        var bodies = h.Sent;
        Assert.StartsWith("【一队】1. ", bodies[0], StringComparison.Ordinal);
        Assert.StartsWith("【二队】1. ", bodies[1], StringComparison.Ordinal);
        var verified = bodies.Select(body => PostCode.VerifyLine(body, "me", Party)).ToList();
        Assert.All(verified, v => Assert.True(v.Ok));
        Assert.Equal(["【一队】1. Me#NA1 2. Ann", "【二队】1. Bo 2. Cy"], verified.Select(v => v.Text!));
        Assert.Equal([1, 2], verified.Select(v => v.Team));
        Assert.Equal(verified[0].Nonce, verified[1].Nonce);

        var state = h.Session.State;
        Assert.Equal(SendNote.Sent, state.Note);
        Assert.Null(state.NoteDetail);
        Assert.Null(state.Preview);
        Assert.False(state.Busy);
        Assert.Equal(20, state.LockSeconds);
        h.Clock.Advance(TimeSpan.FromSeconds(19));
        Assert.Equal(1, h.Session.State.LockSeconds);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(0, h.Session.State.LockSeconds);
        Assert.Equal(["teams shuffled (4 players, 0 past games)", "teams posted (2 lines)"], h.Logs);
    }

    [Fact]
    public async Task Confirm_twice_posts_once()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);
        // The first confirm waits on my puuid, before anything is posted: the guard covers the whole confirm.
        var puuid = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.CurrentSummoner, _ => puuid.Task);

        var first = h.Session.ConfirmAsync();
        Assert.True(h.Session.State.Busy);
        var second = h.Session.ConfirmAsync();
        Assert.True(second.IsCompleted);
        Assert.Equal(SendNote.None, await second);
        Assert.Empty(h.Sent);

        puuid.SetResult(Response(new { puuid = "me" }));
        Assert.Equal(SendNote.Sent, await first);
        Assert.Equal(2, h.Sent.Count);
        Assert.False(h.Session.State.Busy);
        // The candidate is gone: a third confirm has nothing to post.
        Assert.Equal(SendNote.None, await h.Session.ConfirmAsync());
        Assert.Equal(2, h.Sent.Count);
    }

    [Fact]
    public async Task Shuffle_is_refused_while_locked()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);
        await h.Session.ConfirmAsync();
        Assert.Equal(20, h.Session.State.LockSeconds);

        await h.ShuffleAsync(0.99);
        Assert.Null(h.Session.State.Preview);
        Assert.Single(h.Randoms); // no split was drawn

        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.Session.ShuffleAsync();
        Assert.NotNull(h.Session.State.Preview);

        // Another player's post seen while the app watches the chat locks too.
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await h.ChatPostAsync("r1", "BBB", ["[Team 1] 1. Me 2. Ann", "[Team 2] 1. Bo 2. Cy"]);
        Assert.Equal(20, h.Session.State.LockSeconds);
        await h.ShuffleAsync(0.5);
        Assert.Null(h.Session.State.Preview);
        Assert.Single(h.Randoms);
        Assert.Equal(2, h.Logs.Count(line => line.StartsWith("teams shuffled", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Shuffle_waits_at_most_2_5_s_for_the_history()
    {
        using var h = new Harness();
        var list = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.MatchList("me"), _ => list.Task);
        h.Lcu.Get(LcuPaths.MatchGame(7), CustomGame(7, NowMs - Day, ["me", "b1"], ["r1", "r2"]));
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);

        var shuffle = h.Session.ShuffleAsync();
        Assert.False(shuffle.IsCompleted);
        // A second shuffle meanwhile is refused at once.
        Assert.True(h.Session.ShuffleAsync().IsCompleted);
        h.Clock.Advance(TimeSpan.FromMilliseconds(2499));
        Assert.False(shuffle.IsCompleted);
        // The fake clock runs the due wait on this thread, so a longer wait fails here instead of hanging below.
        h.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.True(shuffle.IsCompleted);
        await shuffle;
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(0, h.Session.State.Preview.History);

        // The history lands later and counts from the next shuffle on.
        list.SetResult(Response(Listing(Listed(7, type: Custom, created: NowMs - Day))));
        h.Session.Cancel();
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(1, h.Session.State.Preview.History);
        Assert.Equal(["teams shuffled (4 players, 0 past games)", "teams shuffled (4 players, 1 past games)"], h.Logs);
    }

    [Fact]
    public async Task Cancel_drops_the_candidate()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);
        var changes = h.Changes;

        h.Session.Cancel();
        Assert.Null(h.Session.State.Preview);
        Assert.Equal(changes + 1, h.Changes);
        Assert.Equal(SendNote.None, await h.Session.ConfirmAsync());
        Assert.Empty(h.Sent);
    }

    [Fact]
    public async Task A_member_joining_drops_the_candidate()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);

        // A spectator is not seated: the candidate still fits the players.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], ["twin"]);
        Assert.NotNull(h.Session.State.Preview);
        await h.EnterAsync(["me", "b1"], ["r1", "r2", "p5"], ["twin"]);
        Assert.Null(h.Session.State.Preview);
        Assert.Equal(SendNote.None, await h.Session.ConfirmAsync());
        Assert.Empty(h.Sent);
    }

    [Fact]
    public async Task A_post_by_someone_else_drops_the_candidate()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0.99); // r1 and r2 on Team 1: I belong on Team 2
        await h.Session.ConfirmAsync();
        var mine = h.Sent;
        await h.EchoAsync(mine);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);

        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);

        // r1 posts the very same teams again: only the sender differs, and that is a new plan.
        string[] sameTeams = [.. mine.Select(body => PostCode.VerifyLine(body, "me", Party).Text!)];
        await h.ChatPostAsync("r1", "BBB", sameTeams);
        Assert.Null(h.Session.State.Preview);
        Assert.Equal(SendNote.None, await h.Session.ConfirmAsync());
        Assert.Equal(2, h.Sent.Count);
        Assert.Equal(Side.Red, h.Session.State.BelongIn); // now read from r1's post

        // r1 then posts teams that leave me where I sit; my old result would still send me to Team 2.
        await h.ChatPostAsync("r1", "CCC", ["[Team 1] 1. Me 2. Ann", "[Team 2] 1. Bo 2. Cy"]);
        Assert.Null(h.Session.State.BelongIn);
    }

    [Fact]
    public async Task My_own_post_keeps_the_result()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0.99); // first send: I belong on Team 2
        await h.Session.ConfirmAsync();
        var first = h.Sent;
        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.ShuffleAsync(0); // second send: everyone stays where they sit
        await h.Session.ConfirmAsync();
        Assert.Null(h.Session.State.BelongIn);
        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.ShuffleAsync(0.5); // a third shuffle, not sent
        var candidate = h.Session.State.Preview;
        Assert.NotNull(candidate);

        // Only now does the chat deliver my first send. It is my own post: my result (the second send) and the
        // candidate stay. Dropping the result would make the first send the split and send me to Team 2.
        await h.EchoAsync(first);
        var state = h.Session.State;
        Assert.Null(state.BelongIn);
        Assert.NotNull(state.Preview);
        Assert.Equal(candidate.Team1, state.Preview.Team1);
        Assert.Equal(candidate.Team2, state.Preview.Team2);
    }

    [Fact]
    public async Task A_valid_post_putting_me_on_the_other_side_sets_belong_in_and_prompts_once()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        string[] plan = ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"];
        await h.ChatPostAsync("r1", "AAA", plan);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        Assert.Equal([Side.Red], h.Prompts);

        // The same post read again, a lobby update, leaving and coming back: still once.
        await h.Auto.OnChatEventAsync(ChatUri);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.Session.OnLobbyAsync(null);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        Assert.Single(h.Prompts);

        // The same teams from another sender, then other teams: each is a new plan.
        await h.ChatPostAsync("b1", "BBB", plan);
        Assert.Equal(2, h.Prompts.Count);
        await h.ChatPostAsync("b1", "CCC", ["[Team 1] 1. Bo 2. Ann", "[Team 2] 1. Cy 2. Me"]);
        Assert.Equal(3, h.Prompts.Count);

        // My own post counts too.
        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.ShuffleAsync(0.99); // r1 and r2 on Team 1
        await h.Session.ConfirmAsync();
        await h.EchoAsync(h.Sent);
        Assert.Equal(4, h.Prompts.Count);

        // r1's first post again, in another lobby.
        h.Say("r1", "AAA", plan, "party2");
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], party: "party2");
        Assert.Equal([Side.Red, Side.Red, Side.Red, Side.Red, Side.Red], h.Prompts);
    }

    [Fact]
    public async Task Belong_in_matches_the_full_name_when_game_names_repeat()
    {
        using var h = new Harness();
        // Me#NA1 (me) sits on Team 1, Me#EUW on Team 2.
        await h.EnterAsync(["me", "b1"], ["twin", "r1"]);
        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Me#EUW 2. Ann", "[Team 2] 1. Me#NA1 2. Bo"]);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        await h.ChatPostAsync("r1", "BBB", ["[Team 1] 1. Me#NA1 2. Ann", "[Team 2] 1. Me#EUW 2. Bo"]);
        Assert.Null(h.Session.State.BelongIn);
    }

    [Fact]
    public async Task No_prompt_while_auto_switch_is_on_or_the_prompt_is_off()
    {
        using var h = new Harness { AutoSwitchOn = true };
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"]);
        // The window's line shows whatever the settings; they only hold back the notification.
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        Assert.Empty(h.Prompts);

        h.AutoSwitchOn = false;
        h.PromptOn = false;
        await h.ChatPostAsync("r1", "BBB", ["[Team 1] 1. Bo 2. Ann", "[Team 2] 1. Me 2. Cy"]);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        Assert.Empty(h.Prompts);

        h.PromptOn = true;
        await h.ChatPostAsync("r1", "CCC", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Cy 2. Me"]);
        Assert.Equal([Side.Red], h.Prompts);
    }

    [Fact]
    public async Task Switch_posts_one_move_to_the_team_the_post_gives_me_and_reports_a_full_team()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        // No post and no result: there is nowhere to go.
        Assert.False(await h.Session.SwitchAsync());
        Assert.Empty(h.Moves);

        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"]);
        Assert.True(await h.Session.SwitchAsync());
        Assert.Equal([Team2Path], h.Moves);

        h.Lcu.Post(Team2Path, 400, "{\"errorCode\":\"RPC_ERROR\",\"message\":\"TEAM_SIZE_LIMIT\"}");
        var changes = h.Changes;
        Assert.False(await h.Session.SwitchAsync());
        Assert.Equal([Team2Path, Team2Path], h.Moves);
        Assert.True(h.Session.State.TeamFull);
        Assert.True(h.Changes > changes);

        // Until the next lobby update.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.False(h.Session.State.TeamFull);

        // A post that gives me Team 1 while I sit on Team 2.
        await h.EnterAsync(["b1", "r1"], ["me", "r2"]);
        await h.ChatPostAsync("r1", "BBB", ["[Team 1] 1. Me 2. Ann", "[Team 2] 1. Bo 2. Cy"]);
        Assert.Equal(Side.Blue, h.Session.State.BelongIn);
        Assert.True(await h.Session.SwitchAsync());
        Assert.Equal(Team1Path, h.Moves[^1]);
        Assert.Equal(["switch: TEAM2 204", "switch: TEAM2 400", "switch: TEAM1 204"], h.Logs);
    }

    [Fact]
    public async Task No_chat_or_no_puuid_posts_nothing_and_says_why()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);

        h.Lcu.Get(LcuPaths.Conversations, new object[] { new { id = "x", type = "club" } });
        Assert.Equal(SendNote.NoChat, await h.Session.ConfirmAsync());
        var state = h.Session.State;
        Assert.Equal(SendNote.NoChat, state.Note);
        Assert.Null(state.NoteDetail);
        Assert.NotNull(state.Preview); // the candidate stays for another try

        h.Lcu.Get(LcuPaths.Conversations, new object[] { new { id = ConversationId, type = "customGame" } });
        h.Lcu.Get(LcuPaths.CurrentSummoner, null, 404);
        Assert.Equal(SendNote.NoSignature, await h.Session.ConfirmAsync());
        state = h.Session.State;
        Assert.Equal(SendNote.NoSignature, state.Note);
        Assert.Null(state.NoteDetail);
        Assert.NotNull(state.Preview);

        Assert.Empty(h.Sent);
        Assert.Equal(0, state.LockSeconds);
        Assert.Equal(["teams shuffled (4 players, 0 past games)", "team post failed: NoChat", "team post failed: NoSignature"], h.Logs);
    }

    [Fact]
    public async Task A_refused_line_stops_the_send_and_says_why()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);

        h.Lcu.Post(LcuPaths.Messages(ConversationId), 500);
        Assert.Equal(SendNote.Failed, await h.Session.ConfirmAsync());
        Assert.Single(h.Sent); // the second line is not tried
        var state = h.Session.State;
        Assert.Equal(SendNote.Failed, state.Note);
        Assert.Equal("500", state.NoteDetail);
        Assert.Equal(0, state.LockSeconds);
        Assert.NotNull(state.Preview);

        h.Lcu.Route(HttpMethod.Get, LcuPaths.Conversations, _ => throw new HttpRequestException("refused"));
        Assert.Equal(SendNote.Failed, await h.Session.ConfirmAsync());
        Assert.Equal("HttpRequestException", h.Session.State.NoteDetail);
        Assert.False(h.Session.State.Busy);
        Assert.Equal(
            ["teams shuffled (4 players, 0 past games)", "team post failed: Failed 500", "team post failed: Failed HttpRequestException"],
            h.Logs);
    }

    [Fact]
    public async Task Leaving_the_lobby_clears_lock_candidate_and_result()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0.99); // I belong on Team 2
        await h.Session.ConfirmAsync();
        Assert.Equal(20, h.Session.State.LockSeconds);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);

        await h.Session.OnLobbyAsync(null);
        Assert.Equal(LobbyState.None, h.Session.State);

        // Back in the same lobby: nothing of the send is left, and a shuffle works at once.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.Equal(0, h.Session.State.LockSeconds);
        Assert.Null(h.Session.State.BelongIn);
        await h.ShuffleAsync(0.99);
        Assert.NotNull(h.Session.State.Preview);

        // A lobby that is not a custom one is no custom lobby either.
        await h.Session.OnLobbyAsync(new JsonObject { ["partyId"] = Party, ["gameConfig"] = new JsonObject { ["isCustom"] = false } });
        Assert.Equal(LobbyState.None, h.Session.State);

        // The lobby view goes in champion select, and the candidate with it.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0.99);
        h.Session.OnPhase("ChampSelect");
        Assert.False(h.Session.State.InCustomLobby);
        Assert.Null(h.Session.State.Preview);
        h.Session.OnPhase("Lobby");
        Assert.True(h.Session.State.InCustomLobby);
        Assert.Null(h.Session.State.Preview);
    }

    [Fact]
    public async Task Shuffle_avoids_recent_teammates_and_balances_by_rating()
    {
        // me and r1 won their last five Mayhem games, b1 and r2 lost theirs: ratings of 55 and 45.
        var sgp = FakeSgp.Answering(url =>
        {
            var puuid = new[] { "me", "b1", "r1", "r2" }.Single(p => url.Contains($"/player/{p}/", StringComparison.Ordinal));
            return Page(MayhemGames(puuid, won: puuid is "me" or "r1"));
        });
        using var h = new Harness(Client(), sgp);
        // My last custom game had me with b1, and r1 with r2.
        h.Lcu.Get(LcuPaths.MatchList("me"), Listing(Listed(7, type: Custom, created: NowMs - Day)));
        h.Lcu.Get(LcuPaths.MatchGame(7), CustomGame(7, NowMs - Day, ["me", "b1"], ["r1", "r2"]));
        await h.Ratings.LoadAsync(["me", "b1", "r1", "r2"], null, Ct);
        Assert.Equal(55, h.Ratings.Get("r1")!.Rating!.Value, 1e-9);
        Assert.Equal(45, h.Ratings.Get("r2")!.Rating!.Value, 1e-9);

        await h.EnterAsync(["me", "r1"], ["b1", "r2"]);
        // Balanced splits pair a 55 with a 45; of those, only me with r2 against r1 with b1 splits both old pairs.
        // Without ratings, me with r1 would be first; without the history, me with b1.
        await h.ShuffleAsync(0);
        var preview = h.Session.State.Preview;
        Assert.NotNull(preview);
        Assert.Equal(["Me", "Cy"], preview.Team1);
        Assert.Equal(["Bo", "Ann"], preview.Team2);
        Assert.Equal(1, preview.History);
        Assert.Equal(["teams shuffled (4 players, 1 past games)"], h.Logs);
    }

    [Fact]
    public async Task Ratings_load_when_the_seated_players_change_and_are_never_cancelled()
    {
        var hold = new Hold();
        var sgp = new FakeSgp(_ => hold.Run(() => Page([])));
        using var h = new Harness(Client(), sgp);
        await h.EnterAsync(["me", "b1"], []);
        await hold.ExactlyAsync(2);

        // The same seats again, a new spectator, then r1 sits down: only r1 is new, and the loads for me and b1 go on.
        await h.EnterAsync(["me", "b1"], []);
        await h.EnterAsync(["me", "b1"], [], ["twin"]);
        await h.EnterAsync(["me", "b1"], ["r1"], ["twin"]);
        await hold.ExactlyAsync(1);

        // Each finished rating raises Changed.
        string[] seated = ["me", "b1", "r1"];
        var allReady = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        h.Session.Changed += () =>
        {
            if (seated.All(p => h.Ratings.Get(p)?.State == RatingState.Ready)) allReady.TrySetResult();
        };
        hold.Release();
        await allReady.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(3, hold.Total);
    }

    [Fact]
    public async Task Names_are_read_once_per_member_and_a_missing_one_again()
    {
        using var h = new Harness();
        h.Lcu.Get(LcuPaths.SummonerByPuuid("r2"), null, 404);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.Single(h.Lcu.Calls, c => c.Path == LcuPaths.SummonerByPuuid("me"));
        Assert.Equal(2, h.Lcu.Calls.Count(c => c.Path == LcuPaths.SummonerByPuuid("r2")));

        // A member without a name is the unknown player, in the app's language.
        h.PostLang = Lang.ZhHans;
        await h.ShuffleAsync(0.99); // r1 and r2 on Team 1
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(["Bo", "未知玩家"], h.Session.State.Preview.Team1);
    }

    [Fact]
    public async Task Auto_switch_notes_reach_the_state()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        // A team line typed by hand carries no valid code.
        h.Chat.Add(new { id = 99, body = "[Team 1] 1. Me 2. Ann", fromPuuid = "r1", timestamp = Iso(NowMs) });
        await h.Auto.OnChatEventAsync(ChatUri);
        Assert.True(h.Session.State.IgnoredPost);

        h.Auto.SetEnabled(true);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"]);
        Assert.Equal([Team2Path], h.Moves);
        Assert.Equal(AutoStatus.MovedRed, h.Session.State.Auto);
        Assert.False(h.Session.State.IgnoredPost);
    }

    [Fact]
    public async Task A_confirm_stops_when_the_lobby_changes()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);
        // The lobby changes while the confirm reads my puuid: its lines are signed for the old lobby.
        var puuid = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.CurrentSummoner, _ => puuid.Task);
        var confirm = h.Session.ConfirmAsync();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], party: "party2");
        puuid.SetResult(Response(new { puuid = "me" }));
        Assert.Equal(SendNote.None, await confirm);
        Assert.Empty(h.Sent);
        Assert.Equal(0, h.Session.State.LockSeconds);
        Assert.Equal(SendNote.None, h.Session.State.Note);

        // The lobby goes between the two lines: the second one is not posted.
        h.Lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "me" });
        await h.ShuffleAsync(0);
        var firstLine = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Post, LcuPaths.Messages(ConversationId), _ => firstLine.Task);
        confirm = h.Session.ConfirmAsync();
        await h.Session.OnLobbyAsync(null);
        firstLine.SetResult(new LcuResponse(204, []));
        Assert.Equal(SendNote.None, await confirm);
        Assert.Single(h.Sent);
        Assert.Equal(LobbyState.None, h.Session.State);

        // A new lobby while the last line is on its way: both lines went to the old lobby, the new one gets no lock,
        // no note and no sent split.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], party: "party3");
        await h.ShuffleAsync(0);
        var lastLine = new TaskCompletionSource<LcuResponse>();
        var lines = 0;
        h.Lcu.Route(HttpMethod.Post, LcuPaths.Messages(ConversationId),
            _ => ++lines == 1 ? Task.FromResult(new LcuResponse(204, [])) : lastLine.Task);
        confirm = h.Session.ConfirmAsync();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], party: "party4");
        lastLine.SetResult(new LcuResponse(204, []));
        Assert.Equal(SendNote.None, await confirm);
        Assert.Equal(3, h.Sent.Count);
        Assert.Equal(0, h.Session.State.LockSeconds);
        Assert.Equal(SendNote.None, h.Session.State.Note);
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(0, h.Session.State.Preview.History);
        Assert.Equal(
            ["teams shuffled (4 players, 0 past games)", "team post stopped: the lobby changed",
                "teams shuffled (4 players, 0 past games)", "team post stopped: the lobby changed",
                "teams shuffled (4 players, 0 past games)", "team post stopped: the lobby changed",
                "teams shuffled (4 players, 0 past games)"],
            h.Logs);
    }

    [Fact]
    public async Task A_post_while_a_shuffle_waits_for_the_history_refuses_it()
    {
        using var h = new Harness();
        var list = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.MatchList("me"), _ => list.Task);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);

        h.Randoms.Enqueue(0.5);
        var shuffle = h.Session.ShuffleAsync();
        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Me 2. Ann", "[Team 2] 1. Bo 2. Cy"]);
        Assert.Equal(20, h.Session.State.LockSeconds);
        h.Clock.Advance(TimeSpan.FromMilliseconds(2500));
        Assert.True(shuffle.IsCompleted);
        await shuffle;
        Assert.Null(h.Session.State.Preview);
        Assert.Single(h.Randoms); // no split was drawn
        Assert.Empty(h.Logs);
    }

    [Fact]
    public async Task A_post_read_before_my_name_arrives_still_prompts_once()
    {
        using var h = new Harness();
        var myName = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.SummonerByPuuid("me"), _ => myName.Task);
        // r1's post is in the chat when I come in. It names me by my game name, which the app does not know yet.
        h.Say("r1", "AAA", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"]);
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.Null(h.Session.State.BelongIn);
        Assert.Empty(h.Prompts);

        myName.SetResult(Response(new { puuid = "me", gameName = "Me", tagLine = "NA1" }));
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        Assert.Equal([Side.Red], h.Prompts);

        // A name that arrives later (a new member's) prompts no more for that post.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], ["p5"]);
        Assert.Single(h.Prompts);
    }

    [Fact]
    public async Task The_preview_names_me_as_the_team_lists_do_once_my_name_is_read()
    {
        using var h = new Harness();
        var myName = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.SummonerByPuuid("me"), _ => myName.Task);
        // Me#EUW watches, so the team lists name me with my tag.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"], ["twin"]);
        await h.ShuffleAsync(0); // me and b1 on Team 1
        var before = h.Session.State.Preview;
        Assert.NotNull(before);
        Assert.Equal(["Unknown player", "Ann"], before.Team1);
        Assert.Null(before.Me);

        myName.SetResult(Response(new { puuid = "me", gameName = "Me", tagLine = "NA1" }));
        var after = h.Session.State.Preview;
        Assert.NotNull(after);
        Assert.Equal(["Me#NA1", "Ann"], after.Team1);
        Assert.Equal("Me#NA1", after.Me);
    }

    [Fact]
    public async Task A_sent_split_counts_as_a_past_game_and_a_failed_send_does_not()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);
        h.Lcu.Post(LcuPaths.Messages(ConversationId), 500);
        Assert.Equal(SendNote.Failed, await h.Session.ConfirmAsync());
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(0, h.Session.State.Preview.History);

        h.Lcu.Post(LcuPaths.Messages(ConversationId));
        Assert.Equal(SendNote.Sent, await h.Session.ConfirmAsync());
        h.Clock.Advance(TimeSpan.FromSeconds(20));
        await h.ShuffleAsync(0);
        Assert.NotNull(h.Session.State.Preview);
        Assert.Equal(1, h.Session.State.Preview.History);
    }

    [Fact]
    public async Task Belong_in_ignores_my_result_while_other_players_sit()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0.99); // I belong on Team 2
        await h.Session.ConfirmAsync();
        Assert.Equal(Side.Red, h.Session.State.BelongIn);

        // p5 sits down: the result is not about the players seated now, and no post was read.
        await h.EnterAsync(["me", "b1"], ["r1", "r2", "p5"]);
        Assert.Null(h.Session.State.BelongIn);
        // p5 leaves: the result counts again, it was only set aside.
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
        // p5 is back, and my post is read from the chat: the post is the split now.
        await h.EnterAsync(["me", "b1"], ["r1", "r2", "p5"]);
        await h.EchoAsync(h.Sent);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
    }

    [Fact]
    public async Task Empty_answers_count_as_missing_and_log_no_error()
    {
        using var h = new Harness();
        h.Lcu.Get(LcuPaths.SummonerByPuuid("r2"), null); // 200 without a body
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ShuffleAsync(0);

        h.Lcu.Get(LcuPaths.Conversations, null);
        Assert.Equal(SendNote.NoChat, await h.Session.ConfirmAsync());
        h.Lcu.Get(LcuPaths.Conversations, new object[] { new { id = ConversationId, type = "customGame" } });
        h.Lcu.Get(LcuPaths.CurrentSummoner, null);
        Assert.Equal(SendNote.NoSignature, await h.Session.ConfirmAsync());
        Assert.Empty(h.Sent);
        Assert.Equal(["teams shuffled (4 players, 0 past games)", "team post failed: NoChat", "team post failed: NoSignature"], h.Logs);
    }

    [Fact]
    public async Task Belong_in_and_switch_wait_for_the_lobby_view()
    {
        using var h = new Harness();
        await h.EnterAsync(["me", "b1"], ["r1", "r2"]);
        await h.ChatPostAsync("r1", "AAA", ["[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy"]);
        Assert.Equal(Side.Red, h.Session.State.BelongIn);

        // Champion select: the lobby resource is still there, but the client refuses seat moves.
        h.Session.OnPhase("ChampSelect");
        Assert.Null(h.Session.State.BelongIn);
        Assert.False(await h.Session.SwitchAsync());
        Assert.Empty(h.Moves);
        h.Session.OnPhase("Lobby");
        Assert.Equal(Side.Red, h.Session.State.BelongIn);
    }
}
