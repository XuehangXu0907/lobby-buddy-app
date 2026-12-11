using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Advice;

public static class Advisor
{
    private const double StrongLift = 4;
    private const double LineLift = 2;

    /// <summary>
    /// One entry per slot, null where the card id is null. held == null means unknown. Without tier lines (too few ranked
    /// augments) a card with enough games shows "few games" and is never the best.
    /// </summary>
    public static IReadOnlyList<CardAdvice?> Advise(ChampionStats stats, TierLines? lines, IReadOnlyList<int?> cards, IReadOnlyList<int>? held,
        IReadOnlySet<int> newAugments, Func<int, bool> isNamed)
    {
        var pairs = PairIndex.Build(stats);
        var result = new CardAdvice?[cards.Count];
        var scores = new double?[cards.Count];

        for (var slot = 0; slot < cards.Count; slot++)
        {
            if (cards[slot] is not int id) continue;
            if (!stats.Augments.TryGetValue(id, out var row))
            {
                var badge = newAugments.Contains(id) ? Badge.New : Badge.FewGames;
                result[slot] = new CardAdvice(slot, id, badge, 0, null, false);
                continue;
            }
            if (row.Games < Scoring.MinCardGames || lines is null)
            {
                result[slot] = new CardAdvice(slot, id, Badge.FewGames, row.Games, null, false);
                continue;
            }

            var score = Scoring.ShrunkDelta(row);
            (int Id, double Lift)? strongest = null;
            foreach (var h in held ?? [])
            {
                if (Scoring.Lift(stats, pairs, h, id) is not double lift) continue;
                score += lift;
                if (strongest is null || Math.Abs(lift) > Math.Abs(strongest.Value.Lift)) strongest = (h, lift);
            }

            var line = LineFor(strongest) ?? BestPartner(stats, pairs, id, isNamed);
            scores[slot] = score;
            result[slot] = new CardAdvice(slot, id, (Badge)(int)lines.Of(score), row.Games, line, false);
        }

        var best = -1;
        for (var slot = 0; slot < cards.Count; slot++)
        {
            if (scores[slot] is not double s) continue;
            if (best < 0 || s > scores[best] || (s == scores[best] && result[slot]!.Games > result[best]!.Games)) best = slot;
        }
        if (best >= 0) result[best] = result[best]! with { Recommended = true };
        return result;
    }

    private static SynergyLine? LineFor((int Id, double Lift)? strongest)
    {
        if (strongest is not { } s) return null;
        if (s.Lift >= StrongLift) return new SynergyLine(LineKind.StrongSynergy, s.Id);
        if (s.Lift >= LineLift) return new SynergyLine(LineKind.Synergy, s.Id);
        if (s.Lift <= -LineLift) return new SynergyLine(LineKind.Conflict, s.Id);
        return null;
    }

    private static SynergyLine? BestPartner(ChampionStats stats, PairIndex pairs, int card, Func<int, bool> isNamed)
    {
        int? bestId = null;
        var bestLift = LineLift;
        foreach (var partner in pairs.PartnersOf(card))
        {
            if (!isNamed(partner)) continue;
            if (Scoring.Lift(stats, pairs, partner, card) is double lift && lift >= bestLift && (bestId is null || lift > bestLift))
            {
                bestId = partner;
                bestLift = lift;
            }
        }
        return bestId is int id ? new SynergyLine(LineKind.BestPartner, id) : null;
    }
}
