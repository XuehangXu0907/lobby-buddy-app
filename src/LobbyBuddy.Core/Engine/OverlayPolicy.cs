using LobbyBuddy.Core.Config;

namespace LobbyBuddy.Core.Engine;

public static class OverlayPolicy
{
    /// <summary>
    /// Labels may be drawn only over a game window that exists, is not minimized, is in the foreground, has a
    /// non-empty client area and is not exclusive fullscreen (an overlay cannot draw over that), and only when
    /// labels are turned on.
    /// </summary>
    public static bool ShouldShow(bool exists, bool minimized, bool foreground, int width, int height, WindowMode mode, bool enabled)
        => exists && !minimized && foreground && width > 0 && height > 0 && mode != WindowMode.Fullscreen && enabled;
}
