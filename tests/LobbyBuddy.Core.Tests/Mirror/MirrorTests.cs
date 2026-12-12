using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Mirror;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Mirror;

public sealed class MirrorTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aa-mirror-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(Now);

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    // ---- fixtures -------------------------------------------------------------------------------------------

    private static string Module(string json) => "export default " + json + ";";

    private static byte[] Pack(IDictionary<string, string> entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
            foreach (var (name, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        return ms.ToArray();
    }

    private static string Sha(byte[] data) => Convert.ToHexStringLower(SHA256.HashData(data));

    private static string Iso(DateTimeOffset t) => t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'");

    private sealed record Asset(string Name, byte[] Data)
    {
        public MirrorAsset Info => new(Name, Data.Length, Sha(Data));
    }

    private static Asset Zip(string version, string marker)
        => new($"resg-{version}.zip", Pack(new Dictionary<string, string>
        {
            [$"api/v1/versions/{version}/champions.js"] = Module($"{{\"items\":[{{\"id\":39,\"alias\":\"Irelia\",\"tm\":{marker.Length}}}]}}"),
            [$"api/v1/versions/{version}/augments.js"] = Module("{\"items\":[{\"id\":1}]}"),
            [$"api/v1/versions/{version}/champions/39.js"] = Module($"{{\"marker\":\"{marker}\"}}"),
        }));

    private static readonly string VersionsText = Module("[{\"version\":\"16.24\",\"collectedAt\":\"2026-12-10T10:35:07.148Z\"},{\"version\":\"16.23\",\"collectedAt\":\"2026-12-08T19:06:07.208Z\"}]");

    private static string ManifestText(DateTimeOffset checkedAt, Asset versions, params (string Version, Asset Zip, int[] Missing)[] zips)
        => new MirrorManifest(1, checkedAt, versions.Info, zips.Select((z, i) => new MirrorVersion(
            z.Version, new DateTimeOffset(2026, 12, 10 - 2 * i, 10, 0, 0, TimeSpan.Zero), z.Zip.Name, z.Zip.Data.Length, Sha(z.Zip.Data), z.Missing)).ToList()).ToJson();

    /// <summary>Serves release assets by name; counts requests per name.</summary>
    private sealed class FakeGitHub : HttpMessageHandler
    {
        public Dictionary<string, Func<HttpResponseMessage>> Routes { get; } = new();
        /// <summary>Assets served by the redirect target host.</summary>
        public Dictionary<string, Func<HttpResponseMessage>> Cdn { get; } = new();
        public List<HttpRequestMessage> Requests { get; } = new();
        public List<string> Names => Requests.Select(r => r.RequestUri!.Segments[^1]).ToList();

        public void Serve(string name, byte[] data) => Routes[name] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        public void Serve(string name, string text) => Serve(name, Encoding.UTF8.GetBytes(text));

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            var name = request.RequestUri!.Segments[^1];
            var routes = request.RequestUri.Host switch { "github.com" => Routes, "objects.githubusercontent.com" => Cdn, _ => null };
            return Task.FromResult(routes is not null && routes.TryGetValue(name, out var respond) ? respond() : new HttpResponseMessage(HttpStatusCode.NotFound));
        }
    }

    private static FakeGitHub Publish(Asset versions, string manifest, params Asset[] zips)
    {
        var gh = new FakeGitHub();
        gh.Serve("manifest.json", manifest);
        gh.Serve(versions.Name, versions.Data);
        foreach (var z in zips) gh.Serve(z.Name, z.Data);
        return gh;
    }

    private static Asset VersionsAsset() => new("versions.js", Encoding.UTF8.GetBytes(VersionsText));

    private MirrorSync NewSync(MirrorFolder folder, HttpMessageHandler gh) => new(folder, gh, _time);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // ---- manifest -------------------------------------------------------------------------------------------

    /// <summary>The manifest text with <paramref name="firstSeen"/> set on its first version, as the job writes it.</summary>
    private static string WithFirstSeen(string manifest, string firstSeen)
    {
        var root = System.Text.Json.Nodes.JsonNode.Parse(manifest)!;
        root["versions"]![0]!["firstSeenAt"] = firstSeen;
        return root.ToJsonString();
    }

    [Fact]
    public void Manifest_keeps_when_a_version_was_first_seen()
    {
        var text = ManifestText(Now, VersionsAsset(), ("16.24", Zip("16.24", "a"), []));
        Assert.Null(MirrorManifest.Parse(text).Versions[0].FirstSeenAt);
        Assert.DoesNotContain("firstSeenAt", text);

        var seen = MirrorManifest.Parse(WithFirstSeen(text, "2026-12-09T02:07:00Z"));
        Assert.Equal(new DateTimeOffset(2026, 12, 9, 2, 7, 0, TimeSpan.Zero), seen.Versions[0].FirstSeenAt);
        Assert.Equal(seen.Versions[0].FirstSeenAt, MirrorManifest.Parse(seen.ToJson()).Versions[0].FirstSeenAt);
    }

    [Fact]
    public void Manifest_round_trips_and_rejects_bad_json()
    {
        var z = Zip("16.24", "a");
        var manifest = MirrorManifest.Parse(ManifestText(Now, VersionsAsset(), ("16.24", z, [12, 99])));
        Assert.Equal(1, manifest.Schema);
        Assert.Equal(Now, manifest.CheckedAt);
        Assert.Equal("versions.js", manifest.VersionsFile!.Asset);
        var v = Assert.Single(manifest.Versions);
        Assert.Equal(new[] { 12, 99 }, v.Missing);
        Assert.Equal(Sha(z.Data), v.Sha256);

        var again = MirrorManifest.Parse(manifest.ToJson());
        Assert.Equal(manifest.CheckedAt, again.CheckedAt);
        Assert.Equal(manifest.Versions[0].CollectedAt, again.Versions[0].CollectedAt);
        Assert.Equal(manifest.ToJson(), again.ToJson());

        // The job's own output format, and the committed placeholder.
        var job = MirrorManifest.Parse("{\"schema\":1,\"checkedAt\":\"2026-12-10T02:07:00Z\",\"source\":\"https://cdn.resg.top/\",\"versionsFile\":{\"asset\":\"versions.js\",\"size\":5,\"sha256\":\"" + new string('a', 64) + "\"},\"versions\":[]}");
        Assert.Equal(new DateTimeOffset(2026, 12, 10, 2, 7, 0, TimeSpan.Zero), job.CheckedAt);
        var blank = MirrorManifest.Parse("{\"schema\":1,\"checkedAt\":null,\"source\":\"https://cdn.resg.top/\",\"versionsFile\":null,\"versions\":[]}");
        Assert.Null(blank.CheckedAt);
        Assert.Null(blank.VersionsFile);
        Assert.Empty(blank.Versions);

        Assert.Throws<FormatException>(() => MirrorManifest.Parse("not json"));
        Assert.Throws<FormatException>(() => MirrorManifest.Parse("[]"));
        Assert.Throws<FormatException>(() => MirrorManifest.Parse("{\"schema\":2,\"versions\":[]}"));
        Assert.Throws<FormatException>(() => MirrorManifest.Parse("{\"schema\":1,\"versions\":[{\"version\":\"16.24\"}]}"));
        Assert.Throws<FormatException>(() => MirrorManifest.Parse(ManifestText(Now, VersionsAsset(), ("16.24", z, [])).Replace("resg-16.24.zip", "../evil.zip")));
    }

    // ---- sync -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Sync_downloads_manifest_then_changed_zips_only()
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "new24");
        var z23 = Zip("16.23", "old23");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z24, []), ("16.23", z23, [])), z24, z23);
        var folder = new MirrorFolder(_dir);
        var first = await NewSync(folder, gh).SyncAsync(Ct);
        Assert.True(first.Ok, first.Error);
        Assert.Equal(3, first.Updated.Count);
        Assert.Equal("manifest.json", gh.Names[0]);
        Assert.True(folder.TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("new24", text);

        // Only 16.24 changes; the unchanged zip and versions.js are not requested again.
        var z24b = Zip("16.24", "newer24");
        var gh2 = Publish(versions, ManifestText(Now, versions, ("16.24", z24b, []), ("16.23", z23, [])), z24b, z23);
        var second = await NewSync(new MirrorFolder(_dir), gh2).SyncAsync(Ct);
        Assert.True(second.Ok, second.Error);
        Assert.Equal(new[] { "manifest.json", "resg-16.24.zip" }, gh2.Names);
        Assert.Equal(new[] { "resg-16.24.zip" }, second.Updated);

        // Nothing changed: only the manifest is fetched, and it is still saved (checkedAt moves).
        var gh3 = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", z24b, []), ("16.23", z23, [])), z24b, z23);
        var f3 = new MirrorFolder(_dir);
        var third = await NewSync(f3, gh3).SyncAsync(Ct);
        Assert.True(third.Ok, third.Error);
        Assert.Equal(new[] { "manifest.json" }, gh3.Names);
        Assert.Empty(third.Updated);
        Assert.Equal(Now.AddDays(1), f3.Manifest!.CheckedAt);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
    }

    [Fact]
    public async Task Sync_follows_a_redirect_to_another_host()
    {
        var versions = VersionsAsset();
        var z = Zip("16.24", "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z, [])), z);
        gh.Cdn["resg-16.24.zip"] = gh.Routes["resg-16.24.zip"];
        gh.Routes["resg-16.24.zip"] = () => new HttpResponseMessage(HttpStatusCode.Found)
        {
            Headers = { Location = new Uri("https://objects.githubusercontent.com/github-production-release-asset/resg-16.24.zip?sig=1") },
        };
        var folder = new MirrorFolder(_dir);
        var result = await NewSync(folder, gh).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        Assert.Contains(gh.Requests, r => r.RequestUri!.Host == "objects.githubusercontent.com");
        Assert.True(folder.TryRead("api/v1/versions/16.24/champions/39.js", out _));
    }

    [Fact]
    public async Task Sync_keeps_previous_files_when_a_zip_hash_mismatches()
    {
        var versions = VersionsAsset();
        var old = Zip("16.24", "old");
        var folder = new MirrorFolder(_dir);
        Assert.True((await NewSync(folder, Publish(versions, ManifestText(Now, versions, ("16.24", old, [])), old)).SyncAsync(Ct)).Ok);

        // The publish window: the manifest already names the new zip, but the asset still has other bytes.
        var announced = Zip("16.24", "newer");
        var stale = Zip("16.24", "other");
        var gh = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", announced, [])), stale);
        var result = await NewSync(folder, gh).SyncAsync(Ct);
        Assert.False(result.Ok);
        Assert.False(string.IsNullOrEmpty(result.Error));
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
        Assert.Equal(Now, folder.Manifest!.CheckedAt);
        var reopened = new MirrorFolder(_dir);
        Assert.True(reopened.TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("old", text);

        // A 404 for the asset is the same transient failure.
        var gh404 = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", announced, [])));
        var r404 = await NewSync(reopened, gh404).SyncAsync(Ct);
        Assert.False(r404.Ok);
        Assert.NotNull(r404.Error);
        Assert.True(reopened.TryRead("api/v1/versions/16.24/champions/39.js", out text));
        Assert.Contains("old", text);
    }

    private sealed class DroppingStream(byte[] data) : Stream
    {
        private int _pos;
        public override int Read(byte[] buffer, int offset, int count)
        {
            if (_pos >= data.Length / 2) throw new IOException("connection reset");
            var n = Math.Min(count, Math.Min(data.Length / 2 - _pos, 16));
            Array.Copy(data, _pos, buffer, offset, n);
            _pos += n;
            return n;
        }
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Sync_keeps_previous_files_when_the_connection_drops_midway()
    {
        var versions = VersionsAsset();
        var old = Zip("16.24", "old");
        var folder = new MirrorFolder(_dir);
        Assert.True((await NewSync(folder, Publish(versions, ManifestText(Now, versions, ("16.24", old, [])), old)).SyncAsync(Ct)).Ok);

        var next = Zip("16.24", "next-with-more-bytes");
        var gh = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", next, [])), next);
        gh.Routes["resg-16.24.zip"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppingStream(next.Data)) };
        var result = await NewSync(folder, gh).SyncAsync(Ct);
        Assert.False(result.Ok);
        Assert.NotNull(result.Error);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
        Assert.True(new MirrorFolder(_dir).TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("old", text);
    }

    [Fact]
    public async Task Sync_deletes_dropped_versions_only_after_saving_the_new_manifest()
    {
        var versions = VersionsAsset();
        var z23 = Zip("16.23", "a");
        var z24 = Zip("16.24", "b");
        var folder = new MirrorFolder(_dir);
        Assert.True((await NewSync(folder, Publish(versions, ManifestText(Now, versions, ("16.24", z24, []), ("16.23", z23, [])), z24, z23)).SyncAsync(Ct)).Ok);
        Assert.True(File.Exists(Path.Combine(_dir, "resg-16.23.zip")));

        // The new manifest drops 16.23 but its new zip fails: nothing is deleted.
        var z25 = Zip("16.25", "c");
        var bad = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.25", z25, []), ("16.24", z24, [])), Zip("16.25", "wrong"), z24);
        Assert.False((await NewSync(folder, bad).SyncAsync(Ct)).Ok);
        Assert.True(File.Exists(Path.Combine(_dir, "resg-16.23.zip")));
        Assert.Equal("16.24", folder.Manifest!.Versions[0].Version);

        var good = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.25", z25, []), ("16.24", z24, [])), z25, z24);
        var result = await NewSync(folder, good).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        Assert.False(File.Exists(Path.Combine(_dir, "resg-16.23.zip")));
        Assert.True(File.Exists(Path.Combine(_dir, "resg-16.25.zip")));
        Assert.Equal("16.25", new MirrorFolder(_dir).Manifest!.Versions[0].Version);
        Assert.False(folder.TryRead("api/v1/versions/16.23/champions.js", out _));
    }

    [Fact]
    public async Task Sync_sweeps_leftover_parts_and_unnamed_zips_but_keeps_named_ones()
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "b");
        var folder = new MirrorFolder(_dir);
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z24, [])), z24);
        Assert.True((await NewSync(folder, gh).SyncAsync(Ct)).Ok);

        // Residue: a crashed download, an orphan zip no manifest names, and an unrelated file.
        File.WriteAllText(Path.Combine(_dir, "resg-16.99.zip.part"), "x");
        File.WriteAllText(Path.Combine(_dir, "versions.js.part"), "x");
        File.WriteAllText(Path.Combine(_dir, "resg-16.22.zip"), "x");
        File.WriteAllText(Path.Combine(_dir, "notes.txt"), "x");

        // A sync that fails before it has a manifest removes the orphan zip only: a part may belong to the new manifest.
        var failing = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", z24, [])));
        failing.Routes.Remove("manifest.json");
        Assert.False((await NewSync(new MirrorFolder(_dir), failing).SyncAsync(Ct)).Ok);
        Assert.False(File.Exists(Path.Combine(_dir, "resg-16.22.zip")));
        Assert.True(File.Exists(Path.Combine(_dir, "resg-16.99.zip.part")));

        // The next sync that reads a manifest drops the parts it does not name, and finishes with none left.
        var again = Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", z24, [])), z24);
        Assert.True((await NewSync(new MirrorFolder(_dir), again).SyncAsync(Ct)).Ok);
        Assert.Equal(new[] { "manifest.json", "notes.txt", "resg-16.24.zip", "versions.js" },
            Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToArray());
        Assert.True(new MirrorFolder(_dir).TryRead("api/v1/versions/16.24/champions/39.js", out _));
    }

    [Fact]
    public async Task Sync_does_not_fail_when_an_orphan_cannot_be_deleted()
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "b");
        var folder = new MirrorFolder(_dir);
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z24, [])), z24);
        Assert.True((await NewSync(folder, gh).SyncAsync(Ct)).Ok);

        var locked = Path.Combine(_dir, "resg-16.22.zip");
        File.WriteAllText(locked, "x");
        File.WriteAllText(Path.Combine(_dir, "resg-16.21.zip.part"), "x");
        using (new FileStream(locked, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var result = await NewSync(folder, Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", z24, [])), z24)).SyncAsync(Ct);
            Assert.True(result.Ok, result.Error);
            Assert.True(File.Exists(locked));
            Assert.False(File.Exists(Path.Combine(_dir, "resg-16.21.zip.part")));
        }
        Assert.True((await NewSync(folder, Publish(versions, ManifestText(Now.AddDays(1), versions, ("16.24", z24, [])), z24)).SyncAsync(Ct)).Ok);
        Assert.False(File.Exists(locked)); // the next sync removes it once it is free
    }

    [Fact]
    public async Task A_verified_part_survives_a_failed_sync_and_is_reused()
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "new24");
        var z23 = Zip("16.23", "new23");
        var manifest = ManifestText(Now, versions, ("16.24", z24, []), ("16.23", z23, []));
        // 16.24 downloads fine, 16.23 drops midway: the whole sync fails.
        var gh = Publish(versions, manifest, z24, z23);
        gh.Routes["resg-16.23.zip"] = () => new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new DroppingStream(z23.Data)) };
        var folder = new MirrorFolder(_dir);
        Assert.False((await NewSync(folder, gh).SyncAsync(Ct)).Ok);
        Assert.True(File.Exists(Path.Combine(_dir, "resg-16.24.zip.part")));
        Assert.False(File.Exists(Path.Combine(_dir, "resg-16.23.zip.part")));
        Assert.Contains("resg-16.24.zip", gh.Names);

        // The next attempt asks only for what is missing.
        var gh2 = Publish(versions, manifest, z24, z23);
        var result = await NewSync(new MirrorFolder(_dir), gh2).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        Assert.DoesNotContain("resg-16.24.zip", gh2.Names);
        Assert.Contains("resg-16.23.zip", gh2.Names);
        Assert.Equal(3, result.Updated.Count);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
        Assert.True(new MirrorFolder(_dir).TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("new24", text);
    }

    [Fact]
    public async Task A_part_with_a_wrong_hash_is_downloaded_again_and_a_part_of_a_dropped_version_is_removed()
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "new24");
        Directory.CreateDirectory(_dir);
        File.WriteAllBytes(Path.Combine(_dir, "resg-16.24.zip.part"), z24.Data.Select(b => (byte)(b ^ 1)).ToArray()); // same size, other bytes
        File.WriteAllText(Path.Combine(_dir, "resg-16.20.zip.part"), "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z24, [])), z24);
        var folder = new MirrorFolder(_dir);
        var result = await NewSync(folder, gh).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        Assert.Contains("resg-16.24.zip", gh.Names);
        Assert.Empty(Directory.GetFiles(_dir, "*.part"));
        Assert.True(folder.TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("new24", text);
    }

    private static string Segment(HttpRequestMessage r) => r.RequestUri!.AbsoluteUri;

    [Fact]
    public async Task A_redirect_to_http_is_refused()
    {
        var versions = VersionsAsset();
        var z = Zip("16.24", "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z, [])), z);
        gh.Routes["resg-16.24.zip"] = () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("http://objects.githubusercontent.com/resg-16.24.zip") } };
        var result = await NewSync(new MirrorFolder(_dir), gh).SyncAsync(Ct);
        Assert.False(result.Ok);
        Assert.Contains("non-https", result.Error);
        Assert.DoesNotContain(gh.Requests, r => r.RequestUri!.Scheme == "http");
    }

    [Fact]
    public async Task A_relative_location_resolves_against_the_current_hop()
    {
        var versions = VersionsAsset();
        var z = Zip("16.24", "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z, [])), z);
        var data = z.Data;
        // Routes are by last segment, so the second hop is served by the same route.
        var hops = 0;
        gh.Routes["resg-16.24.zip"] = () => hops++ == 0
            ? new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("/cdn/hop1/resg-16.24.zip", UriKind.Relative) } }
            : new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data) };
        var result = await NewSync(new MirrorFolder(_dir), gh).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        var zipRequests = gh.Requests.Where(r => r.RequestUri!.Segments[^1] == "resg-16.24.zip").Select(Segment).ToList();
        Assert.Equal(["https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/resg-16.24.zip", "https://github.com/cdn/hop1/resg-16.24.zip"], zipRequests);
    }

    [Fact]
    public async Task More_than_five_redirects_fail_and_every_hop_sends_the_user_agent()
    {
        var versions = VersionsAsset();
        var z = Zip("16.24", "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z, [])), z);
        gh.Routes["resg-16.24.zip"] = () => new HttpResponseMessage(HttpStatusCode.Found) { Headers = { Location = new Uri("https://github.com/loop/resg-16.24.zip") } };
        var result = await NewSync(new MirrorFolder(_dir), gh).SyncAsync(Ct);
        Assert.False(result.Ok);
        Assert.Contains("redirects", result.Error);
        var zipRequests = gh.Requests.Where(r => r.RequestUri!.Segments[^1] == "resg-16.24.zip").ToList();
        Assert.Equal(6, zipRequests.Count); // the asset itself plus five hops, then the sixth answer is refused
        Assert.All(gh.Requests, r => Assert.Contains(r.Headers.UserAgent, p => p.Product?.Name == "LobbyBuddy"));
    }

    [Fact]
    public void Failures_back_off_one_two_four_hours_up_to_a_day_and_a_success_resets()
    {
        Assert.Equal(TimeSpan.FromHours(1), SyncSchedule.RetryDelay(1));
        Assert.Equal(TimeSpan.FromHours(2), SyncSchedule.RetryDelay(2));
        Assert.Equal(TimeSpan.FromHours(4), SyncSchedule.RetryDelay(3));
        Assert.Equal(TimeSpan.FromHours(8), SyncSchedule.RetryDelay(4));
        Assert.Equal(TimeSpan.FromHours(16), SyncSchedule.RetryDelay(5));
        Assert.Equal(TimeSpan.FromHours(24), SyncSchedule.RetryDelay(6));
        Assert.Equal(TimeSpan.FromHours(24), SyncSchedule.RetryDelay(500));

        Assert.False(SyncSchedule.Due(null, Now.AddMinutes(-119), inGame: false, Now, failures: 2));
        Assert.True(SyncSchedule.Due(null, Now.AddMinutes(-121), inGame: false, Now, failures: 2));
        Assert.False(SyncSchedule.Due(null, Now.AddHours(-3), inGame: false, Now, failures: 3));
        Assert.True(SyncSchedule.Due(null, Now.AddHours(-4), inGame: false, Now, failures: 3));
        Assert.False(SyncSchedule.Due(null, Now.AddHours(-23), inGame: false, Now, failures: 9));
        Assert.True(SyncSchedule.Due(null, Now.AddHours(-24), inGame: false, Now, failures: 9));
        // A success after the failures (the caller resets the count) is back to the daily rhythm.
        Assert.False(SyncSchedule.Due(Now.AddHours(-2), Now.AddHours(-5), inGame: false, Now, failures: 0));
        Assert.True(SyncSchedule.Due(Now.AddHours(-24), Now.AddHours(-25), inGame: false, Now, failures: 0));
    }

    [Fact]
    public async Task Sync_sends_no_accept_language_and_a_user_agent()
    {
        var versions = VersionsAsset();
        var z = Zip("16.24", "x");
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z, [])), z);
        Assert.True((await NewSync(new MirrorFolder(_dir), gh).SyncAsync(Ct)).Ok);
        Assert.NotEmpty(gh.Requests);
        foreach (var request in gh.Requests)
        {
            Assert.Empty(request.Headers.AcceptLanguage);
            Assert.Contains(request.Headers.UserAgent, p => p.Product?.Name == "LobbyBuddy");
            Assert.Equal("github.com", request.RequestUri!.Host);
            Assert.StartsWith(MirrorSource.BaseUrl.AbsoluteUri, request.RequestUri.AbsoluteUri);
        }
    }

    [Fact]
    public async Task Sync_rejects_oversized_zip_and_entry()
    {
        var versions = VersionsAsset();
        var ok = Zip("16.23", "fine");

        // A zip the manifest declares over 200 MB is refused before any download.
        var huge = MirrorManifest.Parse(ManifestText(Now, versions, ("16.24", ok, []))) with { };
        var hugeJson = huge.ToJson().Replace($"\"size\": {ok.Data.Length}", $"\"size\": {MirrorSource.MaxZipBytes + 1}");
        var gh = Publish(versions, hugeJson, ok);
        var r1 = await NewSync(new MirrorFolder(_dir), gh).SyncAsync(Ct);
        Assert.False(r1.Ok);
        Assert.Equal(new[] { "manifest.json" }, gh.Names);

        // A zip with an entry over 20 MB uncompressed matches its hash but is still refused.
        var bomb = new Asset("resg-16.24.zip", Pack(new Dictionary<string, string>
        {
            ["api/v1/versions/16.24/champions.js"] = new string('0', (int)MirrorSource.MaxEntryBytes + 1),
        }));
        var gh2 = Publish(versions, ManifestText(Now, versions, ("16.24", bomb, [])), bomb);
        var folder = new MirrorFolder(_dir);
        var r2 = await NewSync(folder, gh2).SyncAsync(Ct);
        Assert.False(r2.Ok);
        Assert.Contains("entry", r2.Error);
        Assert.Null(folder.Manifest);
        Assert.False(File.Exists(Path.Combine(_dir, "resg-16.24.zip")));
        Assert.False(File.Exists(Path.Combine(_dir, "resg-16.24.zip.part"))); // the refused zip is dropped; verified versions.js stays
    }

    // ---- folder ---------------------------------------------------------------------------------------------

    private async Task<MirrorFolder> SyncedFolder(DateTimeOffset checkedAt, int[]? missing = null)
    {
        var versions = VersionsAsset();
        var z24 = Zip("16.24", "m24");
        var folder = new MirrorFolder(_dir);
        var result = await NewSync(folder, Publish(versions, ManifestText(checkedAt, versions, ("16.24", z24, missing ?? [])), z24)).SyncAsync(Ct);
        Assert.True(result.Ok, result.Error);
        return folder;
    }

    [Fact]
    public async Task Folder_reads_entries_in_place_and_maps_versions_js()
    {
        var folder = await SyncedFolder(Now);
        Assert.True(folder.TryRead("api/v1/versions.js", out var versions));
        Assert.Equal(VersionsText, versions);
        Assert.True(folder.TryRead("api/v1/versions/16.24/champions/39.js", out var text));
        Assert.Contains("m24", text);
        Assert.False(folder.TryRead("api/v1/versions/16.24/champions/40.js", out _));
        Assert.False(folder.TryRead("api/v1/versions/16.99/champions.js", out _));
        Assert.False(folder.TryRead("api/v1/other.js", out _));
        Assert.False(folder.TryRead("api/v1/versions/../../manifest.json", out _));
        // Entries are read in place: no champion files exist on disk.
        Assert.Equal(new[] { "manifest.json", "resg-16.24.zip", "versions.js" }, Directory.GetFiles(_dir).Select(Path.GetFileName).Order().ToArray());

        Assert.True(folder.IsFresh(Now.AddDays(3)));
        Assert.False(folder.IsFresh(Now.AddDays(3).AddSeconds(1)));
        Assert.False(new MirrorFolder(Path.Combine(_dir, "none")).IsFresh(Now));
    }

    // ---- fetcher --------------------------------------------------------------------------------------------

    private sealed class FakeFallback : IResgFetcher
    {
        public Dictionary<string, string> Files { get; } = new();
        public List<string> Requests { get; } = new();
        public bool Down { get; set; }

        public Task<string> GetAsync(string path, CancellationToken ct)
        {
            Requests.Add(path);
            if (Down) throw new ResgUnavailableException("resg is down");
            return Files.TryGetValue(path, out var t) ? Task.FromResult(t) : throw new ResgNotFoundException(path);
        }
    }

    [Fact]
    public async Task Fetcher_fresh_mirror_serves_files_without_fallback()
    {
        var folder = await SyncedFolder(Now);
        var fallback = new FakeFallback();
        var fetcher = new MirrorFetcher(folder, fallback, _time);
        Assert.Contains("m24", await fetcher.GetAsync("api/v1/versions/16.24/champions/39.js", Ct));
        Assert.Equal(VersionsText, await fetcher.GetAsync("api/v1/versions.js", Ct));
        Assert.Empty(fallback.Requests);
    }

    [Fact]
    public async Task Fetcher_fresh_mirror_missing_file_uses_fallback()
    {
        var folder = await SyncedFolder(Now);
        var fallback = new FakeFallback();
        fallback.Files["api/v1/versions/16.24/champions/40.js"] = "from resg";
        var fetcher = new MirrorFetcher(folder, fallback, _time);
        Assert.Equal("from resg", await fetcher.GetAsync("api/v1/versions/16.24/champions/40.js", Ct));
        Assert.Single(fallback.Requests);
        await Assert.ThrowsAsync<ResgNotFoundException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/41.js", Ct));
    }

    [Fact]
    public async Task Fetcher_stale_mirror_prefers_fallback_and_uses_mirror_when_fallback_is_down()
    {
        var folder = await SyncedFolder(Now.AddDays(-10));
        var fallback = new FakeFallback();
        fallback.Files["api/v1/versions/16.24/champions/39.js"] = "from resg";
        var fetcher = new MirrorFetcher(folder, fallback, _time);
        Assert.Equal("from resg", await fetcher.GetAsync("api/v1/versions/16.24/champions/39.js", Ct));

        fallback.Down = true;
        Assert.Contains("m24", await fetcher.GetAsync("api/v1/versions/16.24/champions/39.js", Ct));
        // Down and not in the mirror: the fallback's failure is rethrown.
        await Assert.ThrowsAsync<ResgUnavailableException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/40.js", Ct));
        // A 404 from resg is authoritative, even where the stale mirror has the file.
        fallback.Down = false;
        fallback.Files.Clear();
        await Assert.ThrowsAsync<ResgNotFoundException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/39.js", Ct));

        // An absent mirror behaves the same: fallback first.
        var none = new MirrorFetcher(new MirrorFolder(Path.Combine(_dir, "none")), fallback, _time);
        fallback.Files["api/v1/versions.js"] = "x";
        Assert.Equal("x", await none.GetAsync("api/v1/versions.js", Ct));
    }

    [Fact]
    public void App_never_asks_resg_directly()
    {
        Assert.False(MirrorSource.AllowResgFallback);
    }

    [Fact]
    public async Task Fetcher_stale_mirror_without_fallback_serves_the_mirrors_copy()
    {
        var folder = await SyncedFolder(Now.AddDays(-10));
        var fetcher = new MirrorFetcher(folder, null, _time);
        Assert.Contains("m24", await fetcher.GetAsync("api/v1/versions/16.24/champions/39.js", Ct));
    }

    [Fact]
    public async Task Fetcher_absent_mirror_without_fallback_is_unavailable()
    {
        var fetcher = new MirrorFetcher(new MirrorFolder(Path.Combine(_dir, "none")), null, _time);
        await Assert.ThrowsAsync<ResgUnavailableException>(() => fetcher.GetAsync("api/v1/versions.js", Ct));
    }

    [Fact]
    public async Task Fetcher_fresh_mirror_without_the_file_and_without_fallback_reports_a_listed_champion_as_missing()
    {
        var folder = await SyncedFolder(Now, missing: [12]);
        var fetcher = new MirrorFetcher(folder, null, _time);
        await Assert.ThrowsAsync<ResgNotFoundException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/12.js", Ct));
        await Assert.ThrowsAsync<ResgUnavailableException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/40.js", Ct));
    }

    [Fact]
    public async Task Fetcher_missing_champion_without_fallback_is_not_found()
    {
        var folder = await SyncedFolder(Now, missing: [12]);
        var fetcher = new MirrorFetcher(folder, null, _time);
        await Assert.ThrowsAsync<ResgNotFoundException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/12.js", Ct));
        await Assert.ThrowsAsync<ResgNotFoundException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/12.ac.js", Ct));
        await Assert.ThrowsAsync<ResgUnavailableException>(() => fetcher.GetAsync("api/v1/versions/16.24/champions/13.js", Ct));
        await Assert.ThrowsAsync<ResgUnavailableException>(() => fetcher.GetAsync("api/v1/versions/16.24/augments.js.bak", Ct));
    }

    private sealed class ThrowingFallback : IResgFetcher
    {
        public Task<string> GetAsync(string path, CancellationToken ct) => throw new InvalidOperationException("fallback must not be called: " + path);
    }

    [Fact]
    public async Task Store_reads_through_mirror_fetcher_end_to_end()
    {
        var fixtures = Path.Combine(TestPaths.Fixtures, "resg-synthetic");
        string F(string n) => File.ReadAllText(Path.Combine(fixtures, n));
        // 16.23 stopped growing on 12-03, so at Now (12-10) 16.24 is past its 7th day and is the one read.
        var versions = new Asset("versions.js", Encoding.UTF8.GetBytes(Module(
            "[{\"version\":\"16.24\",\"collectedAt\":\"2026-12-10T10:35:07.148Z\"},{\"version\":\"16.23\",\"collectedAt\":\"2026-12-03T19:06:07.208Z\"}]")));
        Asset Build(string v, string champions, string augments) => new($"resg-{v}.zip", Pack(new Dictionary<string, string>
        {
            [$"api/v1/versions/{v}/champions.js"] = champions,
            [$"api/v1/versions/{v}/augments.js"] = augments,
            [$"api/v1/versions/{v}/champions/39.js"] = F("39.js"),
            [$"api/v1/versions/{v}/champions/39.ac.js"] = F("39.ac.js"),
        }));
        var z24 = Build("16.24", Module("{\"items\":[{\"id\":39,\"alias\":\"Irelia\",\"tm\":30000}]}"), Module("{\"items\":[{\"id\":1},{\"id\":2},{\"id\":3}]}"));
        var z23 = Build("16.23", Module("{\"items\":[{\"id\":39,\"alias\":\"Irelia\",\"tm\":40000}]}"), F("augments.js"));
        var folder = new MirrorFolder(_dir);
        var gh = Publish(versions, ManifestText(Now, versions, ("16.24", z24, []), ("16.23", z23, [])), z24, z23);
        Assert.True((await NewSync(folder, gh).SyncAsync(Ct)).Ok);

        var store = new ResgStore(new MirrorFetcher(folder, new ThrowingFallback(), _time), Path.Combine(_dir, "store"), _time);
        var data = await store.ForChampionAsync("Irelia", Ct);
        Assert.NotNull(data);
        Assert.Equal("16.24", data.Version);
        Assert.Null(store.Status.Error);
    }

    [Fact]
    public async Task Store_counts_a_new_version_from_its_first_sighting_in_the_mirror()
    {
        var fixtures = Path.Combine(TestPaths.Fixtures, "resg-synthetic");
        string F(string n) => File.ReadAllText(Path.Combine(fixtures, n));
        // By resg's times 16.24 is on its 2nd day (16.23 last grew on 12-08), but the mirror found it on 12-03.
        var versions = new Asset("versions.js", Encoding.UTF8.GetBytes(Module(
            "[{\"version\":\"16.24\",\"collectedAt\":\"2026-12-10T10:35:07.148Z\"},{\"version\":\"16.23\",\"collectedAt\":\"2026-12-08T19:06:07.208Z\"}]")));
        Asset Build(string v) => new($"resg-{v}.zip", Pack(new Dictionary<string, string>
        {
            [$"api/v1/versions/{v}/champions.js"] = Module("{\"items\":[{\"id\":39,\"alias\":\"Irelia\",\"tm\":30000}]}"),
            [$"api/v1/versions/{v}/augments.js"] = F("augments.js"),
            [$"api/v1/versions/{v}/champions/39.js"] = F("39.js"),
            [$"api/v1/versions/{v}/champions/39.ac.js"] = F("39.ac.js"),
        }));
        var z24 = Build("16.24");
        var z23 = Build("16.23");
        var folder = new MirrorFolder(_dir);
        var manifest = WithFirstSeen(ManifestText(Now, versions, ("16.24", z24, []), ("16.23", z23, [])), "2026-12-03T02:07:00Z");
        Assert.True((await NewSync(folder, Publish(versions, manifest, z24, z23)).SyncAsync(Ct)).Ok);

        var fetcher = new MirrorFetcher(folder, null, _time);
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 2, 7, 0, TimeSpan.Zero), fetcher.FirstSeen("16.24"));
        Assert.Null(fetcher.FirstSeen("16.23"));
        var data = await new ResgStore(fetcher, Path.Combine(_dir, "store"), _time).ForChampionAsync("Irelia", Ct);
        Assert.Equal("16.24", data?.Version);
    }

    [Fact]
    public void Sync_is_due_at_start_and_daily_never_in_game()
    {
        Assert.True(SyncSchedule.Due(null, null, inGame: false, Now));
        Assert.False(SyncSchedule.Due(Now.AddHours(-23), null, inGame: false, Now));
        Assert.True(SyncSchedule.Due(Now.AddHours(-24), null, inGame: false, Now));
        Assert.False(SyncSchedule.Due(null, null, inGame: true, Now));
        Assert.False(SyncSchedule.Due(Now.AddDays(-3), null, inGame: true, Now));
    }

    [Fact]
    public void A_failed_sync_is_tried_again_after_an_hour_a_successful_one_after_a_day()
    {
        Assert.False(SyncSchedule.Due(null, Now.AddMinutes(-59), inGame: false, Now));
        Assert.True(SyncSchedule.Due(null, Now.AddMinutes(-61), inGame: false, Now));
        Assert.False(SyncSchedule.Due(Now.AddHours(-23), null, inGame: false, Now));
        // A failure after an old success retries in an hour; a failure older than the success does not matter.
        Assert.False(SyncSchedule.Due(Now.AddHours(-30), Now.AddMinutes(-59), inGame: false, Now));
        Assert.True(SyncSchedule.Due(Now.AddHours(-30), Now.AddMinutes(-61), inGame: false, Now));
        Assert.False(SyncSchedule.Due(Now.AddHours(-1), Now.AddHours(-5), inGame: false, Now));
        Assert.False(SyncSchedule.Due(null, Now.AddMinutes(-61), inGame: true, Now));
    }

    [Fact]
    public void A_clock_that_went_backwards_makes_the_sync_due()
    {
        Assert.True(SyncSchedule.Due(Now.AddMinutes(5), null, inGame: false, Now));
        Assert.True(SyncSchedule.Due(null, Now.AddMinutes(5), inGame: false, Now));
        Assert.False(SyncSchedule.Due(Now.AddMinutes(5), null, inGame: true, Now));
    }
}
