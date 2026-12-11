using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Lcu;

public class ClientLinkTests
{
    private const string Waiting = "client link: waiting for the League client";
    private const string SocketLine = "client link: socket";
    private const string PollingLine = "client link: polling (socket: WebSocketException)";
    private const string Closed = "client link: client closed";

    /// <summary>A fake clock that counts the timers created, so a test knows when the link is waiting.</summary>
    private sealed class Clock : FakeTimeProvider
    {
        private int _timers;

        public int Timers => Volatile.Read(ref _timers);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = base.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _timers);
            return timer;
        }
    }

    /// <summary>Holds posted callbacks until the test runs them, like a busy UI thread.</summary>
    private sealed class RecordingContext : SynchronizationContext
    {
        private readonly List<(SendOrPostCallback Callback, object? State)> _posted = [];

        public int Count
        {
            get { lock (_posted) return _posted.Count; }
        }

        public override void Post(SendOrPostCallback d, object? state)
        {
            lock (_posted) _posted.Add((d, state));
        }

        public override void Send(SendOrPostCallback d, object? state) => throw new InvalidOperationException("The link must post.");

        public void RunAll()
        {
            (SendOrPostCallback Callback, object? State)[] posted;
            lock (_posted)
            {
                posted = [.. _posted];
                _posted.Clear();
            }
            foreach (var (callback, state) in posted) callback(state);
        }
    }

    /// <summary>A UI context that is gone, as the tray app's is once it has exited: every Post throws.</summary>
    private sealed class GoneContext : SynchronizationContext
    {
        private int _posts;

        public int Posts => Volatile.Read(ref _posts);

        public override void Post(SendOrPostCallback d, object? state)
        {
            Interlocked.Increment(ref _posts);
            throw new InvalidOperationException("Invoke or BeginInvoke cannot be called on a control until the window handle has been created.");
        }
    }

    /// <summary>A link over a fake client, recording what it raises and logs.</summary>
    private sealed class Link : IAsyncDisposable
    {
        private readonly List<string> _seen = [];
        private readonly List<ILcuApi?> _apis = [];
        private readonly List<string> _logs = [];
        private readonly CancellationTokenSource _stop = new();
        private Task? _run;
        private int _connects;
        private int _disposed;
        private int _parkedTimers;
        private bool _stopped;
        private volatile bool _clientUp = true;
        private volatile Exception? _connectError;

        public Link(SynchronizationContext? context = null)
        {
            Target = new ClientLink(ConnectAsync, Time, context, line => { lock (_logs) _logs.Add(line); });
            Target.StateChanged += (state, api) =>
            {
                Add($"state {state}");
                lock (_apis) _apis.Add(api);
            };
            Target.EventReceived += e => Add(e.Data is null ? $"{e.EventType} {e.Uri}" : $"{e.EventType} {e.Uri} {e.Data.ToJsonString()}");
        }

        public ClientLink Target { get; }
        public FakeLcu Lcu { get; } = new();
        public FakeEventSocket Socket { get; } = new();
        public Clock Time { get; } = new();

        /// <summary>Whether connecting finds a client.</summary>
        public bool ClientUp { get => _clientUp; set => _clientUp = value; }

        /// <summary>When set, connecting throws it.</summary>
        public Exception? ConnectError { get => _connectError; set => _connectError = value; }

        public int Connects => Volatile.Read(ref _connects);
        public int Disposed => Volatile.Read(ref _disposed);

        public string[] Seen
        {
            get { lock (_seen) return [.. _seen]; }
        }

        public ILcuApi?[] Apis
        {
            get { lock (_apis) return [.. _apis]; }
        }

        public string[] Logs
        {
            get { lock (_logs) return [.. _logs]; }
        }

        public string[] SeenSince(int count) => Seen[count..];

        public int Count(string seen) => Seen.Count(s => s == seen);

        public void Start() => _run = Target.RunAsync(_stop.Token);

        /// <summary>Whether the link's task ended before it was stopped (it faulted).</summary>
        public bool Ended => _run is { IsCompleted: true };

        /// <summary>Waits (real time, at most 5 s) until <paramref name="condition"/> holds.</summary>
        public void Until(Func<bool> condition)
            => Assert.True(SpinWait.SpinUntil(condition, TimeSpan.FromSeconds(5)), "The link did not get there within 5 s.");

        /// <summary>Waits until the link starts a new wait on the clock.</summary>
        public void Parked()
        {
            var before = _parkedTimers;
            Until(() => Time.Timers > before);
            _parkedTimers = Time.Timers;
        }

        /// <summary>Moves the clock on while the link waits, then waits until it waits again.</summary>
        public void Step(TimeSpan by)
        {
            Time.Advance(by);
            Parked();
        }

        public async ValueTask DisposeAsync()
        {
            if (_stopped) return;
            _stopped = true;
            await _stop.CancelAsync();
            if (_run is not null) await _run.WaitAsync(TimeSpan.FromSeconds(5)); // stopping returns, never throws
            _stop.Dispose();
        }

        private void Add(string seen)
        {
            lock (_seen) _seen.Add(seen);
        }

        private Task<LcuConnection?> ConnectAsync(CancellationToken ct)
        {
            Interlocked.Increment(ref _connects);
            if (_connectError is { } error) throw error;
            return Task.FromResult(_clientUp ? new LcuConnection(Lcu, () => Socket, new Owner(this)) : null);
        }

        private sealed class Owner(Link link) : IDisposable
        {
            public void Dispose() => Interlocked.Increment(ref link._disposed);
        }
    }

    private static LcuEvent Event(string uri, string type, string json) => new(uri, type, JsonNode.Parse(json));

    [Fact]
    public async Task Link_reads_a_snapshot_then_follows_the_socket()
    {
        await using var link = new Link();
        link.Lcu.Get(LcuPaths.Phase, "Lobby");
        link.Lcu.Get(LcuPaths.Lobby, new { partyId = "p1" });
        link.Start();

        link.Until(() => link.Seen.Contains("state Socket"));
        link.Socket.Send(Event(LcuPaths.Lobby, "Update", "{\"partyId\":\"p2\"}"));
        link.Socket.Send(Event("/lol-chat/v1/conversations/c1/messages/m1", "Create", "{\"body\":\"hi\"}"));
        link.Until(() => link.Seen.Length == 8);

        Assert.Equal(
        [
            "state Polling",
            "Update /lol-gameflow/v1/gameflow-phase \"Lobby\"",
            "Update /lol-lobby/v2/lobby {\"partyId\":\"p1\"}",
            "Delete /lol-matchmaking/v1/ready-check",
            "Delete /lol-champ-select/v1/session",
            "state Socket",
            "Update /lol-lobby/v2/lobby {\"partyId\":\"p2\"}",
            "Create /lol-chat/v1/conversations/c1/messages/m1 {\"body\":\"hi\"}",
        ], link.Seen);
        Assert.All(link.Apis, api => Assert.Same(link.Lcu, api));
        Assert.Equal(LinkState.Socket, link.Target.State);
        Assert.Equal(1, link.Socket.Opened);
        Assert.Equal(LcuPaths.Watched.Select(Wamp.EventName), link.Socket.Subscribed);
        Assert.Equal(LcuPaths.Polled, link.Lcu.Calls.Select(c => c.Path)); // one snapshot read per polled path, then only the socket
        Assert.All(link.Lcu.Calls, c => Assert.Equal(HttpMethod.Get, c.Method));
        Assert.Equal([Waiting, SocketLine], link.Logs);

        await link.DisposeAsync();
        Assert.Equal(1, link.Disposed);
    }

    [Fact]
    public async Task Link_polls_every_second_when_the_socket_fails_and_raises_only_changes()
    {
        await using var link = new Link();
        link.Lcu.Get(LcuPaths.Phase, "None");
        link.Start();
        link.Until(() => link.Seen.Contains("state Socket"));
        var atSocket = link.Seen.Length;

        link.Socket.Fail();
        link.Parked();
        // The first tick raises every polled path again, whatever the snapshot said.
        Assert.Equal(
        [
            "state Polling",
            "Update /lol-gameflow/v1/gameflow-phase \"None\"",
            "Delete /lol-lobby/v2/lobby",
            "Delete /lol-matchmaking/v1/ready-check",
            "Delete /lol-champ-select/v1/session",
        ], link.SeenSince(atSocket));
        Assert.Equal([Waiting, SocketLine, PollingLine], link.Logs);
        var calls = link.Lcu.Calls.Count;

        link.Time.Advance(TimeSpan.FromMilliseconds(999));
        Assert.Equal(calls, link.Lcu.Calls.Count);

        link.Lcu.Get(LcuPaths.Lobby, new { partyId = "p1" });
        var seen = link.Seen.Length;
        link.Step(TimeSpan.FromMilliseconds(1));
        Assert.Equal(["Update /lol-lobby/v2/lobby {\"partyId\":\"p1\"}"], link.SeenSince(seen));
        Assert.Equal(calls + LcuPaths.Polled.Count, link.Lcu.Calls.Count);

        seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Empty(link.SeenSince(seen));
        Assert.Equal(calls + 2 * LcuPaths.Polled.Count, link.Lcu.Calls.Count);

        link.Lcu.Get(LcuPaths.Phase, "Matchmaking");
        link.Lcu.Get(LcuPaths.Lobby, null, 404);
        link.Lcu.Get(LcuPaths.ReadyCheck, new { state = "InProgress" });
        seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Equal(
        [
            "Update /lol-gameflow/v1/gameflow-phase \"Matchmaking\"",
            "Delete /lol-lobby/v2/lobby",
            "Update /lol-matchmaking/v1/ready-check {\"state\":\"InProgress\"}",
        ], link.SeenSince(seen));

        Assert.Equal(LinkState.Polling, link.Target.State);
        Assert.Equal(1, link.Socket.Opened);
    }

    [Fact]
    public async Task Link_polls_the_lobby_chat_only_in_the_lobby_phase()
    {
        await using var link = new Link();
        link.Lcu.Get(LcuPaths.Phase, "Lobby");
        link.Start();
        link.Until(() => link.Seen.Contains("state Socket"));
        Assert.DoesNotContain(link.Seen, s => s.Contains(LcuPaths.ChatPoll)); // the snapshot and the socket do not poll the chat
        var atSocket = link.Seen.Length;

        link.Socket.Fail();
        link.Parked();
        Assert.Equal(
        [
            "state Polling",
            "Update /lol-gameflow/v1/gameflow-phase \"Lobby\"",
            "Delete /lol-lobby/v2/lobby",
            "Delete /lol-matchmaking/v1/ready-check",
            "Delete /lol-champ-select/v1/session",
            "Update lobbybuddy:chat-poll",
        ], link.SeenSince(atSocket));

        var seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Equal(["Update lobbybuddy:chat-poll"], link.SeenSince(seen));

        link.Lcu.Get(LcuPaths.Phase, "Matchmaking");
        seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Equal(["Update /lol-gameflow/v1/gameflow-phase \"Matchmaking\""], link.SeenSince(seen));

        seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Empty(link.SeenSince(seen));

        link.Lcu.Get(LcuPaths.Phase, "Lobby");
        seen = link.Seen.Length;
        link.Step(ClientLink.PollInterval);
        Assert.Equal(["Update /lol-gameflow/v1/gameflow-phase \"Lobby\"", "Update lobbybuddy:chat-poll"], link.SeenSince(seen));
    }

    [Fact]
    public async Task Link_retries_the_socket_after_30_s_and_stops_polling()
    {
        await using var link = new Link();
        link.Lcu.Get(LcuPaths.Phase, "None");
        link.Start();
        link.Until(() => link.Seen.Contains("state Socket"));

        link.Socket.Fail();
        link.Parked();
        for (var second = 1; second < 30; second++) link.Step(ClientLink.PollInterval);
        Assert.Equal(1, link.Socket.Opened);

        link.Time.Advance(ClientLink.PollInterval);
        link.Until(() => link.Count("state Socket") == 2 && link.Socket.Opened == 2);
        Assert.Equal(TimeSpan.FromSeconds(30), ClientLink.SocketRetry);

        var calls = link.Lcu.Calls.Count;
        var timers = link.Time.Timers;
        link.Time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(calls, link.Lcu.Calls.Count); // no polling while the socket runs
        Assert.Equal(timers, link.Time.Timers);

        link.Socket.Send(Event(LcuPaths.Lobby, "Update", "{\"partyId\":\"p1\"}"));
        link.Until(() => link.Seen[^1] == "Update /lol-lobby/v2/lobby {\"partyId\":\"p1\"}");
        Assert.Equal(["state Polling", "state Socket", "state Polling", "state Socket"], link.Seen.Where(s => s.StartsWith("state ", StringComparison.Ordinal)));
        Assert.Equal([Waiting, SocketLine, PollingLine, SocketLine], link.Logs);
        Assert.Equal(LcuPaths.Watched.Select(Wamp.EventName), link.Socket.Subscribed);
    }

    [Fact]
    public async Task Link_reports_disconnected_when_the_client_stops_answering_and_connects_again()
    {
        await using var link = new Link();
        link.Lcu.Get(LcuPaths.Phase, "None");
        link.ConnectError = new InvalidOperationException("lookup failed");
        link.Start();
        link.Parked();
        link.Step(ClientLink.ScanInterval);
        Assert.Equal(2, link.Connects);
        Assert.Equal([Waiting, "client link: connect failed (InvalidOperationException)"], link.Logs); // the same failure is logged once

        link.ConnectError = null;
        link.ClientUp = false;
        link.Time.Advance(ClientLink.ScanInterval - TimeSpan.FromMilliseconds(1));
        Assert.Equal(2, link.Connects);
        link.Step(TimeSpan.FromMilliseconds(1));
        Assert.Equal(3, link.Connects);
        Assert.Empty(link.Seen); // no state change while no client is found

        link.ClientUp = true;
        link.Time.Advance(ClientLink.ScanInterval);
        link.Until(() => link.Seen.Contains("state Socket"));

        // The client closes: the socket drops and the client stops answering.
        link.Lcu.Down = true;
        link.ClientUp = false;
        link.Socket.Fail();
        link.Parked();
        Assert.Equal("state Disconnected", link.Seen[^1]);
        Assert.Null(link.Apis[^1]);
        Assert.Equal(LinkState.Disconnected, link.Target.State);
        Assert.Equal(1, link.Disposed);

        // It comes back.
        link.Lcu.Down = false;
        link.ClientUp = true;
        link.Time.Advance(ClientLink.ScanInterval);
        link.Until(() => link.Count("state Socket") == 2);

        // The socket fails while the client answers, then the client stops answering while polling.
        link.Socket.Fail();
        link.Parked();
        link.Lcu.Down = true;
        link.ClientUp = false;
        link.Step(ClientLink.PollInterval);

        Assert.Equal(
            ["state Polling", "state Socket", "state Disconnected", "state Polling", "state Socket", "state Polling", "state Disconnected"],
            link.Seen.Where(s => s.StartsWith("state ", StringComparison.Ordinal)));
        Assert.Equal(2, link.Disposed);
        Assert.Equal(
            [Waiting, "client link: connect failed (InvalidOperationException)", SocketLine, Closed, SocketLine, PollingLine, Closed],
            link.Logs);
    }

    [Fact]
    public async Task A_ui_that_is_gone_drops_the_posts_and_the_link_runs_on_until_it_is_stopped()
    {
        var context = new GoneContext();
        await using var link = new Link(context);
        link.Lcu.Get(LcuPaths.Phase, "Lobby");
        link.Start();
        link.Until(() => link.Socket.Opened == 1 || link.Ended);
        Assert.False(link.Ended);
        Assert.Equal(6, context.Posts);   // Polling, the four polled paths, Socket

        // The client closes: the Disconnected post comes after the connection's own catch, and fails too.
        link.Lcu.Down = true;
        link.ClientUp = false;
        link.Socket.Fail();
        link.Until(() => context.Posts == 7 || link.Ended);
        link.Parked();
        Assert.False(link.Ended);
        Assert.Equal(1, link.Disposed);

        // It connects again.
        link.Lcu.Down = false;
        link.ClientUp = true;
        link.Time.Advance(ClientLink.ScanInterval);
        link.Until(() => link.Socket.Opened == 2 || link.Ended);
        Assert.False(link.Ended);
        Assert.Empty(link.Seen);
        Assert.Equal([Waiting, SocketLine, Closed, SocketLine], link.Logs);   // no "client link: error"
        await link.DisposeAsync();   // the task ends without a fault
    }

    [Fact]
    public async Task Link_posts_events_to_the_context_in_order()
    {
        var context = new RecordingContext();
        await using var link = new Link(context);
        link.Lcu.Get(LcuPaths.Phase, "Lobby");
        link.Start();

        link.Until(() => context.Count == 6);
        link.Socket.Send(Event(LcuPaths.Lobby, "Update", "{\"partyId\":\"p2\"}"));
        link.Until(() => context.Count == 7);
        Assert.Empty(link.Seen); // nothing ran on the link's own thread
        Assert.Equal(LinkState.Disconnected, link.Target.State);

        context.RunAll();
        Assert.Equal(
        [
            "state Polling",
            "Update /lol-gameflow/v1/gameflow-phase \"Lobby\"",
            "Delete /lol-lobby/v2/lobby",
            "Delete /lol-matchmaking/v1/ready-check",
            "Delete /lol-champ-select/v1/session",
            "state Socket",
            "Update /lol-lobby/v2/lobby {\"partyId\":\"p2\"}",
        ], link.Seen);
        Assert.Equal(LinkState.Socket, link.Target.State);
    }
}
