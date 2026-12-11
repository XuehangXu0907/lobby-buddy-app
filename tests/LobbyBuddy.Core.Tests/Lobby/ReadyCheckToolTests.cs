using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Lobby;

public sealed class ReadyCheckToolTests
{
    private const string Accept = LcuPaths.ReadyCheck + "/accept", Decline = LcuPaths.ReadyCheck + "/decline";

    private sealed class Rig
    {
        public FakeLcu Lcu { get; } = new();
        public FakeTimeProvider Time { get; } = new();
        public bool AutoAccept { get; set; } = true;
        public double Random { get; set; } = 0; // 1000 ms
        public List<string> Log { get; } = [];
        public ReadyCheckTool Tool { get; }

        public Rig()
        {
            Lcu.Post(Accept);
            Lcu.Post(Decline);
            Tool = new ReadyCheckTool(Lcu, Time, () => Random, () => AutoAccept, Log.Add);
        }

        public int Posts(string path) => Lcu.Calls.Count(c => c.Path == path);

        private Task? _armed;
        private int _elapsed;

        /// <summary>Advances the clock; awaits the accept task only once its delay has fully elapsed, so no real sleep is needed.</summary>
        public async Task WaitAsync(int ms)
        {
            var task = Tool.AcceptTask;
            if (!ReferenceEquals(task, _armed))
            {
                _armed = task;
                _elapsed = 0;
            }
            _elapsed += ms;
            Time.Advance(TimeSpan.FromMilliseconds(ms));
            if (task is not null && _elapsed >= ReadyCheckTool.AcceptDelayMs(() => Random)) await task;
        }
    }

    private static JsonNode Check(string response) => new JsonObject { ["playerResponse"] = response };

    [Fact]
    public void Accept_delay_is_between_1_and_3_s()
    {
        Assert.Equal(1000, ReadyCheckTool.AcceptDelayMs(() => 0));
        Assert.Equal(2999, ReadyCheckTool.AcceptDelayMs(() => 0.99999));
        Assert.Equal(2000, ReadyCheckTool.AcceptDelayMs(() => 0.5));
    }

    [Fact]
    public async Task Auto_accept_posts_once_after_the_delay()
    {
        var rig = new Rig { Random = 0.5 }; // 2000 ms
        rig.Tool.OnPhase("ReadyCheck");
        Assert.True(rig.Tool.State.AutoAcceptPending);
        Assert.True(rig.Tool.State.Active);
        await rig.WaitAsync(1999);
        Assert.Equal(0, rig.Posts(Accept));
        await rig.WaitAsync(1);
        Assert.Equal(1, rig.Posts(Accept));
        Assert.False(rig.Tool.State.AutoAcceptPending);
        Assert.Contains("ready check accepted automatically", rig.Log);

        rig.Tool.OnPhase("ReadyCheck"); // the same check again: still one accept
        rig.Tool.SettingChanged();
        await rig.WaitAsync(5000);
        Assert.Equal(1, rig.Posts(Accept));
    }

    [Fact]
    public async Task Auto_accept_does_nothing_when_off()
    {
        var rig = new Rig { AutoAccept = false };
        rig.Tool.OnPhase("ReadyCheck");
        Assert.False(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));
        Assert.Empty(rig.Lcu.Calls);
    }

    [Fact]
    public async Task Auto_accept_skips_when_the_player_already_responded()
    {
        var rig = new Rig();
        rig.Tool.OnPhase("ReadyCheck");
        rig.Tool.OnReadyCheck(Check("Accepted"));
        Assert.Equal("Accepted", rig.Tool.State.PlayerResponse);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));
        Assert.False(rig.Tool.State.AutoAcceptPending);
    }

    [Fact]
    public async Task A_decline_pauses_auto_accept_until_the_lobby()
    {
        var rig = new Rig();
        rig.Tool.OnPhase("ReadyCheck");
        rig.Tool.OnReadyCheck(Check("Declined"));
        Assert.False(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));

        // The queue pops again without passing through the lobby: still paused.
        rig.Tool.OnPhase("Matchmaking");
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));

        rig.Tool.OnPhase("Lobby");
        rig.Tool.OnPhase("ReadyCheck");
        Assert.True(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(1000);
        Assert.Equal(1, rig.Posts(Accept));
    }

    [Fact]
    public async Task Leaving_the_ready_check_cancels_the_pending_accept_and_the_next_one_rearms()
    {
        var rig = new Rig();
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(500);
        rig.Tool.OnPhase("Matchmaking"); // the check ended during the delay
        Assert.False(rig.Tool.State.AutoAcceptPending);
        Assert.False(rig.Tool.State.Active);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));

        rig.Tool.OnPhase("ReadyCheck");
        Assert.True(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(1000);
        Assert.Equal(1, rig.Posts(Accept));

        rig.Tool.OnReadyCheck(Check("Accepted"));
        rig.Tool.OnPhase("Matchmaking"); // resets done and the response
        Assert.Equal("None", rig.Tool.State.PlayerResponse);
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(1000);
        Assert.Equal(2, rig.Posts(Accept));
    }

    [Fact]
    public async Task Turning_auto_accept_on_during_a_ready_check_arms_it()
    {
        var rig = new Rig { AutoAccept = false };
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(2000);
        rig.AutoAccept = true;
        rig.Tool.SettingChanged();
        Assert.True(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(1000);
        Assert.Equal(1, rig.Posts(Accept));

        // Turning it off during the delay stops it without a post.
        var other = new Rig();
        other.Tool.OnPhase("ReadyCheck");
        other.AutoAccept = false;
        await other.WaitAsync(5000);
        Assert.Equal(0, other.Posts(Accept));
    }

    [Fact]
    public async Task Decline_posts_also_after_accepting_and_not_outside_a_ready_check()
    {
        var rig = new Rig();
        Assert.False(await rig.Tool.DeclineAsync(CancellationToken.None));
        Assert.Empty(rig.Lcu.Calls);

        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(1000);
        rig.Tool.OnReadyCheck(Check("Accepted"));
        Assert.True(await rig.Tool.DeclineAsync(CancellationToken.None));
        Assert.Equal(1, rig.Posts(Decline));
        Assert.Contains("ready check declined", rig.Log);

        var failing = new Rig();
        failing.Lcu.Post(Decline, 500);
        failing.Tool.OnPhase("ReadyCheck");
        Assert.False(await failing.Tool.DeclineAsync(CancellationToken.None));
        Assert.Contains(failing.Log, l => l.Contains("decline failed") && l.Contains("500"));

        failing.Lcu.Down = true;
        Assert.False(await failing.Tool.DeclineAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_failure_while_waiting_clears_the_pending_accept_and_logs_the_type_only()
    {
        var lcu = new FakeLcu();
        lcu.Post(Accept);
        var log = new List<string>();
        var calls = 0;
        var tool = new ReadyCheckTool(lcu, new FakeTimeProvider(), () => ++calls == 1 ? throw new InvalidOperationException("secret") : 0, () => true, log.Add);
        tool.OnPhase("ReadyCheck");
        await tool.AcceptTask!;
        Assert.False(tool.State.AutoAcceptPending);
        Assert.Contains(log, l => l.Contains("InvalidOperationException"));
        Assert.DoesNotContain(log, l => l.Contains("secret"));
        tool.SettingChanged(); // armed again, not blocked
        Assert.True(tool.State.AutoAcceptPending);
    }

    [Fact]
    public async Task Turning_auto_accept_off_during_the_delay_cancels_the_pending_accept()
    {
        var rig = new Rig();
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(500);
        rig.AutoAccept = false;
        rig.Tool.SettingChanged();
        Assert.False(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));
    }

    [Fact]
    public async Task A_successful_decline_cancels_the_pending_accept()
    {
        var rig = new Rig();
        rig.Tool.OnPhase("ReadyCheck");
        await rig.WaitAsync(500);
        Assert.True(await rig.Tool.DeclineAsync(CancellationToken.None));
        Assert.False(rig.Tool.State.AutoAcceptPending);
        await rig.WaitAsync(5000);
        Assert.Equal(0, rig.Posts(Accept));
    }
}
