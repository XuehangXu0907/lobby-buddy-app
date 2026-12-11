using LobbyBuddy.Core.Data;

namespace LobbyBuddy.Core.Tests.Data;

public class LookupRetryTests
{
    [Fact]
    public void Waits_grow_to_four_minutes_and_stay_there()
        => Assert.Equal(
            [TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(1), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(4)],
            Enumerable.Range(0, 5).Select(LookupRetry.Delay));

    [Fact]
    public void Retries_a_failure_or_an_unknown_champion_but_not_data_or_a_definite_miss()
    {
        var data = new ChampionData(null!, new HashSet<int>(), "16.24");
        Assert.True(LookupRetry.ShouldRetry("Irelia", new ChampionLookup(null, "resg has no file api/v1/versions/16.24/champions.js")));
        Assert.True(LookupRetry.ShouldRetry(null, new ChampionLookup(null, null))); // champion not known yet
        Assert.False(LookupRetry.ShouldRetry("Irelia", new ChampionLookup(null, null))); // resg has no statistics for it
        Assert.False(LookupRetry.ShouldRetry("Irelia", new ChampionLookup(data, null)));
    }

    [Fact]
    public void Lookup_retry_stops_after_five_tries()
    {
        Assert.All(Enumerable.Range(0, 4), tries => Assert.True(LookupRetry.MayTryAgain(tries + 1)));
        Assert.False(LookupRetry.MayTryAgain(5));
        Assert.False(LookupRetry.MayTryAgain(6));
    }
}

