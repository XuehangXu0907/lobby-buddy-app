using System.Text.RegularExpressions;
using LobbyBuddy.Core.Data;

namespace LobbyBuddy.Core.Mirror;

/// <summary>
/// Serves resg paths from the mirror folder. The app passes <c>null</c> as the fallback, so a file the mirror lacks
/// counts as no data and a stale mirror is read as it is. With a fallback (tests only; the app never builds one),
/// a fresh mirror is asked first; a stale or absent one only answers when the fallback cannot.
/// </summary>
public sealed partial class MirrorFetcher(MirrorFolder folder, IResgFetcher? fallback, TimeProvider time) : IResgFetcher
{
    public async Task<string> GetAsync(string path, CancellationToken ct)
    {
        if (folder.IsFresh(time.GetUtcNow()))
        {
            if (folder.TryRead(path, out var text)) return text;
            if (fallback is not null) return await fallback.GetAsync(path, ct);
            throw Unanswered(path);
        }

        // Stale or absent mirror: resg is the authority. Accepted limitation: when resg is down and the mirror's older
        // copy is served, the store may cache it under resg's newer collectedAt; the next collection replaces it.
        if (fallback is not null)
        {
            try { return await fallback.GetAsync(path, ct); }
            catch (ResgUnavailableException) when (folder.TryRead(path, out _)) { /* use the mirror's copy below */ }
        }
        if (folder.TryRead(path, out var old)) return old;
        throw Unanswered(path);
    }

    /// <summary>When the mirror job first found <paramref name="version"/> at resg, from the synced manifest.</summary>
    public DateTimeOffset? FirstSeen(string version) => folder.Manifest?.Versions.FirstOrDefault(v => v.Version == version)?.FirstSeenAt;

    /// <summary>A champion the job found missing at resg is a definite 404; anything else cannot be answered.</summary>
    private Exception Unanswered(string path)
    {
        var m = ChampionFile().Match(path);
        if (m.Success && folder.Manifest?.Versions.FirstOrDefault(v => v.Version == m.Groups[1].Value) is { } version
            && version.Missing.Contains(int.Parse(m.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture)))
            return new ResgNotFoundException(path);
        return new ResgUnavailableException($"the statistics mirror has no file {path}");
    }

    [GeneratedRegex(@"^api/v1/versions/([^/]+)/champions/(\d{1,9})(?:\.ac)?\.js$")]
    private static partial Regex ChampionFile();
}
