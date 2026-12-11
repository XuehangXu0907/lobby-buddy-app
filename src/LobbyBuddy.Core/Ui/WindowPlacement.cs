using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Ui;

/// <summary>Decides whether the saved window position is still on a screen.</summary>
public static class WindowPlacement
{
    /// <summary>The saved top-left when the point (left + 40, top + 10) lies in a working area; else null (centre on the primary screen).</summary>
    public static (int Left, int Top)? Restore(int? left, int? top, IReadOnlyList<Rect> workingAreas)
    {
        if (left is not { } l || top is not { } t) return null;
        var x = l + 40;
        var y = t + 10;
        foreach (var a in workingAreas)
            if (x >= a.X && x < a.Right && y >= a.Y && y < a.Bottom) return (l, t);
        return null;
    }
}
