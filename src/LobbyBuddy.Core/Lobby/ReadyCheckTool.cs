using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Lobby;

/// <summary>What the window shows of the ready check.</summary>
public sealed record ReadyState(bool Active, string PlayerResponse, bool AutoAcceptPending)
{
    /// <summary>No ready check: what a new tool shows.</summary>
    public static readonly ReadyState None = new(false, "None", false);
}

/// <summary>
/// The ready check helpers of tools.js: auto accept after a random 1 to 3 s, only while the user's switch is on,
/// and decline, also after accepting. Runs on the lobby's one synchronization context.
/// </summary>
public sealed class ReadyCheckTool(ILcuApi lcu, TimeProvider time, Func<double> random, Func<bool> autoAccept, Action<string>? log = null)
{
    private string? _phase;
    private string _response = ReadyState.None.PlayerResponse;
    private bool _paused, _done;
    private CancellationTokenSource? _pending;

    public static int AcceptDelayMs(Func<double> random) => 1000 + (int)Math.Floor(random() * 2000);

    public ReadyState State => new(_phase == "ReadyCheck", _response, _pending is not null);

    /// <summary>Raised when the phase, the player's response or the pending accept changes.</summary>
    public event Action? Changed;

    /// <summary>The latest accept wait, for tests to await.</summary>
    internal Task? AcceptTask { get; private set; }

    public void OnPhase(string? phase)
    {
        var previous = _phase;
        _phase = phase;
        if (phase is "Lobby" or "None") _paused = false;
        if (previous == "ReadyCheck" && phase != "ReadyCheck")
        {
            CancelAccept();
            _done = false;
            _response = "None";
        }
        if (phase == "ReadyCheck" && previous != "ReadyCheck") Arm();
        if (phase != previous) Changed?.Invoke();
    }

    /// <summary>The ready-check resource: <c>playerResponse</c> is "None", "Accepted" or "Declined".</summary>
    public void OnReadyCheck(JsonNode? data)
    {
        _response = data is JsonObject { } obj && obj["playerResponse"] is JsonValue value && value.TryGetValue<string>(out var text)
            ? text
            : "None";
        if (_response == "Declined")
        {
            _paused = true;
            CancelAccept();
        }
        Changed?.Invoke();
    }

    /// <summary>The user turned auto accept on or off: turning it on during a ready check arms it.</summary>
    public void SettingChanged()
    {
        if (!autoAccept())
        {
            if (_pending is null) return;
            CancelAccept();
            Changed?.Invoke();
            return;
        }
        Arm();
    }

    /// <summary>Declines the ready check, also after accepting. False outside a ready check or when the client refuses.</summary>
    public async Task<bool> DeclineAsync(CancellationToken ct)
    {
        if (_phase != "ReadyCheck") return false;
        try
        {
            var response = await lcu.PostAsync(LcuPaths.ReadyCheck + "/decline", ct);
            if (response.Ok)
            {
                if (_pending is not null)
                {
                    CancelAccept(); // the Declined event may come after the accept is due
                    Changed?.Invoke();
                }
                log?.Invoke("ready check declined");
                return true;
            }
            log?.Invoke($"ready check decline failed: status {response.Status}");
        }
        catch (Exception e)
        {
            log?.Invoke($"ready check decline failed: {e.GetType().Name}");
        }
        return false;
    }

    private void CancelAccept()
    {
        var pending = _pending;
        if (pending is null) return;
        _pending = null;
        pending.Cancel();
        pending.Dispose();
        AcceptTask = null;
    }

    // One accept per ready check; nothing is armed while one is pending, done or paused.
    private void Arm()
    {
        if (_pending is not null || _done || _paused) return;
        if (_phase != "ReadyCheck" || !autoAccept()) return;
        var cts = new CancellationTokenSource();
        _pending = cts;
        AcceptTask = AcceptAfterDelayAsync(cts);
        Changed?.Invoke();
    }

    private async Task AcceptAfterDelayAsync(CancellationTokenSource cts)
    {
        try
        {
            try
            {
                await Task.Delay(TimeSpan.FromMilliseconds(AcceptDelayMs(random)), time, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (!ReferenceEquals(_pending, cts)) return;
            _pending = null;
            cts.Dispose();
            if (!autoAccept() || _phase != "ReadyCheck" || _response != "None" || _paused)
            {
                Changed?.Invoke();
                return;
            }
            _done = true;
            Changed?.Invoke();
            var response = await lcu.PostAsync(LcuPaths.ReadyCheck + "/accept", CancellationToken.None);
            log?.Invoke(response.Ok
                ? "ready check accepted automatically"
                : $"ready check accept failed: status {response.Status}");
        }
        catch (Exception e)
        {
            if (ReferenceEquals(_pending, cts)) // failed while waiting: allow arming again
            {
                _pending = null;
                cts.Dispose();
            }
            log?.Invoke($"ready check accept failed: {e.GetType().Name}");
        }
    }
}
