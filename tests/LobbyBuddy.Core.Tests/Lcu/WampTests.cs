using System.Text;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Tests.Lcu;

public class WampTests
{
    [Fact]
    public void Wamp_names_and_parses_events()
    {
        Assert.Equal("OnJsonApiEvent_lol-lobby_v2_lobby", Wamp.EventName("/lol-lobby/v2/lobby"));
        Assert.Equal("OnJsonApiEvent_lol-gameflow_v1_gameflow-phase", Wamp.EventName(LcuPaths.Phase));
        Assert.Equal("[5,\"OnJsonApiEvent_lol-lobby_v2_lobby\"]", Wamp.Subscribe("OnJsonApiEvent_lol-lobby_v2_lobby"));

        var update = Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":{\"partyId\":\"p1\"},\"eventType\":\"Update\",\"uri\":\"/lol-lobby/v2/lobby\"}]");
        Assert.NotNull(update);
        Assert.Equal("/lol-lobby/v2/lobby", update.Uri);
        Assert.Equal("Update", update.EventType);
        Assert.Equal("p1", update.Data!["partyId"]!.GetValue<string>());
        Assert.Null(update.Data.Parent); // free to be kept or attached elsewhere

        // A deeper path arrives under its parent's event name, with its own uri.
        var message = Wamp.TryParse("[8,\"OnJsonApiEvent_lol-chat_v1_conversations\",{\"data\":{\"body\":\"hi\"},\"eventType\":\"Create\",\"uri\":\"/lol-chat/v1/conversations/c1/messages/m1\"}]");
        Assert.Equal("/lol-chat/v1/conversations/c1/messages/m1", message!.Uri);
        Assert.Equal("Create", message.EventType);

        var deleted = Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":null,\"eventType\":\"Delete\",\"uri\":\"/lol-lobby/v2/lobby\"}]");
        Assert.Equal(new LcuEvent("/lol-lobby/v2/lobby", "Delete", null), deleted);

        Assert.Null(Wamp.TryParse("[0,\"session-id\",1,\"server\"]"));
        Assert.Null(Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":{},\"eventType\":\"Update\"}]"));
        Assert.Null(Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":{},\"eventType\":\"Update\",\"uri\":5}]"));
        Assert.Null(Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"data\":{},\"uri\":\"/lol-lobby/v2/lobby\"}]"));
        Assert.Null(Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",\"text\"]"));
        Assert.Null(Wamp.TryParse("[8]"));
        Assert.Null(Wamp.TryParse("{\"uri\":\"/lol-lobby/v2/lobby\"}"));
        Assert.Null(Wamp.TryParse("[8,\"OnJsonApiEvent_lol-lobby_v2_lobby\",{\"uri\":"));
        Assert.Null(Wamp.TryParse("not json"));
        Assert.Null(Wamp.TryParse(""));
    }

    [Fact]
    public void Paths_are_the_client_api_paths()
    {
        Assert.Equal("/lol-summoner/v2/summoners/puuid/a-b", LcuPaths.SummonerByPuuid("a-b"));
        Assert.Equal("/lol-chat/v1/conversations/c1@champ-select.pvp.net/messages", LcuPaths.Messages("c1@champ-select.pvp.net"));
        Assert.Equal("/lol-champ-select/v1/session/bench/swap/266", LcuPaths.BenchSwap(266));
        Assert.Equal("/lol-game-data/assets/v1/champion-icons/-1.png", LcuPaths.ChampionIcon(-1));
        Assert.Equal("/lol-match-history/v1/products/lol/a-b/matches?begIndex=0&endIndex=99", LcuPaths.MatchList("a-b"));
        Assert.Equal("/lol-match-history/v1/games/7012345678", LcuPaths.MatchGame(7012345678));
        Assert.Equal([LcuPaths.Phase, LcuPaths.Lobby, LcuPaths.ReadyCheck, LcuPaths.ChampSelectSession, LcuPaths.Conversations], LcuPaths.Watched);
        Assert.Equal([LcuPaths.Phase, LcuPaths.Lobby, LcuPaths.ReadyCheck, LcuPaths.ChampSelectSession], LcuPaths.Polled);
    }

    [Fact]
    public async Task Api_helpers_read_json_only_from_2xx_answers()
    {
        Assert.True(new LcuResponse(204, []).Ok);
        Assert.False(new LcuResponse(404, []).Ok);
        Assert.Null(new LcuResponse(200, []).Json());
        Assert.Null(new LcuResponse(200, Encoding.UTF8.GetBytes("<html>")).Json());
        Assert.Equal("一队", new LcuResponse(200, Encoding.UTF8.GetBytes("\"一队\"")).Json()!.GetValue<string>());
        Assert.Equal("{\"x\":1}", new LcuResponse(500, Encoding.UTF8.GetBytes("{\"x\":1}")).Text);

        var lcu = new FakeLcu();
        lcu.Get(LcuPaths.Lobby, new { partyId = "p1" });
        lcu.Get(LcuPaths.ReadyCheck, new { state = "InProgress" }, 500);
        lcu.Post("/lol-lobby/v2/lobby/team/one", 409, "{\"message\":\"TEAM_SIZE_LIMIT\"}");

        Assert.Equal("p1", (await lcu.GetJsonAsync(LcuPaths.Lobby, CancellationToken.None))!["partyId"]!.GetValue<string>());
        Assert.Null(await lcu.GetJsonAsync(LcuPaths.ReadyCheck, CancellationToken.None));
        Assert.Null(await lcu.GetJsonAsync(LcuPaths.Phase, CancellationToken.None));
        var posted = await lcu.PostAsync("/lol-lobby/v2/lobby/team/one", CancellationToken.None, "{\"a\":1}");
        Assert.Equal(409, posted.Status);
        Assert.Contains("TEAM_SIZE_LIMIT", posted.Text);
        Assert.Equal((HttpMethod.Post, "/lol-lobby/v2/lobby/team/one", (string?)"{\"a\":1}"), lcu.Calls[^1]);

        lcu.Down = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => lcu.GetJsonAsync(LcuPaths.Lobby, CancellationToken.None));
    }
}
