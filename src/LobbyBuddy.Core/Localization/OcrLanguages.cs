namespace LobbyBuddy.Core.Localization;

/// <summary>A Windows text-recognition language: its capability tag and its name in its own script.</summary>
public sealed record OcrLanguage(string Tag, string Name);

/// <summary>
/// The League client languages Windows can read, by the tag of their optional Windows feature
/// (<c>Language.OCR~~~tag~0.0.1.0</c>). Thai, Vietnamese and Indonesian have no Windows recognizer.
/// </summary>
public static class OcrLanguages
{
    public static IReadOnlyList<OcrLanguage> All { get; } =
    [
        new("en-US", "English"), new("zh-CN", "简体中文"), new("zh-TW", "繁體中文"), new("ko-KR", "한국어"),
        new("ja-JP", "日本語"), new("de-DE", "Deutsch"), new("fr-FR", "Français"), new("es-ES", "Español (España)"),
        new("es-MX", "Español (México)"), new("it-IT", "Italiano"), new("pt-BR", "Português (Brasil)"),
        new("ru-RU", "Русский"), new("pl-PL", "Polski"), new("tr-TR", "Türkçe"), new("cs-CZ", "Čeština"),
        new("el-GR", "Ελληνικά"), new("hu-HU", "Magyar"), new("ro-RO", "Română"), new("ar-SA", "العربية"),
    ];

    /// <summary>The tag to install for a client locale ("ko_KR"); null when Windows has no recognizer for it.</summary>
    public static string? ForClient(string clientLocale)
    {
        var locale = clientLocale.Trim().Replace('_', '-');
        var tag = locale switch
        {
            "zh-CN" or "zh-MY" or "zh-SG" => "zh-CN",
            "zh-TW" or "zh-HK" => "zh-TW",
            "es-MX" or "es-AR" => "es-MX",
            "ar-AE" => "ar-SA",
            _ when locale.StartsWith("en-", StringComparison.Ordinal) => "en-US",
            _ => locale,
        };
        return IsKnown(tag) ? tag : null;
    }

    public static bool IsKnown(string tag) => All.Any(l => string.Equals(l.Tag, tag, StringComparison.Ordinal));

    /// <summary>The Windows capability that holds the recognizer; only for a tag in <see cref="All"/>.</summary>
    public static string CapabilityName(string tag) => IsKnown(tag)
        ? $"Language.OCR~~~{tag}~0.0.1.0"
        : throw new ArgumentException($"not a text recognition language: {tag}", nameof(tag));

    public static string Name(string tag) => All.FirstOrDefault(l => l.Tag == tag)?.Name ?? tag;
}
