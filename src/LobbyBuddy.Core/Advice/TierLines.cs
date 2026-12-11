using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Advice;

/// <summary>
/// The lower score line of each tier from SSS to ZZ for one champion, taken from the ranking of its augments' single-card
/// scores: the top 3% are SSS, then 5% SS, 7% S, 15% A, 20% B, 20% C, 15% D, 7% Z, 5% ZZ, and the rest ZZZ. A card's
/// full score (with synergy) is placed against these lines, so synergy can move it away from its own rank.
/// </summary>
public sealed class TierLines
{
    /// <summary>A champion with fewer ranked augments gets no tiers.</summary>
    public const int MinRanked = 20;

    /// <summary>Cumulative shares from the top, in per mille (integers: 0.03 * 100 is not 3 in floating point).</summary>
    public static IReadOnlyList<int> CumulativePerMille { get; } = [30, 80, 150, 300, 500, 700, 850, 920, 970];

    /// <summary>Nine lower lines, SSS to ZZ, not increasing; a score on a line belongs to that tier.</summary>
    public IReadOnlyList<double> Lines { get; }

    public TierLines(IReadOnlyList<double> lines)
    {
        if (lines.Count != CumulativePerMille.Count)
            throw new ArgumentException($"expected {CumulativePerMille.Count} lines, got {lines.Count}", nameof(lines));
        for (var k = 1; k < lines.Count; k++)
            if (lines[k] > lines[k - 1]) throw new ArgumentException("lines must not increase", nameof(lines));
        Lines = lines.ToArray();
    }

    /// <summary>Lines from the champion's augments with enough games; null when fewer than <see cref="MinRanked"/>.</summary>
    public static TierLines? From(ChampionStats stats)
    {
        var ranked = stats.Augments.Values
            .Where(r => r.Games >= Scoring.MinCardGames)
            .Select(Scoring.ShrunkDelta)
            .OrderByDescending(s => s)
            .ToArray();
        var n = ranked.Length;
        if (n < MinRanked) return null;
        return new TierLines(CumulativePerMille.Select(perMille => ranked[(perMille * n + 999) / 1000 - 1]).ToArray());
    }

    public Tier Of(double score)
    {
        for (var k = 0; k < Lines.Count; k++)
            if (score >= Lines[k]) return (Tier)k;
        return Tier.ZZZ;
    }
}
