using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Rates;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Rates;

public sealed class ChampionRatesTests : IDisposable
{
    // 2026-12-11 10:00 at UTC+8: local midnight is 16:00 UTC.
    private static readonly DateTimeOffset Start = new(2026, 12, 11, 2, 0, 0, TimeSpan.Zero);
    private static readonly TimeZoneInfo China = TimeZoneInfo.CreateCustomTimeZone("test+8", TimeSpan.FromHours(8), "test+8", "test+8");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "lb-rates-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _clock = new(Start);
    private readonly FakeServer _server = new();

    public ChampionRatesTests() => _clock.SetLocalTimeZone(China);

    public void Dispose()
    {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
    }

    /// <summary>A synthetic file in the plugin's format: ids 1..count, id 99 at 52.4 % with a 2.2 % pick rate.</summary>
    private static string File(int count = 120, string patch = "16.23", Action<JsonObject>? change = null)
    {
        var champions = new JsonObject();
        for (var id = 1; id <= count; id++)
            champions[id.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject { ["win"] = 50.0, ["pick"] = 1.0 };
        if (count >= 99) champions["99"] = new JsonObject { ["win"] = 52.4, ["pick"] = 2.2 };
        change?.Invoke(champions);
        return new JsonObject
        {
            ["source"] = "test", ["credit"] = "数据来源：Test（example.com）", ["url"] = "https://example.com/", ["patch"] = patch,
            ["date"] = "2026-12-09", ["buildId"] = "x", ["note"] = "synthetic", ["champions"] = champions,
        }.ToJsonString();
    }

    private ChampionRatesFeed Feed() => new(_folder, _clock, _server);

    [Fact]
    public void Parse_reads_rates_by_numeric_id()
    {
        var rates = ChampionRates.Parse(File())!;
        Assert.Equal(52.4, rates.Champions[99].Win);
        Assert.Equal(2.2, rates.Champions[99].Pick);
        Assert.Equal(50.0, rates.Champions[1].Win);
        Assert.Equal(120, rates.Champions.Count);
        Assert.Equal("16.23", rates.Patch);
        Assert.Equal("2026-12-09", rates.Date);
        Assert.Equal("数据来源：Test（example.com）", rates.Credit);
    }

    [Fact]
    public void Parse_reads_the_table_the_mirror_computes_from_resg()
    {
        // The layout of lobby-buddy-data's winrates.py since 2026-12-11: one line per field and per champion,
        // no buildId, plus collectedAt and games. Synthetic numbers.
        var rows = string.Join(",\n", Enumerable.Range(1, 150).Select(id => $"    \"{id}\": {{\"win\":50.0,\"pick\":6.7}}"));
        var text = "{\n  \"source\": \"resg.top\",\n  \"credit\": \"数据来源：resg.top\",\n  \"url\": \"https://resg.top/\",\n" +
                   "  \"patch\": \"16.24\",\n  \"date\": \"2026-12-11\",\n  \"collectedAt\": \"2026-12-11T10:31:50.080Z\",\n" +
                   "  \"games\": 150000,\n  \"note\": \"synthetic\",\n  \"champions\": {\n" + rows + "\n  }\n}\n";
        var rates = ChampionRates.Parse(text)!;
        Assert.Equal(150, rates.Champions.Count);
        Assert.Equal(new ChampionRate(50.0, 6.7), rates.Champions[150]);
        Assert.Equal(("16.24", "2026-12-11", "数据来源：resg.top"), (rates.Patch, rates.Date, rates.Credit));
    }

    [Fact]
    public void Parse_rejects_a_file_with_fewer_than_100_usable_champions()
    {
        Assert.NotNull(ChampionRates.Parse(File(count: 100)));
        Assert.Null(ChampionRates.Parse(File(count: 99)));
        // 99 good entries and bad ones that do not count.
        Assert.Null(ChampionRates.Parse(File(count: 99, change: c =>
        {
            c["abc"] = new JsonObject { ["win"] = 50.0, ["pick"] = 1.0 };
            c["0"] = new JsonObject { ["win"] = 50.0, ["pick"] = 1.0 };
            c["-3"] = new JsonObject { ["win"] = 50.0, ["pick"] = 1.0 };
            c["500"] = new JsonObject { ["win"] = "50", ["pick"] = 1.0 };
            c["501"] = new JsonObject { ["pick"] = 1.0 };
            c["502"] = new JsonArray(50.0, 1.0);
        })));
    }

    [Fact]
    public void Parse_skips_bad_entries_and_never_throws()
    {
        var rates = ChampionRates.Parse(File(change: c =>
        {
            c["7"] = new JsonObject { ["win"] = "50", ["pick"] = 1.0 };
            c["8"] = new JsonObject { ["win"] = 150.0, ["pick"] = 1.0 };
            c["9"] = null;
        }))!;
        Assert.False(rates.Champions.ContainsKey(7));
        Assert.False(rates.Champions.ContainsKey(8));
        Assert.False(rates.Champions.ContainsKey(9));
        Assert.True(rates.Champions.ContainsKey(10));

        foreach (var bad in new[] { "", "not json", "[]", "null", """{"champions":[]}""", """{"champions":{}}""", "{\"champions\":" })
            Assert.Null(ChampionRates.Parse(bad));
        // Text fields that are not strings are read as empty, not thrown on.
        var odd = JsonNode.Parse(File())!.AsObject();
        odd["patch"] = 16;
        odd["credit"] = null;
        var parsed = ChampionRates.Parse(odd.ToJsonString())!;
        Assert.Equal("", parsed.Patch);
        Assert.Equal("", parsed.Credit);
    }

    [Fact]
    public async Task Refresh_fetches_once_per_local_day()
    {
        _server.Body = File();
        using var feed = Feed();
        var changes = 0;
        feed.Changed += () => changes++;
        Assert.Null(feed.Current);

        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);
        Assert.Equal(52.4, feed.Current!.Champions[99].Win);
        Assert.Equal(1, changes);
        Assert.Equal(ChampionRatesFeed.Source, _server.LastUri);
        Assert.Equal("https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/winrates.json", _server.LastUri!.AbsoluteUri);
        Assert.StartsWith("LobbyBuddy/", _server.LastUserAgent);

        // Later the same local day: no request.
        _clock.Advance(TimeSpan.FromHours(13));   // 23:00 local
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);

        // After local midnight: the next fetch.
        _clock.Advance(TimeSpan.FromHours(1) + TimeSpan.FromMinutes(1));
        _server.Body = File(patch: "16.24");
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, _server.Requests);
        Assert.Equal("16.24", feed.Current!.Patch);
        Assert.Equal(2, changes);
    }

    [Fact]
    public async Task A_failed_fetch_is_tried_again_after_an_hour()
    {
        _server.Status = HttpStatusCode.InternalServerError;
        using var feed = Feed();
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);
        Assert.Null(feed.Current);

        _clock.Advance(TimeSpan.FromMinutes(59));
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);

        _clock.Advance(TimeSpan.FromMinutes(1));
        _server.Status = HttpStatusCode.OK;
        _server.Body = File();
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, _server.Requests);
        Assert.NotNull(feed.Current);

        // A thrown request counts as a failure too.
        _clock.Advance(TimeSpan.FromDays(1));
        _server.Throw = true;
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(3, _server.Requests);
        Assert.NotNull(feed.Current);
        _clock.Advance(TimeSpan.FromMinutes(30));
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(3, _server.Requests);
    }

    [Fact]
    public async Task A_bad_or_oversized_body_keeps_the_last_good_rates()
    {
        _server.Body = File();
        using var feed = Feed();
        await feed.RefreshAsync(CancellationToken.None);
        var good = feed.Current;
        var changes = 0;
        feed.Changed += () => changes++;

        foreach (var body in new[] { "not json", File(count: 50), File() + new string(' ', ChampionRatesFeed.MaxBytes) })
        {
            _clock.Advance(TimeSpan.FromDays(1));
            _server.Body = body;
            await feed.RefreshAsync(CancellationToken.None);
            Assert.Same(good, feed.Current);
        }
        Assert.Equal(0, changes);
        Assert.Equal(4, _server.Requests);

        // The cache still holds the good file.
        using var next = Feed();
        Assert.Equal(52.4, next.Current!.Champions[99].Win);
    }

    [Fact]
    public async Task The_cache_is_used_at_start_and_counts_as_todays_fetch()
    {
        _server.Body = File();
        using (var first = Feed()) await first.RefreshAsync(CancellationToken.None);
        Assert.True(System.IO.File.Exists(Path.Combine(_folder, ChampionRatesFeed.CacheFileName)));

        using var feed = Feed();
        Assert.Equal(52.4, feed.Current!.Champions[99].Win);
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);

        // The next day the cached rates stay until the new file lands.
        _clock.Advance(TimeSpan.FromDays(1));
        _server.Status = HttpStatusCode.NotFound;
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, _server.Requests);
        Assert.Equal(52.4, feed.Current!.Champions[99].Win);
    }

    [Fact]
    public void A_broken_cache_is_ignored()
    {
        Directory.CreateDirectory(_folder);
        foreach (var text in new[] { "garbage", "{}", JsonSerializer.Serialize(new { fetchedUtc = "x", body = File() }),
            JsonSerializer.Serialize(new { fetchedUtc = Start, body = "not json" }) })
        {
            System.IO.File.WriteAllText(Path.Combine(_folder, ChampionRatesFeed.CacheFileName), text);
            using var feed = Feed();
            Assert.Null(feed.Current);
        }
    }

    [Fact]
    public async Task A_body_that_stalls_fails_at_the_timeout_and_is_tried_again_later()
    {
        _server.Body = File();
        _server.Stall = true;
        using var feed = Feed();
        var stalled = feed.RefreshAsync(CancellationToken.None);
        Assert.False(stalled.IsCompleted);
        _clock.Advance(ChampionRatesFeed.Timeout);
        await stalled.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Null(feed.Current);

        // The failure counts as one: an hour later the next refresh asks again.
        _server.Stall = false;
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(1, _server.Requests);
        _clock.Advance(ChampionRatesFeed.RetryAfter);
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Equal(2, _server.Requests);
        Assert.NotNull(feed.Current);
    }

    [Fact]
    public async Task A_body_without_a_length_is_still_capped()
    {
        _server.Body = File() + new string(' ', ChampionRatesFeed.MaxBytes);
        _server.NoLength = true;
        using var feed = Feed();
        await feed.RefreshAsync(CancellationToken.None);
        Assert.Null(feed.Current);

        // The same file at its own size is read.
        _clock.Advance(ChampionRatesFeed.RetryAfter);
        _server.Body = File();
        await feed.RefreshAsync(CancellationToken.None);
        Assert.NotNull(feed.Current);
    }

    [Fact]
    public async Task One_fetch_at_a_time()
    {
        _server.Body = File();
        _server.Gate = new TaskCompletionSource();
        using var feed = Feed();
        var first = feed.RefreshAsync(CancellationToken.None);
        await feed.RefreshAsync(CancellationToken.None);
        _server.Gate.SetResult();
        await first;
        Assert.Equal(1, _server.Requests);
    }

    /// <summary>Answers every request with <see cref="Body"/> and <see cref="Status"/>; never the network.</summary>
    private sealed class FakeServer : HttpMessageHandler
    {
        public string Body { get; set; } = "";
        public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
        public bool Throw { get; set; }
        public TaskCompletionSource? Gate { get; set; }
        /// <summary>Sends the headers, then a body that never arrives.</summary>
        public bool Stall { get; set; }
        /// <summary>Sends the body without a Content-Length.</summary>
        public bool NoLength { get; set; }
        public int Requests { get; private set; }
        public Uri? LastUri { get; private set; }
        public string? LastUserAgent { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            LastUri = request.RequestUri;
            LastUserAgent = request.Headers.UserAgent.ToString();
            if (Gate is { } gate) await gate.Task;
            if (Throw) throw new HttpRequestException("down");
            HttpContent content = Stall ? new StreamContent(new StallingStream())
                : NoLength ? new UnsizedContent(Encoding.UTF8.GetBytes(Body))
                : new StringContent(Body, Encoding.UTF8, "text/plain");
            return new HttpResponseMessage(Status) { Content = content };
        }
    }

    private sealed class StallingStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => 0; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
    }

    private sealed class UnsizedContent(byte[] body) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, System.Net.TransportContext? context) =>
            stream.WriteAsync(body, 0, body.Length);

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }
}
