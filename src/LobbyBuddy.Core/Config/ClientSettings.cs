using System.Text.RegularExpressions;

namespace LobbyBuddy.Core.Config;

public static partial class ClientSettings
{
    [GeneratedRegex("""^\s*locale:\s*["']?([A-Za-z_\-]+)["']?\s*$""", RegexOptions.Multiline)]
    private static partial Regex LocaleLine();

    /// <summary>Reads the client's locale (for example en_US) from its settings YAML.</summary>
    public static string? ReadLocale(string yamlText)
    {
        var m = LocaleLine().Match(yamlText);
        return m.Success ? m.Groups[1].Value : null;
    }
}
