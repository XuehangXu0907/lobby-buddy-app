using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Tests.Lcu;

namespace LobbyBuddy.Core.Tests.Lobby;

/// <summary>Riot's match-history service (SGP) for tests: each request goes to <see cref="Respond"/> and is recorded with its headers.</summary>
internal sealed class FakeSgp(Func<HttpRequestMessage, Task<HttpResponseMessage>> respond) : HttpMessageHandler
{
    public sealed record Seen(string Url, string? Authorization, string UserAgent, string Accept);

    private readonly List<Seen> _seen = [];
    private volatile Func<HttpRequestMessage, Task<HttpResponseMessage>> _respond = respond;
    private volatile bool _disposed;

    /// <summary>A service that answers each request URL at once.</summary>
    public static FakeSgp Answering(Func<string, HttpResponseMessage> answer) =>
        new(request => Task.FromResult(answer(request.RequestUri!.OriginalString)));

    public Func<HttpRequestMessage, Task<HttpResponseMessage>> Respond { get => _respond; set => _respond = value; }

    public IReadOnlyList<Seen> Requests
    {
        get { lock (_seen) return [.. _seen]; }
    }

    public bool Disposed => _disposed;

    /// <summary>The requests for <paramref name="puuid"/>'s history.</summary>
    public int ReadsOf(string puuid) => Requests.Count(r => r.Url.Contains($"/player/{puuid}/SUMMARY?", StringComparison.Ordinal));

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        lock (_seen)
        {
            _seen.Add(new Seen(request.RequestUri!.OriginalString, request.Headers.Authorization?.ToString(),
                request.Headers.UserAgent.ToString(), request.Headers.Accept.ToString()));
        }
        return _respond(request);
    }

    protected override void Dispose(bool disposing)
    {
        _disposed = true;
        base.Dispose(disposing);
    }
}

/// <summary>Holds requests until <see cref="Release"/> and counts how many are held at once.</summary>
internal sealed class Hold
{
    private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim _entered = new(0);
    private int _inside, _peak, _total;

    /// <summary>The most requests held at once.</summary>
    public int Peak => Volatile.Read(ref _peak);

    /// <summary>The requests seen so far.</summary>
    public int Total => Volatile.Read(ref _total);

    /// <summary>Waits until released, then answers.</summary>
    public async Task<T> Run<T>(Func<T> answer)
    {
        Interlocked.Increment(ref _total);
        var inside = Interlocked.Increment(ref _inside);
        int peak;
        while (inside > (peak = Volatile.Read(ref _peak)) && Interlocked.CompareExchange(ref _peak, inside, peak) != peak)
        {
        }
        _entered.Release();
        try
        {
            await _release.Task;
            return answer();
        }
        finally
        {
            Interlocked.Decrement(ref _inside);
        }
    }

    /// <summary>Waits (real time, at most 5 s) until <paramref name="count"/> requests are held, then checks that no other one starts within 300 ms.</summary>
    public async Task ExactlyAsync(int count)
    {
        var ct = TestContext.Current.CancellationToken;
        for (var i = 0; i < count; i++)
        {
            Assert.True(await _entered.WaitAsync(TimeSpan.FromSeconds(5), ct), $"Only {i} of {count} requests started.");
        }
        Assert.False(await _entered.WaitAsync(TimeSpan.FromMilliseconds(300), ct), $"More than {count} requests started.");
    }

    public void Release() => _release.TrySetResult();
}

/// <summary>Match-history data for tests, as SGP and the client send it.</summary>
internal static partial class HistoryData
{
    public const string Endpoint = "https://player-preferences-usw2.pp.sgp.pvp.net", Sgp = "https://usw2-red.pp.sgp.pvp.net";
    public const string Matched = "MATCHED_GAME", Custom = "CUSTOM_GAME";
    public const long Day = 86_400_000;

    public static readonly DateTimeOffset Now = DateTimeOffset.FromUnixTimeMilliseconds(1_765_353_600_000);

    public static long NowMs => Now.ToUnixTimeMilliseconds();

    /// <summary>A client whose entitlement token and player preferences point at the match server.</summary>
    public static FakeLcu Client(string token = "tok")
    {
        var lcu = new FakeLcu();
        lcu.Get(LcuPaths.EntitlementsToken, new { accessToken = token });
        lcu.Get(LcuPaths.PlayerPreferences, new { ServiceEndpoint = Endpoint });
        return lcu;
    }

    /// <summary>One SGP SUMMARY entry; it was created <paramref name="i"/> minutes before <see cref="Now"/> unless <paramref name="created"/> says when.</summary>
    public static JsonObject SgpGame(int i, string mode, string type = Matched, long? created = null) => new()
    {
        ["metadata"] = new JsonObject { ["matchId"] = $"m{i}" },
        ["json"] = new JsonObject
        {
            ["gameMode"] = mode,
            ["gameType"] = type,
            ["gameCreation"] = created ?? NowMs - i * 60_000L,
            ["gameDuration"] = 900,
            ["participants"] = new JsonArray(),
        },
    };

    public static HttpResponseMessage Page(IEnumerable<JsonObject> games) =>
        Answer(new JsonObject { ["games"] = new JsonArray([.. games]) });

    public static HttpResponseMessage Answer(object body) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(FakeLcu.Json(body)) };

    public static HttpResponseMessage Status(HttpStatusCode status) => new(status) { Content = new ByteArrayContent([]) };

    [GeneratedRegex("startIndex=([0-9]+)&")]
    private static partial Regex StartIndex();

    /// <summary>The startIndex of an SGP request URL.</summary>
    public static int StartOf(string url) => int.Parse(StartIndex().Match(url).Groups[1].Value, CultureInfo.InvariantCulture);

    /// <summary>A game in the client's match list.</summary>
    public static JsonObject Listed(long id, string mode = "KIWI", string? type = Matched, long? created = null)
    {
        var game = new JsonObject { ["gameId"] = id, ["gameMode"] = mode };
        if (type is not null) game["gameType"] = type;
        if (created is not null) game["gameCreation"] = created;
        return game;
    }

    /// <summary>The client's match list answer.</summary>
    public static JsonObject Listing(params IEnumerable<JsonObject> games) =>
        new() { ["games"] = new JsonObject { ["games"] = new JsonArray([.. games]) } };

    public static LcuResponse Response(object body) => new(200, FakeLcu.Json(body));

    /// <summary>A matchmade Mayhem game as the client's /lol-match-history/v1/games/&lt;id&gt; sends it; created at 1000 + id.</summary>
    public static JsonObject ClientDetail(long id, string mine = "me", string other = "other") => new()
    {
        ["gameId"] = id,
        ["gameMode"] = "KIWI",
        ["gameType"] = Matched,
        ["gameCreation"] = 1000 + id,
        ["gameDuration"] = 900,
        ["participants"] = new JsonArray(
            new JsonObject
            {
                ["participantId"] = 1, ["teamId"] = 100, ["championId"] = 64,
                ["stats"] = new JsonObject
                {
                    ["win"] = true, ["kills"] = 5, ["deaths"] = 2, ["assists"] = 3, ["totalDamageDealtToChampions"] = 1000,
                    ["damageDealtToTurrets"] = 70, ["totalMinionsKilled"] = 9,
                },
            },
            new JsonObject
            {
                ["participantId"] = 2, ["teamId"] = 200,
                ["stats"] = new JsonObject { ["win"] = false, ["kills"] = 1, ["assists"] = 1 },
            }),
        ["participantIdentities"] = new JsonArray(
            new JsonObject { ["participantId"] = 1, ["player"] = new JsonObject { ["puuid"] = mine } },
            new JsonObject { ["participantId"] = 2, ["player"] = new JsonObject { ["puuid"] = other } }),
    };

    /// <summary>A custom game with <paramref name="players"/> players g&lt;id&gt;p1..: the first two on team 100, the rest on team 200.</summary>
    public static JsonObject CustomDetail(long id, long? at, int players = 4)
    {
        var participants = new JsonArray();
        var identities = new JsonArray();
        for (var n = 1; n <= players; n++)
        {
            participants.Add(new JsonObject { ["participantId"] = n, ["teamId"] = n <= 2 ? 100 : 200, ["stats"] = new JsonObject() });
            identities.Add(new JsonObject { ["participantId"] = n, ["player"] = new JsonObject { ["puuid"] = $"g{id}p{n}" } });
        }
        var game = new JsonObject { ["gameId"] = id, ["gameMode"] = "KIWI" };
        if (at is not null) game["gameCreation"] = at;
        game["participants"] = participants;
        game["participantIdentities"] = identities;
        return game;
    }
}
