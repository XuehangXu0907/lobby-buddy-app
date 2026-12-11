using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Plugin;

/// <summary>
/// Whether the Lobby Buddy Pengu plugin runs in the client: checked when the client connects and every
/// <see cref="Interval"/> while it stays connected, and false at once when it disconnects. The plugin only loads when
/// the client starts or reloads, so a result may be up to one interval old.
/// </summary>
public sealed class PluginWatch(IPluginProbe probe, TimeProvider time, Action<string>? log = null) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly object _gate = new();
    private ITimer? _timer;
    private int _generation;
    private bool _running;
    private bool _disposed;

    /// <summary>True while the last check found the plugin and the client has not disconnected since.</summary>
    public bool Running
    {
        get
        {
            lock (_gate) return _running;
        }
    }

    /// <summary>Raised, on the thread that checked, when <see cref="Running"/> changes.</summary>
    public event Action? Changed;

    /// <summary>The client link's state changed; the same shape as <see cref="ClientLink.StateChanged"/>.</summary>
    public void OnLinkState(LinkState state, ILcuApi? api)
    {
        ITimer? stopped = null;
        bool changed;
        lock (_gate)
        {
            if (_disposed) return;
            _generation++;
            if (state != LinkState.Disconnected)
            {
                _timer ??= time.CreateTimer(_ => Check(), null, Interval, Interval);
                changed = false;
            }
            else
            {
                stopped = _timer;
                _timer = null;
                changed = _running;
                _running = false;
            }
        }
        stopped?.Dispose();
        if (state != LinkState.Disconnected) Check();
        else if (changed) Report(false);
    }

    public void Dispose()
    {
        ITimer? timer;
        lock (_gate)
        {
            _disposed = true;
            _generation++;
            timer = _timer;
            _timer = null;
        }
        timer?.Dispose();
    }

    // The probe runs outside the lock; a result from before the last link change is dropped.
    private void Check()
    {
        int generation;
        lock (_gate)
        {
            if (_disposed || _timer is null) return;
            generation = _generation;
        }

        bool found;
        try
        {
            found = probe.IsRunning();
        }
        catch (Exception e) // a broken probe means "not running"; the message may hold a path, so only the type is logged
        {
            log?.Invoke("Pengu plugin check failed: " + e.GetType().Name);
            found = false;
        }

        lock (_gate)
        {
            if (_disposed || generation != _generation || found == _running) return;
            _running = found;
        }
        Report(found);
    }

    private void Report(bool running)
    {
        log?.Invoke("Pengu plugin running: " + (running ? "yes" : "no"));
        Changed?.Invoke();
    }
}
