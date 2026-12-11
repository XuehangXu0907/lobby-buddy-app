using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Plugin;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Plugin;

public sealed class PluginWatchTests : IDisposable
{
    private sealed class FakeProbe : IPluginProbe
    {
        public bool Value { get; set; }
        public int Calls { get; private set; }
        public Action? During { get; set; }
        public Exception? Throw { get; set; }

        public bool IsRunning()
        {
            Calls++;
            During?.Invoke();
            if (Throw is not null) throw Throw;
            return Value;
        }
    }

    private readonly FakeTimeProvider _clock = new();
    private readonly FakeProbe _probe = new();
    private readonly List<string> _logs = [];
    private readonly PluginWatch _watch;
    private int _changes;

    public PluginWatchTests()
    {
        _watch = new PluginWatch(_probe, _clock, _logs.Add);
        _watch.Changed += () => _changes++;
    }

    public void Dispose() => _watch.Dispose();

    [Fact]
    public void Connecting_checks_at_once_and_every_30_seconds()
    {
        _probe.Value = true;
        _watch.OnLinkState(LinkState.Socket, null);
        Assert.Equal(1, _probe.Calls);
        Assert.True(_watch.Running);
        Assert.Equal(1, _changes);

        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(2, _probe.Calls);
        Assert.Equal(1, _changes); // unchanged: no event

        _probe.Value = false;
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(_watch.Running);
        Assert.Equal(2, _changes);
    }

    [Fact]
    public void A_disconnect_clears_at_once_and_stops_checking()
    {
        _probe.Value = true;
        _watch.OnLinkState(LinkState.Socket, null);
        _watch.OnLinkState(LinkState.Disconnected, null);
        Assert.False(_watch.Running);
        Assert.Equal(2, _changes);

        _clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(1, _probe.Calls);
    }

    [Fact]
    public void A_second_connected_state_does_not_start_a_second_timer()
    {
        _watch.OnLinkState(LinkState.Socket, null);
        _watch.OnLinkState(LinkState.Polling, null);
        Assert.Equal(2, _probe.Calls);
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.Equal(3, _probe.Calls);
    }

    [Fact]
    public void A_check_after_the_disconnect_does_not_count()
    {
        _probe.Value = true;
        _probe.During = () => _watch.OnLinkState(LinkState.Disconnected, null);
        _watch.OnLinkState(LinkState.Socket, null);
        Assert.False(_watch.Running);
        Assert.Equal(0, _changes);
    }

    [Fact]
    public void A_throwing_probe_counts_as_not_running()
    {
        _probe.Value = true;
        _watch.OnLinkState(LinkState.Socket, null);
        _probe.Throw = new InvalidOperationException(@"D:\secret\path");
        _clock.Advance(TimeSpan.FromSeconds(30));
        Assert.False(_watch.Running);
        Assert.DoesNotContain(_logs, line => line.Contains("secret", StringComparison.Ordinal));
    }

    [Fact]
    public void Changes_are_logged_without_paths()
    {
        _probe.Value = true;
        _watch.OnLinkState(LinkState.Socket, null);
        _watch.OnLinkState(LinkState.Disconnected, null);
        Assert.Equal(["Pengu plugin running: yes", "Pengu plugin running: no"], _logs);
    }
}
