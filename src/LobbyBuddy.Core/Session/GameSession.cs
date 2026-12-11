namespace LobbyBuddy.Core.Session;

/// <summary>
/// One game: its mode, the player's champion and the augments picked so far. Snapshots arrive on the polling
/// thread; picks, <see cref="Held"/> and <see cref="BeginFrames"/> belong to the capture thread.
/// </summary>
public sealed class GameSession
{
    /// <summary>
    /// The held list is complete only if the game was in front without frames for at most this long (seconds): no
    /// first pick in 447 recorded games came before 10.96 s. A game first seen after this game time is unknown at once.
    /// </summary>
    public const double HeldKnownLimit = 10;

    /// <summary>
    /// After frames have flowed once, a later gap in front of the game of this long (seconds) may hide a pick, since a
    /// pick takes a click on a card; the 10 s budget only covers the wait before the first frame.
    /// </summary>
    public const double ResumedGapLimit = 2;

    private readonly object _gate = new();
    private readonly List<int> _held = [];
    private readonly Dictionary<string, int> _seen = new();
    private readonly List<string> _seenOrder = [];
    private readonly Dictionary<string, string> _names = new();
    private volatile bool _heldKnown;
    private bool _framesBegun; // capture thread only
    private volatile GameClock? _clock;

    public GameSession(double firstGameTime, string? gameMode = null)
    {
        FirstGameTime = firstGameTime;
        GameMode = gameMode;
        _heldKnown = firstGameTime <= HeldKnownLimit;
    }

    /// <summary>Game time of the first snapshot.</summary>
    public double FirstGameTime { get; }

    /// <summary>The Live API's game mode, null when it was not reported.</summary>
    public string? GameMode { get; }

    public bool IsMayhem => GameModes.IsMayhem(GameMode);

    public bool HeldKnown => _heldKnown;

    /// <summary>Picks seen from the game start; null when some may have been missed.</summary>
    public IReadOnlyList<int>? Held => HeldKnown ? _held : null;

    /// <summary>Most observed alias of the active player (Viego changes name while possessing); ties go to the first seen.</summary>
    public string? ChampionAlias
    {
        get { lock (_gate) return BestAlias(); }
    }

    /// <summary>The champion as the game names it (in the game's language) for <see cref="ChampionAlias"/>, else the alias.</summary>
    public string? ChampionName
    {
        get
        {
            lock (_gate)
            {
                var alias = BestAlias();
                return alias is null ? null : _names.GetValueOrDefault(alias, alias);
            }
        }
    }

    public void Observe(LiveSnapshot s, DateTimeOffset at)
    {
        _clock = new GameClock(s.GameTime, at);
        if (LiveClientParser.Me(s) is not { } me) return;
        var alias = me.ChampionAlias;
        lock (_gate)
        {
            if (_seen.TryGetValue(alias, out var n)) _seen[alias] = n + 1;
            else { _seen[alias] = 1; _seenOrder.Add(alias); }
            if (me.ChampionName is { } name) _names[alias] = name;
        }
    }

    /// <summary>Game time at <paramref name="at"/>: the latest snapshot's game time plus the wall time since it.</summary>
    public double? GameTimeAt(DateTimeOffset at) => _clock is { } c ? c.GameTime + (at - c.At).TotalSeconds : null;

    /// <summary>
    /// Frames reach the engine from <paramref name="at"/> on, after none: the game's start or a gap such as exclusive
    /// fullscreen. Picks need the game in front, so only <paramref name="frontWithoutFrames"/> (the time the game
    /// window was in front with no frame, see <see cref="FrontGapClock"/>) counts: more than
    /// <see cref="HeldKnownLimit"/> before the first frame of the game, or at least <see cref="ResumedGapLimit"/>
    /// after frames have flowed, makes the held list unknown. Returns the game time at that moment (null when no
    /// snapshot gave one).
    /// </summary>
    public double? BeginFrames(DateTimeOffset at, TimeSpan frontWithoutFrames)
    {
        var gap = frontWithoutFrames.TotalSeconds;
        if (_framesBegun ? gap >= ResumedGapLimit : gap > HeldKnownLimit) MarkHeldUnknown();
        _framesBegun = true;
        return GameTimeAt(at);
    }

    public void MarkHeldUnknown() => _heldKnown = false;

    public void OnPick(int augmentId) => _held.Add(augmentId);

    private string? BestAlias()
    {
        string? best = null;
        var bestCount = 0;
        foreach (var a in _seenOrder)
            if (_seen[a] > bestCount) { best = a; bestCount = _seen[a]; }
        return best;
    }

    private sealed record GameClock(double GameTime, DateTimeOffset At);
}
