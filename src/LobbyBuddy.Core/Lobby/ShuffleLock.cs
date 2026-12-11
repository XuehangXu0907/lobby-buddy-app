namespace LobbyBuddy.Core.Lobby;

/// <summary>
/// The shuffle lock (shuffle-lock.js): after a team split was posted to the lobby chat, by anyone,
/// nobody may shuffle again for <see cref="LockMs"/>. Runs on the lobby's one synchronization context;
/// the window redraws the countdown on <see cref="Changed"/> and from its own timer.
/// </summary>
public sealed class ShuffleLock(TimeProvider time)
{
    public const int LockMs = 20000;

    private long _lockedUntil;

    /// <summary>Raised when a lock starts or is cleared.</summary>
    public event Action? Changed;

    /// <summary>
    /// When a team post starts the lock, in ms. A post that arrives while we watch the chat counts from
    /// the moment we saw it. One already there when the chat was first read counts from the earlier of
    /// that moment and its own timestamp, so a reload cannot restart the lock and an old post does not lock.
    /// </summary>
    public static long PostStart(long firstSeenMs, long? timestampMs, bool live)
    {
        if (live) return firstSeenMs;
        return timestampMs is { } stamp ? Math.Min(firstSeenMs, stamp) : firstSeenMs;
    }

    /// <summary>Whole seconds left, rounded up; 0 when unlocked.</summary>
    public static int Remaining(long lockedUntilMs, long nowMs) =>
        lockedUntilMs <= nowMs ? 0 : (int)((lockedUntilMs - nowMs + 999) / 1000);

    /// <summary>A team post that started at <paramref name="startMs"/>. Never moves the lock earlier; ignores a start already 20 s old.</summary>
    public void PostedAt(long startMs)
    {
        var until = startMs + LockMs;
        if (until <= _lockedUntil || until <= Now()) return;
        _lockedUntil = until;
        Notify();
    }

    public int Remaining() => Remaining(_lockedUntil, Now());

    public bool Locked => Remaining() > 0;

    public void Clear()
    {
        var was = _lockedUntil != 0;
        _lockedUntil = 0;
        if (was) Notify();
    }

    private long Now() => time.GetUtcNow().ToUnixTimeMilliseconds();

    // A failing listener must not break the lock, as the plugin's try/catch around onChange.
    private void Notify()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception)
        {
            // Nothing to log here; the lock state is already consistent.
        }
    }
}
