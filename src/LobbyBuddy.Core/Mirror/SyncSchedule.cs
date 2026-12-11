namespace LobbyBuddy.Core.Mirror;

/// <summary>
/// When the mirror is synchronized: at start, then daily after a success, again after 1 h, 2 h, 4 h, ... (at most 24 h) when the last tries
/// failed, and never while a game is in progress. A clock that went backwards makes a sync due.
/// </summary>
public static class SyncSchedule
{
    public static readonly TimeSpan Interval = TimeSpan.FromHours(24);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromHours(1);

    /// <summary>Wait after <paramref name="failures"/> failures in a row: 1 h, 2 h, 4 h, ..., at most <see cref="Interval"/>.</summary>
    public static TimeSpan RetryDelay(int failures)
        => failures <= 1 ? RetryInterval : TimeSpan.FromTicks(Math.Min(RetryInterval.Ticks << Math.Min(failures - 1, 10), Interval.Ticks));

    public static bool Due(DateTimeOffset? lastSuccess, DateTimeOffset? lastFailure, bool inGame, DateTimeOffset now, int failures = 1)
    {
        if (inGame) return false;
        var failed = lastFailure is { } f && (lastSuccess is null || f > lastSuccess);
        var last = failed ? lastFailure : lastSuccess;
        if (last is null || now < last.Value) return true;
        return now - last.Value >= (failed ? RetryDelay(failures) : Interval);
    }
}
