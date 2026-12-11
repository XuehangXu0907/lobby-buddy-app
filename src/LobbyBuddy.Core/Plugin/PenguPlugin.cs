namespace LobbyBuddy.Core.Plugin;

/// <summary>
/// Finds Pengu Loader in a League client's loaded modules and the Lobby Buddy plugin in its plugins folder. The same
/// rule as Leagueforge's client check: Pengu's <c>core.dll</c>, or in its symlink mode a <c>version.dll</c> outside the
/// Windows folder that links to <c>core.dll</c>.
/// </summary>
public static class PenguPlugin
{
    /// <summary>The plugin's folder names: its name now and the one it had before.</summary>
    public static readonly IReadOnlyList<string> PluginFolders = ["lobby-buddy", "room-shuffle"];

    /// <summary>
    /// The Pengu Loader folder the client loaded it from, or null. <paramref name="linkTarget"/> gives a link's final
    /// target, or null when the file is not a link or cannot be read. File names compare case-insensitively.
    /// </summary>
    public static string? LoadedFolder(IEnumerable<string> modulePaths, string windowsDir, Func<string, string?> linkTarget)
    {
        var windows = windowsDir.TrimEnd('\\', '/') + "\\";
        foreach (var path in modulePaths)
        {
            if (string.IsNullOrEmpty(path)) continue;
            var name = Path.GetFileName(path);
            if (IsCore(path)) return Path.GetDirectoryName(path);
            if (string.Equals(name, "version.dll", StringComparison.OrdinalIgnoreCase)
                && !path.StartsWith(windows, StringComparison.OrdinalIgnoreCase)
                && linkTarget(path) is { } target && IsCore(target))
            {
                return Path.GetDirectoryName(target);
            }
        }
        return null;
    }

    /// <summary>True when the plugin is in <paramref name="penguFolder"/> and turned on (a turned-off one has <c>index.js_</c>).</summary>
    public static bool Installed(string penguFolder, Func<string, bool> fileExists) =>
        PluginFolders.Any(name => fileExists(Path.Combine(penguFolder, "plugins", name, "index.js")));

    private static bool IsCore(string path) => string.Equals(Path.GetFileName(path), "core.dll", StringComparison.OrdinalIgnoreCase);
}
