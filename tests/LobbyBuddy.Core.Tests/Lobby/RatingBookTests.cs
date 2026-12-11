using System.Net;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;
using static LobbyBuddy.Core.Tests.Lobby.HistoryData;

namespace LobbyBuddy.Core.Tests.Lobby;

public class RatingBookTests
{
    private const string A = "puuid-a", B = "puuid-b", C = "puuid-c";

    private static readonly RatingEntry ReadyFromSgp = new(RatingState.Ready, Rating.Neutral, "sgp");
    private static readonly RatingEntry ReadyFromClient = new(RatingState.Ready, Rating.Neutral, "client");
    private static readonly RatingEntry Loading = new(RatingState.Loading, null, null);
    private static readonly RatingEntry Failed = new(RatingState.Failed, null, null);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Ratings_reuse_ready_entries_until_the_ttl_and_retry_failed_ones()
    {
        var time = new FakeTimeProvider(Now);
        var lcu = Client();
        var bFails = true;
        // B's history cannot be read from either source while bFails.
        using var sgp = FakeSgp.Answering(url => bFails && url.Contains($"/player/{B}/", StringComparison.Ordinal) ? Status(HttpStatusCode.InternalServerError) : Page([]));
        lcu.Route(HttpMethod.Get, LcuPaths.MatchList(B), _ => Task.FromResult(bFails ? new LcuResponse(500, []) : Response(Listing())));
        using var history = new MatchHistory(lcu, sgp, time);
        var book = new RatingBook(history, time);

        await book.LoadAsync([A], null, Ct);
        Assert.Equal(ReadyFromSgp, book.Get(A));
        Assert.Equal(1, sgp.ReadsOf(A));
        time.Advance(RatingBook.Ttl - TimeSpan.FromMilliseconds(1));
        await book.LoadAsync([A], null, Ct);
        Assert.Equal(1, sgp.ReadsOf(A));
        time.Advance(TimeSpan.FromMilliseconds(1));
        await book.LoadAsync([A], null, Ct);
        Assert.Equal(2, sgp.ReadsOf(A));

        // A failed player is loaded again by the next load, at any time.
        await book.LoadAsync([B], null, Ct);
        Assert.Equal(Failed, book.Get(B));
        await book.LoadAsync([B], null, Ct);
        Assert.Equal(Failed, book.Get(B));
        Assert.Equal(2, lcu.Calls.Count(c => c.Path == LcuPaths.MatchList(B)));
        bFails = false;
        await book.LoadAsync([B], null, Ct);
        Assert.Equal(ReadyFromSgp, book.Get(B));
        Assert.Null(book.Get(C));

        // While loading: a new player reads Loading, a stale rating stays visible, and a second load does not read it twice.
        time.Advance(RatingBook.Ttl);
        var hold = new Hold();
        sgp.Respond = _ => hold.Run(() => Page([]));
        var load = book.LoadAsync([A, C], null, Ct);
        await hold.ExactlyAsync(2);
        Assert.Equal(ReadyFromSgp, book.Get(A));
        Assert.Equal(Loading, book.Get(C));
        await book.LoadAsync([A, C], null, Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        hold.Release();
        await load;
        Assert.Equal(2, hold.Total);
        Assert.Equal(ReadyFromSgp, book.Get(A));
        Assert.Equal(ReadyFromSgp, book.Get(C));
    }

    [Fact]
    public async Task Ratings_load_at_most_4_players_at_once_and_report_each()
    {
        var hold = new Hold();
        var lcu = new FakeLcu();
        var token = Response(new { accessToken = "tok" });
        lcu.Route(HttpMethod.Get, LcuPaths.EntitlementsToken, _ => hold.Run(() => token));
        lcu.Get(LcuPaths.PlayerPreferences, new { ServiceEndpoint = Endpoint });
        using var sgp = FakeSgp.Answering(_ => Page([]));
        var time = new FakeTimeProvider(Now);
        using var history = new MatchHistory(lcu, sgp, time);
        var book = new RatingBook(history, time);
        List<string> puuids = [.. Enumerable.Range(0, 10).Select(i => $"p{i}")];

        // Each report comes after a player is done: at the k-th, at least k players are ready.
        var readyAtReport = new List<int>();
        var load = book.LoadAsync([.. puuids, "p3"], () =>
        {
            var ready = puuids.Count(p => book.Get(p)?.State == RatingState.Ready);
            lock (readyAtReport) readyAtReport.Add(ready);
        }, Ct);
        await hold.ExactlyAsync(4);
        Assert.All(puuids, p => Assert.Equal(Loading, book.Get(p)));
        hold.Release();
        await load;

        Assert.Equal(4, hold.Peak);
        Assert.Equal(10, hold.Total);
        Assert.Equal(10, readyAtReport.Count);
        Assert.All(readyAtReport.Select((ready, k) => (ready, k)), report => Assert.True(report.ready >= report.k + 1, $"report {report.k}: {report.ready} ready"));
        Assert.All(puuids, p => Assert.Equal(ReadyFromSgp, book.Get(p)));
        Assert.Null(book.Get("unknown"));
    }

    [Fact]
    public async Task A_failing_change_handler_does_not_stop_the_other_players()
    {
        var logs = new List<string>();
        var time = new FakeTimeProvider(Now);
        using var sgp = FakeSgp.Answering(_ => Page([]));
        using var history = new MatchHistory(Client(), sgp, time);
        var book = new RatingBook(history, time, line =>
        {
            lock (logs) logs.Add(line);
        });
        List<string> puuids = [.. Enumerable.Range(0, 10).Select(i => $"p{i}")];

        // Every player still loads; the handler's failure is logged by type.
        await book.LoadAsync(puuids, () => throw new InvalidOperationException("handler failed"), Ct);
        Assert.All(puuids, p => Assert.Equal(ReadyFromSgp, book.Get(p)));
        Assert.Equal(10, logs.Count);
        Assert.All(logs, line => Assert.Equal("ratings: change handler failed (InvalidOperationException)", line));
    }

    [Fact]
    public async Task A_cancelled_load_keeps_what_the_players_had()
    {
        var logs = new List<string>();
        var time = new FakeTimeProvider(Now);
        using var sgp = FakeSgp.Answering(_ => Page([]));
        using var history = new MatchHistory(Client(), sgp, time);
        var book = new RatingBook(history, time, line =>
        {
            lock (logs) logs.Add(line);
        });
        await book.LoadAsync([A], null, Ct);
        time.Advance(RatingBook.Ttl);

        // A stale rating stays; players never loaded, also those queued behind the first four, have no entry. Nothing is logged.
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();
        List<string> others = [.. Enumerable.Range(0, 6).Select(i => $"p{i}")];
        await book.LoadAsync([A, .. others], null, cancelled.Token);
        Assert.Equal(ReadyFromSgp, book.Get(A));
        Assert.All(others, p => Assert.Null(book.Get(p)));
        Assert.Empty(logs);
        Assert.Equal(1, sgp.ReadsOf(A));

        // They are all still due: the next load reads each.
        await book.LoadAsync([A, .. others], null, Ct);
        Assert.Equal(2, sgp.ReadsOf(A));
        Assert.All(others, p => Assert.Equal(ReadyFromSgp, book.Get(p)));
    }

    [Fact]
    public async Task A_load_that_starts_while_a_cancelled_load_runs_takes_the_player_over()
    {
        var time = new FakeTimeProvider(Now);
        var lcu = Client();
        lcu.Get(LcuPaths.MatchList(A), Listing());
        var hold = new Hold();
        using var sgp = new FakeSgp(_ => hold.Run(() => Page([])));
        using var history = new MatchHistory(lcu, sgp, time);
        var book = new RatingBook(history, time);

        // The first load waits at the match server when its token is cancelled.
        using var first = new CancellationTokenSource();
        var firstLoad = book.LoadAsync([A], null, first.Token);
        await hold.ExactlyAsync(1);
        await first.CancelAsync();

        // A second load reads A again (the match server now refuses, so from the client history), and its rating stays
        // after the first load returns.
        sgp.Respond = _ => Task.FromResult(Status(HttpStatusCode.Forbidden));
        await book.LoadAsync([A], null, Ct).WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(ReadyFromClient, book.Get(A));
        hold.Release();
        await firstLoad.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(ReadyFromClient, book.Get(A));
        Assert.Equal(1, lcu.Calls.Count(c => c.Path == LcuPaths.MatchList(A)));
    }

    [Fact]
    public async Task A_game_shared_by_two_players_is_read_once()
    {
        const string me = "me", other = "other";
        var lcu = Client();
        lcu.Get(LcuPaths.MatchList(me), Listing(Listed(1), Listed(2)));
        lcu.Get(LcuPaths.MatchList(other), Listing(Listed(1), Listed(3)));
        var failGame2 = true;
        var reads = new List<long>();
        var hold = new Hold();
        // A player reads game 2 or 3 right after asking for game 1.
        using var asked = new SemaphoreSlim(0);
        foreach (var id in new long[] { 1, 2, 3 })
        {
            lcu.Route(HttpMethod.Get, LcuPaths.MatchGame(id), _ =>
            {
                lock (reads) reads.Add(id);
                if (id == 1) return hold.Run(() => Response(ClientDetail(id, me, other)));
                asked.Release();
                return Task.FromResult(id == 2 && failGame2 ? new LcuResponse(500, []) : Response(ClientDetail(id, me, other)));
            });
        }
        using var sgp = FakeSgp.Answering(_ => Status(HttpStatusCode.Forbidden));
        var time = new FakeTimeProvider(Now);
        using var history = new MatchHistory(lcu, sgp, time);
        var book = new RatingBook(history, time);

        // Game 1's read is held until both players have asked for it: the one read in flight serves both.
        var load = book.LoadAsync([me, other], null, Ct);
        for (var i = 0; i < 2; i++) Assert.True(await asked.WaitAsync(TimeSpan.FromSeconds(5), Ct), $"Only {i} of 2 players asked for game 1.");
        await hold.ExactlyAsync(1);
        hold.Release();
        await load;

        Assert.Equal(1, hold.Total);
        Assert.Equal([1L, 2L, 3L], reads.Order());
        // Each rating comes from the games read for that player: game 2 failed, so "me" has game 1 only.
        var expected = Rating.PlayerRating([MatchHistory.FromClientGame(ClientDetail(1, me, other))], me).Rating;
        Assert.Equal(new RatingEntry(RatingState.Ready, expected, "client"), book.Get(me));
        Assert.Equal(RatingState.Ready, book.Get(other)!.State);

        // After the ttl, only the game that failed is read again.
        time.Advance(RatingBook.Ttl);
        failGame2 = false;
        lock (reads) reads.Clear();
        await book.LoadAsync([me, other], null, Ct);
        Assert.Equal([2L], reads);
    }
}
