namespace LobbyBuddy.Core.Session;

/// <summary>
/// A run of capture attempts that gave no frame. A run of at least <paramref name="gap"/> counts as a gap in the
/// frames. Iterations that attempt no capture (the game is minimized or not in front) end the run. Capture thread only.
/// </summary>
public sealed class NullRun(TimeSpan gap)
{
    private TimeSpan? _since;

    /// <summary>An attempt at <paramref name="now"/> gave no frame; true once the run has lasted the gap.</summary>
    public bool NoFrame(TimeSpan now)
    {
        _since ??= now;
        return now - _since >= gap;
    }

    /// <summary>A frame was captured.</summary>
    public void Frame() => _since = null;

    /// <summary>No capture was attempted: the run is over.</summary>
    public void NotCapturing() => _since = null;
}
