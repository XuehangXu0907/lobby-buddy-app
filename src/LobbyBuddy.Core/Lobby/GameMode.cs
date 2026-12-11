using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lobby;

/// <summary>The game mode of a gameflow session.</summary>
public static class GameMode
{
    /// <summary>ARAM Mayhem's mode name in the client, as the Pengu plugin reads it.</summary>
    public const string Mayhem = "KIWI";

    /// <summary>Whether <paramref name="gameflowSession"/> is ARAM Mayhem: <c>gameData.queue.gameMode</c> is <c>KIWI</c>.</summary>
    public static bool IsMayhem(JsonNode? gameflowSession) =>
        (gameflowSession as JsonObject)?["gameData"] is JsonObject game && game["queue"] is JsonObject queue
        && queue["gameMode"] is JsonValue mode && mode.TryGetValue<string>(out var name)
        && string.Equals(name, Mayhem, StringComparison.Ordinal);
}
