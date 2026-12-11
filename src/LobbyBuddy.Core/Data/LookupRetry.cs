namespace LobbyBuddy.Core.Data;

/// <summary>
/// When to look up a game's statistics again: while the game has none and the last try failed or did not know the
/// champion yet, after 30 s, 1 min, 2 min, then every 4 min, with at most five tries per game.
/// </summary>
public static class LookupRetry
{
    private static readonly TimeSpan[] Delays = [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4)];

    public const int MaxTries = 5;

    /// <summary>True while another try is allowed after <paramref name="triesMade"/> tries in this game.</summary>
    public static bool MayTryAgain(int triesMade) => triesMade < MaxTries;

    /// <summary>The wait before retry number <paramref name="retry"/> (0 is the first retry).</summary>
    public static TimeSpan Delay(int retry) => Delays[Math.Clamp(retry, 0, Delays.Length - 1)];

    /// <summary>
    /// True without data when the champion was not known yet (<paramref name="alias"/> null) or the lookup failed;
    /// false once data arrived or resg definitely has none for the champion.
    /// </summary>
    public static bool ShouldRetry(string? alias, ChampionLookup lookup)
        => lookup.Data is null && (alias is null || lookup.Error is not null);
}
