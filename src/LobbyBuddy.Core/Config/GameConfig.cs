namespace LobbyBuddy.Core.Config;

public enum WindowMode { Fullscreen = 0, Windowed = 1, Borderless = 2, Unknown = -1 }

public static class GameConfig
{
    /// <summary>Reads [General] WindowMode from game.cfg text (mapping to be verified live).</summary>
    public static WindowMode ReadWindowMode(string gameCfgText)
    {
        var inGeneral = false;
        foreach (var raw in gameCfgText.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('['))
            {
                inGeneral = line.Equals("[General]", StringComparison.OrdinalIgnoreCase);
                continue;
            }
            if (!inGeneral) continue;
            var eq = line.IndexOf('=');
            if (eq < 0 || !line[..eq].Trim().Equals("WindowMode", StringComparison.OrdinalIgnoreCase)) continue;
            return int.TryParse(line[(eq + 1)..].Trim(), out var v) && v is >= 0 and <= 2
                ? (WindowMode)v
                : WindowMode.Unknown;
        }
        return WindowMode.Unknown;
    }
}
