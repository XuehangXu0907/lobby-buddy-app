namespace LobbyBuddy.Core.Session;

public enum GameEventKind { None, Started, Ended }

/// <summary>Turns a stream of live snapshots (null = no answer) into game start and end events.</summary>
public sealed class GameWatcher
{
    private static readonly TimeSpan SilenceLimit = TimeSpan.FromSeconds(10);
    private const double BackwardJump = 30;

    private DateTimeOffset _lastSeen;
    private double _lastGameTime;

    public GameSession? Current { get; private set; }

    public GameEventKind Update(LiveSnapshot? snapshot, DateTimeOffset now)
    {
        if (snapshot == null)
        {
            if (Current != null && now - _lastSeen >= SilenceLimit)
            {
                Current = null;
                return GameEventKind.Ended;
            }
            return GameEventKind.None;
        }

        if (Current != null && snapshot.GameTime < _lastGameTime - BackwardJump)
        {
            // A new game began right after the old one; the next snapshot starts it.
            Current = null;
            _lastGameTime = snapshot.GameTime;
            return GameEventKind.Ended;
        }

        _lastSeen = now;
        _lastGameTime = snapshot.GameTime;
        var started = Current == null;
        if (started) Current = new GameSession(snapshot.GameTime, snapshot.GameMode);
        Current!.Observe(snapshot, now);
        return started ? GameEventKind.Started : GameEventKind.None;
    }
}
