using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Tests.Localization;

public class LocalizationTests
{
    [Theory]
    [InlineData("zh_CN", Lang.ZhHans)] [InlineData("zh_SG", Lang.ZhHans)] [InlineData("zh_MY", Lang.ZhHans)]
    [InlineData("zh_TW", Lang.ZhHant)] [InlineData("zh_HK", Lang.ZhHant)] [InlineData("zh-Hant", Lang.ZhHant)]
    [InlineData("zh-hans-CN", Lang.ZhHans)] [InlineData("ZH_tw", Lang.ZhHant)]
    [InlineData("ko_KR", Lang.Ko)] [InlineData("ko", Lang.Ko)] [InlineData("en_US", Lang.En)]
    [InlineData("ja_JP", Lang.En)] [InlineData("", Lang.En)] [InlineData(null, Lang.En)]
    public void Pick_maps_client_locales(string? locale, Lang expected) => Assert.Equal(expected, Languages.Pick(locale));

    [Theory]
    [InlineData("zh_CN", "zh-Hans-CN")] [InlineData("zh_TW", "zh-Hant-TW")] [InlineData("en_US", "en-US")] [InlineData("ko_KR", "ko-KR")]
    // Windows has no recognizer for "zh-MY" or "zh-HK" (no script): Malaysian and Singaporean Chinese clients read
    // simplified Chinese, Hong Kong clients traditional. A Malaysian client got no labels at all (2026-12-11).
    [InlineData("zh_MY", "zh-Hans-CN")] [InlineData("zh_SG", "zh-Hans-CN")] [InlineData("zh_HK", "zh-Hant-TW")]
    public void OcrTag_maps_locales(string locale, string tag) => Assert.Equal(tag, Languages.OcrTag(locale));

    [Theory]
    [InlineData(Lang.En, "English")] [InlineData(Lang.ZhHans, "简体中文")]
    [InlineData(Lang.ZhHant, "繁體中文")] [InlineData(Lang.Ko, "한국어")]
    public void NativeName_is_per_language(Lang lang, string name) => Assert.Equal(name, Languages.NativeName(lang));

    [Theory]
    [InlineData(Lang.En, "Lobby Buddy")] [InlineData(Lang.ZhHans, "开黑助手")]
    [InlineData(Lang.ZhHant, "開黑助手")] [InlineData(Lang.Ko, "Lobby Buddy")]
    public void App_name_is_localized(Lang lang, string name) => Assert.Equal(name, Strings.T(lang, "app.name"));

    [Fact]
    public void User_agent_is_LobbyBuddy() => Assert.StartsWith("LobbyBuddy/", AppInfo.UserAgent);

    [Fact]
    public void Every_language_has_every_key()
    {
        Assert.NotEmpty(Strings.Keys);
        foreach (var lang in Enum.GetValues<Lang>()) Assert.Empty(Strings.MissingKeys(lang));
    }

    [Fact]
    public void Every_language_keeps_the_placeholders_and_line_breaks_of_english()
    {
        foreach (var key in Strings.Keys)
        {
            var en = Strings.T(Lang.En, key);
            foreach (var lang in Enum.GetValues<Lang>())
            {
                var text = Strings.T(lang, key);
                for (var i = 0; i < 2; i++)
                    Assert.Equal(en.Contains("{" + i + "}"), text.Contains("{" + i + "}"));
                Assert.Equal(en.Count(c => c == '\n'), text.Count(c => c == '\n'));
            }
        }
    }


    [Fact]
    public void T_formats_and_falls_back()
    {
        Assert.Equal("强联动 秘术冲拳", Strings.T(Lang.ZhHans, "line.strong", "秘术冲拳"));
        Assert.Equal("no.such.key", Strings.T(Lang.Ko, "no.such.key"));
    }

    [Theory]
    [InlineData(Lang.En, "Best", "Few games", "New")]
    [InlineData(Lang.ZhHans, "推荐", "样本少", "新")]
    [InlineData(Lang.ZhHant, "推薦", "樣本少", "新")]
    [InlineData(Lang.Ko, "추천", "표본 적음", "신규")]
    public void Label_copy_is_exact(Lang lang, string best, string few, string neu)
    {
        Assert.Equal(best, Strings.T(lang, "label.recommended"));
        Assert.Equal(few, Strings.T(lang, "label.fewGames"));
        Assert.Equal(neu, Strings.T(lang, "label.new"));
    }
}
