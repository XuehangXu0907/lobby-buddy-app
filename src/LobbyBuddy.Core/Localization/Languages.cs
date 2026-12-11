namespace LobbyBuddy.Core.Localization;

/// <summary>Maps League client locales to UI languages and OCR language tags.</summary>
public static class Languages
{
    public static Lang Pick(string? clientLocale)
    {
        if (string.IsNullOrWhiteSpace(clientLocale)) return Lang.En;
        var l = clientLocale.Trim().Replace('-', '_').ToLowerInvariant();
        if (l.Contains("hans")) return Lang.ZhHans;
        if (l.Contains("hant")) return Lang.ZhHant;
        if (l is "zh_cn" or "zh_sg" or "zh_my") return Lang.ZhHans;
        if (l is "zh_tw" or "zh_hk") return Lang.ZhHant;
        if (l == "ko" || l.StartsWith("ko_", StringComparison.Ordinal)) return Lang.Ko;
        return Lang.En;
    }

    /// <summary>
    /// The Windows text-recognition language for a client locale. Chinese needs its script: Windows has no recognizer for
    /// "zh-MY" or "zh-HK", so Malaysian and Singaporean clients use simplified Chinese and Hong Kong traditional.
    /// </summary>
    public static string OcrTag(string clientLocale) => clientLocale.Trim().Replace('_', '-') switch
    {
        "zh-CN" or "zh-MY" or "zh-SG" => "zh-Hans-CN",
        "zh-TW" or "zh-HK" => "zh-Hant-TW",
        var tag => tag,
    };

    public static string NativeName(Lang lang) => lang switch
    {
        Lang.ZhHans => "简体中文",
        Lang.ZhHant => "繁體中文",
        Lang.Ko => "한국어",
        _ => "English",
    };
}
