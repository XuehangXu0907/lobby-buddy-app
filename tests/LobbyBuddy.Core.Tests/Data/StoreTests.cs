using LobbyBuddy.Core.Data;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Data;

public sealed class StoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aa-store-" + Guid.NewGuid().ToString("N"));
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private sealed class FakeFetcher : IResgFetcher
    {
        public Dictionary<string, string> Files { get; } = new();
        public List<string> Requests { get; } = new();
        public bool Offline { get; set; }

        public Task<string> GetAsync(string path, CancellationToken ct)
        {
            Requests.Add(path);
            if (Offline) throw new ResgUnavailableException("offline");
            return Files.TryGetValue(path, out var text) ? Task.FromResult(text) : throw new ResgNotFoundException(path);
        }
    }

    private static string Fixture(string name) => File.ReadAllText(Path.Combine(TestPaths.Fixtures, "resg-synthetic", name));

    private static string Module(string json) => "export default " + json + ";";

    /// <summary>
    /// Two versions; Irelia (39) has <paramref name="newestGames"/> games in 16.24. By default 16.23 stopped growing on
    /// 2026-12-03, so at the test clock (2026-12-10 12:00) 16.24 is on its 7th day or later and is used.
    /// </summary>
    private static FakeFetcher Serve(int newestGames = 30000, string collected24 = "2026-12-10T10:35:07.148Z",
        string collected23 = "2026-12-03T19:06:07.208Z")
    {
        var f = new FakeFetcher();
        f.Files["api/v1/versions.js"] = Module($"[{{\"version\":\"16.24\",\"collectedAt\":\"{collected24}\"}},{{\"version\":\"16.23\",\"collectedAt\":\"{collected23}\"}}]");
        f.Files["api/v1/versions/16.24/champions.js"] = Module($"{{\"items\":[{{\"id\":39,\"alias\":\"Irelia\",\"tm\":{newestGames}}},{{\"id\":157,\"alias\":\"Yasuo\",\"tm\":500}}]}}");
        f.Files["api/v1/versions/16.23/champions.js"] = Module("{\"items\":[{\"id\":39,\"alias\":\"Irelia\",\"tm\":40000}]}");
        f.Files["api/v1/versions/16.24/augments.js"] = Module("{\"items\":[{\"id\":1},{\"id\":2},{\"id\":3}]}");
        f.Files["api/v1/versions/16.23/augments.js"] = Fixture("augments.js");
        foreach (var v in new[] { "16.24", "16.23" })
        {
            f.Files[$"api/v1/versions/{v}/champions/39.js"] = Fixture("39.js");
            f.Files[$"api/v1/versions/{v}/champions/39.ac.js"] = Fixture("39.ac.js");
        }
        return f;
    }

    private ResgStore NewStore(IResgFetcher f) => new(f, _dir, _time);

    private static int Count(FakeFetcher f, string path) => f.Requests.Count(r => r == path);

    [Fact]
    public async Task Store_fetches_champion_once_per_collectedAt()
    {
        var f = Serve();
        var store = NewStore(f);
        var a = await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        var b = await store.ForChampionAsync("irelia", TestContext.Current.CancellationToken);
        Assert.NotNull(a);
        Assert.Equal("16.24", a.Version);
        Assert.Equal(a.Stats.Augments.Count, b!.Stats.Augments.Count);
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions/39.js"));
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions/39.ac.js"));
        // A new store on the same directory reuses the cache too.
        await NewStore(f).ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions/39.js"));
        Assert.True(File.Exists(Path.Combine(_dir, "16.24", "20261210T103507Z", "champions", "39.js")));
        Assert.True(File.Exists(Path.Combine(_dir, "versions.js")));
        Assert.True(File.Exists(Path.Combine(_dir, "index.json")));
    }

    [Fact]
    public async Task Store_refetches_when_collectedAt_changes()
    {
        var f = Serve();
        var store = NewStore(f);
        await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        f.Requests.Clear();
        _time.Advance(TimeSpan.FromHours(1));
        var again = Serve(collected24: "2026-12-10T12:30:00.000Z");
        foreach (var kv in again.Files) f.Files[kv.Key] = kv.Value;
        await store.RefreshIndexAsync(force: true, TestContext.Current.CancellationToken);
        var data = await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.NotNull(data);
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions.js"));
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions/39.js"));
        Assert.Equal(1, Count(f, "api/v1/versions/16.24/champions/39.ac.js"));
        Assert.Equal(0, Count(f, "api/v1/versions/16.23/champions.js")); // unchanged collectedAt stays cached
        Assert.True(File.Exists(Path.Combine(_dir, "16.24", "20261210T123000Z", "champions", "39.js")));
    }

    [Fact]
    public async Task Store_refreshes_index_at_most_once_a_day_unless_forced()
    {
        var f = Serve();
        var store = NewStore(f);
        await store.RefreshIndexAsync(false, TestContext.Current.CancellationToken);
        _time.Advance(TimeSpan.FromHours(23));
        await store.RefreshIndexAsync(false, TestContext.Current.CancellationToken);
        Assert.Equal(1, Count(f, "api/v1/versions.js"));
        await store.RefreshIndexAsync(true, TestContext.Current.CancellationToken);
        Assert.Equal(2, Count(f, "api/v1/versions.js"));
        _time.Advance(TimeSpan.FromHours(25));
        await store.RefreshIndexAsync(false, TestContext.Current.CancellationToken);
        Assert.Equal(3, Count(f, "api/v1/versions.js"));
        Assert.Null(store.Status.Error);
        Assert.Equal(2, store.Status.Versions.Count);
        Assert.NotNull(store.Status.LastRefresh);
    }

    [Fact]
    public async Task Store_uses_cache_when_offline()
    {
        var f = Serve();
        var first = await NewStore(f).ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        f.Offline = true;
        var store = NewStore(f);
        await store.RefreshIndexAsync(force: true, TestContext.Current.CancellationToken);
        Assert.NotNull(store.Status.Error);
        Assert.Equal(2, store.Status.Versions.Count);
        var again = await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.NotNull(again);
        Assert.Equal(first!.Version, again.Version);
        Assert.Equal(first.Stats.Augments.Keys.Order(), again.Stats.Augments.Keys.Order());
        Assert.Equal(first.NewAugments, again.NewAugments);
    }

    [Fact]
    public async Task Store_returns_null_without_data()
    {
        var f = new FakeFetcher { Offline = true };
        var store = NewStore(f);
        Assert.Null(await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken));
        Assert.NotNull(store.Status.Error);
    }

    [Fact]
    public async Task Store_returns_null_for_unknown_champion()
    {
        var f = Serve();
        var store = NewStore(f);
        Assert.Null(await store.ForChampionAsync("Nobody", TestContext.Current.CancellationToken));
        f.Files.Remove("api/v1/versions/16.24/champions/39.js");
        f.Files.Remove("api/v1/versions/16.23/champions/39.js");
        Assert.Null(await NewStore(f).ForChampionAsync("Irelia", TestContext.Current.CancellationToken)); // 404
    }

    [Fact]
    public async Task Store_treats_malformed_files_as_data_errors()
    {
        var f = Serve();
        f.Files["api/v1/versions/16.24/champions/39.js"] = Module("{\"ra\":[[1]]}");
        var store = NewStore(f);
        Assert.Null(await store.ForChampionAsync("Irelia", TestContext.Current.CancellationToken));
        Assert.NotNull(store.Status.Error);

        var g = Serve();
        g.Files["api/v1/versions.js"] = Module("{\"nope\":1}");
        var s2 = new ResgStore(g, Path.Combine(_dir, "other"), _time);
        await s2.RefreshIndexAsync(true, TestContext.Current.CancellationToken);
        Assert.NotNull(s2.Status.Error);
        Assert.Null(await s2.ForChampionAsync("Irelia", TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Store_rejects_version_names_that_escape_the_cache()
    {
        var f = Serve();
        f.Files["api/v1/versions.js"] = Module("[{\"version\":\"../evil\",\"collectedAt\":\"2026-12-10T10:35:07.148Z\"}]");
        var store = NewStore(f);
        await store.RefreshIndexAsync(true, TestContext.Current.CancellationToken);
        Assert.NotNull(store.Status.Error);
        Assert.False(Directory.Exists(Path.Combine(_dir, "..", "evil")));
    }

    [Fact]
    public async Task Store_uses_the_previous_version_before_the_newest_ones_seventh_day()
    {
        var f = Serve(collected23: "2026-12-08T19:06:07.208Z"); // 16.24 is on its 2nd day
        var data = await NewStore(f).ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.NotNull(data);
        Assert.Equal("16.23", data.Version);
        Assert.Equal(new HashSet<int> { 3 }, data.NewAugments); // ids only in 16.24
        Assert.Equal(1, Count(f, "api/v1/versions/16.23/champions/39.js"));
        Assert.Equal(0, Count(f, "api/v1/versions/16.24/champions/39.js"));
    }

    [Fact]
    public async Task Store_uses_the_newest_version_from_its_seventh_day_even_with_few_games()
    {
        var f = Serve(newestGames: 3506, collected23: "2026-12-08T19:06:07.208Z");
        _time.SetUtcNow(new DateTimeOffset(2026, 12, 14, 19, 6, 7, 208, TimeSpan.Zero));
        var data = await NewStore(f).ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.NotNull(data);
        Assert.Equal("16.24", data.Version);
    }

    [Fact]
    public async Task Store_has_no_new_augments_when_newest_is_chosen()
    {
        var data = await NewStore(Serve()).ForChampionAsync("Irelia", TestContext.Current.CancellationToken);
        Assert.Empty(data!.NewAugments);
    }

    private CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Lookup_without_the_champion_is_definite_not_an_error()
    {
        var f = Serve();
        var store = NewStore(f);
        var unknown = await store.LookupChampionAsync("Nobody", Ct);
        Assert.Null(unknown.Data);
        Assert.Null(unknown.Error);
        f.Files.Remove("api/v1/versions/16.24/champions/39.js");
        var missing = await NewStore(f).LookupChampionAsync("Irelia", Ct); // 404 for the champion's file
        Assert.Null(missing.Data);
        Assert.Null(missing.Error);
    }

    [Fact]
    public async Task Lookup_reports_a_missing_champion_list_as_an_error()
    {
        var f = Serve();
        f.Files.Remove("api/v1/versions/16.24/champions.js");
        f.Files.Remove("api/v1/versions/16.23/champions.js");
        var store = NewStore(f);
        var lookup = await store.LookupChampionAsync("Irelia", Ct);
        Assert.Null(lookup.Data);
        Assert.NotNull(lookup.Error);
        Assert.Equal(lookup.Error, store.Status.Error);
    }

    [Fact]
    public async Task Lookup_clears_an_earlier_error_when_it_finds_data()
    {
        var f = Serve();
        f.Offline = true;
        var store = NewStore(f);
        var failed = await store.LookupChampionAsync("Irelia", Ct);
        Assert.Null(failed.Data);
        Assert.NotNull(failed.Error);

        f.Offline = false;
        _time.Advance(TimeSpan.FromDays(2)); // the failed refresh is not retried within a day
        var found = await store.LookupChampionAsync("Irelia", Ct);
        Assert.NotNull(found.Data);
        Assert.Null(found.Error);
        Assert.Null(store.Status.Error);
    }

    [Fact]
    public async Task Offline_lookup_served_from_the_cache_is_not_an_error()
    {
        var f = Serve();
        await NewStore(f).ForChampionAsync("Irelia", Ct);
        f.Offline = true;
        var store = NewStore(f);
        await store.RefreshIndexAsync(force: true, Ct);
        Assert.NotNull(store.Status.Error); // the index refresh failed
        var lookup = await store.LookupChampionAsync("Irelia", Ct);
        Assert.NotNull(lookup.Data);
        Assert.Null(lookup.Error);
        Assert.Null(store.Status.Error);
    }

    [Fact]
    public async Task A_champion_new_this_version_falls_back_to_the_newest_version()
    {
        // Yasuo (157) is in 16.24 only, with 500 games: the previous version has no files for him.
        var f = Serve();
        f.Files["api/v1/versions/16.24/champions/157.js"] = Fixture("39.js");
        f.Files["api/v1/versions/16.24/champions/157.ac.js"] = Fixture("39.ac.js");
        var data = await NewStore(f).ForChampionAsync("Yasuo", Ct);
        Assert.NotNull(data);
        Assert.Equal("16.24", data.Version);
        Assert.Empty(data.NewAugments);
    }

    [Fact]
    public async Task A_successful_refresh_prunes_collections_no_version_points_to()
    {
        string Make(params string[] parts)
        {
            var d = Path.Combine([_dir, .. parts]);
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, "x.js"), "x");
            return d;
        }
        Make("16.24", "20261201T000000Z");
        Make("16.24", "20261205T000000Z");
        Make("16.24", "20261209T000000Z");
        Make("16.24", "notes");
        Make("16.20", "20261101T000000Z");
        string[] Names(string version) => Directory.GetDirectories(Path.Combine(_dir, version)).Select(Path.GetFileName).Order().ToArray()!;

        var f = Serve();
        f.Offline = true;
        await NewStore(f).RefreshIndexAsync(true, Ct); // a failed refresh deletes nothing
        Assert.Equal(["20261201T000000Z", "20261205T000000Z", "20261209T000000Z", "notes"], Names("16.24"));

        f.Offline = false;
        await NewStore(f).RefreshIndexAsync(true, Ct);
        // 16.24 keeps the collection it points to and the newest older one (offline fallback).
        Assert.Equal(["20261209T000000Z", "20261210T103507Z", "notes"], Names("16.24"));
        Assert.Equal(["20261203T190607Z"], Names("16.23"));
        Assert.False(Directory.Exists(Path.Combine(_dir, "16.20"))); // no listed version
    }

    [Fact]
    public async Task Prune_keeps_the_newest_older_copy_of_each_champion()
    {
        void Pair(string collection, int id)
        {
            var d = Path.Combine(_dir, "16.24", collection, "champions");
            Directory.CreateDirectory(d);
            File.WriteAllText(Path.Combine(d, id + ".js"), "x");
            File.WriteAllText(Path.Combine(d, id + ".ac.js"), "x");
        }
        Pair("20261209T000000Z", 39);   // newest older: Irelia and Ahri
        Pair("20261209T000000Z", 103);
        Pair("20261208T000000Z", 39);   // both again: not needed
        Pair("20261208T000000Z", 103);
        Pair("20261207T000000Z", 157);  // the newest older copy of Yasuo
        Pair("20261207T000000Z", 103);
        Pair("20261206T000000Z", 157);  // not needed
        Directory.CreateDirectory(Path.Combine(_dir, "16.24", "20261205T000000Z", "champions"));
        File.WriteAllText(Path.Combine(_dir, "16.24", "20261205T000000Z", "champions", "99.js"), "x"); // half a pair: nothing to keep it for

        await NewStore(Serve()).RefreshIndexAsync(true, Ct);

        var names = Directory.GetDirectories(Path.Combine(_dir, "16.24")).Select(Path.GetFileName).Order().ToArray();
        Assert.Equal(["20261207T000000Z", "20261209T000000Z", "20261210T103507Z"], names);
    }
}
