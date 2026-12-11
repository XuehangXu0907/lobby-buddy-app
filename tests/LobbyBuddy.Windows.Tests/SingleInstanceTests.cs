using LobbyBuddy.Windows;

namespace LobbyBuddy.Windows.Tests;

public class SingleInstanceTests
{
    [Fact]
    public void A_second_acquire_fails_until_the_first_is_released()
    {
        var name = @"Local\LobbyBuddyTest-" + Guid.NewGuid().ToString("N");
        var first = SingleInstance.TryAcquire(name);
        Assert.NotNull(first);
        Assert.Null(SingleInstance.TryAcquire(name));

        first.Dispose();
        using var again = SingleInstance.TryAcquire(name);
        Assert.NotNull(again);
    }
}
