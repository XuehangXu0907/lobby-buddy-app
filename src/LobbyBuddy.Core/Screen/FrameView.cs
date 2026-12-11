namespace LobbyBuddy.Core.Screen;

/// <summary>Read-only view of a BGRA frame.</summary>
public readonly ref struct FrameView(ReadOnlySpan<byte> bgra, int width, int height, int stride)
{
    public ReadOnlySpan<byte> Bgra { get; } = bgra;
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Stride { get; } = stride;
}
