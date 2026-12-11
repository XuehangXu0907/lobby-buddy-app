using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Advice;

public class TierLinesTests
{
    // A ranked row with 1000 games and delta d: its score d * 1000/1200 keeps the order of d.
    private static AugmentRow Row(int id, double d, int games = 1000) => new(id, games, 50 + d, d);

    private static ChampionStats Champion(IEnumerable<AugmentRow> rows, IReadOnlyList<PairRow>? pairs = null)
        => new(1, "t", 50, rows.ToDictionary(r => r.AugmentId), pairs ?? []);

    private static int[] CountPerTier(TierLines lines, ChampionStats stats)
    {
        var counts = new int[10];
        foreach (var row in stats.Augments.Values) counts[(int)lines.Of(Scoring.ShrunkDelta(row))]++;
        return counts;
    }

    [Fact] public void Shares_split_a_hundred_ranked_augments()
    {
        var stats = Champion(Enumerable.Range(1, 100).Select(i => Row(i, i)));
        Assert.Equal([3, 5, 7, 15, 20, 20, 15, 7, 5, 3], CountPerTier(TierLines.From(stats)!, stats));
    }

    [Fact] public void Equal_scores_share_the_higher_tier()
    {
        // The top five share one score: all five are SSS, none drops to SS.
        var stats = Champion(Enumerable.Range(1, 100).Select(i => Row(i, i > 95 ? 200 : i)));
        var counts = CountPerTier(TierLines.From(stats)!, stats);
        Assert.Equal(5, counts[(int)Tier.SSS]);
        Assert.Equal(3, counts[(int)Tier.SS]);
    }

    [Fact] public void Augments_under_30_games_are_not_ranked()
    {
        var ranked = Enumerable.Range(1, 20).Select(i => Row(i, i)).ToList();
        var alone = TierLines.From(Champion(ranked))!;
        var withFew = TierLines.From(Champion(ranked.Concat(Enumerable.Range(100, 10).Select(i => Row(i, 50, games: 29)))))!;
        var withPairs = TierLines.From(Champion(ranked, [new PairRow(1, 2, 5000, 90)]))!;
        Assert.Equal(alone.Lines, withFew.Lines);
        Assert.Equal(alone.Lines, withPairs.Lines);
    }

    [Fact] public void Fewer_than_20_ranked_augments_give_no_lines()
    {
        Assert.Null(TierLines.From(Champion(Enumerable.Range(1, 19).Select(i => Row(i, i)))));
        Assert.NotNull(TierLines.From(Champion(Enumerable.Range(1, 20).Select(i => Row(i, i)))));
    }

    [Fact] public void Lines_must_be_nine_and_not_increasing()
    {
        Assert.Throws<ArgumentException>(() => new TierLines([8, 6, 4, 2, 0, -2, -4, -6]));
        Assert.Throws<ArgumentException>(() => new TierLines([8, 6, 4, 2, 0, -2, -4, -6, -5]));
    }

    [Fact] public void Scores_past_the_ends_are_SSS_and_ZZZ()
    {
        var lines = new TierLines([8, 6, 4, 2, 0, -2, -4, -6, -8]);
        Assert.Equal(Tier.SSS, lines.Of(1000));
        Assert.Equal(Tier.ZZZ, lines.Of(-1000));
        for (var k = 0; k < 9; k++) Assert.Equal((Tier)k, lines.Of(lines.Lines[k]));
        Assert.Equal(Tier.ZZZ, lines.Of(-8.0001));
    }
}
