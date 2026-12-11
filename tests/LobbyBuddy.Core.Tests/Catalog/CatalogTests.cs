using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;

namespace LobbyBuddy.Core.Tests.Catalog;

public class CatalogTests
{
    private static AugmentCatalog Catalog()
        => AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "catalog", "en_US.json")))!);

    [Theory]
    [InlineData("Takeem Down Down Dovvn", "Take'em Down Down Down", 0.8947)]
    [InlineData("tur Healing,", "Nature is Healing", 0.8)]
    [InlineData("Jeweled Gauntiet", "Jeweled Gauntlet", 0.9333)]
    [InlineData("秘 术 冲 拳", "秘术冲拳", 1.0)]
    public void Ratio_matches_difflib(string a, string b, double expected)
        => Assert.Equal(expected, TextSimilarity.Ratio(TextSimilarity.Normalize(a), TextSimilarity.Normalize(b)), 3);

    // Values computed with difflib.SequenceMatcher(None, a, b, autojunk=False).ratio() on 2026-12-10.
    [Theory]
    [InlineData("abcabcd", "bcdabc", 0.46153846153846156)] // equal-length blocks: earliest in a wins
    [InlineData("aaaa", "aa", 0.6666666666666666)]
    [InlineData("xabcyabc", "abcabcz", 0.8)]
    [InlineData("", "", 1.0)]
    [InlineData("abc", "", 0.0)]
    public void Ratio_raw_matches_difflib(string a, string b, double expected)
        => Assert.Equal(expected, TextSimilarity.Ratio(a, b), 12);

    [Fact] public void Normalize_drops_spaces_and_punctuation_keeps_allowed()
        => Assert.Equal("take'emdowndown!&-:", TextSimilarity.Normalize("Take'em Down, Down. ！& - :"));

    [Fact] public void Match_prefers_aram_entry_for_shared_names() => Assert.Equal(1058, Catalog().Match("Mystic Punch")!.Augment.Id);
    [Fact] public void Match_prefers_aram_entry_for_dual_wield() => Assert.Equal(1225, Catalog().Match("Dual Wield")!.Augment.Id);
    [Theory]
    [InlineData("From Beginning To End")]
    [InlineData("From Beginning to End")]
    public void Match_is_case_insensitive_and_prefers_aram(string text) => Assert.Equal(1038, Catalog().Match(text)!.Augment.Id);

    [Theory]
    [InlineData("Light 'Em Up!")]
    [InlineData("Light 'em Up!")]
    public void Match_light_em_up_variants_resolve_to_aram(string text) => Assert.Equal(1051, Catalog().Match(text)!.Augment.Id);
    [Fact] public void Match_rejects_below_threshold() => Assert.Null(Catalog().Match("qqqq zzzz"));
    [Fact] public void Match_handles_noisy_ocr() => Assert.Equal(3116, Catalog().Match("Takeem Down Down Dovvn")!.Augment.Id);
    [Fact] public void Match_blank_text_is_null() => Assert.Null(Catalog().Match("  "));

    [Fact]
    public void Get_and_IsNamed_work_on_fixture()
    {
        var c = Catalog();
        Assert.Equal(1048, c.Match("Jeweled Gauntlet")!.Augment.Id);
        Assert.Equal(2043, c.Match("Nature is Healing")!.Augment.Id);
        Assert.True(c.IsNamed(1058));
        Assert.True(c.Get(1058)!.Aram);
        Assert.False(c.Get(90001)!.Aram);
        Assert.Null(c.Get(-5));
    }

    [Fact]
    public void Blank_names_are_known_but_unnamed()
    {
        var table = JsonNode.Parse("""
            [{"id":3176,"nameTRA":"   ","rarity":"kGold","augmentNameId":"ARAM_3176"},
             {"id":5,"nameTRA":"Real","rarity":"kSilver","augmentNameId":"ARAM_5"},
             {"nameTRA":"No Id"},{"id":6}]
            """)!;
        var c = AugmentCatalog.FromLcu(table);
        Assert.NotNull(c.Get(3176));
        Assert.False(c.IsNamed(3176));
        Assert.True(c.IsNamed(5));
        Assert.Null(c.Get(6));
        Assert.Equal(2, c.All.Count);
        Assert.Null(c.Match("   "));
        Assert.Equal(5, c.Match("real")!.Augment.Id);
    }

    [Fact]
    public void Aram_flag_from_name_id_or_kiwi_icon()
    {
        var c = AugmentCatalog.FromLcu(JsonNode.Parse("""
            [{"id":1,"nameTRA":"A","augmentNameId":"ARAM_A"},
             {"id":2,"nameTRA":"B","augmentNameId":"Arena_B","augmentSmallIconPath":"/lol-game-data/x/Kiwi/b.png"},
             {"id":3,"nameTRA":"C","augmentNameId":"Arena_C"}]
            """)!);
        Assert.True(c.Get(1)!.Aram);
        Assert.True(c.Get(2)!.Aram);
        Assert.False(c.Get(3)!.Aram);
    }

    [Fact]
    public void Tie_prefers_aram_regardless_of_order()
    {
        var c = AugmentCatalog.FromLcu(JsonNode.Parse("""
            [{"id":1,"nameTRA":"Same","augmentNameId":"Arena_Same"},
             {"id":2,"nameTRA":"Same","augmentNameId":"ARAM_Same"}]
            """)!);
        Assert.Equal(2, c.Match("Same")!.Augment.Id);
    }
}
