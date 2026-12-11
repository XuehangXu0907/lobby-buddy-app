using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lcu;

/// <summary>One connection to a running client: its API, its event socket, and what to dispose when it is gone.</summary>
public sealed class LcuConnection(ILcuApi api, Func<ILcuEventSocket> openSocket, IDisposable? owner = null) : IDisposable
{
    public ILcuApi Api { get; } = api;

    public ILcuEventSocket OpenSocket() => openSocket();

    public void Dispose() => owner?.Dispose();
}

public enum LinkState { Disconnected, Socket, Polling }

/// <summary>
/// Keeps one connection to the League client. It reads a snapshot of the polled paths, then follows the event socket;
/// while the socket is down it polls every second and tries the socket again every 30 s. It runs on a background task
/// and hands every event and state to <paramref name="context"/> through Post, in order (inline when null).
/// </summary>
public sealed class ClientLink(Func<CancellationToken, Task<LcuConnection?>> connect, TimeProvider time,
    SynchronizationContext? context = null, Action<string>? log = null)
{
    public static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(3), PollInterval = TimeSpan.FromSeconds(1),
        SocketRetry = TimeSpan.FromSeconds(30);

    private const string LobbyPhase = "Lobby";
    private static readonly string[] EventNames = [.. LcuPaths.Watched.Select(Wamp.EventName)];

    // Used only by the link's own task, one step at a time.
    private readonly Dictionary<string, (int Status, string Text)> _lastRead = [];
    private LinkState _state = LinkState.Disconnected;
    private LinkState? _loggedMode;
    private string? _phase;
    private volatile LinkState _delivered = LinkState.Disconnected;

    /// <summary>The state last delivered through <see cref="StateChanged"/>.</summary>
    public LinkState State => _delivered;

    public event Action<LcuEvent>? EventReceived;

    /// <summary>Raised once per change; the API is the connection's, null when disconnected.</summary>
    public event Action<LinkState, ILcuApi?>? StateChanged;

    /// <summary>Runs until <paramref name="ct"/> is cancelled, then returns; it does not throw.</summary>
    public Task RunAsync(CancellationToken ct) => Task.Run(() => LoopAsync(ct), CancellationToken.None);

    private async Task LoopAsync(CancellationToken ct)
    {
        log?.Invoke("client link: waiting for the League client");
        string? lastConnectError = null;
        try
        {
            while (true)
            {
                LcuConnection? connection = null;
                try
                {
                    connection = await connect(ct);
                    lastConnectError = null;
                }
                catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    var type = e.GetType().Name;
                    if (type != lastConnectError) log?.Invoke($"client link: connect failed ({type})");
                    lastConnectError = type;
                }

                if (connection is not null)
                {
                    using (connection)
                    {
                        try
                        {
                            await FollowAsync(connection, ct);
                            log?.Invoke("client link: client closed");
                        }
                        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
                        {
                            // Not the client: a handler that threw while delivering inline. Start over with a new connection.
                            log?.Invoke($"client link: error ({e.GetType().Name})");
                        }
                    }
                    SetState(LinkState.Disconnected, null);
                }

                await Task.Delay(ScanInterval, time, ct);
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    /// <summary>Follows one connection; returns when the client is gone.</summary>
    private async Task FollowAsync(LcuConnection connection, CancellationToken ct)
    {
        var api = connection.Api;
        _phase = null;
        _loggedMode = null;
        EnterPolling(api);
        if (!await PollAsync(api, chatPoll: false, ct)) return;

        while (true)
        {
            var ended = await RunSocketAsync(connection, api, ct);
            if (!await IsAliveAsync(api, ct)) return;

            if (_loggedMode != LinkState.Polling) log?.Invoke($"client link: polling (socket: {ended})");
            _loggedMode = LinkState.Polling;
            EnterPolling(api);
            var started = time.GetTimestamp();
            do
            {
                if (!await PollAsync(api, chatPoll: true, ct)) return;
                await Task.Delay(PollInterval, time, ct);
            }
            while (time.GetElapsedTime(started) < SocketRetry);
        }
    }

    /// <summary>Runs one socket; returns how it ended: "closed", or the type of the exception it failed with.</summary>
    private async Task<string> RunSocketAsync(LcuConnection connection, ILcuApi api, CancellationToken ct)
    {
        try
        {
            var socket = connection.OpenSocket();
            SetState(LinkState.Socket, api);
            if (_loggedMode != LinkState.Socket) log?.Invoke("client link: socket");
            _loggedMode = LinkState.Socket;
            await socket.RunAsync(EventNames, OnSocketEvent, ct);
            return "closed";
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return e.GetType().Name;
        }
    }

    private Task OnSocketEvent(LcuEvent e)
    {
        Raise(e);
        return Task.CompletedTask;
    }

    /// <summary>Whether the client still answers at all; a transport failure or timeout means it is gone.</summary>
    private static async Task<bool> IsAliveAsync(ILcuApi api, CancellationToken ct)
    {
        try
        {
            await api.SendAsync(HttpMethod.Get, LcuPaths.Phase, null, ct);
            return true;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            return false;
        }
    }

    /// <summary>
    /// Reads the polled paths and raises those whose status or body changed since the last read: a 2xx answer as
    /// Update with its JSON, a 404 as Delete. False when the client did not answer.
    /// </summary>
    private async Task<bool> PollAsync(ILcuApi api, bool chatPoll, CancellationToken ct)
    {
        foreach (var path in LcuPaths.Polled)
        {
            LcuResponse response;
            try { response = await api.SendAsync(HttpMethod.Get, path, null, ct); }
            catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested) { return false; }

            var read = (response.Status, response.Text);
            if (_lastRead.TryGetValue(path, out var last) && last == read) continue;
            _lastRead[path] = read;
            if (response.Ok) Raise(new LcuEvent(path, "Update", response.Json()));
            else if (response.Status == 404) Raise(new LcuEvent(path, "Delete", null));
        }
        if (chatPoll && _phase == LobbyPhase) Raise(new LcuEvent(LcuPaths.ChatPoll, "Update", null));
        return true;
    }

    /// <summary>Polling starts from nothing, so its first read raises every polled path.</summary>
    private void EnterPolling(ILcuApi api)
    {
        SetState(LinkState.Polling, api);
        _lastRead.Clear();
    }

    private void Raise(LcuEvent e)
    {
        if (e.Uri == LcuPaths.Phase)
            _phase = e.Data is JsonValue value && value.TryGetValue<string>(out var phase) ? phase : null;
        Deliver(() => EventReceived?.Invoke(e));
    }

    private void SetState(LinkState state, ILcuApi? api)
    {
        if (_state == state) return;
        _state = state;
        Deliver(() =>
        {
            _delivered = state;
            StateChanged?.Invoke(state, api);
        });
    }

    private void Deliver(Action action)
    {
        if (context is null)
        {
            action();
            return;
        }
        try
        {
            context.Post(static a => ((Action)a!)(), action);
        }
        catch (InvalidOperationException)
        {
            // The UI is gone (the app is exiting; ObjectDisposedException is one too): there is no one to deliver to.
        }
    }
}
