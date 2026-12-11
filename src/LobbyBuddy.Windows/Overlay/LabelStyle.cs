using System.Drawing;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Windows.Overlay;

/// <summary>Colours, sizes (reference pixels) and fonts of the compact label look.</summary>
internal static class LabelStyle
{
    public static readonly Color Ink = Color.FromArgb(10, 14, 22);
    public static readonly Color LinePillFill = Color.FromArgb(220, 10, 14, 22);
    public static readonly Color Gold = Color.FromArgb(200, 170, 110);
    public static readonly Color Teal = Color.FromArgb(64, 208, 160);
    public static readonly Color Red = Color.FromArgb(232, 104, 93);
    public static readonly Color Cream = Color.FromArgb(240, 236, 226);

    public const float TabRadius = 8;
    public const float LinePillRadius = 10;
    public const float LetterSize = 26;
    public const float WordSize = 16;
    public const float WordPad = 16;
    public const float TabMinWidth = 54;
    public const float StarSize = 16;
    public const float LineSize = 16;
    public const float LineMinSize = 13;
    public const float LinePad = 12;
    public const float RecommendedBorder = 3;

    /// <summary>Gold for the top tiers, green, grey, orange and red to deep red for the bottom; all readable under <see cref="Ink"/>.</summary>
    public static Color TierColor(Badge badge) => badge switch
    {
        Badge.SSS => Color.FromArgb(255, 224, 120),
        Badge.SS => Color.FromArgb(246, 196, 70),
        Badge.S => Color.FromArgb(236, 168, 52),
        Badge.A => Color.FromArgb(64, 208, 160),
        Badge.B => Color.FromArgb(200, 200, 200),
        Badge.C => Color.FromArgb(232, 170, 132),
        Badge.D => Color.FromArgb(236, 132, 84),
        Badge.Z => Color.FromArgb(232, 104, 93),
        Badge.ZZ => Color.FromArgb(214, 76, 80),
        Badge.ZZZ => Color.FromArgb(190, 48, 60),
        _ => Color.FromArgb(150, 150, 150),
    };

    public static Color LineColor(LineKind? kind) => kind switch
    {
        LineKind.StrongSynergy or LineKind.Synergy => Teal,
        LineKind.Conflict => Red,
        _ => Cream,
    };

    public static string FontFamily(Lang lang) => lang switch
    {
        Lang.ZhHans => "Microsoft YaHei UI",
        Lang.ZhHant => "Microsoft JhengHei UI",
        Lang.Ko => "Malgun Gothic",
        _ => "Segoe UI",
    };
}
