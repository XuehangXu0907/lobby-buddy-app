using System.Diagnostics;
using System.Globalization;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Config;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Session;
using LobbyBuddy.Windows.Capture;
using LobbyBuddy.Windows.Diagnostics;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.App;

/// <summary>The game being watched: its engine and session, the client's augment names, game.cfg and the diagnostics folder name.</summary>
internal sealed record CaptureGame(AdvisorEngine Engine, GameSession Session, AugmentCatalog Catalog, string? GameCfgPath, string Stamp);

/// <summary>
/// The one capture thread (capture and OCR are not thread-safe): finds the game window, applies the overlay
/// policy, captures the client area, feeds the engine at its pace and saves diagnostics when they are on.
/// When frames first reach the engine, or come back after exclusive fullscreen stopped them, the session decides
/// whether picks may have been missed (<paramref name="heldUnknown"/> is told). A frame that cannot be captured
/// hides the labels and is logged with its reason. Errors are logged and never end the thread.
/// </summary>
internal sealed class CaptureLoop(
    OverlaySink sink, DiagnosticsWriter diagnostics, Func<Settings> settings, Action<bool> fullscreenChanged, Action<GameSession> heldUnknown)
{
    private static readonly TimeSpan FindInterval = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan NoGameDelay = TimeSpan.FromMilliseconds(500);
    private static readonly TimeSpan NoCaptureDelay = CaptureSchedule.Idle;
    private static readonly TimeSpan ErrorDelay = TimeSpan.FromSeconds(1);
    private static readonly TimeSpan NullGap = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan MinSleep = TimeSpan.FromMilliseconds(10);

    private readonly CancellationTokenSource _cts = new();
    // One clock for all frames: a recreated capture source restarts its own, and the engine needs time to move forward.
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private volatile CaptureGame? _next;
    private Thread? _thread;

    // Capture thread only.
    private CaptureGame? _game;
    private IFrameSource? _source;
    private GameWindowInfo? _window;
    private long _lastFind;
    private WindowMode _mode = WindowMode.Unknown;
    private DateTime _cfgWrite;
    private bool _fullscreen;
    private bool _framesFlowing; // frames reach the engine since the game's start or the last gap
    private bool _framesSeen;
    private readonly NullRun _nullRun = new(NullGap); // the current run of attempts that gave no frame
    private bool _frontStarted;
    private FrontGapClock _front = new(); // time in front without frames: only that can hide picks
    private DiagnosticsRecorder? _recorder;

    public void Start()
    {
        _thread = new Thread(Run) { IsBackground = true, Name = "LobbyBuddy capture" };
        _thread.Start();
    }

    /// <summary>Starts watching a game (null stops). Takes effect on the next iteration of the capture thread.</summary>
    public void Watch(CaptureGame? game) => _next = game;

    public void Stop()
    {
        _cts.Cancel();
        _thread?.Join(TimeSpan.FromSeconds(3));
    }

    private void Run()
    {
        var ct = _cts.Token;
        while (!ct.IsCancellationRequested)
        {
            var started = Stopwatch.GetTimestamp();
            TimeSpan delay;
            try
            {
                delay = Iterate();
            }
            catch (Exception e)
            {
                Log.ErrorThrottled("capture", "capture failed", e);
                sink.Hide(); // labels drawn before must not stay frozen over the game
                ReleaseSource(); // recreated on the next frame
                delay = ErrorDelay;
            }
            var wait = delay - Stopwatch.GetElapsedTime(started);
            if (ct.WaitHandle.WaitOne(wait < MinSleep ? MinSleep : wait)) break;
        }
        ReleaseSource();
    }

    private TimeSpan Iterate()
    {
        var game = _next;
        if (game is null)
        {
            if (_game is not null) StopWatching();
            return NoGameDelay;
        }
        if (!ReferenceEquals(game, _game)) BeginWatching(game);

        UpdateWindow(game);
        var w = _window;
        var inFront = w is { Foreground: true, Minimized: false };
        if (_frontStarted) _front.Observe(_clock.Elapsed, inFront);
        else
        {
            // The wait for client info and the polling came before this first look: that time counts when the game is in front.
            _frontStarted = true;
            var since = game.Session.GameTimeAt(DateTimeOffset.UtcNow) - game.Session.FirstGameTime;
            _front.Start(_clock.Elapsed, inFront, TimeSpan.FromSeconds(since ?? 0));
        }
        var current = settings();
        bool Allowed(bool enabled) => OverlayPolicy.ShouldShow(w is not null, w?.Minimized ?? false, w?.Foreground ?? false,
            w?.ClientOnScreen.Width ?? 0, w?.ClientOnScreen.Height ?? 0, _mode, enabled);

        // Pixels are read only while the game is in front: the duplicated screen would show another window otherwise.
        // Picks are tracked even with labels turned off, so the held list stays right if they are turned on again.
        sink.SetTarget(w?.ClientOnScreen ?? default, Allowed(current.ShowLabels));
        var fullscreen = w is not null && _mode == WindowMode.Fullscreen;
        SetFullscreen(fullscreen);
        if (fullscreen) _framesFlowing = false; // the player can pick while nothing is captured: a gap
        if (w is null || !Allowed(true))
        {
            _nullRun.NotCapturing(); // a run of failures ends when nothing is attempted
            return NoCaptureDelay;
        }

        _source ??= new DesktopDuplicationSource();
        using var frame = _source.Capture(w.ClientOnScreen);
        if (frame is null)
        {
            // Labels drawn before must not stay frozen over the game while nothing can be captured.
            sink.Hide();
            Log.WarnThrottled("capture-null", $"no frame captured: {_source.LastError ?? "no reason given"}");
            // A longer run is a gap like exclusive fullscreen: the game is in front, so the player can pick meanwhile.
            if (_nullRun.NoFrame(_clock.Elapsed)) _framesFlowing = false;
            return NoCaptureDelay;
        }
        _nullRun.Frame();
        var time = _clock.Elapsed;
        if (!_framesFlowing) BeginFrames(game.Session);
        _front.Reset(time);

        var tick = game.Engine.OnFrame(frame.View, time);
        foreach (var pick in tick.Picks)
            Log.Info($"pick: {pick.AugmentId} {game.Catalog.Get(pick.AugmentId)?.Name ?? "?"} (layout {pick.Layout}, slot {pick.Slot})");

        if (current.Diagnostics) Record(game, frame, time, tick);
        else _recorder?.Reset();
        return tick.NextDelay;
    }

    private void BeginWatching(CaptureGame game)
    {
        _game = game;
        _window = null;
        _lastFind = 0;
        _mode = WindowMode.Unknown;
        _cfgWrite = default;
        _framesFlowing = false;
        _framesSeen = false;
        _nullRun.NotCapturing();
        _front = new FrontGapClock();
        _frontStarted = false;
        _recorder = new DiagnosticsRecorder(game.Catalog);
    }

    /// <summary>Frames reach the engine again (or for the first time): picks made before may not have been seen.</summary>
    private void BeginFrames(GameSession session)
    {
        var wasKnown = session.HeldKnown;
        var at = session.BeginFrames(DateTimeOffset.UtcNow, _front.Counted);
        Log.Info($"frames {(_framesSeen ? "resumed" : "began")} at game time {Seconds(at)} (game first seen at {Seconds(session.FirstGameTime)}, {_front.Counted.TotalSeconds.ToString("F1", CultureInfo.InvariantCulture)} s in front without frames): "
                 + (session.HeldKnown ? "picks known from the start" : wasKnown ? "earlier picks may be missed, held list now unknown" : "held list unknown"));
        _framesFlowing = true;
        _framesSeen = true;
        if (wasKnown && !session.HeldKnown) heldUnknown(session);
    }

    private static string Seconds(double? time) => time is { } t ? t.ToString("F1", CultureInfo.InvariantCulture) + " s" : "unknown";

    private void StopWatching()
    {
        _game = null;
        _window = null;
        _recorder = null;
        sink.SetTarget(default, false);
        SetFullscreen(false);
        ReleaseSource(); // capture stops between games
    }

    private void UpdateWindow(CaptureGame game)
    {
        if (Stopwatch.GetElapsedTime(_lastFind) >= FindInterval)
        {
            _window = GameWindow.Find();
            _lastFind = Stopwatch.GetTimestamp();
            UpdateWindowMode(game.GameCfgPath);
        }
        else if (_window is not null)
        {
            _window = GameWindow.Refresh(_window); // every frame: foreground and position change at once
        }
    }

    private void UpdateWindowMode(string? path)
    {
        if (path is null) return;
        try
        {
            if (!File.Exists(path)) return;
            var written = File.GetLastWriteTimeUtc(path);
            if (written == _cfgWrite) return;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream);
            var mode = GameConfig.ReadWindowMode(reader.ReadToEnd());
            _cfgWrite = written;
            if (mode != _mode) Log.Info($"game window mode: {mode}");
            _mode = mode;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // keep the last mode
    }

    private void Record(CaptureGame game, CapturedFrame frame, TimeSpan time, EngineTick tick)
    {
        try
        {
            if (_recorder?.Observe(frame.View, time, tick) is not { } record) return;
            diagnostics.SaveScreen(game.Stamp, record.Layout, record.Strips, record.Decision);
            Log.Info($"diagnostics saved: layout {record.Layout}, pick {record.Decision.Pick?.AugmentId.ToString() ?? "none"}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or System.Runtime.InteropServices.ExternalException)
        {
            Log.ErrorThrottled("diagnostics", "saving diagnostics failed", e);
        }
    }

    private void SetFullscreen(bool fullscreen)
    {
        if (fullscreen == _fullscreen) return;
        _fullscreen = fullscreen;
        if (fullscreen) Log.Info("the game is in exclusive fullscreen: labels are not shown");
        fullscreenChanged(fullscreen);
    }

    // Called from the error path too: nothing here may escape and end the thread.
    private void ReleaseSource()
    {
        var source = _source;
        _source = null;
        try { source?.Dispose(); }
        catch (Exception e) { Log.ErrorThrottled("capture-release", "releasing the capture failed", e); }
    }
}
