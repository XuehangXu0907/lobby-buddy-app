using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Data;

/// <summary>
/// Downloads resg files once per version and collection time, caches them on disk and serves a champion's stats.
/// Any failure to fetch or decode a file is a data error: it lands in <see cref="Status"/> and the cache is used.
/// </summary>
public sealed partial class ResgStore
{
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromDays(1);

    private readonly IResgFetcher _fetcher;
    private readonly string _cacheDir;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private volatile StoreStatus _status;

    public ResgStore(IResgFetcher fetcher, string cacheDir, TimeProvider time)
    {
        _fetcher = fetcher;
        _cacheDir = cacheDir;
        _time = time;
        _status = new StoreStatus(LoadCachedVersions(), LoadLastRefresh(), null);
    }

    public StoreStatus Status => _status;

    public async Task RefreshIndexAsync(bool force, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try { await RefreshCoreAsync(force, ct); }
        finally { _gate.Release(); }
    }

    public async Task<ChampionData?> ForChampionAsync(string alias, CancellationToken ct)
        => (await LookupChampionAsync(alias, ct)).Data;

    /// <summary>
    /// A champion's statistics, or why there are none. <see cref="StoreStatus.Error"/> is cleared as the lookup
    /// starts, set by any failure on the way and cleared again when data is found, so it always describes the
    /// latest lookup.
    /// </summary>
    public async Task<ChampionLookup> LookupChampionAsync(string alias, CancellationToken ct)
    {
        await _gate.WaitAsync(ct);
        try
        {
            _status = _status with { Error = null };
            if (_status.Versions.Count == 0) await RefreshCoreAsync(false, ct);
            var versions = _status.Versions.OrderByDescending(v => v.CollectedAt).ToList();
            ChampionData? data = null;
            if (versions.Count > 0)
            {
                try { data = await LoadChampionAsync(alias, versions, ct); }
                catch (ResgNotFoundException) { } // resg has no files for this champion: definite
                catch (Exception ex) when (IsDataError(ex, ct)) { SetError(ex); }
            }
            if (data is not null) _status = _status with { Error = null };
            return new ChampionLookup(data, _status.Error);
        }
        finally { _gate.Release(); }
    }

    private async Task RefreshCoreAsync(bool force, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (!force && _status.LastRefresh is { } last && now - last < RefreshInterval) return;
        try
        {
            var text = await _fetcher.GetAsync("api/v1/versions.js", ct);
            var versions = ResgDecoder.Versions(ResgModule.Parse(text));
            foreach (var v in versions) CheckName(v.Version);
            AtomicFile.WriteAllText(Path.Combine(_cacheDir, "versions.js"), text);
            _status = _status with { Versions = versions };

            foreach (var v in versions.OrderByDescending(v => v.CollectedAt).Take(2))
            {
                await GetCachedAsync(v, "champions.js", t => ResgDecoder.Champions(ResgModule.Parse(t)), ct);
                await GetCachedAsync(v, "augments.js", t => ResgDecoder.AugmentIds(ResgModule.Parse(t)), ct);
            }
            AtomicFile.WriteAllText(Path.Combine(_cacheDir, "index.json"),
                new JsonObject { ["lastRefresh"] = now.ToString("O", CultureInfo.InvariantCulture) }.ToJsonString());
            _status = _status with { LastRefresh = now, Error = null };
            Prune(versions);
        }
        catch (Exception ex) when (IsDataError(ex, ct)) { SetError(ex); }
    }

    private async Task<ChampionData?> LoadChampionAsync(string alias, List<VersionInfo> versions, CancellationToken ct)
    {
        var newest = versions[0];
        // The newest version's list decides the id and the games; fall back to the previous one's list for the id.
        IReadOnlyList<ChampionTotal>? newestList = null;
        IReadOnlyList<ChampionTotal>? anyList = null;
        foreach (var v in versions.Take(2))
        {
            try
            {
                var list = await GetCachedAsync(v, "champions.js", t => ResgDecoder.Champions(ResgModule.Parse(t)), ct);
                anyList ??= list;
                if (v == newest) newestList = list;
            }
            catch (Exception ex) when (IsDataError(ex, ct)) { SetError(ex); } // a listed version always has this file
            if (newestList != null) break;
        }

        var champion = anyList?.FirstOrDefault(c => string.Equals(c.Alias, alias, StringComparison.OrdinalIgnoreCase));
        if (champion is null) return null;

        var chosenName = VersionChoice.Choose(versions, v => v == newest.Version ? newestList?.FirstOrDefault(c => c.Id == champion.Id)?.Games : null);
        var chosen = versions.First(v => v.Version == chosenName);

        ChampionStats? stats;
        try { stats = await LoadStatsAsync(champion.Id, chosen, ct); }
        catch (ResgNotFoundException) when (chosen != newest)
        {
            // A champion released this version has no files in the previous one: use the newest despite few games.
            chosen = newest;
            stats = await LoadStatsAsync(champion.Id, chosen, ct);
        }
        if (stats is null) return null;

        var newAugments = new HashSet<int>();
        if (chosen != newest)
        {
            try
            {
                var newestIds = await GetCachedAsync(newest, "augments.js", t => ResgDecoder.AugmentIds(ResgModule.Parse(t)), ct);
                var chosenIds = await GetCachedAsync(chosen, "augments.js", t => ResgDecoder.AugmentIds(ResgModule.Parse(t)), ct);
                newAugments.UnionWith(newestIds.Except(chosenIds));
            }
            catch (Exception ex) when (IsDataError(ex, ct)) { SetError(ex); }
        }
        return new ChampionData(stats, newAugments, chosen.Version);
    }

    /// <summary>Loads a champion's two files for the exact collection time, fetching what is missing.</summary>
    private async Task<ChampionStats?> LoadStatsAsync(int id, VersionInfo version, CancellationToken ct)
    {
        try
        {
            var detail = await GetCachedAsync(version, $"champions/{id}.js", ResgModule.Parse, ct);
            var ac = await GetCachedAsync(version, $"champions/{id}.ac.js", ResgModule.Parse, ct);
            return ResgDecoder.Champion(id, version.Version, detail, ac);
        }
        catch (ResgNotFoundException) { throw; }
        catch (Exception ex) when (IsDataError(ex, ct))
        {
            SetError(ex);
            // Offline or broken: use an older collection of the same version if one is on disk.
            return TryOlderCache(id, version);
        }
    }

    private ChampionStats? TryOlderCache(int id, VersionInfo version)
    {
        var versionDir = Path.Combine(_cacheDir, version.Version);
        if (!Directory.Exists(versionDir)) return null;
        foreach (var dir in Directory.GetDirectories(versionDir).OrderByDescending(d => d, StringComparer.Ordinal))
        {
            var detail = Path.Combine(dir, "champions", id + ".js");
            var ac = Path.Combine(dir, "champions", id + ".ac.js");
            if (!File.Exists(detail) || !File.Exists(ac)) continue;
            try { return ResgDecoder.Champion(id, version.Version, ResgModule.Parse(File.ReadAllText(detail)), ResgModule.Parse(File.ReadAllText(ac))); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* try the next older collection */ }
        }
        return null;
    }

    /// <summary>Reads <c>relative</c> from the cache for this collection or fetches, validates and stores it.</summary>
    private async Task<T> GetCachedAsync<T>(VersionInfo version, string relative, Func<string, T> decode, CancellationToken ct)
    {
        CheckName(version.Version);
        var file = Path.Combine(_cacheDir, version.Version, CollectedDir(version), relative.Replace('/', Path.DirectorySeparatorChar));
        if (File.Exists(file))
        {
            try { return decode(File.ReadAllText(file)); }
            catch (Exception ex) when (ex is not OperationCanceledException) { /* damaged cache file: fetch it again */ }
        }
        var text = await _fetcher.GetAsync($"api/v1/versions/{version.Version}/{relative}", ct);
        var value = decode(text);
        AtomicFile.WriteAllText(file, text);
        return value;
    }

    /// <summary>
    /// Deletes cached collections that no listed version points to. Per version it keeps the newest older one and, for
    /// each champion, the newest older one that holds that champion's file pair, as the offline fallback. Only folders named like a collection are touched, and nothing here fails the refresh.
    /// </summary>
    private void Prune(IReadOnlyList<VersionInfo> versions)
    {
        var pointed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var v in versions) pointed[v.Version] = CollectedDir(v);
        try
        {
            foreach (var versionDir in Directory.GetDirectories(_cacheDir))
            {
                var collections = Directory.GetDirectories(versionDir).Select(d => Path.GetFileName(d))
                    .Where(n => CollectionName().IsMatch(n)).OrderByDescending(n => n, StringComparer.Ordinal).ToList();
                var keep = new HashSet<string>(StringComparer.Ordinal);
                var listed = pointed.TryGetValue(Path.GetFileName(versionDir), out var current);
                if (listed)
                {
                    keep.Add(current!);
                    var olders = collections.Where(n => string.CompareOrdinal(n, current) < 0).ToList();
                    if (olders.Count > 0) keep.Add(olders[0]);
                    var covered = new HashSet<int>();
                    foreach (var name in olders) // newest first: a collection stays if it is the newest copy of some champion
                    {
                        var newestCopy = false;
                        foreach (var id in ChampionPairs(Path.Combine(versionDir, name))) newestCopy |= covered.Add(id);
                        if (newestCopy) keep.Add(name);
                    }
                }
                foreach (var name in collections.Where(n => !keep.Contains(n))) TryDelete(Path.Combine(versionDir, name));
                if (!listed && !Directory.EnumerateFileSystemEntries(versionDir).Any()) TryDelete(versionDir);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* try again after the next refresh */ }
    }

    /// <summary>Champion ids whose detail and ability-combination files are both in the collection.</summary>
    private static List<int> ChampionPairs(string collectionDir)
    {
        var dir = Path.Combine(collectionDir, "champions");
        var ids = new List<int>();
        if (!Directory.Exists(dir)) return ids;
        foreach (var file in Directory.EnumerateFiles(dir, "*.js"))
        {
            var name = Path.GetFileName(file);
            if (name.EndsWith(".ac.js", StringComparison.Ordinal)) continue;
            if (int.TryParse(name.AsSpan(0, name.Length - 3), NumberStyles.None, CultureInfo.InvariantCulture, out var id)
                && File.Exists(Path.Combine(dir, id.ToString(CultureInfo.InvariantCulture) + ".ac.js")))
                ids.Add(id);
        }
        return ids;
    }

    private static void TryDelete(string dir)
    {
        try { Directory.Delete(dir, recursive: true); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* a locked file: next time */ }
    }

    private static string CollectedDir(VersionInfo v)
        => v.CollectedAt.UtcDateTime.ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture);

    private static void CheckName(string version)
    {
        if (!SafeName().IsMatch(version) || version.Contains(".."))
            throw new FormatException($"unsafe version name '{version}'");
    }

    private IReadOnlyList<VersionInfo> LoadCachedVersions()
    {
        try { return ResgDecoder.Versions(ResgModule.Parse(File.ReadAllText(Path.Combine(_cacheDir, "versions.js")))); }
        catch (Exception) { return []; }
    }

    private DateTimeOffset? LoadLastRefresh()
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(Path.Combine(_cacheDir, "index.json")));
            return DateTimeOffset.Parse(node!["lastRefresh"]!.GetValue<string>(), CultureInfo.InvariantCulture);
        }
        catch (Exception) { return null; }
    }

    /// <summary>Everything except the caller's own cancellation counts: decoders throw several exception types on bad shapes.</summary>
    private static bool IsDataError(Exception ex, CancellationToken ct) => !(ex is OperationCanceledException && ct.IsCancellationRequested);

    private void SetError(Exception ex) => _status = _status with { Error = ex.Message };

    [GeneratedRegex("^[0-9A-Za-z._-]+$")]
    private static partial Regex SafeName();

    [GeneratedRegex("^[0-9]{8}T[0-9]{6}Z$")]
    private static partial Regex CollectionName();
}
