using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Capture;

public interface IFrameSource : IDisposable
{
    /// <summary>Captures a rectangle in physical screen pixels, or null when nothing could be captured yet.</summary>
    CapturedFrame? Capture(Rect screenRect);

    /// <summary>Why the last <see cref="Capture"/> that returned null did so (set on every null path); for the log.</summary>
    string? LastError { get; }
}
