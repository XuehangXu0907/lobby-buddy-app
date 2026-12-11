namespace LobbyBuddy.Core.Session;

/// <summary>
/// Time during which the game window was in front and no frame reached the engine. Only then can the player
/// click a card unseen, so time with the game behind another window or minimized never counts, before the first
/// frame or in a later gap. Capture thread only.
/// </summary>
public sealed class FrontGapClock
{
    private TimeSpan? _last;
    private bool _lastInFront;

    /// <summary>In-front time without frames since the last <see cref="Reset"/>.</summary>
    public TimeSpan Counted { get; private set; }

    /// <summary>
    /// The first observation, made some time after the game was first seen: when the window is in front, the time since
    /// first sight counts too (it was in front and no frame was seen); when not, nothing before counts.
    /// </summary>
    public void Start(TimeSpan now, bool inFront, TimeSpan sinceFirstSight)
    {
        Counted = inFront && sinceFirstSight > TimeSpan.Zero ? sinceFirstSight : TimeSpan.Zero;
        _last = now;
        _lastInFront = inFront;
    }

    /// <summary>Notes the window state at <paramref name="now"/>; the interval since the previous call counts when the game was in front then.</summary>
    public void Observe(TimeSpan now, bool inFront)
    {
        if (_last is { } last && _lastInFront && now > last) Counted += now - last;
        _last = now;
        _lastInFront = inFront;
    }

    /// <summary>A frame reached the engine at <paramref name="now"/>: the game is in front and nothing is missing.</summary>
    public void Reset(TimeSpan now)
    {
        Counted = TimeSpan.Zero;
        _last = now;
        _lastInFront = true;
    }
}
