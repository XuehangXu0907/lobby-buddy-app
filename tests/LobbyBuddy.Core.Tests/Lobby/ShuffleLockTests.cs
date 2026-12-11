using Microsoft.Extensions.Time.Testing;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class ShuffleLockTests
{
    private static FakeTimeProvider ClockAt(long ms) => new(DateTimeOffset.FromUnixTimeMilliseconds(ms));

    [Fact]
    public void PostStart_and_Remaining_match_the_plugin()
    {
        var starts = Section("shuffleLock")["postStart"]!.AsArray();
        Assert.True(starts.Count >= 10);
        foreach (var v in starts)
            Assert.Equal(v!["result"]!.GetValue<long>(), ShuffleLock.PostStart(v["firstSeen"]!.GetValue<long>(), v["timestamp"]?.GetValue<long>(), v["live"]!.GetValue<bool>()));

        var remaining = Section("shuffleLock")["remaining"]!.AsArray();
        Assert.True(remaining.Count >= 15);
        foreach (var v in remaining)
            Assert.Equal(v!["seconds"]!.GetValue<int>(), ShuffleLock.Remaining(v["lockedUntil"]!.GetValue<long>(), v["now"]!.GetValue<long>()));
        Assert.Equal(20, ShuffleLock.Remaining(20_000, 0));
        Assert.Equal(20, ShuffleLock.Remaining(19_001 + 1000, 1000));
        Assert.Equal(1, ShuffleLock.Remaining(1001, 1000));
        Assert.Equal(0, ShuffleLock.Remaining(1000, 1000));
    }

    [Fact]
    public void Lock_sequences_match_the_plugin()
    {
        var sequences = Section("shuffleLock")["sequences"]!.AsArray();
        Assert.True(sequences.Count >= 8);
        foreach (var sequence in sequences)
        {
            var ops = sequence!["ops"]!.AsArray();
            var clock = ClockAt(ops[0]!["now"]!.GetValue<long>());
            var shuffle = new ShuffleLock(clock);
            var changes = 0;
            shuffle.Changed += () => changes++;
            for (var i = 0; i < ops.Count; i++)
            {
                var op = ops[i]!;
                clock.SetUtcNow(DateTimeOffset.FromUnixTimeMilliseconds(op["now"]!.GetValue<long>()));
                var before = changes;
                switch (Text(op["op"]))
                {
                    case "postedAt": shuffle.PostedAt(op["start"]!.GetValue<long>()); break;
                    case "clear": shuffle.Clear(); break;
                }
                var seconds = sequence["remaining"]![i]!.GetValue<int>();
                Assert.Equal(seconds, shuffle.Remaining());
                Assert.Equal(seconds > 0, shuffle.Locked);
                Assert.Equal(sequence["locked"]![i]!.GetValue<bool>(), shuffle.Locked);
                Assert.Equal(sequence["notified"]![i]!.GetValue<int>(), changes - before);
            }
        }
    }

    [Fact]
    public void Lock_raises_changed_on_start_and_clear_only()
    {
        var clock = ClockAt(1_765_353_600_000);
        var shuffle = new ShuffleLock(clock);
        var changes = 0;
        shuffle.Changed += () => changes++;
        var now = clock.GetUtcNow().ToUnixTimeMilliseconds();

        shuffle.Clear();
        Assert.Equal(0, changes);
        shuffle.PostedAt(now - ShuffleLock.LockMs);
        shuffle.PostedAt(now - 60_000);
        Assert.Equal(0, changes);
        Assert.False(shuffle.Locked);

        shuffle.PostedAt(now - 5000);
        Assert.Equal(1, changes);
        Assert.Equal(15, shuffle.Remaining());
        shuffle.PostedAt(now - 10_000);
        shuffle.PostedAt(now - 5000);
        Assert.Equal(1, changes);
        Assert.Equal(15, shuffle.Remaining());

        shuffle.Clear();
        Assert.Equal(2, changes);
        Assert.False(shuffle.Locked);
        shuffle.Clear();
        Assert.Equal(2, changes);
    }

    [Fact]
    public void A_failing_listener_does_not_break_the_lock()
    {
        var clock = ClockAt(1_765_353_600_000);
        var shuffle = new ShuffleLock(clock);
        shuffle.Changed += () => throw new InvalidOperationException("listener");
        shuffle.PostedAt(clock.GetUtcNow().ToUnixTimeMilliseconds());
        Assert.True(shuffle.Locked);
        shuffle.Clear();
        Assert.False(shuffle.Locked);
    }
}
