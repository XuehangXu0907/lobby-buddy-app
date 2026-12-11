using LobbyBuddy.Core.Screen;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Core.Tests.Ui;

public class WindowPlacementTests
{
    private static readonly Rect[] Areas = [new Rect(0, 0, 1920, 1040), new Rect(-1280, 100, 1280, 900)];

    [Fact]
    public void Placement_keeps_a_visible_position_else_centres()
    {
        Assert.Equal((100, 50), WindowPlacement.Restore(100, 50, Areas));
        Assert.Equal((-1200, 200), WindowPlacement.Restore(-1200, 200, Areas)); // second monitor
        Assert.Equal((1879, 1029), WindowPlacement.Restore(1879, 1029, Areas)); // probe (1919, 1039) is the last pixel inside

        Assert.Null(WindowPlacement.Restore(null, 50, Areas));
        Assert.Null(WindowPlacement.Restore(50, null, Areas));
        Assert.Null(WindowPlacement.Restore(3000, 50, Areas));      // monitor gone
        Assert.Null(WindowPlacement.Restore(1880, 50, Areas));      // probe at x = 1920, outside
        Assert.Null(WindowPlacement.Restore(100, 1030, Areas));     // probe at y = 1040, outside
        Assert.Null(WindowPlacement.Restore(100, 50, []));
    }
}
