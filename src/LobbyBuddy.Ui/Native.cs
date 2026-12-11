using System.Runtime.InteropServices;

namespace LobbyBuddy.Ui;

internal static class Native
{
    public static readonly IntPtr HwndTopmost = new(-1), HwndNoTopmost = new(-2);

    /// <summary>DWMWA_USE_IMMERSIVE_DARK_MODE: the thin frame Windows draws around the window turns dark.</summary>
    public const int DwmUseDarkMode = 20;

    /// <summary>DWMWA_WINDOW_CORNER_PREFERENCE (Windows 11); DWMWCP_ROUND rounds the corners. Older Windows refuses it.</summary>
    public const int DwmCornerPreference = 33, DwmRoundCorners = 2;

    [DllImport("user32.dll")]
    public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    [DllImport("user32.dll")]
    public static extern bool ShowWindow(IntPtr hwnd, int cmd);

    [DllImport("dwmapi.dll")]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
}
