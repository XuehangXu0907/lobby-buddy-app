using System.Drawing;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.Windows.Tests;

public class LabelStyleTests
{
    private static readonly Badge[] Tiers =
        [Badge.SSS, Badge.SS, Badge.S, Badge.A, Badge.B, Badge.C, Badge.D, Badge.Z, Badge.ZZ, Badge.ZZZ];

    // WCAG relative luminance and contrast ratio.
    private static double Luminance(Color c)
    {
        static double Lin(int v) => v / 255.0 <= 0.04045 ? v / 255.0 / 12.92 : Math.Pow((v / 255.0 + 0.055) / 1.055, 2.4);
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    private static double Contrast(Color a, Color b)
    {
        var (la, lb) = (Luminance(a), Luminance(b));
        return (Math.Max(la, lb) + 0.05) / (Math.Min(la, lb) + 0.05);
    }

    [Fact] public void Every_tier_has_its_own_readable_colour()
    {
        var colours = Tiers.Select(LabelStyle.TierColor).ToList();
        Assert.Equal(10, colours.Select(c => c.ToArgb()).Distinct().Count());
        Assert.DoesNotContain(Color.FromArgb(150, 150, 150).ToArgb(), colours.Select(c => c.ToArgb()));
        // 26 px bold letters are large text: 3:1 is WCAG's floor for it.
        Assert.All(colours, c => Assert.True(Contrast(c, LabelStyle.Ink) >= 3.0, $"{c} on ink: {Contrast(c, LabelStyle.Ink):F2}"));
    }

    [Fact] public void A_three_letter_tier_widens_its_tab()
    {
        using var bitmap = new Bitmap(400, 100);
        using var g = Graphics.FromImage(bitmap);
        var family = LabelStyle.FontFamily(Lang.En);
        var reference = new RectangleF(100, 0, 54, 34);
        static LabelTexts Label(Badge badge, string text) => new(badge, text, null, null, false, "★ Best");

        Assert.Equal(reference, LabelRenderer.TabRect(g, reference, Label(Badge.S, "S"), family, 1));

        var wide = LabelRenderer.TabRect(g, reference, Label(Badge.ZZZ, "ZZZ"), family, 1);
        Assert.True(wide.Width > 54);
        Assert.Equal(127, wide.X + wide.Width / 2, 3);
        Assert.Equal(reference.Y, wide.Y);
        Assert.Equal(reference.Height, wide.Height);
        Assert.True(wide.Width >= LabelRenderer.TextWidth(g, "ZZZ", family, LabelStyle.LetterSize, true) + LabelStyle.WordPad - 0.01f);
    }
}
