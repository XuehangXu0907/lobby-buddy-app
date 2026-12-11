using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class TeamPostsTests
{
    private const string Party = "party-1";

    private static JsonArray Scenarios() => Section("teamPosts")["scenarios"]!.AsArray();

    private static List<ChatMessage> MessagesOf(JsonNode? scenario) =>
        [.. scenario!["messages"]!.AsArray().Select(ChatMessage.FromJson)];

    private static Side SideOf(string? team) => team == "blue" ? Side.Blue : Side.Red;

    private static string Describe(Side team, IEnumerable<string> names, string sender, string nonce) =>
        $"{team} {JsonSerializer.Serialize(names)} {sender} {nonce}";

    private static string Iso(int seconds) =>
        new DateTimeOffset(2026, 12, 10, 8, 0, 0, TimeSpan.Zero).AddSeconds(seconds).ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    // A send as the app makes it: team lines signed with one nonce, as a chat message each.
    private static List<ChatMessage> Send(string from, int[] seconds, double random, params string[] lines)
    {
        var signed = TeamLines.Sign(lines, from, Party, () => random)!;
        return [.. signed.Select((body, i) => new ChatMessage($"{from}-{random}-{i}", body, from, Iso(seconds[i])))];
    }

    [Fact]
    public void TeamPostOf_matches_the_plugin()
    {
        var count = 0;
        foreach (var scenario in Scenarios())
        {
            var partyId = Text(scenario!["partyId"]);
            var messages = MessagesOf(scenario);
            for (var i = 0; i < messages.Count; i++)
            {
                var expected = scenario["posts"]![i] is { } p
                    ? Describe(SideOf(Text(p["team"])), Texts(p["names"]), Text(p["sender"])!, Text(p["nonce"])!)
                    : null;
                var post = TeamPosts.TeamPostOf(messages[i], partyId);
                Assert.Equal(expected, post is null ? null : Describe(post.Line.Team, post.Line.Names, post.Sender, post.Nonce));
                count++;
            }
        }
        Assert.True(count > 60);
        Assert.Null(TeamPosts.TeamPostOf(null, Party));
    }

    [Fact]
    public void NewestPlan_matches_the_plugin()
    {
        var withPlan = 0;
        foreach (var scenario in Scenarios())
        {
            var plan = TeamPosts.NewestPlan(MessagesOf(scenario), Text(scenario!["partyId"]))?.Plan;
            if (scenario["plan"] is not { } expected)
            {
                Assert.Null(plan);
                continue;
            }
            withPlan++;
            Assert.NotNull(plan);
            Assert.Equal(Texts(expected["team1"]), plan.Team1);
            Assert.Equal(Texts(expected["team2"]), plan.Team2);
        }
        Assert.True(withPlan > 20);
        Assert.Null(TeamPosts.NewestPlan(null, Party));
    }

    [Fact]
    public void NewestPlan_names_the_sender_of_the_newest_post()
    {
        // A pair, then a newer send from another player.
        var first = Send("p1", [0, 1], 0.1, "[Team 1] 1. Ann", "[Team 2] 1. Cy");
        var second = Send("p2", [10, 11], 0.4, "[Team 1] 1. Eve", "[Team 2] 1. Gus");
        Assert.Equal("p2", TeamPosts.NewestPlan([.. first, .. second], Party)!.Sender);
        Assert.Equal("p1", TeamPosts.NewestPlan([.. first], Party)!.Sender);

        // Equal timestamps: the later message in the input wins, whoever sent it.
        var a = Send("p1", [5], 0.1, "[Team 1] 1. Ann");
        var b = Send("p2", [5], 0.4, "[Team 1] 1. Eve");
        var ab = TeamPosts.NewestPlan([.. a, .. b], Party)!;
        Assert.Equal("p2", ab.Sender);
        Assert.Equal(["Eve"], ab.Plan.Team1);
        var ba = TeamPosts.NewestPlan([.. b, .. a], Party)!;
        Assert.Equal("p1", ba.Sender);
        Assert.Equal(["Ann"], ba.Plan.Team1);

        // Out of order in the input: the newest by time, not by position.
        Assert.Equal("p2", TeamPosts.NewestPlan([.. second, .. first], Party)!.Sender);

        // A line of another send by the same sender is not paired: only the newest send counts.
        var oldRed = Send("p1", [0], 0.7, "[Team 2] 1. Cy");
        var newBlue = Send("p1", [3], 0.8, "[Team 1] 1. Ann");
        var lone = TeamPosts.NewestPlan([.. oldRed, .. newBlue], Party)!;
        Assert.Equal("p1", lone.Sender);
        Assert.Equal(["Ann"], lone.Plan.Team1);
        Assert.Empty(lone.Plan.Team2);

        // A post without a parsable time is skipped, as the plugin does.
        var untimed = new ChatMessage("x", first[1].Body, "p1", "x");
        Assert.Equal("p2", TeamPosts.NewestPlan([.. second, untimed], Party)!.Sender);
        Assert.Null(TeamPosts.NewestPlan([untimed], Party));
    }

    [Fact]
    public void NewestIgnoredLine_matches_the_plugin()
    {
        var ignored = 0;
        foreach (var scenario in Scenarios())
        {
            var messages = MessagesOf(scenario);
            var found = TeamPosts.NewestIgnoredLine(messages, Text(scenario!["partyId"]));
            if (scenario["ignoredIndex"] is not { } index)
            {
                Assert.Null(found);
                continue;
            }
            ignored++;
            Assert.Same(messages[index.GetValue<int>()], found);
        }
        Assert.True(ignored >= 5);
        Assert.Null(TeamPosts.NewestIgnoredLine(null, Party));
    }

    [Fact]
    public void LatestAssignment_matches_the_plugin()
    {
        var found = 0;
        var none = 0;
        foreach (var scenario in Scenarios())
        {
            var messages = MessagesOf(scenario);
            foreach (var v in scenario!["assignments"]!.AsArray())
            {
                var assignment = TeamPosts.LatestAssignment(messages, Texts(v!["labels"]), v["since"]!.GetValue<long>(), Text(scenario["partyId"]));
                if (v["result"] is not { } expected)
                {
                    Assert.Null(assignment);
                    none++;
                    continue;
                }
                found++;
                Assert.Equal(new Assignment(SideOf(Text(expected["team"])), expected["at"]!.GetValue<long>()), assignment);
            }
        }
        Assert.True(found > 30);
        Assert.True(none > 30);
        Assert.Null(TeamPosts.LatestAssignment(null, ["Ann"], 0, Party));
    }

    [Fact]
    public void NextMove_matches_the_plugin()
    {
        var vectors = Section("teamPosts")["nextMove"]!.AsArray();
        Assert.True(vectors.Count > 80);
        var seen = new HashSet<Move>();
        foreach (var v in vectors)
        {
            var spot = Text(v!["spot"]) switch { "blue" => Spot.Blue, "red" => Spot.Red, _ => Spot.Spectator };
            var counts = v["counts"]!;
            var expected = Text(v["move"]) switch
            {
                null => Move.Arrived,
                "TEAM1" => Move.Team1,
                "TEAM2" => Move.Team2,
                "SPECTATOR" => Move.Spectator,
                _ => Move.Wait,
            };
            var move = TeamPosts.NextMove(spot, SideOf(Text(v["target"])), counts["blue"]!.GetValue<int>(), counts["red"]!.GetValue<int>(),
                counts["spectators"]!.GetValue<int>(), v["teamSize"]!.GetValue<int>(), v["spectatorSeats"]!.GetValue<int>());
            Assert.Equal(expected, move);
            seen.Add(move);
        }
        Assert.Equal(5, seen.Count);
    }

    [Fact]
    public void MovePath_names_the_seat()
    {
        Assert.Equal("/lol-lobby/v2/lobby/team/TEAM1", TeamPosts.MovePath(Move.Team1));
        Assert.Equal("/lol-lobby/v2/lobby/team/TEAM2", TeamPosts.MovePath(Move.Team2));
        Assert.Equal("/lol-lobby/v2/lobby/team/SPECTATOR", TeamPosts.MovePath(Move.Spectator));
        Assert.Throws<ArgumentOutOfRangeException>(() => TeamPosts.MovePath(Move.Wait));
    }

    [Fact]
    public void ShouldAttempt_keeps_1_5_s_between_attempts()
    {
        Assert.Equal(1500, TeamPosts.AttemptGapMs);
        var vectors = Section("teamPosts")["shouldAttempt"]!.AsArray();
        foreach (var v in vectors)
            Assert.Equal(v!["result"]!.GetValue<bool>(), TeamPosts.ShouldAttempt(v["last"]?.GetValue<long>(), v["now"]!.GetValue<long>()));
        Assert.True(TeamPosts.ShouldAttempt(null, 0));
        Assert.False(TeamPosts.ShouldAttempt(1000, 2499));
        Assert.True(TeamPosts.ShouldAttempt(1000, 2500));
    }

    [Fact]
    public void Conversation_uri_matches_raw_and_percent_encoded_ids()
    {
        const string Id = "abc@lobby.pvp.net";
        Assert.True(TeamPosts.IsConversationMessageUri($"/lol-chat/v1/conversations/{Id}/messages/12", Id));
        Assert.True(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/abc%40lobby.pvp.net/messages/12", Id));
        Assert.True(TeamPosts.IsConversationMessageUri($"/lol-chat/v1/conversations/{Id}/messages", "abc%40lobby.pvp.net"));
        Assert.True(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/%E5%B0%8F%40x/messages", "\u5C0F@x"));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/other%40lobby.pvp.net/messages/12", Id));
        Assert.False(TeamPosts.IsConversationMessageUri($"/lol-chat/v1/conversations/{Id}/members", Id));
        Assert.False(TeamPosts.IsConversationMessageUri($"/lol-chat/v1/friends/{Id}/messages", Id));

        // A malformed escape: decodeURIComponent throws, so the raw text is compared and nothing is decoded half way.
        const string Bad = "c@d%E0%A4%A";
        Assert.True(TeamPosts.IsConversationMessageUri($"/lol-chat/v1/conversations/{Bad}/messages", Bad));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/c%40d%E0%A4%A/messages", Bad));
        Assert.True(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/b%40x/messages", "b@x"));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/%ZZ/messages", "other"));
        // Bytes that are not UTF-8 (an overlong form, a lone continuation byte) throw in the plugin too.
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/%C0%80%40x/messages", "\0@x"));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/%80%40x/messages", "\u0080@x"));
        // Strict UTF-8: an overlong form, an encoded surrogate and a lone '%' make the plugin fall back to the raw text.
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/c%40d%C0%80/messages", "c@d%C0%80"));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/c%40d%ED%A0%80/messages", "c@d%ED%A0%80"));
        Assert.False(TeamPosts.IsConversationMessageUri("/lol-chat/v1/conversations/c%40d%/messages", "c@d%"));
    }

    [Fact]
    public void MessageKey_uses_the_id_else_time_and_body()
    {
        Assert.Equal("id:m1", TeamPosts.MessageKey(new ChatMessage("m1", "hi", "p1", "2026-12-10T08:00:00.000Z")));
        Assert.Equal("id:", TeamPosts.MessageKey(new ChatMessage("", "hi", "p1", "t")));
        Assert.Equal("2026-12-10T08:00:00.000Z|hi", TeamPosts.MessageKey(new ChatMessage(null, "hi", "p1", "2026-12-10T08:00:00.000Z")));
        Assert.NotEqual(
            TeamPosts.MessageKey(new ChatMessage(null, "a", "p1", "t")),
            TeamPosts.MessageKey(new ChatMessage(null, "b", "p1", "t")));
    }

    [Fact]
    public void ChatMessage_reads_string_and_number_ids()
    {
        var read = ChatMessage.FromJson(JsonNode.Parse("""{"id":"m7","body":"hi","fromPuuid":"p1","timestamp":"2026-12-10T08:00:00.000Z"}"""));
        Assert.Equal(new ChatMessage("m7", "hi", "p1", "2026-12-10T08:00:00.000Z"), read);
        Assert.Equal("17", ChatMessage.FromJson(JsonNode.Parse("""{"id":17}""")).Id);
        Assert.Equal("1765353600123", ChatMessage.FromJson(JsonNode.Parse("""{"id":1765353600123}""")).Id);
        Assert.Equal("-3", ChatMessage.FromJson(JsonNode.Parse("""{"id":-3}""")).Id);
        Assert.Equal("1.5", ChatMessage.FromJson(JsonNode.Parse("""{"id":1.5}""")).Id);
        Assert.Null(ChatMessage.FromJson(JsonNode.Parse("""{"id":null,"body":5,"fromPuuid":true}""")).Id);
        Assert.Equal(new ChatMessage(null, null, null, null), ChatMessage.FromJson(JsonNode.Parse("""{"id":null,"body":5,"fromPuuid":true}""")));
        Assert.Equal(new ChatMessage(null, null, null, null), ChatMessage.FromJson(null));
        Assert.Equal(new ChatMessage(null, null, null, null), ChatMessage.FromJson(JsonNode.Parse("[1]")));
        Assert.Equal("", ChatMessage.FromJson(JsonNode.Parse("""{"id":""}""")).Id);
    }
}
