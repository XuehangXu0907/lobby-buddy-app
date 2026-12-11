namespace LobbyBuddy.Windows.Capture;

public static class CaptureExclusion
{
    /// <summary>Hides a window from screen capture (WDA_EXCLUDEFROMCAPTURE, Windows 10 2004+).</summary>
    public static bool Exclude(IntPtr hwnd)
        => NativeMethods.SetWindowDisplayAffinity(hwnd, NativeMethods.WdaExcludeFromCapture);
}
