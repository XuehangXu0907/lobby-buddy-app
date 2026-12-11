using System.Text.Json;

namespace LobbyBuddy.Core.Engine;

/// <summary>
/// The user's choices from the tray. <paramref name="Language"/> is a UI language code
/// (<c>en</c>, <c>zh-Hans</c>, <c>zh-Hant</c>, <c>ko</c>) or null to follow the League client.
/// <paramref name="PluginHandOver"/>: null, not decided yet; true, the duplicate tools are left to the Lobby Buddy Pengu
/// plugin while it runs in the client; false, refused.
/// <paramref name="BotReport"/>: report each finished game to Tuoz1 Bot (off by default; its token is kept elsewhere).
/// </summary>
public sealed record Settings(bool ShowLabels = true, bool ShowSynergy = true, string? Language = null, bool Diagnostics = false,
    bool AutoSwitch = false, bool AutoAccept = false, bool SwitchPrompt = true, bool BringToFront = true,
    int? WindowLeft = null, int? WindowTop = null, bool WindowShownOnce = false, bool? PluginHandOver = null,
    bool BotReport = false)
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
    };

    /// <summary>Reads the settings file; defaults when it is missing or unreadable.</summary>
    public static Settings Load(string path)
    {
        try
        {
            return JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new Settings();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return new Settings();
        }
    }

    /// <summary>Writes the file through a temporary file so a crash never leaves half a file.</summary>
    public void Save(string path) => AtomicFile.WriteAllText(path, JsonSerializer.Serialize(this, Json));
}
