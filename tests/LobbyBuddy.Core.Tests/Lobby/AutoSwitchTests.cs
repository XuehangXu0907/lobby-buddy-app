using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Lobby;

/// <summary>
/// The scenarios of the plugin's autoswitch.test.js and shuffle-lock.test.js for createAutoSwitch. A response the test
/// releases (the plugin's deferred()) is a TaskCompletionSource; its continuations run inline, so the test stays on one
/// thread. Unlike the plugin tests' timers, which fire only on advanceTo, the fake clock fires a due retry when it passes.
/// </summary>
public class AutoSwitchTests
{
    private static readonly long T0 = new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
    private const string Party = "party";
    private const string ChatUri = "/lol-chat/v1/conversations/c1/messages/42";
    private const string Team1 = "/lol-lobby/v2/lobby/team/TEAM1";
    private const string Team2 = "/lol-lobby/v2/lobby/team/TEAM2";
    private const string Spectator = "/lol-lobby/v2/lobby/team/SPECTATOR";

    private static string Iso(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // A chat message as the chat server delivers it: team lines carry the plugin's code
    // (made for the sender, the lobby and one send's nonce).
    private static string Signed(string text, string from = "sender", string nonce = "AAA", string party = Party)
    {
        var line = TeamLines.Parse(text);
        return line is null ? text : PostCode.SignLine(text, from, party, nonce, line.Team == Side.Blue ? 1 : 2)!;
    }

    private static object Msg(int id, string body, long ms, string from = "sender", string nonce = "AAA", string party = Party, bool raw = false) =>
        new { id, body = raw ? body : Signed(body, from, nonce, party), fromPuuid = from, timestamp = Iso(ms) };

    private static LcuResponse Answer(int status, object? json = null) => new(status, FakeLcu.Json(json));

    private static LcuResponse TextAnswer(int status, string body) => new(status, Encoding.UTF8.GetBytes(body));

    private static Roster RosterOf(string key = Party, string[]? blue = null, string[]? red = null, string[]? spec = null, int botsBlue = 0, int botsRed = 0) =>
        new(key,
            [.. (blue ?? ["me"]).Select(id => new Member(id, null, Spot.Blue, "")), .. (red ?? []).Select(id => new Member(id, null, Spot.Red, ""))],
            [.. (spec ?? []).Select(id => new Member(id, null, Spot.Spectator, ""))],
            botsBlue, botsRed, 5);

    private static JsonObject LobbyOf(int spectatorSeats = 4) =>
        new() { ["gameConfig"] = new JsonObject { ["maxLobbySpectatorCount"] = spectatorSeats } };

    private static string[] Ids(int n, string prefix) => [.. Enumerable.Range(0, n).Select(i => prefix + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>An auto switch over a fake client that knows the local player (Me#NA1) and the lobby conversation.</summary>
    private sealed class Harness
    {
        public FakeTimeProvider Clock { get; } = new(DateTimeOffset.FromUnixTimeMilliseconds(T0));
        public FakeLcu Lcu { get; } = new();
        public List<AutoStatus?> Statuses { get; } = [];
        public List<PlanState?> Plans { get; } = [];
        public List<(bool Ignored, string? Key)> Ignored { get; } = [];
        public List<string> Logs { get; } = [];
        public List<object> Messages { get; set; } = [];
        public AutoSwitch Auto { get; }

        public Harness(string conversationId = "c1", Action<string>? log = null)
        {
            Lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "me", gameName = "Me", tagLine = "NA1" });
            Lcu.Get(LcuPaths.Conversations, new object[] { new { id = conversationId, type = "customGame" }, new { id = "x", type = "club" } });
            Lcu.Route(HttpMethod.Get, LcuPaths.Messages(conversationId), _ => Task.FromResult(Answer(200, Messages)));
            PostAnswers(() => Task.FromResult(Answer(204)));
            Auto = new AutoSwitch(Lcu, Clock, log ?? Logs.Add);
            Auto.StatusChanged += Statuses.Add;
            Auto.PlanChanged += Plans.Add;
            Auto.IgnoredChanged += (ignored, key) => Ignored.Add((ignored, key));
        }

        public List<string> Posts => [.. Lcu.Calls.Where(c => c.Method == HttpMethod.Post).Select(c => c.Path)];

        /// <summary>Every seat move answers this way.</summary>
        public void PostAnswers(Func<Task<LcuResponse>> answer)
        {
            foreach (var path in new[] { Team1, Team2, Spectator }) Lcu.Route(HttpMethod.Post, path, _ => answer());
        }

        public void At(long ms) => Clock.SetUtcNow(DateTimeOffset.FromUnixTimeMilliseconds(ms));

        public Task Chat(string uri = ChatUri) => Auto.OnChatEventAsync(uri);
    }

    [Fact]
    public async Task A_red_line_for_me_posts_one_TEAM2_move_and_reports_it_after_the_lobby_confirms()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me", "b1"], red: Ids(3, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me、x", T0 + 4000)];
        await h.Chat();
        Assert.Equal([Team2], h.Posts);
        h.At(T0 + 8000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["b1"], red: ["me", .. Ids(3, "r")]), LobbyOf());
        Assert.Equal(AutoStatus.MovedRed, h.Auto.Status);
        Assert.Equal(AutoStatus.MovedRed, h.Statuses[^1]);
        Assert.Single(h.Posts);
        Assert.Equal(["auto switch: moved to TEAM2"], h.Logs);
    }

    [Fact]
    public async Task A_full_side_answers_TEAM_SIZE_LIMIT_and_sets_waiting()
    {
        var h = new Harness();
        h.PostAnswers(() => Task.FromResult(TextAnswer(400, "{\"message\":\"TEAM_SIZE_LIMIT\"}")));
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(4, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Single(h.Posts);
        Assert.Equal(AutoStatus.Waiting, h.Auto.Status);
        Assert.Equal(["auto switch: move failed (400)"], h.Logs);
    }

    [Fact]
    public async Task Other_post_errors_set_failed()
    {
        var h = new Harness();
        h.PostAnswers(() => Task.FromResult(TextAnswer(500, "boom")));
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Equal(AutoStatus.Failed, h.Auto.Status);
        Assert.Equal(["auto switch: move failed (500)"], h.Logs);

        // A 400 without TEAM_SIZE_LIMIT and a move that throws fail too; the entry point does not throw.
        var plain400 = new Harness();
        plain400.PostAnswers(() => Task.FromResult(TextAnswer(400, "{\"message\":\"NOT_ALLOWED\"}")));
        var thrown = new Harness();
        thrown.PostAnswers(() => throw new HttpRequestException("refused"));
        foreach (var other in new[] { plain400, thrown })
        {
            other.Auto.SetEnabled(true);
            await other.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
            other.At(T0 + 5000);
            other.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
            await other.Chat();
            Assert.Single(other.Posts);
            Assert.Equal(AutoStatus.Failed, other.Auto.Status);
        }
        Assert.Equal(["auto switch: move failed (HttpRequestException)"], thrown.Logs);
    }

    [Fact]
    public async Task A_full_target_sends_the_player_to_spectators_then_to_the_team_when_a_seat_frees()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(5, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Equal([Spectator], h.Posts);
        Assert.Equal(["auto switch: moved to SPECTATOR"], h.Logs);
        h.At(T0 + 7000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: [], red: Ids(5, "r"), spec: ["me"]), LobbyOf());
        Assert.Equal(AutoStatus.Waiting, h.Auto.Status);
        Assert.Single(h.Posts);
        h.At(T0 + 9000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: [], red: Ids(4, "r"), spec: ["me"]), LobbyOf());
        Assert.Equal(Team2, h.Posts[^1]);
    }

    [Fact]
    public async Task Bots_count_toward_a_side()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(3, "r"), botsRed: 2), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Equal([Spectator], h.Posts);
    }

    [Fact]
    public async Task Two_lobby_updates_within_1_5_s_make_one_POST()
    {
        var h = new Harness();
        h.PostAnswers(() => Task.FromResult(TextAnswer(500, "")));
        h.Auto.SetEnabled(true);
        var r = RosterOf(blue: ["me"], red: Ids(2, "r"));
        await h.Auto.OnLobbyAsync(r, LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        h.At(T0 + 5500);
        await h.Auto.OnLobbyAsync(r, LobbyOf());
        Assert.Single(h.Posts);
        // The gap holds the move back for one retry at T0 + 6500. Passing it fires that retry, so here the
        // second POST is the retry's, and the update that follows at once is held back in turn.
        var retry = h.Auto.RetryTask;
        Assert.NotNull(retry);
        h.At(T0 + 6600);
        await retry;
        Assert.Equal(2, h.Posts.Count);
        await h.Auto.OnLobbyAsync(r, LobbyOf());
        Assert.Equal(2, h.Posts.Count);
    }

    [Fact]
    public async Task Switch_off_sends_nothing_and_clears_the_status()
    {
        var h = new Harness();
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Empty(h.Posts);
        h.Auto.SetEnabled(true);
        h.At(T0 + 6000);
        h.Messages = [Msg(2, "【红队】Me", T0 + 6000 + 1)];
        h.At(T0 + 7000);
        await h.Chat();
        Assert.Single(h.Posts);
        h.Auto.SetEnabled(false);
        Assert.Null(h.Auto.Status);
        Assert.Null(h.Statuses[^1]);
        h.At(T0 + 20000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        Assert.Single(h.Posts);
    }

    [Fact]
    public async Task Messages_from_before_the_switch_was_turned_on_or_the_lobby_was_entered_are_ignored()
    {
        var h = new Harness { Messages = [Msg(1, "【红队】Me", T0 - 10000)] };
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        h.At(T0 + 1000);
        await h.Chat();
        Assert.Empty(h.Posts);

        // Each of the two times counts on its own: since is the later one.
        var enteredLater = new Harness { Messages = [Msg(1, "【红队】Me", T0 + 1000)] };
        enteredLater.Auto.SetEnabled(true);
        enteredLater.At(T0 + 2000);
        await enteredLater.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        await enteredLater.Chat();
        Assert.Empty(enteredLater.Posts);

        var enabledLater = new Harness { Messages = [Msg(1, "【红队】Me", T0 + 1000)] };
        await enabledLater.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        enabledLater.At(T0 + 2000);
        enabledLater.Auto.SetEnabled(true);
        await enabledLater.Chat();
        Assert.Empty(enabledLater.Posts);
    }

    [Fact]
    public async Task Other_uris_are_ignored_and_a_lobby_change_clears_the_target()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(2, "r")), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat("/lol-chat/v1/conversations/other/messages/1");
        await h.Chat("/lol-chat/v1/conversations/c1");
        Assert.Empty(h.Posts);
        await h.Chat();
        Assert.Single(h.Posts);
        h.At(T0 + 10000);
        await h.Auto.OnLobbyAsync(RosterOf(key: "party2", blue: ["me"], red: Ids(2, "r")), LobbyOf());
        Assert.Null(h.Auto.Status);
        Assert.Single(h.Posts);
    }

    [Fact]
    public async Task A_lobby_update_during_the_POST_still_confirms_the_move()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource<LcuResponse>();
        h.PostAnswers(() => gate.Task);
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        var chat = h.Chat();
        Assert.False(chat.IsCompleted);
        h.At(T0 + 5100);
        await h.Auto.OnLobbyAsync(RosterOf(blue: [], red: ["r1", "me"]), LobbyOf());
        gate.SetResult(Answer(204));
        await chat;
        Assert.Equal(AutoStatus.MovedRed, h.Auto.Status);
        // The update was not lost: it confirmed the arrival, so the target is released and a later
        // move of the player's own is left alone.
        h.At(T0 + 9000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        Assert.Equal([Team2], h.Posts);
    }

    [Fact]
    public async Task Out_of_order_chat_reads_do_not_flip_the_target_back()
    {
        var h = new Harness();
        object[] old = [Msg(1, "【蓝队】Me", T0 + 1000), Msg(2, "【红队】x", T0 + 1001)];
        var second = Msg(3, "【蓝队】y", T0 + 9000);
        var third = Msg(4, "【红队】Me", T0 + 9001);
        TaskCompletionSource[] gates = [new(), new()];
        var reads = 0;
        h.Lcu.Route(HttpMethod.Get, LcuPaths.Messages("c1"), async _ =>
        {
            var i = reads++;
            if (i > 0) await gates[i - 1].Task;
            return Answer(200, i switch { 0 => old, 1 => [.. old, second], _ => [.. old, second, third] });
        });
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: [], red: ["me"]), LobbyOf());
        h.At(T0 + 2000);
        await h.Chat();
        h.At(T0 + 2500);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        h.At(T0 + 10000);
        var a = h.Chat();
        var b = h.Chat();
        gates[1].SetResult();
        await b;
        gates[0].SetResult();
        await a;
        // The older read changes nothing: the plan stays the newer read's.
        Assert.Equal(["y"], h.Plans[^1]!.Plan.Team1);
        Assert.Equal(["Me"], h.Plans[^1]!.Plan.Team2);
        // The plugin test confirms the arrival at T0 + 12000 with frozen timers. Here the clock would fire
        // the retry the gap holds back (due at T0 + 11500), so the lobby confirms inside the gap.
        h.At(T0 + 11000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: [], red: ["me"]), LobbyOf());
        Assert.Null(h.Auto.RetryTask);
        Assert.Equal([Team1, Team2], h.Posts);
    }

    [Fact]
    public async Task A_read_finishing_after_the_switch_was_turned_off_and_on_is_discarded()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        var gated = true;
        h.Lcu.Route(HttpMethod.Get, LcuPaths.Messages("c1"), async _ =>
        {
            if (gated) await gate.Task;
            return Answer(200, new[] { Msg(1, "【红队】Me", T0 + 4000) });
        });
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        h.At(T0 + 5000);
        var p = h.Chat();
        h.Auto.SetEnabled(false);
        gated = false;
        gate.SetResult();
        await p;
        h.At(T0 + 60000);
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        Assert.Empty(h.Posts);
    }

    [Fact]
    public async Task A_conversation_lookup_that_crosses_a_lobby_change_is_not_cached()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource();
        var first = true;
        h.Lcu.Route(HttpMethod.Get, LcuPaths.Conversations, async _ =>
        {
            if (!first) return Answer(200, new[] { new { id = "c1", type = "customGame" } });
            first = false;
            await gate.Task;
            return Answer(200, new[] { new { id = "old", type = "customGame" } });
        });
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(key: "A", blue: ["me"], red: []), LobbyOf());
        var p = h.Chat("/lol-chat/v1/conversations/old/messages/1");
        await h.Auto.OnLobbyAsync(RosterOf(key: "B", blue: ["me"], red: []), LobbyOf());
        gate.SetResult();
        await p;
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000, party: "B")];
        await h.Chat();
        Assert.Equal([Team2], h.Posts);
    }

    [Fact]
    public async Task A_POST_finishing_after_a_lobby_change_leaves_no_note()
    {
        var h = new Harness();
        var gate = new TaskCompletionSource<LcuResponse>();
        h.PostAnswers(() => gate.Task);
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(key: "A", blue: ["me"]), LobbyOf());
        h.At(T0 + 5000);
        // Signed for lobby A, so the move is really sent (the plugin test's line is signed for another
        // lobby, so it never reaches the POST).
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000, party: "A")];
        var p = h.Chat();
        Assert.Equal([Team2], h.Posts);
        Assert.False(p.IsCompleted);
        await h.Auto.OnLobbyAsync(RosterOf(key: "B", blue: ["me"]), LobbyOf());
        gate.SetResult(TextAnswer(500, ""));
        await p;
        Assert.Null(h.Auto.Status);
        Assert.DoesNotContain(AutoStatus.Failed, h.Statuses);
    }

    // 5v5: me on red, sent to blue; blue frees a seat 300 ms after my spectator move.
    private static async Task FullSwap(Harness h)
    {
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["y", .. Ids(4, "b")], red: ["me", .. Ids(4, "r")]), LobbyOf());
        h.At(T0 + 10000);
        h.Messages = [Msg(1, "【蓝队】Me、b0、b1、b2、b3", T0 + 9000)];
        await h.Chat();
        Assert.Equal([Spectator], h.Posts);
        h.At(T0 + 10150);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["y", .. Ids(4, "b")], red: Ids(4, "r"), spec: ["me"]), LobbyOf());
        Assert.Equal(AutoStatus.Waiting, h.Auto.Status);
        h.At(T0 + 10300);
        await h.Auto.OnLobbyAsync(RosterOf(blue: Ids(4, "b"), red: ["y", .. Ids(4, "r")], spec: ["me"]), LobbyOf());
        Assert.Equal([Spectator], h.Posts);
    }

    [Fact]
    public async Task A_seat_that_frees_inside_the_gap_is_taken_once_the_gap_has_passed()
    {
        var h = new Harness();
        await FullSwap(h);
        var retry = h.Auto.RetryTask;
        Assert.NotNull(retry);
        h.At(T0 + 11499);
        Assert.False(retry.IsCompleted);
        Assert.Equal([Spectator], h.Posts);
        h.At(T0 + 11500);
        await retry;
        Assert.Equal([Spectator, Team1], h.Posts);
        Assert.Equal(AutoStatus.MovedBlue, h.Auto.Status);
        Assert.Null(h.Auto.RetryTask);
    }

    [Fact]
    public async Task A_pending_retry_is_dropped_when_the_switch_is_turned_off_or_the_lobby_changes()
    {
        var off = new Harness();
        await FullSwap(off);
        var offRetry = off.Auto.RetryTask;
        Assert.NotNull(offRetry);
        off.Auto.SetEnabled(false);
        Assert.Null(off.Auto.RetryTask);
        await offRetry;
        off.At(T0 + 20000);
        Assert.Equal([Spectator], off.Posts);

        var moved = new Harness();
        await FullSwap(moved);
        var movedRetry = moved.Auto.RetryTask;
        Assert.NotNull(movedRetry);
        moved.At(T0 + 10400);
        await moved.Auto.OnLobbyAsync(RosterOf(key: "other", blue: Ids(4, "b"), red: Ids(4, "r"), spec: ["me"]), LobbyOf());
        Assert.Null(moved.Auto.RetryTask);
        await movedRetry;
        moved.At(T0 + 20000);
        Assert.Equal([Spectator], moved.Posts);
    }

    [Fact]
    public async Task Dispose_drops_a_pending_retry()
    {
        var h = new Harness();
        await FullSwap(h);
        var retry = h.Auto.RetryTask;
        Assert.NotNull(retry);
        var statuses = h.Statuses.Count;
        h.Auto.Dispose();
        Assert.Null(h.Auto.RetryTask);
        await retry;
        h.At(T0 + 20000);
        Assert.Equal([Spectator], h.Posts);
        Assert.Equal(statuses, h.Statuses.Count);
    }

    [Fact]
    public async Task Dispose_discards_a_chat_read_in_flight()
    {
        var h = new Harness();
        var starts = new List<long>();
        h.Auto.TeamPostSeen += starts.Add;
        var gate = new TaskCompletionSource<LcuResponse>();
        h.Lcu.Route(HttpMethod.Get, LcuPaths.Messages("c1"), _ => gate.Task);
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        h.At(T0 + 5000);
        var chat = h.Chat();
        Assert.False(chat.IsCompleted);
        h.Auto.Dispose();
        // A verified post for me (a plan, a lock start, a move) and a newer unsigned line (the notice).
        gate.SetResult(Answer(200, new[] { Msg(1, "【红队】Me", T0 + 4000), Msg(2, "【一队】Me", T0 + 4500, raw: true) }));
        await chat;
        Assert.Empty(h.Plans);
        Assert.Empty(starts);
        Assert.Empty(h.Ignored);
        Assert.Empty(h.Statuses);
        Assert.Empty(h.Posts);
    }

    [Fact]
    public async Task Entry_points_after_Dispose_do_nothing_and_do_not_throw()
    {
        var h = new Harness { Messages = [Msg(1, "【红队】Me", T0 + 4000)] };
        var starts = new List<long>();
        h.Auto.TeamPostSeen += starts.Add;
        h.Auto.SetEnabled(true);
        var roster = RosterOf(blue: ["me"], red: []);
        await h.Auto.OnLobbyAsync(roster, LobbyOf());
        Assert.Empty(h.Lcu.Calls);
        h.Auto.Dispose();
        h.At(T0 + 5000);
        await h.Auto.ReadPlanAsync();
        await h.Chat();
        await h.Auto.OnLobbyAsync(RosterOf(key: "other", blue: ["me"], red: []), LobbyOf());
        await h.Auto.OnLobbyAsync(roster, LobbyOf());
        h.Auto.SetEnabled(false);
        h.Auto.SetEnabled(true);
        h.Auto.Dispose();
        Assert.Empty(h.Lcu.Calls);
        Assert.Empty(h.Plans);
        Assert.Empty(starts);
        Assert.Empty(h.Ignored);
        Assert.Empty(h.Statuses);
        Assert.Null(h.Auto.Status);
        Assert.Null(h.Auto.RetryTask);
    }

    [Fact]
    public async Task A_log_that_throws_changes_nothing()
    {
        static void Throw(string line) => throw new InvalidOperationException("The log is broken.");

        // A move that succeeds stays a success; a listener that throws is still contained.
        var ok = new Harness(log: Throw);
        ok.Auto.StatusChanged += _ => throw new InvalidOperationException("The listener is broken.");
        ok.Auto.SetEnabled(true);
        await ok.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        ok.At(T0 + 5000);
        ok.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await ok.Chat();
        Assert.Equal([Team2], ok.Posts);
        Assert.Equal(AutoStatus.MovedRed, ok.Auto.Status);

        // A move that throws is a failure, logged through the same broken log, and the entry point does not throw.
        var thrown = new Harness(log: Throw);
        thrown.PostAnswers(() => throw new HttpRequestException("refused"));
        thrown.Auto.SetEnabled(true);
        await thrown.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        thrown.At(T0 + 5000);
        thrown.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await thrown.Chat();
        Assert.Equal([Team2], thrown.Posts);
        Assert.Equal(AutoStatus.Failed, thrown.Auto.Status);
    }

    [Fact]
    public async Task A_failed_note_clears_after_a_later_success_and_after_a_manual_move()
    {
        var ok = false;
        var h = new Harness();
        h.PostAnswers(() => Task.FromResult(ok ? Answer(204) : TextAnswer(500, "")));
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Equal(AutoStatus.Failed, h.Auto.Status);
        h.At(T0 + 7000);
        ok = true;
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        Assert.Equal(AutoStatus.MovedRed, h.Auto.Status);

        var m = new Harness();
        m.PostAnswers(() => Task.FromResult(TextAnswer(500, "")));
        m.Auto.SetEnabled(true);
        await m.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        m.At(T0 + 5000);
        m.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await m.Chat();
        Assert.Equal(AutoStatus.Failed, m.Auto.Status);
        m.At(T0 + 7000);
        await m.Auto.OnLobbyAsync(RosterOf(blue: [], red: ["r1", "me"]), LobbyOf());
        Assert.Null(m.Auto.Status);
    }

    [Fact]
    public async Task After_arriving_the_players_own_move_back_is_left_alone_until_a_new_line()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me", "b1"], red: ["r1"]), LobbyOf());
        h.At(T0 + 10000);
        h.Messages = [Msg(1, "【红队】Me、r1", T0 + 9000)];
        await h.Chat();
        h.At(T0 + 11000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["b1"], red: ["me", "r1"]), LobbyOf());
        Assert.Equal(AutoStatus.MovedRed, h.Auto.Status);
        // Minutes later (or after a game in the same lobby) the player clicks back to blue.
        h.At(T0 + 300000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me", "b1"], red: ["r1"]), LobbyOf());
        Assert.Equal([Team2], h.Posts);
        Assert.Equal(AutoStatus.MovedRed, h.Auto.Status);
        // Other chat re-reads the same old line: still left alone.
        h.Messages = [.. h.Messages, Msg(2, "gg", T0 + 300500)];
        h.At(T0 + 301000);
        await h.Chat();
        Assert.Null(h.Auto.RetryTask);
        h.At(T0 + 310000);
        Assert.Equal([Team2], h.Posts);
        // A newly posted line arms it again, even for the same side.
        h.Messages = [.. h.Messages, Msg(3, "【红队】Me、r1", T0 + 302000)];
        h.At(T0 + 312000);
        await h.Chat();
        Assert.Equal([Team2, Team2], h.Posts);
    }

    [Fact]
    public async Task A_percent_encoded_chat_uri_still_matches_the_lobby_conversation()
    {
        var h = new Harness("c1@sec.pvp.net");
        h.Auto.SetEnabled(true);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: ["r1"]), LobbyOf());
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat("/lol-chat/v1/conversations/c2%40sec.pvp.net/messages/1");
        await h.Chat("/lol-chat/v1/conversations/%E0%A4%A/messages/1");
        Assert.Empty(h.Posts);
        await h.Chat("/lol-chat/v1/conversations/c1%40sec.pvp.net/messages/42");
        Assert.Equal([Team2], h.Posts);
    }

    [Fact]
    public async Task A_lobby_that_allows_no_spectators_waits_for_a_seat()
    {
        var h = new Harness();
        h.Auto.SetEnabled(true);
        var closed = new JsonObject { ["gameConfig"] = new JsonObject { ["maxLobbySpectatorCount"] = 4, ["spectatorPolicy"] = "NotAllowed" } };
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(5, "r")), closed);
        h.At(T0 + 5000);
        h.Messages = [Msg(1, "【红队】Me", T0 + 4000)];
        await h.Chat();
        Assert.Empty(h.Posts);
        Assert.Equal(AutoStatus.Waiting, h.Auto.Status);
        h.At(T0 + 9000);
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: Ids(4, "r")), closed);
        Assert.Equal([Team2], h.Posts);
    }

    [Fact]
    public async Task The_plan_is_read_with_auto_switch_off_kept_per_lobby_and_cleared_on_a_lobby_change()
    {
        var h = new Harness { Messages = [Msg(1, "【队伍1】Me、B", T0 + 1), Msg(2, "【队伍2】C", T0 + 2)] };
        var roster = RosterOf(blue: ["me"], red: []);
        await h.Auto.OnLobbyAsync(roster, LobbyOf());
        Assert.Empty(h.Plans);
        await h.Chat();
        var plan = Assert.Single(h.Plans);
        Assert.NotNull(plan);
        Assert.Equal(roster.LobbyKey, plan.LobbyKey);
        Assert.Equal(["Me", "B"], plan.Plan.Team1);
        Assert.Equal(["C"], plan.Plan.Team2);
        Assert.Equal("sender", plan.Sender);
        // The same read again reports nothing new.
        await h.Chat();
        Assert.Single(h.Plans);
        await h.Auto.OnLobbyAsync(null, null);
        Assert.Null(h.Plans[^1]);
        // A lobby joined later is read on request.
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        await h.Auto.ReadPlanAsync();
        Assert.Equal("C", h.Plans[^1]!.Plan.Team2[0]);
        Assert.Null(h.Auto.Status);
        Assert.Empty(h.Posts);
    }

    [Fact]
    public async Task The_ignored_line_flag_appears_and_goes_with_a_verified_post()
    {
        var h = new Harness { Messages = [Msg(1, "【一队】Me、B", T0 + 1, raw: true)] };
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        await h.Auto.ReadPlanAsync();
        Assert.Equal([(true, "id:1")], h.Ignored);
        h.Messages = [.. h.Messages, Msg(2, "【一队】Me、B", T0 + 2)];
        await h.Chat();
        Assert.Equal([(true, "id:1"), (false, (string?)null)], h.Ignored);
    }

    [Fact]
    public async Task A_newer_post_from_another_player_replaces_the_plan_and_names_its_sender()
    {
        var h = new Harness
        {
            Messages = [Msg(1, "[Team 1] 1. Me 2. B", T0 + 1, from: "me"), Msg(2, "[Team 2] 1. C", T0 + 2, from: "me")],
        };
        await h.Auto.OnLobbyAsync(RosterOf(blue: ["me"], red: []), LobbyOf());
        await h.Chat();
        Assert.Equal("me", h.Plans[^1]!.Sender);
        h.Messages = [.. h.Messages, Msg(3, "[Team 1] 1. C", T0 + 10, from: "other", nonce: "BBB"), Msg(4, "[Team 2] 1. Me 2. B", T0 + 11, from: "other", nonce: "BBB")];
        await h.Chat();
        AssertPlan(h.Plans[^1], ["C"], ["Me", "B"], "other");

        // Preflight F9: the plan is compared with its sender, so a third player posting the same
        // teams again is a change, as the plugin's JSON comparison makes it.
        var count = h.Plans.Count;
        h.Messages = [.. h.Messages, Msg(5, "[Team 1] 1. C", T0 + 20, from: "third", nonce: "CCC"), Msg(6, "[Team 2] 1. Me 2. B", T0 + 21, from: "third", nonce: "CCC")];
        await h.Chat();
        Assert.Equal(count + 1, h.Plans.Count);
        AssertPlan(h.Plans[^1], ["C"], ["Me", "B"], "third");
        await h.Chat();
        Assert.Equal(count + 1, h.Plans.Count);
    }

    private static void AssertPlan(PlanState? plan, string[] team1, string[] team2, string sender)
    {
        Assert.NotNull(plan);
        Assert.Equal(Party, plan.LobbyKey);
        Assert.Equal(team1, plan.Plan.Team1);
        Assert.Equal(team2, plan.Plan.Team2);
        Assert.Equal(sender, plan.Sender);
    }

    private const string BlueLine = "【一队 均分53】a、b";
    private const string RedLine = "[Team 2 avg 50] c, d";
    private const string LockChatUri = "/lol-chat/v1/conversations/c1/messages/9";

    // The shuffle lock fed by the auto switch's team posts, as the plugin's chatHarness wires it.
    private static (Harness H, ShuffleLock Lock, Roster Roster) LockHarness(params object[] messages)
    {
        var h = new Harness { Messages = [.. messages] };
        var shuffleLock = new ShuffleLock(h.Clock);
        h.Auto.TeamPostSeen += shuffleLock.PostedAt;
        return (h, shuffleLock, RosterOf(blue: ["me"], red: []));
    }

    [Fact]
    public async Task History_posts_lock_from_their_own_time_live_posts_from_first_sight()
    {
        // History on the first read: a 5 s old post locks for 15 s, a 30 s old one does not.
        var (a, aLock, aRoster) = LockHarness(Msg(1, BlueLine, T0 - 5000));
        await a.Auto.OnLobbyAsync(aRoster, new JsonObject());
        await a.Auto.ReadPlanAsync();
        Assert.Equal(15, aLock.Remaining());
        var (b, bLock, bRoster) = LockHarness(Msg(1, BlueLine, T0 - 30000));
        await b.Auto.OnLobbyAsync(bRoster, new JsonObject());
        await b.Auto.ReadPlanAsync();
        Assert.Equal(0, bLock.Remaining());

        // A post by someone else arriving live locks from the time we saw it, though its timestamp
        // is a little older (clock skew).
        var (live, liveLock, liveRoster) = LockHarness();
        await live.Auto.OnLobbyAsync(liveRoster, new JsonObject());
        await live.Auto.ReadPlanAsync();
        Assert.Equal(0, liveLock.Remaining());
        live.At(T0 + 4000);
        live.Messages = [Msg(2, RedLine, T0 + 1000)];
        await live.Chat(LockChatUri);
        Assert.Equal(20, liveLock.Remaining());

        // An unsigned or copied team line never locks; a signed one does.
        var (h, hLock, hRoster) = LockHarness();
        await h.Auto.OnLobbyAsync(hRoster, new JsonObject());
        await h.Auto.ReadPlanAsync();
        h.Messages =
        [
            Msg(2, BlueLine, T0, raw: true),
            Msg(3, BlueLine, T0, party: "old-party"),
            new { id = 4, body = Signed(BlueLine), fromPuuid = "someone-else", timestamp = Iso(T0) },
        ];
        await h.Chat(LockChatUri);
        Assert.Equal(0, hLock.Remaining());
        h.Messages = [.. h.Messages, Msg(5, BlueLine, T0)];
        await h.Chat(LockChatUri);
        Assert.Equal(20, hLock.Remaining());

        // Leaving the lobby resets what counts as seen, so a new lobby's first read is history again.
        var (n, nLock, nRoster) = LockHarness(Msg(1, BlueLine, T0 - 5000));
        await n.Auto.OnLobbyAsync(nRoster, new JsonObject());
        await n.Auto.ReadPlanAsync();
        nLock.Clear();
        await n.Auto.OnLobbyAsync(null, null);
        n.Messages = [Msg(1, BlueLine, T0 - 5000, party: "other")];
        await n.Auto.OnLobbyAsync(RosterOf(key: "other", blue: ["me"], red: []), new JsonObject());
        await n.Auto.ReadPlanAsync();
        Assert.Equal(15, nLock.Remaining());
    }
}
