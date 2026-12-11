using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Tests.Localization;

public class OcrLanguagesTests
{
    [Fact] public void All_lists_the_nineteen_languages_in_order()
        => Assert.Equal(
            ["en-US", "zh-CN", "zh-TW", "ko-KR", "ja-JP", "de-DE", "fr-FR", "es-ES", "es-MX", "it-IT", "pt-BR", "ru-RU",
             "pl-PL", "tr-TR", "cs-CZ", "el-GR", "hu-HU", "ro-RO", "ar-SA"],
            OcrLanguages.All.Select(l => l.Tag));

    [Theory]
    [InlineData("ko_KR", "ko-KR")] [InlineData("zh_MY", "zh-CN")] [InlineData("zh_SG", "zh-CN")] [InlineData("zh_HK", "zh-TW")]
    [InlineData("en_AU", "en-US")] [InlineData("en_GB", "en-US")] [InlineData("es_AR", "es-MX")] [InlineData("ar_AE", "ar-SA")]
    [InlineData("th_TH", null)] [InlineData("vi_VN", null)] [InlineData("id_ID", null)]
    public void Client_locales_map_to_their_capability(string locale, string? tag) => Assert.Equal(tag, OcrLanguages.ForClient(locale));

    [Fact] public void CapabilityName_wraps_the_tag()
        => Assert.Equal("Language.OCR~~~ko-KR~0.0.1.0", OcrLanguages.CapabilityName("ko-KR"));

    [Fact] public void CapabilityName_refuses_an_unknown_tag()
        => Assert.Throws<ArgumentException>(() => OcrLanguages.CapabilityName("ko-KR /x"));
}
