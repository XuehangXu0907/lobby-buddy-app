namespace LobbyBuddy.Core.Config;

public sealed record Lockfile(int Port, string Password)
{
    /// <summary>Parses <c>LeagueClient:pid:port:password:https</c>; null when malformed.</summary>
    public static Lockfile? Parse(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length < 5) return null;
        if (!int.TryParse(parts[2], out var port) || port <= 0) return null;
        var password = string.Join(':', parts[3..^1]);
        return password.Length == 0 ? null : new Lockfile(port, password);
    }

    /// <summary>The password never appears in text (logs, exception messages).</summary>
    public override string ToString() => $"Lockfile {{ Port = {Port}, Password = *** }}";
}
