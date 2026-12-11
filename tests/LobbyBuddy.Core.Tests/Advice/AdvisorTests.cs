using LobbyBuddy.Core.Advice;
using static LobbyBuddy.Core.Tests.Advice.TestStats;

namespace LobbyBuddy.Core.Tests.Advice;

public class AdvisorTests
{
    private static readonly HashSet<int> None = new();
    private static readonly TierLines Lines = new([8, 6, 4, 2, 0, -2, -4, -6, -8]);

    [Fact] public void Small_sample_card_is_never_recommended()
    {
        var s = Stats(singles: [(1, 31, 65.0), (2, 5000, 58.0)]);
        var a = Advisor.Advise(s, Lines, [1, 2], held: [], newAugments: None, isNamed: _ => true);
        Assert.False(a[0]!.Recommended);
        Assert.True(a[1]!.Recommended);
    }

    [Fact] public void Under_30_games_is_few_games_and_never_recommended()
    {
        var a = Advisor.Advise(Stats(singles: [(1, 29, 80.0)]), Lines, [1], held: [], newAugments: None, isNamed: _ => true);
        Assert.Equal(Badge.FewGames, a[0]!.Badge);
        Assert.Equal(29, a[0]!.Games);
        Assert.False(a[0]!.Recommended);
    }

    [Fact] public void Unknown_and_new_and_unread_cards()
    {
        var s = Stats(singles: [(1, 1000, 55.0)]);
        var a = Advisor.Advise(s, Lines, [1, 7, 8, null], held: null, newAugments: new HashSet<int> { 8 }, isNamed: _ => true);
        Assert.Equal(Badge.FewGames, a[1]!.Badge);
        Assert.Equal(0, a[1]!.Games);
        Assert.Equal(Badge.New, a[2]!.Badge);
        Assert.Null(a[3]);
    }

    [Fact] public void Unnamed_partner_is_never_best_partner()
    {
        // Pair (1,9): 60 vs expected 50 + 50 - 50 = 50, lift 10 * 1000/1200 = 8.3.
        var s = Stats(singles: [(1, 1000, 50.0), (9, 1000, 50.0)], pairs: [(1, 9, 1000, 60.0)]);
        var named = Advisor.Advise(s, Lines, [1], held: [], newAugments: None, isNamed: _ => true);
        Assert.Equal(new SynergyLine(LineKind.BestPartner, 9), named[0]!.Line);
        var unnamed = Advisor.Advise(s, Lines, [1], held: [], newAugments: None, isNamed: id => id != 9);
        Assert.Null(unnamed[0]!.Line);
    }

    [Fact] public void Conflict_beats_best_partner_when_a_held_lift_reaches_minus_two()
    {
        // Held 2 conflicts with card 1 (lift -3 * 1000/1200 = -2.5); named partner 3 would give +8.3.
        var s = Stats(singles: [(1, 1000, 50.0), (2, 1000, 50.0), (3, 1000, 50.0)],
            pairs: [(1, 2, 1000, 47.0), (1, 3, 1000, 60.0)]);
        var a = Advisor.Advise(s, Lines, [1], held: [2], newAugments: None, isNamed: _ => true);
        Assert.Equal(new SynergyLine(LineKind.Conflict, 2), a[0]!.Line);
    }

    [Fact] public void Held_lift_under_two_falls_back_to_best_partner()
    {
        // Held 2: lift +1.0 * 1000/1200 = 0.83, below the line threshold.
        var s = Stats(singles: [(1, 1000, 50.0), (2, 1000, 50.0), (3, 1000, 50.0)],
            pairs: [(1, 2, 1000, 51.0), (1, 3, 1000, 60.0)]);
        var a = Advisor.Advise(s, Lines, [1], held: [2], newAugments: None, isNamed: _ => true);
        Assert.Equal(new SynergyLine(LineKind.BestPartner, 3), a[0]!.Line);
    }

    [Fact] public void Held_lift_sets_synergy_kind_and_adds_to_score()
    {
        // Lifts: 5 * 1000/1200 = 4.17 (strong) and 3 * 1000/1200 = 2.5 (plain).
        var s = Stats(singles: [(1, 1000, 50.0), (2, 1000, 50.0), (3, 1000, 50.0), (4, 1000, 50.0)],
            pairs: [(1, 2, 1000, 55.0), (4, 3, 1000, 53.0)]);
        var strong = Advisor.Advise(s, Lines, [1], held: [2], newAugments: None, isNamed: _ => true);
        Assert.Equal(new SynergyLine(LineKind.StrongSynergy, 2), strong[0]!.Line);
        Assert.Equal(Badge.S, strong[0]!.Badge);
        var plain = Advisor.Advise(s, Lines, [3], held: [4], newAugments: None, isNamed: _ => true);
        Assert.Equal(new SynergyLine(LineKind.Synergy, 4), plain[0]!.Line);
        Assert.Equal(Badge.A, plain[0]!.Badge);
    }

    [Fact] public void Without_tier_lines_cards_show_few_games_and_none_is_best()
    {
        var s = Stats(singles: [(1, 1000, 60.0), (2, 1000, 40.0)]);
        var a = Advisor.Advise(s, null, [1, 2], held: [], newAugments: None, isNamed: _ => true);
        Assert.All(a, c => Assert.Equal(Badge.FewGames, c!.Badge));
        Assert.All(a, c => Assert.Equal(1000, c!.Games));
        Assert.All(a, c => Assert.Null(c!.Line));
        Assert.All(a, c => Assert.False(c!.Recommended));
    }

    [Fact] public void Tie_goes_to_more_games()
    {
        var s = Stats(singles: [(1, 1000, 50.0), (2, 2000, 50.0)]);
        // Both cards have delta 0, so the scores tie at 0.
        var a = Advisor.Advise(s, Lines, [1, 2], held: [], newAugments: None, isNamed: _ => true);
        Assert.False(a[0]!.Recommended);
        Assert.True(a[1]!.Recommended);
    }
}
