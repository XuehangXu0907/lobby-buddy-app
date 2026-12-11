using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;
using static LobbyBuddy.Core.Tests.Advice.TestStats;

namespace LobbyBuddy.Core.Tests.Advice;

public class ScoringTests
{
    [Theory] [InlineData(3.0, Tier.S)] [InlineData(2.99, Tier.A)] [InlineData(1.0, Tier.A)] [InlineData(0.99, Tier.B)]
    [InlineData(-1.99, Tier.B)] [InlineData(-2.0, Tier.C)]
    public void TierOf_uses_spec_cutoffs(double score, Tier tier) => Assert.Equal(tier, Scoring.TierOf(score));

    [Fact] public void ShrunkDelta_pulls_small_samples_to_zero()
        => Assert.Equal(5.0 * 200 / 400, Scoring.ShrunkDelta(new AugmentRow(1, 200, 55, 5)), 9);

    [Fact] public void Lift_is_pair_minus_additive_expectation_shrunk()
    {
        var s = Stats(singles: [(1, 1000, 55.0), (2, 1000, 52.0)], pairs: [(1, 2, 300, 61.0)]);
        Assert.Equal((61.0 - (55 + 52 - 50)) * 300 / 500, Scoring.Lift(s, 2, 1)!.Value, 9);
    }

    [Fact] public void Lift_ignores_pairs_under_100_games()
        => Assert.Null(Scoring.Lift(Stats(singles: [(1, 1000, 55.0), (2, 1000, 52.0)], pairs: [(1, 2, 99, 70.0)]), 1, 2));

    [Fact] public void Lift_is_null_when_a_single_row_is_missing()
        => Assert.Null(Scoring.Lift(Stats(singles: [(1, 1000, 55.0)], pairs: [(1, 2, 300, 61.0)]), 1, 2));
}
