using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Advice;

public static class VersionChoice
{
    public const int MinChampionGames = 20000;

    /// <summary>The newest version once the champion has enough games there, else the one before it.</summary>
    public static string? Choose(IReadOnlyList<VersionInfo> versions, Func<string, int?> championGames)
    {
        var ordered = versions.OrderByDescending(v => v.CollectedAt).ToList();
        if (ordered.Count == 0) return null;
        if (championGames(ordered[0].Version) >= MinChampionGames) return ordered[0].Version;
        return ordered.Count > 1 ? ordered[1].Version : ordered[0].Version;
    }
}
