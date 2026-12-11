using LobbyBuddy.Core.Screen;
using StbImageSharp;

namespace LobbyBuddy.Core.Tests;

/// <summary>PNG loaded as a BGRA frame.</summary>
internal sealed class Png(byte[] bgra, int width, int height)
{
    public byte[] Bgra { get; } = bgra;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public FrameView View => new(Bgra, Width, Height, Width * 4);

    public static Png Load(string fileName)
    {
        var path = Path.IsPathRooted(fileName) ? fileName : Path.Combine(TestPaths.Fixtures, "frames", fileName);
        using var stream = File.OpenRead(path);
        var img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
        var data = img.Data;
        for (var i = 0; i < data.Length; i += 4) (data[i], data[i + 2]) = (data[i + 2], data[i]);
        return new Png(data, img.Width, img.Height);
    }

    /// <summary>Nearest-neighbour upscale to a given size.</summary>
    public Png Resize(int newWidth, int newHeight)
    {
        var dst = new byte[newWidth * newHeight * 4];
        for (var y = 0; y < newHeight; y++)
        {
            var sy = Math.Min(Height - 1, y * Height / newHeight);
            for (var x = 0; x < newWidth; x++)
            {
                var sx = Math.Min(Width - 1, x * Width / newWidth);
                Array.Copy(Bgra, (sy * Width + sx) * 4, dst, (y * newWidth + x) * 4, 4);
            }
        }
        return new Png(dst, newWidth, newHeight);
    }
}
