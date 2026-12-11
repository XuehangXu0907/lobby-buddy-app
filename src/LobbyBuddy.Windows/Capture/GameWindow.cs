using System.Diagnostics;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Capture;

public sealed record GameWindowInfo(IntPtr Handle, Rect ClientOnScreen, bool Minimized, bool Foreground);

public static class GameWindow
{
    private const string ProcessName = "League of Legends";
    private const string WindowClass = "RiotWindowClass";

    /// <summary>Finds the game window; the client rectangle is in physical pixels (the process is PerMonitorV2).</summary>
    public static GameWindowInfo? Find()
    {
        var pids = new HashSet<uint>();
        foreach (var p in Process.GetProcessesByName(ProcessName))
        {
            pids.Add((uint)p.Id);
            p.Dispose();
        }
        if (pids.Count == 0) return null;

        IntPtr found = IntPtr.Zero;
        var className = new char[64];
        NativeMethods.EnumWindows((hwnd, _) =>
        {
            NativeMethods.GetWindowThreadProcessId(hwnd, out var pid);
            if (!pids.Contains(pid) || !NativeMethods.IsWindowVisible(hwnd)) return true;
            var n = NativeMethods.GetClassName(hwnd, className, className.Length);
            if (new string(className, 0, n) != WindowClass) return true;
            found = hwnd;
            return false;
        }, IntPtr.Zero);
        return found == IntPtr.Zero ? null : Describe(found);
    }

    /// <summary>
    /// Re-reads position, size, minimized and foreground state of a window found earlier, without searching
    /// processes (cheap enough for every frame). Null once the window is gone or hidden.
    /// </summary>
    public static GameWindowInfo? Refresh(GameWindowInfo known)
        => NativeMethods.IsWindow(known.Handle) && NativeMethods.IsWindowVisible(known.Handle) ? Describe(known.Handle) : null;

    private static GameWindowInfo? Describe(IntPtr hwnd)
    {
        var minimized = NativeMethods.IsIconic(hwnd);
        if (!NativeMethods.GetClientRect(hwnd, out var client)) return null;
        var origin = new NativeMethods.POINT { X = 0, Y = 0 };
        if (!NativeMethods.ClientToScreen(hwnd, ref origin)) return null;
        var rect = new Rect(origin.X, origin.Y, client.Right - client.Left, client.Bottom - client.Top);
        return new GameWindowInfo(hwnd, rect, minimized, NativeMethods.GetForegroundWindow() == hwnd);
    }
}
