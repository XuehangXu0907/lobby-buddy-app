using System.Buffers;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Capture;

/// <summary>A BGRA frame in a pooled buffer. Dispose returns the buffer to the pool.</summary>
public sealed class CapturedFrame : IDisposable
{
    private byte[]? _buffer;

    public CapturedFrame(int width, int height, TimeSpan time)
    {
        Width = width;
        Height = height;
        Stride = width * 4;
        Time = time;
        _buffer = ArrayPool<byte>.Shared.Rent(Stride * height);
    }

    public int Width { get; }
    public int Height { get; }
    public int Stride { get; }
    public TimeSpan Time { get; }

    /// <summary>True when the frame holds a newly acquired desktop image, false for a copy returned on timeout.</summary>
    public bool IsFresh { get; internal set; }

    public FrameView View
    {
        get
        {
            var buffer = _buffer ?? throw new ObjectDisposedException(nameof(CapturedFrame));
            return new FrameView(buffer.AsSpan(0, Stride * Height), Width, Height, Stride);
        }
    }

    /// <summary>Writable pixels, for the capture source filling the frame.</summary>
    internal Span<byte> Pixels
        => (_buffer ?? throw new ObjectDisposedException(nameof(CapturedFrame))).AsSpan(0, Stride * Height);

    public CapturedFrame Copy(TimeSpan time)
    {
        var copy = new CapturedFrame(Width, Height, time);
        Pixels.CopyTo(copy.Pixels);
        return copy;
    }

    public void Dispose()
    {
        var buffer = Interlocked.Exchange(ref _buffer, null);
        if (buffer != null) ArrayPool<byte>.Shared.Return(buffer);
    }
}
