using System.Text.Json.Nodes;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Tests.Engine;

public class LabelBuilderTests
{
    private static CardAdvice Advice(Badge badge, int games, SynergyLine? line = null, bool recommended = false)
        => new(0, 1, badge, games, line, recommended);

    private static AugmentCatalog ZhCatalog() => AugmentCatalog.FromLcu(JsonNode.Parse("""
        [
          {"id":1058,"nameTRA":"秘术冲拳","rarity":"kSilver","augmentNameId":"ARAM_1058"},
          {"id":3078,"nameTRA":"鼓声暴起 低音轰鸣","rarity":"kGold","augmentNameId":"ARAM_3078"}
        ]
        """)!);

    [Theory]
    [InlineData(Badge.SSS, "SSS")] [InlineData(Badge.SS, "SS")] [InlineData(Badge.S, "S")] [InlineData(Badge.A, "A")]
    [InlineData(Badge.B, "B")] [InlineData(Badge.C, "C")] [InlineData(Badge.D, "D")] [InlineData(Badge.Z, "Z")]
    [InlineData(Badge.ZZ, "ZZ")] [InlineData(Badge.ZZZ, "ZZZ")]
    public void A_tier_badge_shows_its_name(Badge badge, string text)
        => Assert.Equal(text, LabelBuilder.Build(Lang.En, [Advice(badge, 500)], ZhCatalog(), true)[0]!.BadgeText);

    [Fact]
    public void Builder_uses_words_not_numbers()
    {
        var t = LabelBuilder.Build(Lang.ZhHans,
            [Advice(Badge.S, 74285, new SynergyLine(LineKind.BestPartner, 1058), recommended: true)],
            ZhCatalog(), true)[0]!;
        Assert.Equal("S", t.BadgeText);
        Assert.Equal("最佳搭配 秘术冲拳", t.Line);
        Assert.Equal(LineKind.BestPartner, t.LineKind);
        Assert.Equal("★ 推荐", t.RecommendedText);
        Assert.DoesNotContain('%', t.Line!);
    }

    [Fact]
    public void Builder_has_no_games_count_and_no_held_text()
    {
        Assert.DoesNotContain(typeof(LabelTexts).GetProperties(), p => p.Name == "Games");
        var t = LabelBuilder.Build(Lang.ZhHans, [Advice(Badge.S, 74285)], ZhCatalog(), true)[0]!;
        Assert.Null(t.Line);
        Assert.DoesNotContain("未知已选", t.BadgeText + t.RecommendedText);
    }

    [Fact]
    public void Builder_hides_lines_when_synergy_is_off()
    {
        var t = LabelBuilder.Build(Lang.ZhHans,
            [Advice(Badge.C, 100, new SynergyLine(LineKind.Conflict, 3078))], ZhCatalog(), false)[0]!;
        Assert.Null(t.Line);
        Assert.Null(t.LineKind);
    }

    [Fact]
    public void Builder_words_for_sparse_cards_and_missing_advice()
    {
        var r = LabelBuilder.Build(Lang.ZhHans, [Advice(Badge.FewGames, 12), null, Advice(Badge.New, 0)], ZhCatalog(), true);
        Assert.Equal("样本少", r[0]!.BadgeText);
        Assert.Null(r[1]);
        Assert.Equal("新", r[2]!.BadgeText);
        var en = LabelBuilder.Build(Lang.En, [Advice(Badge.FewGames, 12), Advice(Badge.New, 0)], ZhCatalog(), true);
        Assert.Equal("Few games", en[0]!.BadgeText);
        Assert.Equal("New", en[1]!.BadgeText);
    }
}
