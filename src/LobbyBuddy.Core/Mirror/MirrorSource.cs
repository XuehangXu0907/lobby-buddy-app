namespace LobbyBuddy.Core.Mirror;

/// <summary>Where the statistics mirror lives and the limits applied to what it serves.</summary>
public static class MirrorSource
{
    /// <summary>
    /// Release assets of the data repository, also the champion win-rate file (see ChampionRatesFeed); the app never calls
    /// api.github.com or raw.githubusercontent.com.
    /// </summary>
    public static readonly Uri BaseUrl = new("https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/");

    /// <summary>Whether resg.top may be asked directly when the mirror cannot answer. It may not: the app only contacts GitHub.</summary>
    public const bool AllowResgFallback = false;

    /// <summary>The mirror counts as fresh while its manifest was checked at most this long ago.</summary>
    public static readonly TimeSpan Freshness = TimeSpan.FromDays(3);

    public const long MaxZipBytes = 200L * 1024 * 1024;
    public const long MaxEntryBytes = 20L * 1024 * 1024;
    public const long MaxManifestBytes = 1024 * 1024;
}
