using System.Text.Json.Nodes;
using LobbyBuddy.Core.Report;

namespace LobbyBuddy.Core.Tests.Report;

public class BotProtocolTests
{
    private static JsonNode? Parse(string json) => JsonNode.Parse(json);

    [Fact] public void End_of_game_stats_keep_the_four_numbers_and_the_afk_flags()
    {
        var (gameId, stats) = BotProtocol.EogStats(Parse("""
            {"gameId": 7, "teams": [{"players": [
              {"puuid": "p1", "stats": {"totalHeal": 10, "TOTAL_HEAL_ON_TEAMMATES": 5, "totalDamageShieldedOnTeammates": "x"}, "wasAfk": true},
              {"stats": {"totalHeal": 1}}
            ]}]}
            """));

        Assert.Equal(7, gameId);
        Assert.True(JsonNode.DeepEquals(Parse("""
            {"p1": {"totalHealsOnTeammates": 5, "totalHeal": 10, "wasAfk": true, "leaver": false}}
            """), stats));
    }

    [Fact] public void The_camel_case_name_wins_over_the_upper_one()
    {
        var (_, stats) = BotProtocol.EogStats(Parse("""
            {"gameId": 1, "teams": [{"players": [{"puuid": "p", "stats": {"totalUnitsHealed": 3, "TOTAL_UNITS_HEALED": 9}}]}]}
            """));

        Assert.Equal("3", stats["p"]!["totalUnitsHealed"]!.ToJsonString());
    }

    [Theory]
    [InlineData("null")]
    [InlineData("[]")]
    [InlineData("""{"teams": 3}""")]
    public void Malformed_end_of_game_stats_give_nothing(string json)
    {
        var (gameId, stats) = BotProtocol.EogStats(Parse(json));

        Assert.Null(gameId);
        Assert.Empty(stats);
    }

    [Fact] public void Champion_aliases_skip_ids_at_or_below_zero()
    {
        var aliases = BotProtocol.ChampionAliases(Parse("""
            [{"id": -1, "alias": "None"}, {"id": 1, "alias": "Annie"}, {"id": 2}]
            """));

        Assert.True(JsonNode.DeepEquals(Parse("""{"1": "Annie"}"""), aliases));
    }

    [Fact] public void The_payload_has_the_seven_keys()
    {
        var payload = BotProtocol.MatchPayload("me", "NA1", new JsonObject { ["gameId"] = 42 },
            new JsonObject { ["1"] = "Annie" }, new JsonObject());

        Assert.Equal(["protocol", "companion_version", "puuid", "platformId", "game", "champions", "eog_stats"],
            payload.Select(p => p.Key));
        Assert.Equal(1, payload["protocol"]!.GetValue<int>());
        Assert.Equal("LobbyBuddy " + AppInfo.Version, payload["companion_version"]!.GetValue<string>());
        Assert.Equal("me", payload["puuid"]!.GetValue<string>());
        Assert.Equal("NA1", payload["platformId"]!.GetValue<string>());
        Assert.Equal(42, payload["game"]!["gameId"]!.GetValue<int>());
    }

    private static string Guilds(params string[] statuses) =>
        new JsonObject { ["guilds"] = new JsonArray([.. statuses.Select(s => (JsonNode)new JsonObject { ["status"] = s })]) }
            .ToJsonString();

    public static TheoryData<int, string, ReportStatus> Answers => new()
    {
        { 401, "", ReportStatus.BadToken },
        { 422, "", ReportStatus.NotBound },
        { 400, "", ReportStatus.Rejected },
        { 503, "", ReportStatus.RetryLater },
        { 500, "", ReportStatus.Failed },
        { 200, "<html>", ReportStatus.Failed },
        { 200, "", ReportStatus.NoServers },
        { 200, """{"status":"ignored_mode"}""", ReportStatus.IgnoredMode },
        { 200, """{"status":"puuid_not_in_match"}""", ReportStatus.NotInMatch },
        { 200, """{"guilds":[]}""", ReportStatus.NoServers },
        { 200, Guilds("broadcast", "not_in_voice"), ReportStatus.NotInVoice },
        { 200, Guilds("accepted"), ReportStatus.Broadcast },
        { 200, Guilds("already_processed"), ReportStatus.AlreadyProcessed },
        { 200, Guilds("error"), ReportStatus.BotError },
        { 200, Guilds("already_processed", "broadcast"), ReportStatus.Broadcast },
        { 200, """{"status":"a","status":"b"}""", ReportStatus.Failed },
        { 200, """{"guilds":[{"status":"broadcast","status":"error"}]}""", ReportStatus.Failed },
    };

    [Theory, MemberData(nameof(Answers))]
    public void Answers_classify(int status, string body, ReportStatus expected)
        => Assert.Equal(expected, BotProtocol.Classify(status, body));

    [Theory]
    [InlineData("  \"abc.def\"\r\n", "abc.def", true)]
    [InlineData("'abc-1_2'", "abc-1_2", true)]
    [InlineData("  \"\"  ", "", true)]
    [InlineData("abc def", "abc def", false)]
    [InlineData("abc\tdef", "abc\tdef", false)]
    [InlineData("令牌：abc123", "令牌：abc123", false)]
    [InlineData("“abc123”", "“abc123”", false)]
    public void Pasted_tokens_are_cleaned_and_checked(string text, string token, bool valid)
        => Assert.Equal((token, valid), BotProtocol.CleanToken(text));

    public static TheoryData<int, string, BindingStatus, int> Pings => new()
    {
        { 401, "", BindingStatus.BadToken, 0 },
        { 500, "", BindingStatus.Unreachable, 0 },
        { 200, "<html>", BindingStatus.Unreachable, 0 },
        { 200, """{"bindings":[{},{}]}""", BindingStatus.Bound, 2 },
        { 200, """{"bindings":[]}""", BindingStatus.NoBindings, 0 },
        { 200, """{"bindings":[{}],"current_bound":false}""", BindingStatus.NotBound, 1 },
        { 200, """{"bindings":[],"bindings":[{}]}""", BindingStatus.Unreachable, 0 },
    };

    [Theory, MemberData(nameof(Pings))]
    public void Ping_answers_classify(int status, string body, BindingStatus expected, int bindings)
        => Assert.Equal(new BindingCheck(expected, bindings), BotProtocol.ParsePing(status, body));
}
