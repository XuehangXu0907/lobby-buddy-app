using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Advice;

public static class Scoring
{
    /// <summary>Shrinkage constant for small samples.</summary>
    public const double K = 200;
    public const int MinCardGames = 30;
    public const int MinPairGames = 100;

    public static double ShrunkDelta(AugmentRow row) => row.Delta * row.Games / (row.Games + K);

    /// <summary>
    /// Shrunk synergy of a and b: pair win rate minus the additive expectation
    /// wr(a) + wr(b) - base. Null when the pair or either single is missing or the pair has under 100 games.
    /// </summary>
    public static double? Lift(ChampionStats stats, int a, int b) => Lift(stats, PairIndex.Build(stats), a, b);

    internal static double? Lift(ChampionStats stats, PairIndex pairs, int a, int b)
    {
        if (!pairs.TryGet(a, b, out var pair) || pair.Games < MinPairGames) return null;
        if (!stats.Augments.TryGetValue(a, out var ra) || !stats.Augments.TryGetValue(b, out var rb)) return null;
        var s = pair.WinRate - (ra.WinRate + rb.WinRate - stats.BaseRate);
        return s * pair.Games / (pair.Games + K);
    }

    public static Tier TierOf(double score) => score >= 3 ? Tier.S : score >= 1 ? Tier.A : score > -2 ? Tier.B : Tier.C;
}

/// <summary>Pairs keyed by (min, max) augment id.</summary>
internal sealed class PairIndex
{
    private readonly Dictionary<(int, int), PairRow> _rows = new();

    public static PairIndex Build(ChampionStats stats)
    {
        var index = new PairIndex();
        foreach (var p in stats.Pairs) index._rows[(Math.Min(p.A, p.B), Math.Max(p.A, p.B))] = p;
        return index;
    }

    public bool TryGet(int a, int b, out PairRow row) => _rows.TryGetValue((Math.Min(a, b), Math.Max(a, b)), out row!);

    public IEnumerable<int> PartnersOf(int id)
    {
        foreach (var p in _rows.Values)
        {
            if (p.A == id) yield return p.B;
            else if (p.B == id) yield return p.A;
        }
    }
}
