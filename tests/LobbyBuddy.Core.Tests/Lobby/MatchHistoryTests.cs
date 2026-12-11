using System.Net;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;
using static LobbyBuddy.Core.Tests.Lobby.HistoryData;

namespace LobbyBuddy.Core.Tests.Lobby;

public class MatchHistoryTests
{
    private const string GamePath = "/lol-match-history/v1/games/";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Fetches "me" over <paramref name="lcu"/> (a client pointing at the match server by default) against an SGP answering each URL.</summary>
    private static async Task<(MayhemGames Result, IReadOnlyList<FakeSgp.Seen> Requests)> FetchAsync(Func<string, HttpResponseMessage> answer, FakeLcu? lcu = null)
    {
        using var sgp = FakeSgp.Answering(answer);
        using var history = new MatchHistory(lcu ?? Client(), sgp, new FakeTimeProvider(Now));
        return (await history.FetchMayhemGamesAsync("me", Ct), sgp.Requests);
    }

    private static List<long> CreationTimes(MayhemGames result) => [.. result.Games.Select(g => g["gameCreation"]!.GetValue<long>())];

    private static List<string> GameReads(FakeLcu lcu) =>
        [.. lcu.Calls.Where(c => c.Path.StartsWith(GamePath, StringComparison.Ordinal)).Select(c => c.Path[GamePath.Length..]).Order(StringComparer.Ordinal)];

    private static string TeamsText(PastGame game) => string.Join(" | ", game.Teams.Select(team => string.Join(",", team)));

    [Fact]
    public void The_match_server_handler_follows_no_redirect()
    {
        // A redirect would make the app contact a host other than the match server.
        using var handler = MatchHistory.CreateSgpHandler();
        Assert.False(handler.AllowAutoRedirect);
    }

    [Fact]
    public void SgpBase_matches_the_plugin()
    {
        var cases = InteropVectors.Section("history")["sgpBase"]!.AsArray();
        Assert.Contains(cases, c => c!["base"] is null);
        Assert.Contains(cases, c => InteropVectors.Text(c!["base"]) is { } found && found.StartsWith("https://USW2-", StringComparison.Ordinal));
        foreach (var c in cases)
        {
            var endpoint = InteropVectors.Text(c!["endpoint"]);
            Assert.Equal($"{endpoint} -> {InteropVectors.Text(c["base"])}", $"{endpoint} -> {MatchHistory.SgpBaseFrom(endpoint)}");
        }
    }

    [Fact]
    public void FromClientGame_matches_the_plugin()
    {
        var cases = InteropVectors.Section("history")["fromClientGame"]!.AsArray();
        Assert.Equal(2, cases.Count);
        foreach (var c in cases)
        {
            var expected = c!["result"];
            var actual = MatchHistory.FromClientGame(c["game"]!.AsObject());
            Assert.True(JsonNode.DeepEquals(expected, actual), $"expected {expected!.ToJsonString()}\nactual   {actual.ToJsonString()}");
        }
        // The vectors reach a stat that is absent, a stat that is null, and a participant without a puuid.
        var partial = cases[1]!["result"]!["participants"]!.AsArray();
        Assert.Contains(partial, p => !p!.AsObject().ContainsKey("damageDealtToBuildings"));
        Assert.Contains(partial, p => p!.AsObject().TryGetPropertyValue("deaths", out var deaths) && deaths is null);
        Assert.Contains(partial, p => !p!.AsObject().ContainsKey("puuid"));
        // They also reach a puuid that a later identity of the same participant takes away (participant 1, "pB1").
        var identities = cases[1]!["game"]!["participantIdentities"]!.AsArray();
        Assert.Contains(identities, i => i!["participantId"]!.ToJsonString() == "1" && i["player"]?["puuid"]?.ToJsonString() == "\"pB1\"");
        Assert.False(partial[0]!.AsObject().ContainsKey("puuid"));
    }

    [Fact]
    public async Task Fetch_stops_at_50_mayhem_games_and_sends_the_bearer_header()
    {
        var lcu = Client("tok");
        var (result, requests) = await FetchAsync(_ => Page(Enumerable.Range(0, 50).Select(i => SgpGame(i, "KIWI"))), lcu);

        Assert.Equal("sgp", result.Source);
        Assert.Equal(50, result.Games.Count);
        var request = Assert.Single(requests);
        Assert.Equal($"{Sgp}/match-history-query/v1/products/lol/player/me/SUMMARY?startIndex=0&count=50", request.Url);
        Assert.Equal("Bearer tok", request.Authorization);
        Assert.Equal(AppInfo.UserAgent, request.UserAgent);
        Assert.Equal("application/json", request.Accept);
        Assert.Equal([LcuPaths.EntitlementsToken, LcuPaths.PlayerPreferences], lcu.Calls.Select(c => c.Path));
    }

    [Fact]
    public async Task Fetch_reads_further_pages_until_50_matchmade_games_at_most_1000_back()
    {
        // A short page ends the reading: 25 Mayhem games in a page of 50, then 15 in a page of 30.
        var (result, requests) = await FetchAsync(url => StartOf(url) switch
        {
            0 => Page(Enumerable.Range(0, 50).Select(i => SgpGame(i, i < 25 ? "KIWI" : "ARAM"))),
            50 => Page(Enumerable.Range(0, 30).Select(i => SgpGame(100 + i, i < 15 ? "KIWI" : "ARAM"))),
            _ => throw new InvalidOperationException("Read past a short page."),
        });
        Assert.Equal("sgp", result.Source);
        Assert.Equal(40, result.Games.Count);
        Assert.Equal(2, requests.Count);

        // 5 matchmade Mayhem games among 45 Summoner's Rift games per page: read until 50 of them.
        (result, requests) = await FetchAsync(url => Page(Enumerable.Range(0, 50).Select(i => SgpGame(StartOf(url) + i, i < 5 ? "KIWI" : "CLASSIC"))));
        Assert.Equal("sgp", result.Source);
        Assert.Equal(50, result.Games.Count);
        Assert.Equal(Enumerable.Range(0, 10).Select(page => page * 50), requests.Select(r => StartOf(r.Url)));

        // No Mayhem games at all: 1000 games back, and no further.
        (result, requests) = await FetchAsync(url => Page(Enumerable.Range(0, 50).Select(i => SgpGame(StartOf(url) + i, "CLASSIC"))));
        Assert.Equal("sgp", result.Source);
        Assert.Empty(result.Games);
        Assert.Equal(20, requests.Count);
        Assert.Equal(950, StartOf(requests[^1].Url));
    }

    [Fact]
    public async Task Fetch_stops_at_a_game_older_than_60_days()
    {
        // Newest first: 30 games from the last 30 days, then 20 from 61 days back on.
        var (result, requests) = await FetchAsync(_ =>
            Page(Enumerable.Range(0, 50).Select(i => SgpGame(i, "KIWI", created: NowMs - (i < 30 ? i : 31 + i) * Day))));
        Assert.Equal("sgp", result.Source);
        Assert.Equal(30, result.Games.Count);
        Assert.Single(requests);

        // A game exactly 60 days old still counts; one a millisecond older ends the reading after its full page.
        var cutoff = NowMs - 60 * Day;
        (result, requests) = await FetchAsync(url => StartOf(url) switch
        {
            0 => Page([.. Enumerable.Range(0, 49).Select(i => SgpGame(i, "CLASSIC")), SgpGame(49, "KIWI", created: cutoff)]),
            50 => Page([
                SgpGame(50, "KIWI", created: cutoff - 1),
                .. Enumerable.Range(51, 40).Select(i => SgpGame(i, "KIWI")),
                .. Enumerable.Range(91, 9).Select(i => SgpGame(i, "CLASSIC"))]),
            _ => Page(Enumerable.Range(0, 50).Select(i => SgpGame(200 + i, "KIWI"))),
        });
        Assert.Equal("sgp", result.Source);
        Assert.Equal(2, requests.Count);
        Assert.Equal([cutoff, .. Enumerable.Range(51, 40).Select(i => NowMs - i * 60_000L)], CreationTimes(result));
    }

    [Fact]
    public async Task Custom_mayhem_games_do_not_count()
    {
        var (result, requests) = await FetchAsync(url => StartOf(url) == 0
            ? Page(Enumerable.Range(0, 50).Select(i => SgpGame(i, "KIWI", i < 20 ? Custom : Matched)))
            : Page(Enumerable.Range(0, 50).Select(i => SgpGame(100 + i, "KIWI"))));

        Assert.Equal(2, requests.Count);
        Assert.All(result.Games, g => Assert.Equal(Matched, g["gameType"]!.GetValue<string>()));
        // The newest 50 that count, in order: 30 from the first page, 20 from the second.
        Assert.Equal([.. Enumerable.Range(20, 30).Concat(Enumerable.Range(100, 20)).Select(i => NowMs - i * 60_000L)], CreationTimes(result));
    }

    [Fact]
    public async Task Sgp_failure_falls_back_to_client_history_with_at_most_4_detail_requests()
    {
        // Only recent matchmade Mayhem games are read; a game whose details fail is left out.
        var lcu = Client();
        lcu.Get(LcuPaths.MatchList("me"), Listing(
            Listed(1), Listed(2, mode: "ARAM", type: null), Listed(5, type: Custom), Listed(6, created: NowMs - 61 * Day), Listed(3), Listed(4)));
        lcu.Get(LcuPaths.MatchGame(1), ClientDetail(1));
        lcu.Get(LcuPaths.MatchGame(3), new { }, status: 500);
        lcu.Get(LcuPaths.MatchGame(4), ClientDetail(4));

        var (result, requests) = await FetchAsync(_ => Status(HttpStatusCode.Forbidden), lcu);

        Assert.Equal("client", result.Source);
        Assert.Equal([1001L, 1004L], CreationTimes(result));
        Assert.Single(requests);
        Assert.Contains(lcu.Calls, c => c.Path == "/lol-match-history/v1/products/lol/me/matches?begIndex=0&endIndex=99");
        Assert.EndsWith($"&endIndex={MatchHistory.ClientListEnd}", LcuPaths.MatchList("me"));
        Assert.Equal(["1", "3", "4"], GameReads(lcu));

        // Twelve games: four detail requests at a time, the results in list order.
        var hold = new Hold();
        var busy = Client();
        busy.Get(LcuPaths.MatchList("me"), Listing(Enumerable.Range(1, 12).Select(id => Listed(id))));
        for (var id = 1; id <= 12; id++)
        {
            var detail = Response(ClientDetail(id));
            busy.Route(HttpMethod.Get, LcuPaths.MatchGame(id), _ => hold.Run(() => detail));
        }
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        using var history = new MatchHistory(busy, sgp, new FakeTimeProvider(Now));

        var fetch = history.FetchMayhemGamesAsync("me", Ct);
        await hold.ExactlyAsync(4);
        hold.Release();
        result = await fetch;

        Assert.Equal("client", result.Source);
        Assert.Equal(12, hold.Total);
        Assert.Equal(4, hold.Peak);
        Assert.Equal(Enumerable.Range(1, 12).Select(id => 1000L + id), CreationTimes(result));
    }

    [Fact]
    public async Task Missing_sgp_base_falls_back_to_client_history()
    {
        static FakeLcu ClientWith(object? token, string endpoint)
        {
            var lcu = new FakeLcu();
            if (token is not null) lcu.Get(LcuPaths.EntitlementsToken, token);
            lcu.Get(LcuPaths.PlayerPreferences, new { ServiceEndpoint = endpoint });
            lcu.Get(LcuPaths.MatchList("me"), Listing());
            return lcu;
        }

        // Another host, an empty token, no token at all: the match server is not asked.
        foreach (var lcu in new[]
        {
            ClientWith(new { accessToken = "tok" }, "https://example.com"),
            ClientWith(new { accessToken = "" }, Endpoint),
            ClientWith(null, Endpoint),
        })
        {
            var (result, requests) = await FetchAsync(_ => throw new InvalidOperationException("The match server was asked."), lcu);
            Assert.Equal("client", result.Source);
            Assert.Empty(result.Games);
            Assert.Empty(requests);
            Assert.Contains(lcu.Calls, c => c.Path == LcuPaths.MatchList("me"));
        }
    }

    [Fact]
    public async Task Token_never_appears_in_errors_or_log_lines()
    {
        const string token = "entitlement-SECRET-7Q", puuid = "4f1d9c2e-puuid-of-the-player";
        var logs = new List<string>();
        void Log(string line)
        {
            lock (logs) logs.Add(line);
        }

        var lcu = Client(token);
        // The match server's error echoes the request: its URL (with the puuid), the header and the token.
        using var sgp = new FakeSgp(request => throw new HttpRequestException(
            $"GET {request.RequestUri!.OriginalString} failed (Authorization: {request.Headers.Authorization}) token={token}"));
        // The client's history fails too, naming the request (with a token in its address) and the path with the puuid.
        var list = LcuPaths.MatchList(puuid);
        lcu.Route(HttpMethod.Get, list, _ => throw new HttpRequestException($"GET https://riot:lcu-token@127.0.0.1:2999{list} failed; {list} is gone"));
        var time = new FakeTimeProvider(Now);
        using var history = new MatchHistory(lcu, sgp, time, Log);

        var error = await Assert.ThrowsAnyAsync<Exception>(() => history.FetchMayhemGamesAsync(puuid, Ct));
        Assert.Null(error.InnerException);

        var book = new RatingBook(history, time, Log);
        await book.LoadAsync([puuid], null, Ct);
        Assert.Equal(RatingState.Failed, book.Get(puuid)!.State);
        Assert.Empty(await history.RecentCustomTeamsAsync(puuid, Ct));

        string[] lines;
        lock (logs) lines = [.. logs];
        Assert.Equal(4, lines.Length);
        Assert.All([lines[0], lines[1]], line =>
        {
            // As in the plugin, "Bearer\s+\S+" also takes the ")" after the token.
            Assert.Equal("ratings: match server not used (GET <url> failed (Authorization: Bearer <token> token=<token>), reading client history", line);
        });
        Assert.Equal("ratings: a player failed (GET <url> failed; /lol-match-history/v1/products/lol/<puuid>/matches?begIndex=0&endIndex=99 is gone)", lines[2]);
        Assert.Contains("history", lines[3]);
        foreach (var text in (string[])[error.Message, error.ToString(), .. lines])
        {
            foreach (var secret in (string[])[token, "lcu-token", puuid, "usw2-red", "127.0.0.1", "startIndex"])
            {
                Assert.False(text.Contains(secret, StringComparison.Ordinal), $"'{secret}' in: {text}");
            }
        }
    }

    [Fact]
    public void ReasonOf_cleans_the_token_urls_and_bearer_values_and_keeps_200_characters()
    {
        var e = new HttpRequestException("tok at HTTPS://x.example/a?b=tok, then bearer abc and Bearer\tdef; tok");
        Assert.Equal("<token> at <url> then Bearer <token> and Bearer <token> <token>", MatchHistory.ReasonOf(e, "tok"));
        Assert.Equal("tok at <url> then Bearer <token> and Bearer <token> tok", MatchHistory.ReasonOf(e, null));
        Assert.Equal(new string('x', 200), MatchHistory.ReasonOf(new InvalidOperationException(new string('x', 300)), "tok"));
    }

    [Fact]
    public async Task Game_cache_keeps_the_newest_1000_games()
    {
        // 21 players with 50 matchmade Mayhem games each, all read from the client.
        var lcu = Client();
        var reads = new int[21 * 50 + 1];
        for (var p = 0; p < 21; p++) lcu.Get(LcuPaths.MatchList($"p{p}"), Listing(Enumerable.Range(p * 50 + 1, 50).Select(id => Listed(id))));
        for (var id = 1; id < reads.Length; id++)
        {
            var gameId = id;
            var detail = Response(ClientDetail(gameId));
            lcu.Route(HttpMethod.Get, LcuPaths.MatchGame(gameId), _ =>
            {
                Interlocked.Increment(ref reads[gameId]);
                return Task.FromResult(detail);
            });
        }
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        using var history = new MatchHistory(lcu, sgp, new FakeTimeProvider(Now));

        for (var p = 0; p < 20; p++) await history.FetchMayhemGamesAsync($"p{p}", Ct);
        await history.FetchMayhemGamesAsync("p0", Ct);
        Assert.All(reads[1..1001], count => Assert.Equal(1, count));

        // Fifty more games push out the fifty oldest.
        await history.FetchMayhemGamesAsync("p20", Ct);
        await history.FetchMayhemGamesAsync("p1", Ct);
        await history.FetchMayhemGamesAsync("p0", Ct);
        Assert.All(reads[51..101], count => Assert.Equal(1, count));
        Assert.All(reads[1..51], count => Assert.Equal(2, count));
    }

    [Fact]
    public async Task A_caller_waiting_on_a_game_read_that_another_caller_cancels_reads_it_again()
    {
        const string me = "me", other = "other";
        var lcu = Client();
        lcu.Get(LcuPaths.MatchList(me), Listing(Listed(1)));
        lcu.Get(LcuPaths.MatchList(other), Listing(Listed(1), Listed(3)));
        using var first = new CancellationTokenSource();
        var hold = new Hold();
        var reads = 0;
        // The first read of game 1 is held, then ends as its caller's token is cancelled; a later read answers.
        lcu.Route(HttpMethod.Get, LcuPaths.MatchGame(1), _ => Interlocked.Increment(ref reads) == 1
            ? hold.Run(() =>
            {
                first.Token.ThrowIfCancellationRequested();
                return Response(ClientDetail(1, me, other));
            })
            : Task.FromResult(Response(ClientDetail(1, me, other))));
        // "other" reads game 3 once it waits for game 1.
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lcu.Route(HttpMethod.Get, LcuPaths.MatchGame(3), _ =>
        {
            waiting.TrySetResult();
            return Task.FromResult(Response(ClientDetail(3, me, other)));
        });
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        using var history = new MatchHistory(lcu, sgp, new FakeTimeProvider(Now));

        var reader = history.FetchMayhemGamesAsync(me, first.Token);
        await hold.ExactlyAsync(1);
        var waiter = history.FetchMayhemGamesAsync(other, Ct);
        await waiting.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(1, Volatile.Read(ref reads));
        await first.CancelAsync();
        hold.Release();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => reader.WaitAsync(TimeSpan.FromSeconds(5), Ct));
        var result = await waiter.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal("client", result.Source);
        Assert.Equal([1001L, 1003L], CreationTimes(result));
        Assert.Equal(2, Volatile.Read(ref reads));
    }

    [Fact]
    public async Task A_passed_sgp_handler_outlives_the_history()
    {
        using var sgp = FakeSgp.Answering(_ => Page([]));
        new MatchHistory(new FakeLcu(), sgp).Dispose();
        Assert.False(sgp.Disposed);

        using var next = new MatchHistory(Client(), sgp, new FakeTimeProvider(Now));
        Assert.Equal("sgp", (await next.FetchMayhemGamesAsync("me", Ct)).Source);
    }

    [Fact]
    public async Task Recent_custom_teams_keep_the_two_newest_and_cache_for_5_minutes()
    {
        var lcu = Client();
        lcu.Get(LcuPaths.MatchList("me"), Listing(
            Listed(1, type: Custom, created: 1000), Listed(2, type: Matched, created: 5000), Listed(3, type: Custom, created: 3000),
            Listed(4, type: Custom, created: 4000), Listed(5, type: Custom, created: 2000)));
        for (var id = 1; id <= 5; id++) lcu.Get(LcuPaths.MatchGame(id), CustomDetail(id, at: 0));
        var time = new FakeTimeProvider(Now);
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        using var history = new MatchHistory(lcu, sgp, time);

        var games = await history.RecentCustomTeamsAsync("me", Ct);

        // Newest first; the list time stands in for a detail time of 0.
        Assert.Equal([4000L, 3000L], games.Select(g => g.At));
        Assert.Equal(["g4p1,g4p2 | g4p3,g4p4", "g3p1,g3p2 | g3p3,g3p4"], games.Select(TeamsText));
        Assert.Equal(["3", "4"], GameReads(lcu));

        // Cached for 5 minutes, then read again; the game details stay in the cache the ratings share.
        time.Advance(MatchHistory.TeamsTtl - TimeSpan.FromMilliseconds(1));
        Assert.Same(games, await history.RecentCustomTeamsAsync("me", Ct));
        Assert.Single(lcu.Calls, c => c.Path == LcuPaths.MatchList("me"));
        time.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal([4000L, 3000L], (await history.RecentCustomTeamsAsync("me", Ct)).Select(g => g.At));
        Assert.Equal(2, lcu.Calls.Count(c => c.Path == LcuPaths.MatchList("me")));
        lcu.Get(LcuPaths.MatchList("you"), Listing(Listed(3), Listed(4)));
        Assert.Equal("client", (await history.FetchMayhemGamesAsync("you", Ct)).Source);
        Assert.Equal(["3", "4"], GameReads(lcu));

        // A game of any age is taken; without a detail time the list time is used.
        lcu.Get(LcuPaths.MatchList("old"), Listing(Listed(7, type: Custom, created: 1)));
        lcu.Get(LcuPaths.MatchGame(7), CustomDetail(7, at: null));
        Assert.Equal([1L], (await history.RecentCustomTeamsAsync("old", Ct)).Select(g => g.At));
    }

    [Fact]
    public async Task Recent_custom_teams_return_empty_on_failure_and_retry_next_time()
    {
        const string puuid = "7a0e-puuid-of-the-player";
        var logs = new List<string>();
        var lcu = new FakeLcu();
        var list = LcuPaths.MatchList(puuid);
        lcu.Route(HttpMethod.Get, list, _ => throw new HttpRequestException($"GET https://secret.example/x?token=abc failed for {puuid}"));
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        using var history = new MatchHistory(lcu, sgp, new FakeTimeProvider(Now), line =>
        {
            lock (logs) logs.Add(line);
        });

        Assert.Empty(await history.RecentCustomTeamsAsync(puuid, Ct));
        var line = Assert.Single(logs);
        Assert.Contains("<url>", line);
        Assert.DoesNotContain("secret.example", line);
        Assert.DoesNotContain("abc", line);
        Assert.DoesNotContain(puuid, line);

        // The failure was not cached.
        lcu.Get(list, Listing());
        Assert.Empty(await history.RecentCustomTeamsAsync(puuid, Ct));
        Assert.Equal(2, lcu.Calls.Count(c => c.Path == list));

        // A game whose details fail is skipped (the third newest does not take its place).
        lcu.Get(LcuPaths.MatchList("a"), Listing(Listed(1, type: Custom, created: 3000), Listed(2, type: Custom, created: 2000), Listed(3, type: Custom, created: 1000)));
        lcu.Get(LcuPaths.MatchGame(1), new { }, status: 500);
        lcu.Get(LcuPaths.MatchGame(2), CustomDetail(2, at: 2000));
        lcu.Get(LcuPaths.MatchGame(3), CustomDetail(3, at: 1000));
        Assert.Equal([2000L], (await history.RecentCustomTeamsAsync("a", Ct)).Select(g => g.At));

        // A game with fewer than two players is dropped.
        lcu.Get(LcuPaths.MatchList("b"), Listing(Listed(4, type: Custom, created: 4000), Listed(5, type: Custom, created: 5000)));
        lcu.Get(LcuPaths.MatchGame(4), CustomDetail(4, at: 4000, players: 1));
        lcu.Get(LcuPaths.MatchGame(5), CustomDetail(5, at: 5000, players: 2));
        var games = await history.RecentCustomTeamsAsync("b", Ct);
        Assert.Equal([5000L], games.Select(g => g.At));
        Assert.Equal(["g5p1,g5p2 | "], games.Select(TeamsText));
    }
}
