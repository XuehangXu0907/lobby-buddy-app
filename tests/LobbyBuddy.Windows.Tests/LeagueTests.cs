using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Session;
using LobbyBuddy.Windows.League;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Windows.Tests;

public class LeagueTests
{
    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            return Task.FromResult(respond(request));
        }
    }

    private sealed class ThrowingHandler : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            => throw new HttpRequestException("connection refused");
    }

    private sealed class RecordingHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<(HttpMethod Method, string Uri, string? Authorization, string? ContentType, byte[]? Body)> Seen { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
            Seen.Add((request.Method, request.RequestUri!.ToString(), request.Headers.Authorization?.ToString(), request.Content?.Headers.ContentType?.ToString(), body));
            return respond(request);
        }
    }

    private sealed class Tracker : IDisposable
    {
        private volatile bool _disposed;
        public bool Disposed => _disposed;
        public void Dispose() => _disposed = true;
    }

    private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static string LiveFixture()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LobbyBuddy.slnx"))) dir = dir.Parent;
        return File.ReadAllText(Path.Combine(dir!.FullName, "tests", "fixtures", "live", "allgamedata.json"));
    }

    private static string TempDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "aa-league-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    /// <summary>Runs a link over one connection until <paramref name="until"/> holds for its log, then stops it.</summary>
    private static async Task<string[]> LinkLogAsync(LcuConnection connection, Func<string[], bool> until, CancellationToken ct)
    {
        var lines = new List<string>();
        string[] Lines() { lock (lines) return [.. lines]; }
        var connects = 0;
        var link = new ClientLink(_ => Task.FromResult(Interlocked.Increment(ref connects) == 1 ? connection : null),
            new FakeTimeProvider(), null, line => { lock (lines) lines.Add(line); });
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var run = link.RunAsync(stop.Token);
        Assert.True(SpinWait.SpinUntil(() => until(Lines()), TimeSpan.FromSeconds(5)), string.Join(" | ", Lines()));
        await stop.CancelAsync();
        await run.WaitAsync(TimeSpan.FromSeconds(5), ct);
        return Lines();
    }

    [Fact]
    public async Task Lcu_send_returns_status_and_body_with_basic_auth()
    {
        var ct = TestContext.Current.CancellationToken;
        var handler = new RecordingHandler(r => r.Method == HttpMethod.Post
            ? new HttpResponseMessage(HttpStatusCode.Conflict) { Content = new StringContent("{\"message\":\"TEAM_SIZE_LIMIT\"}") }
            : Json("{\"partyId\":\"p1\"}"));
        using var lcu = new LcuClient(5555, "tok-en", handler);

        var posted = await lcu.SendAsync(HttpMethod.Post, "/lol-chat/v1/conversations/c1/messages", "{\"body\":\"一队\"}", ct);
        Assert.Equal(409, posted.Status);
        Assert.False(posted.Ok);
        Assert.Equal("{\"message\":\"TEAM_SIZE_LIMIT\"}", posted.Text);

        var read = await lcu.SendAsync(HttpMethod.Get, LcuPaths.Lobby, null, ct);
        Assert.True(read.Ok);
        Assert.Equal("p1", read.Json()!["partyId"]!.GetValue<string>());

        var basic = "Basic " + Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:tok-en"));
        var (method, uri, authorization, contentType, body) = handler.Seen[0];
        Assert.Equal((HttpMethod.Post, "https://127.0.0.1:5555/lol-chat/v1/conversations/c1/messages", basic, "application/json; charset=utf-8"),
            (method, uri, authorization, contentType));
        Assert.Equal(Encoding.UTF8.GetBytes("{\"body\":\"一队\"}"), body);
        Assert.Equal((HttpMethod.Get, "https://127.0.0.1:5555/lol-lobby/v2/lobby", basic, (string?)null, (byte[]?)null), handler.Seen[1]);
    }

    [Fact]
    public async Task Lcu_client_text_never_contains_the_token()
    {
        const string token = "secret-token-xyz";
        var ct = TestContext.Current.CancellationToken;
        var texts = new List<string>();

        // The client is gone: the request and the socket fail at the transport.
        using (var gone = new LcuClient(5555, token, new ThrowingHandler()))
        {
            texts.Add(gone.ToString());
            texts.Add((await Assert.ThrowsAsync<HttpRequestException>(() => gone.SendAsync(HttpMethod.Get, LcuPaths.Phase, null, ct))).ToString());
        }
        var unreachable = new LcuSocket(5555, token, new HttpMessageInvoker(new ThrowingHandler()));
        texts.Add(unreachable.ToString());
        texts.Add((await Assert.ThrowsAsync<System.Net.WebSockets.WebSocketException>(() => unreachable.RunAsync(["OnJsonApiEvent_x"], _ => Task.CompletedTask, ct))).ToString());

        // The client answers but refuses its socket: the link logs the failure and polls.
        var refused = new LcuSocket(5555, token, new HttpMessageInvoker(new FakeHandler(_ => new HttpResponseMessage(HttpStatusCode.Forbidden))));
        texts.Add((await Assert.ThrowsAsync<System.Net.WebSockets.WebSocketException>(() => refused.RunAsync(["OnJsonApiEvent_x"], _ => Task.CompletedTask, ct))).ToString());
        using (var answering = new LcuClient(5555, token, new FakeHandler(_ => Json("\"None\""))))
        {
            var log = await LinkLogAsync(new LcuConnection(answering, () => refused), l => l.Any(x => x.StartsWith("client link: polling", StringComparison.Ordinal)), ct);
            Assert.Contains("client link: polling (socket: WebSocketException)", log);
            texts.AddRange(log);
        }

        // The client answers the snapshot, then stops answering: the link reports it closed.
        var answers = 0;
        using (var closing = new LcuClient(5555, token, new FakeHandler(_ => Interlocked.Increment(ref answers) <= LcuPaths.Polled.Count
            ? Json("\"None\"")
            : throw new HttpRequestException("connection refused"))))
        {
            var log = await LinkLogAsync(new LcuConnection(closing, () => refused), l => l.Contains("client link: client closed"), ct);
            texts.AddRange(log);
        }

        var basic = Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + token));
        Assert.All(texts, text =>
        {
            Assert.DoesNotContain(token, text);
            Assert.DoesNotContain(basic, text);
        });
    }

    [Fact]
    public async Task Connector_returns_null_at_once_without_the_client_process()
    {
        var looked = false;
        var connecting = LcuConnector.ConnectAsync(() => false, () =>
        {
            looked = true;
            return null;
        }, new FakeTimeProvider(), TestContext.Current.CancellationToken);
        Assert.True(connecting.IsCompleted);
        Assert.Null(await connecting);
        Assert.False(looked);
    }

    [Fact]
    public async Task Connector_disposes_a_connection_that_arrives_after_the_timeout()
    {
        var ct = TestContext.Current.CancellationToken;
        var time = new FakeTimeProvider();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var owner = new Tracker();
        using var lcu = new LcuClient(5555, "t", new ThrowingHandler());
        try
        {
            var connecting = LcuConnector.ConnectAsync(() => true, () =>
            {
                started.Set();
                release.Wait(ct);
                return new LcuConnection(lcu, () => throw new InvalidOperationException("no socket in this test"), owner);
            }, time, ct);
            Assert.True(started.Wait(TimeSpan.FromSeconds(5), ct));

            time.Advance(LcuConnector.ConnectTimeout - TimeSpan.FromMilliseconds(1));
            Assert.False(connecting.IsCompleted);
            time.Advance(TimeSpan.FromMilliseconds(1));
            Assert.Null(await connecting.WaitAsync(TimeSpan.FromSeconds(5), ct));
            Assert.False(owner.Disposed);
        }
        finally
        {
            release.Set();
        }
        Assert.True(SpinWait.SpinUntil(() => owner.Disposed, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public void ParseCommandLine_reads_port_and_token()
        => Assert.Equal((61234, "tok-en"), LcuClient.ParseCommandLine("\"C:/x/LeagueClientUx.exe\" --app-port=61234 --remoting-auth-token=tok-en --x"));

    [Fact]
    public void ParseCommandLine_returns_null_without_both_arguments()
        => Assert.Null(LcuClient.ParseCommandLine("LeagueClientUx.exe --app-port=61234"));

    [Theory]
    [InlineData(@"D:\Games\Riot Games\League of Legends\Game\League of Legends.exe", @"D:\Games\Riot Games\League of Legends")]
    [InlineData(@"F:\LoL\game\League of Legends.exe", @"F:\LoL")]
    [InlineData(@"F:\LoL\League of Legends.exe", null)]
    [InlineData(@"League of Legends.exe", null)]
    public void Install_folder_from_the_game_executable(string exe, string? install)
        => Assert.Equal(install, LeagueInstall.FromGameExe(exe));

    [Fact]
    public async Task LiveClient_returns_snapshot()
    {
        var handler = new FakeHandler(_ => Json(LiveFixture()));
        var snap = await new LiveClientApi(handler).TryGetAsync(CancellationToken.None);
        Assert.NotNull(snap);
        Assert.Equal("Irelia", LiveClientParser.MyChampion(snap));
        Assert.Equal("https://127.0.0.1:2999/liveclientdata/allgamedata", handler.Requests[0].RequestUri!.ToString());
    }

    [Fact]
    public async Task LiveClient_returns_null_when_closed()
        => Assert.Null(await new LiveClientApi(new ThrowingHandler()).TryGetAsync(CancellationToken.None));

    [Fact]
    public async Task LiveClient_returns_null_for_garbage()
        => Assert.Null(await new LiveClientApi(new FakeHandler(_ => Json("{\"x\":1}"))).TryGetAsync(CancellationToken.None));

    [Fact]
    public async Task Cache_with_client_saves_locale_and_table_but_no_secret()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "client.json");
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/riotclient/region-locale" => Json("{\"locale\":\"ko_KR\",\"region\":\"KR\"}"),
            "/lol-game-data/assets/v1/cherry-augments.json" => Json("[{\"id\":1,\"nameTRA\":\"A\"}]"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var lcu = new LcuClient(5555, "secret-token-xyz", handler);
        var info = await new ClientInfoCache(path).RefreshAsync(lcu, null, CancellationToken.None);
        Assert.Equal("ko_KR", info!.Locale);
        Assert.Single(info.AugmentTable.AsArray());
        var saved = File.ReadAllText(path);
        Assert.DoesNotContain("secret-token-xyz", saved);
        Assert.DoesNotContain("5555", saved);
        Assert.DoesNotContain("secret-token-xyz", lcu.ToString());
        Assert.NotNull(handler.Requests[0].Headers.Authorization);
    }

    [Fact]
    public async Task Cache_returns_fresh_data_when_saving_fails()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "client.json");
        Directory.CreateDirectory(path); // the save cannot replace a folder
        var handler = new FakeHandler(r => r.RequestUri!.AbsolutePath switch
        {
            "/riotclient/region-locale" => Json("{\"locale\":\"ko_KR\"}"),
            "/lol-game-data/assets/v1/cherry-augments.json" => Json("[{\"id\":1,\"nameTRA\":\"A\"}]"),
            _ => new HttpResponseMessage(HttpStatusCode.NotFound),
        });
        using var lcu = new LcuClient(5555, "t", handler);
        var failures = new List<Exception>();
        var info = await new ClientInfoCache(path, failures.Add).RefreshAsync(lcu, null, CancellationToken.None);
        Assert.Equal("ko_KR", info!.Locale);
        Assert.Single(info.AugmentTable.AsArray());
        Assert.Single(failures);
        Assert.Empty(Directory.GetFiles(dir)); // no temporary file left behind
    }

    [Fact]
    public async Task Cache_falls_back_to_saved_file_and_yaml_locale()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "client.json");
        File.WriteAllText(path, new JsonObject
        {
            ["locale"] = "en_US",
            ["savedAt"] = DateTimeOffset.UtcNow.ToString("O"),
            ["augments"] = new JsonArray(new JsonObject { ["id"] = 1 }),
        }.ToJsonString());
        var install = Path.Combine(dir, "League");
        Directory.CreateDirectory(Path.Combine(install, "Config"));
        File.WriteAllText(Path.Combine(install, "Config", "LeagueClientSettings.yaml"), "install:\n  globals:\n    locale: \"zh_TW\"\n    locales:\n      - en_US\n");

        var info = await new ClientInfoCache(path).RefreshAsync(null, install, CancellationToken.None);
        Assert.Equal("zh_TW", info!.Locale);
        Assert.Single(info.AugmentTable.AsArray());
    }

    [Fact]
    public async Task Cache_falls_back_when_client_fails()
    {
        var dir = TempDir();
        var path = Path.Combine(dir, "client.json");
        File.WriteAllText(path, "{\"locale\":\"en_US\",\"savedAt\":\"2026-01-01T00:00:00Z\",\"augments\":[]}");
        using var lcu = new LcuClient(5555, "t", new ThrowingHandler());
        Assert.Equal("en_US", (await new ClientInfoCache(path).RefreshAsync(lcu, null, CancellationToken.None))!.Locale);
    }

    [Fact]
    public async Task Cache_returns_null_without_client_or_file()
        => Assert.Null(await new ClientInfoCache(Path.Combine(TempDir(), "client.json")).RefreshAsync(null, null, CancellationToken.None));
}
