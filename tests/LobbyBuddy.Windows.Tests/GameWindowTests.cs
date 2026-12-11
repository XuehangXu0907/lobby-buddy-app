using System.Drawing;
using System.Windows.Forms;
using LobbyBuddy.Windows.Capture;

namespace LobbyBuddy.Windows.Tests;

// Shows one small, blank window of its own for a moment; captures nothing.
[Collection("Desktop")]
[Trait("Category", "Desktop")]
public class GameWindowTests
{
    [Fact]
    public void Refresh_follows_a_known_window_until_it_is_gone()
    {
        using var form = new Form
        {
            FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual,
            ShowInTaskbar = false,
            Bounds = new Rectangle(40, 40, 160, 90),
        };
        form.Show();
        var stale = new GameWindowInfo(form.Handle, default, Minimized: true, Foreground: false);

        var info = GameWindow.Refresh(stale);
        Assert.NotNull(info);
        Assert.Equal(form.Handle, info.Handle);
        Assert.False(info.Minimized);
        var origin = form.PointToScreen(Point.Empty);
        Assert.Equal(new LobbyBuddy.Core.Screen.Rect(origin.X, origin.Y, form.ClientSize.Width, form.ClientSize.Height), info.ClientOnScreen);

        form.Hide();
        Assert.Null(GameWindow.Refresh(stale));
        form.Close();
        Assert.Null(GameWindow.Refresh(stale));
    }
}
