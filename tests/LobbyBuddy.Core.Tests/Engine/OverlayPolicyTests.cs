using LobbyBuddy.Core.Config;
using LobbyBuddy.Core.Engine;

namespace LobbyBuddy.Core.Tests.Engine;

public class OverlayPolicyTests
{
    [Theory]
    [InlineData(false, false, true, 2560, 1440, WindowMode.Borderless, true, false)]
    [InlineData(true, true, true, 2560, 1440, WindowMode.Borderless, true, false)]
    [InlineData(true, false, false, 2560, 1440, WindowMode.Borderless, true, false)]
    [InlineData(true, false, true, 0, 0, WindowMode.Borderless, true, false)]
    [InlineData(true, false, true, 2560, 1440, WindowMode.Fullscreen, true, false)]
    [InlineData(true, false, true, 2560, 1440, WindowMode.Borderless, false, false)]
    [InlineData(true, false, true, 2560, 1440, WindowMode.Borderless, true, true)]
    [InlineData(true, false, true, 1920, 1080, WindowMode.Windowed, true, true)]
    [InlineData(true, false, true, 1920, 1080, WindowMode.Unknown, true, true)]
    [InlineData(true, false, true, 1920, 0, WindowMode.Borderless, true, false)]
    public void OverlayPolicy_cases(bool exists, bool minimized, bool foreground, int w, int h, WindowMode mode, bool enabled, bool show)
        => Assert.Equal(show, OverlayPolicy.ShouldShow(exists, minimized, foreground, w, h, mode, enabled));
}
