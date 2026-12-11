using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Tests.Lcu;

/// <summary>
/// A League client API for tests, shared by the lobby tool tests. Routes match the method and the full path,
/// query included; an unrouted request answers 404 with an empty body.
/// </summary>
public sealed class FakeLcu : ILcuApi
{
    private readonly Dictionary<(HttpMethod Method, string Path), Func<string?, Task<LcuResponse>>> _routes = [];
    private readonly List<(HttpMethod Method, string Path, string? Body)> _calls = [];
    private volatile bool _down;

    /// <summary>While true, every call throws <see cref="HttpRequestException"/>, as a closed client does.</summary>
    public bool Down { get => _down; set => _down = value; }

    /// <summary>Every request so far, including those made while <see cref="Down"/>, in order.</summary>
    public IReadOnlyList<(HttpMethod Method, string Path, string? Body)> Calls
    {
        get { lock (_calls) return [.. _calls]; }
    }

    /// <summary>Answers <paramref name="method"/> on <paramref name="path"/>; the responder gets the JSON body sent.</summary>
    public void Route(HttpMethod method, string path, Func<string?, Task<LcuResponse>> respond)
    {
        lock (_routes) _routes[(method, path)] = respond;
    }

    /// <summary>Answers GET with <paramref name="json"/> serialized; null gives an empty body.</summary>
    public void Get(string path, object? json, int status = 200)
        => Route(HttpMethod.Get, path, _ => Task.FromResult(new LcuResponse(status, Json(json))));

    public void Post(string path, int status = 204, string body = "")
        => Route(HttpMethod.Post, path, _ => Task.FromResult(new LcuResponse(status, Encoding.UTF8.GetBytes(body))));

    /// <summary>UTF-8 JSON of <paramref name="value"/> through System.Text.Json; null gives an empty body.</summary>
    public static byte[] Json(object? value) => value is null ? [] : JsonSerializer.SerializeToUtf8Bytes(value);

    public async Task<LcuResponse> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        lock (_calls) _calls.Add((method, path, jsonBody));
        if (_down) throw new HttpRequestException("The fake League client is down.");
        Func<string?, Task<LcuResponse>>? respond;
        lock (_routes) _routes.TryGetValue((method, path), out respond);
        return respond is null ? new LcuResponse(404, []) : await respond(jsonBody);
    }
}

/// <summary>
/// The client's event socket for tests. Each <see cref="RunAsync"/> is one socket: it reports what <see cref="Send"/>
/// delivers until <see cref="Close"/> (returns) or <see cref="Fail"/> (throws). While no socket runs, events and
/// a close or failure wait for the next socket, so a test need not wait for the link to open it.
/// </summary>
public sealed class FakeEventSocket : ILcuEventSocket
{
    private sealed class Session
    {
        public Channel<LcuEvent> Events { get; } = Channel.CreateUnbounded<LcuEvent>();
        public volatile bool Failed;
    }

    private readonly Lock _gate = new();
    private readonly Queue<Session> _endedEarly = new(); // ended before any socket ran on them
    private Session _current = new();                     // the running socket's, else the next one's
    private bool _running;
    private IReadOnlyList<string> _subscribed = [];
    private int _opened;

    /// <summary>The sockets opened so far.</summary>
    public int Opened => Volatile.Read(ref _opened);

    /// <summary>The event names the latest socket was given.</summary>
    public IReadOnlyList<string> Subscribed
    {
        get { lock (_gate) return _subscribed; }
    }

    public void Send(LcuEvent e)
    {
        lock (_gate) _current.Events.Writer.TryWrite(e);
    }

    public void Close() => End(failed: false);

    public void Fail() => End(failed: true);

    private void End(bool failed)
    {
        lock (_gate)
        {
            _current.Failed = failed;
            _current.Events.Writer.TryComplete();
            if (!_running) _endedEarly.Enqueue(_current);
            _current = new Session();
            _running = false;
        }
    }

    public async Task RunAsync(IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct)
    {
        Session session;
        lock (_gate)
        {
            if (_endedEarly.Count > 0)
            {
                session = _endedEarly.Dequeue();
            }
            else
            {
                session = _current;
                _running = true;
            }
            _subscribed = [.. eventNames];
        }
        Interlocked.Increment(ref _opened);
        try
        {
            var reader = session.Events.Reader;
            while (await reader.WaitToReadAsync(ct))
            {
                while (reader.TryRead(out var e)) await onEvent(e);
            }
        }
        finally
        {
            lock (_gate)
            {
                if (_current == session) _running = false; // stopped without an end: the next socket carries on
            }
        }
        if (session.Failed) throw new WebSocketException("The fake event socket failed.");
    }
}
