namespace LobbyBuddy.Core.Session;

public static class GameModes
{
    /// <summary>The Live Client Data <c>gameMode</c> of ARAM Mayhem.</summary>
    public const string Mayhem = "KIWI";

    /// <summary>True for Mayhem; a missing mode also counts, so a renamed or dropped field never hides the labels.</summary>
    public static bool IsMayhem(string? gameMode) => gameMode is null || gameMode == Mayhem;
}
