using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace LobbyBuddy.Core.Mirror;

/// <summary>
/// The local copy of the mirror: <c>manifest.json</c>, <c>versions.js</c> and one zip per version. Zip entries are
/// read in place and never extracted, so a hostile entry name cannot write files.
/// </summary>
public sealed class MirrorFolder
{
    private const string ManifestFile = "manifest.json";
    private const string VersionsPath = "api/v1/versions.js";
    private const string VersionsPrefix = "api/v1/versions/";

    private readonly object _lock = new();
    private volatile MirrorManifest? _manifest;

    public MirrorFolder(string dir)
    {
        Dir = dir;
        _manifest = LoadManifest();
    }

    public string Dir { get; }

    public MirrorManifest? Manifest => _manifest;

    /// <summary>True while the manifest was checked at most three days before <paramref name="now"/>.</summary>
    public bool IsFresh(DateTimeOffset now)
        => _manifest?.CheckedAt is { } checkedAt && now - checkedAt <= MirrorSource.Freshness;

    /// <summary>Reads a resg path (like <c>api/v1/versions/16.24/champions/39.js</c>) from the mirror, if it has it.</summary>
    public bool TryRead(string resgPath, out string text)
    {
        text = "";
        try
        {
            lock (_lock)
            {
                var manifest = _manifest;
                if (manifest is null) return false;
                if (resgPath == VersionsPath)
                {
                    if (manifest.VersionsFile is not { } vf) return false;
                    var file = Path.Combine(Dir, vf.Asset);
                    if (!File.Exists(file) || new FileInfo(file).Length > MirrorSource.MaxEntryBytes) return false;
                    text = File.ReadAllText(file, Encoding.UTF8);
                    return true;
                }
                if (!resgPath.StartsWith(VersionsPrefix, StringComparison.Ordinal)) return false;
                var slash = resgPath.IndexOf('/', VersionsPrefix.Length);
                if (slash < 0) return false;
                var version = manifest.Versions.FirstOrDefault(v => v.Version == resgPath[VersionsPrefix.Length..slash]);
                if (version is null) return false;
                var zipPath = Path.Combine(Dir, version.Asset);
                if (!File.Exists(zipPath)) return false;
                using var zip = ZipFile.OpenRead(zipPath);
                var entry = zip.GetEntry(resgPath);
                if (entry is null || entry.Length > MirrorSource.MaxEntryBytes) return false;
                using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
                text = reader.ReadToEnd();
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return false; // a damaged or locked file counts as absent
        }
    }

    internal string PartPath(string asset) => Path.Combine(Dir, asset + ".part");

    /// <summary>True when the local file for <paramref name="asset"/> has exactly this size and SHA-256.</summary>
    internal bool Matches(MirrorAsset asset) => FileMatches(Path.Combine(Dir, asset.Asset), asset);

    private static bool FileMatches(string file, MirrorAsset asset)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length != asset.Size) return false;
            using var stream = File.OpenRead(file);
            return string.Equals(Convert.ToHexStringLower(SHA256.HashData(stream)), asset.Sha256, StringComparison.Ordinal);
        }
        catch (IOException) { return false; }
    }

    /// <summary>Moves verified <c>.part</c> files over their final names.</summary>
    internal void Install(IEnumerable<string> assets)
    {
        lock (_lock)
        {
            foreach (var asset in assets) File.Move(PartPath(asset), Path.Combine(Dir, asset), overwrite: true);
        }
    }

    /// <summary>Saves the manifest atomically; call it only after every file it names is in place.</summary>
    internal void SaveManifest(MirrorManifest manifest)
    {
        lock (_lock)
        {
            AtomicFile.WriteAllText(Path.Combine(Dir, ManifestFile), manifest.ToJson());
            _manifest = manifest;
        }
    }

    /// <summary>
    /// Deletes every <c>resg-*.zip</c> the current manifest does not name (dropped versions). A file that cannot be
    /// deleted is left for the next sweep.
    /// </summary>
    internal void SweepZips()
    {
        lock (_lock)
        {
            if (!Directory.Exists(Dir)) return;
            var named = (_manifest?.Versions ?? []).Select(v => v.Asset).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Delete(Directory.EnumerateFiles(Dir, "resg-*.zip").Where(f => !named.Contains(Path.GetFileName(f))));
        }
    }

    /// <summary>
    /// Deletes every <c>*.part</c> file except those of <paramref name="keepAssets"/>: a part that is still wanted may
    /// already be verified and is then reused by the next attempt; anything else is residue of a crash or an old sync.
    /// </summary>
    internal void SweepParts(IEnumerable<string> keepAssets)
    {
        lock (_lock)
        {
            if (!Directory.Exists(Dir)) return;
            var keep = keepAssets.Select(PartPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            Delete(Directory.EnumerateFiles(Dir, "*.part").Where(f => !keep.Contains(f)));
        }
    }

    private static void Delete(IEnumerable<string> files)
    {
        foreach (var file in files.ToList())
        {
            try { File.Delete(file); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { /* left for the next sweep */ }
        }
    }

    /// <summary>True when <paramref name="asset"/>'s <c>.part</c> file exists with exactly this size and SHA-256.</summary>
    internal bool PartMatches(MirrorAsset asset) => FileMatches(PartPath(asset.Asset), asset);

    private MirrorManifest? LoadManifest()
    {
        try { return MirrorManifest.Parse(File.ReadAllText(Path.Combine(Dir, ManifestFile))); }
        catch (Exception) { return null; }
    }
}
