namespace LobbyBuddy.Core.Screen;

/// <summary>Maps the 1920x1080 reference grid to a game frame; the 16:9 area is centred and scaled by height.</summary>
public sealed class ScreenMap
{
    public ScreenMap(int width, int height)
    {
        Width = width;
        Height = height;
        Scale = height / (double)CardGeometry.RefHeight;
        OffsetX = (width - CardGeometry.RefWidth * Scale) / 2;
    }

    public int Width { get; }
    public int Height { get; }
    public double Scale { get; }
    public double OffsetX { get; }

    /// <summary>Source pixel under a reference point (floored, clamped inside the frame).</summary>
    public (int X, int Y) ToSource(double refX, double refY) =>
        (Math.Clamp((int)Math.Floor(OffsetX + refX * Scale), 0, Width - 1),
         Math.Clamp((int)Math.Floor(refY * Scale), 0, Height - 1));

    /// <summary>Source rectangle of a reference rectangle (corners floored, clamped to the frame).</summary>
    public Rect ToSource(Rect reference)
    {
        var x0 = Math.Clamp((int)Math.Floor(OffsetX + reference.X * Scale), 0, Width);
        var y0 = Math.Clamp((int)Math.Floor(reference.Y * Scale), 0, Height);
        var x1 = Math.Clamp((int)Math.Floor(OffsetX + reference.Right * Scale), 0, Width);
        var y1 = Math.Clamp((int)Math.Floor(reference.Bottom * Scale), 0, Height);
        return new Rect(x0, y0, x1 - x0, y1 - y0);
    }
}
