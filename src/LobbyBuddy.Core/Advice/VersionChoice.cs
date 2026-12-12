using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Advice;

public static class VersionChoice
{
    /// <summary>A new version is used from its 7th day: six days after it began.</summary>
    public static readonly TimeSpan NewVersionWait = TimeSpan.FromDays(6);

    /// <summary>
    /// The newest version from its 7th day on, else the one before it (the user's rule, 2026-12-11). A version counts as
    /// begun at the earlier of the previous version's last collection (that one stops growing when the patch changes)
    /// and <paramref name="firstSeen"/>, when the mirror first found it; the second bounds the wait should resg keep
    /// adding games to the old version.
    /// </summary>
    public static string? Choose(IReadOnlyList<VersionInfo> versions, DateTimeOffset now, Func<string, DateTimeOffset?>? firstSeen = null)
    {
        var ordered = versions.OrderByDescending(v => v.CollectedAt).ToList();
        if (ordered.Count == 0) return null;
        if (ordered.Count == 1) return ordered[0].Version;
        var began = ordered[1].CollectedAt;
        if (firstSeen?.Invoke(ordered[0].Version) is { } seen && seen < began) began = seen;
        return now >= began + NewVersionWait ? ordered[0].Version : ordered[1].Version;
    }
}
