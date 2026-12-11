using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace LobbyBuddy.Windows.League;

public static class LeagueInstall
{
    private const string GameProcess = "League of Legends";

    /// <summary>
    /// Directory of the running League client, else of the running game, else the first default install folder
    /// that exists.
    /// </summary>
    public static string? Find()
    {
        foreach (var p in Process.GetProcessesByName("LeagueClientUx"))
        {
            try
            {
                var dir = Path.GetDirectoryName(p.MainModule?.FileName);
                if (!string.IsNullOrEmpty(dir)) return dir;
            }
            catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { }
            finally { p.Dispose(); }
        }
        foreach (var p in Process.GetProcessesByName(GameProcess))
        {
            try
            {
                if (ImagePath(p.Id) is { } exe && FromGameExe(exe) is { } dir) return dir;
            }
            finally { p.Dispose(); }
        }
        foreach (var drive in new[] { @"C:\", @"D:\", @"E:\" })
        {
            var dir = Path.Combine(drive, "Riot Games", "League of Legends");
            if (Directory.Exists(dir)) return dir;
        }
        return null;
    }

    /// <summary>The install folder for the game's <c>&lt;install&gt;\Game\League of Legends.exe</c>; null for any other path.</summary>
    internal static string? FromGameExe(string exePath)
    {
        var gameDir = Path.GetDirectoryName(exePath);
        if (string.IsNullOrEmpty(gameDir) || !string.Equals(Path.GetFileName(gameDir), "Game", StringComparison.OrdinalIgnoreCase))
            return null;
        var install = Path.GetDirectoryName(gameDir);
        return string.IsNullOrEmpty(install) ? null : install;
    }

    /// <summary>
    /// The executable's path from Windows, asked with the least access right a process grants
    /// (PROCESS_QUERY_LIMITED_INFORMATION): nothing of the game's memory is read. Null when refused.
    /// </summary>
    private static string? ImagePath(int processId)
    {
        var handle = Native.OpenProcess(Native.ProcessQueryLimitedInformation, false, (uint)processId);
        if (handle == IntPtr.Zero) return null;
        try
        {
            var buffer = new StringBuilder(1024);
            var size = (uint)buffer.Capacity;
            return Native.QueryFullProcessImageName(handle, 0, buffer, ref size) ? buffer.ToString(0, (int)size) : null;
        }
        finally { Native.CloseHandle(handle); }
    }

    private static class Native
    {
        public const uint ProcessQueryLimitedInformation = 0x1000;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr OpenProcess(uint access, bool inherit, uint processId);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
        public static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder name, ref uint size);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr handle);
    }
}
