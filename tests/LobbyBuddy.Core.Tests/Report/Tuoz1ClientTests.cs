using System.Text.Json.Nodes;
using System.Web;
using LobbyBuddy.Core.Report;

namespace LobbyBuddy.Core.Tests.Report;

public class Tuoz1ClientTests
{
    private static readonly CancellationToken None = CancellationToken.None;

    [Fact] public async Task The_report_posts_json_with_the_token()
    {
        var bot = new FakeBot();
        using var client = new Tuoz1Client(bot);
        var payload = new JsonObject { ["protocol"] = 1, ["game"] = new JsonObject { ["gameId"] = 42 } };

        var status = await client.PostMatchAsync("tok", payload, None);

        Assert.Equal(ReportStatus.Broadcast, status);
        var seen = Assert.Single(bot.Requests);
        Assert.Equal(HttpMethod.Post, seen.Method);
        Assert.Equal("http://api.tuoz1bot.com:5016/api/companion/match", seen.Url.ToString());
        Assert.Equal("Bearer tok", seen.Authorization);
        Assert.Equal(AppInfo.UserAgent, seen.UserAgent);
        Assert.Equal("application/json", seen.ContentType);
        Assert.True(JsonNode.DeepEquals(payload, JsonNode.Parse(seen.Body!)));
    }

    [Fact] public async Task The_ping_sends_the_riot_id_as_a_query()
    {
        var bot = new FakeBot { Respond = _ => Task.FromResult(FakeBot.Answer(200, """{"bindings":[{},{}]}""")) };
        using var client = new Tuoz1Client(bot);

        var check = await client.PingAsync("tok", "Name One", "NA1", None);
        await client.PingAsync("tok", null, null, None);

        Assert.Equal(new BindingCheck(BindingStatus.Bound, 2), check);
        var first = bot.Requests[0];
        Assert.Equal(HttpMethod.Get, first.Method);
        Assert.Equal("/api/companion/ping", first.Url.AbsolutePath);
        var query = HttpUtility.ParseQueryString(first.Url.Query);
        Assert.Equal("Name One", query["game_name"]);
        Assert.Equal("NA1", query["tag_line"]);
        Assert.Equal("Bearer tok", first.Authorization);
        Assert.Equal("", bot.Requests[1].Url.Query);
    }

    [Fact] public async Task A_transport_failure_is_failed()
    {
        var bot = new FakeBot { Respond = _ => throw new HttpRequestException("down") };
        using var client = new Tuoz1Client(bot);

        Assert.Equal(ReportStatus.Failed, await client.PostMatchAsync("tok", new JsonObject(), None));
        Assert.Equal(new BindingCheck(BindingStatus.Unreachable, 0), await client.PingAsync("tok", null, null, None));
    }

    [Fact] public async Task A_timeout_is_failed()
    {
        var bot = new FakeBot { Respond = _ => throw new TaskCanceledException("timeout") };
        using var client = new Tuoz1Client(bot);

        Assert.Equal(ReportStatus.Failed, await client.PostMatchAsync("tok", new JsonObject(), None));
        Assert.Equal(new BindingCheck(BindingStatus.Unreachable, 0), await client.PingAsync("tok", null, null, None));
    }

    [Fact] public async Task The_callers_cancellation_still_throws()
    {
        var bot = new FakeBot();
        using var client = new Tuoz1Client(bot);
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.PostMatchAsync("tok", new JsonObject(), cts.Token));
    }
}
