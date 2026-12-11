using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Overlay;

public static class LabelRenderer
{
    /// <summary>
    /// Draws the labels relative to the client area's top-left (the graphics origin), in the tab, star and
    /// line rectangles of <see cref="LabelLayout"/>.
    /// </summary>
    public static void Draw(Graphics g, ScreenMap map, int layout, IReadOnlyList<LabelTexts?> labels, Lang lang)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = TextRenderingHint.AntiAlias;
        var s = (float)map.Scale;
        var family = LabelStyle.FontFamily(lang);
        var tabs = LabelLayout.Tabs(map, layout);
        var stars = LabelLayout.Stars(map, layout);
        var lines = LabelLayout.Lines(map, layout);

        // The real tabs first: a word badge is wider than its nominal rectangle and a neighbour's pill must stop before it.
        var drawn = new RectangleF?[tabs.Count];
        for (var slot = 0; slot < tabs.Count; slot++)
            if (slot < labels.Count && labels[slot] is { } l) drawn[slot] = TabRect(g, ToF(tabs[slot]), l, family, s);

        for (var slot = 0; slot < tabs.Count && slot < labels.Count; slot++)
        {
            if (labels[slot] is not { } label || drawn[slot] is not { } tab) continue;

            using (var path = RoundRect(tab, LabelStyle.TabRadius * s))
            using (var fill = new SolidBrush(LabelStyle.TierColor(label.Badge)))
                g.FillPath(fill, path);
            if (label.Recommended)
            {
                // The border is drawn inside the tab so the tab keeps its size.
                var half = LabelStyle.RecommendedBorder * s / 2;
                using var path = RoundRect(RectangleF.Inflate(tab, -half, -half), LabelStyle.TabRadius * s - half);
                using var pen = new Pen(LabelStyle.Gold, LabelStyle.RecommendedBorder * s) { LineJoin = LineJoin.Round };
                g.DrawPath(pen, path);
            }
            var word = label.Badge is Badge.FewGames or Badge.New;
            DrawText(g, label.BadgeText, family, (word ? LabelStyle.WordSize : LabelStyle.LetterSize) * s, true,
                LabelStyle.Ink, tab, centered: true);

            if (label.Recommended)
                DrawText(g, label.RecommendedText, family, LabelStyle.StarSize * s, true, LabelStyle.Gold,
                    ToF(stars[slot]), centered: true);

            if (label.Line is not null)
            {
                var area = ToF(lines[slot]);
                var maxRight = area.Right;
                // Stop 6 reference px before the next card's tab, whose real left edge may be inside this area.
                for (var next = slot + 1; next < drawn.Length; next++)
                    if (drawn[next] is { } nextTab) { maxRight = Math.Min(maxRight, nextTab.X - 6 * s); break; }
                DrawLine(g, label, family, area, tab.Right + 6 * s, maxRight, s);
            }
        }
    }

    /// <summary>The tab: the reference rectangle, widened (centred) when the badge text does not fit, a word or SSS.</summary>
    internal static RectangleF TabRect(Graphics g, RectangleF reference, LabelTexts label, string family, float s)
    {
        var word = label.Badge is Badge.FewGames or Badge.New;
        var needed = TextWidth(g, label.BadgeText, family, (word ? LabelStyle.WordSize : LabelStyle.LetterSize) * s, true) + LabelStyle.WordPad * s;
        if (!word && needed <= reference.Width) return reference;
        var width = Math.Max(word ? LabelStyle.TabMinWidth * s : reference.Width, needed);
        var centre = reference.X + reference.Width / 2;
        return new RectangleF(centre - width / 2, reference.Y, width, reference.Height);
    }

    private static void DrawLine(Graphics g, LabelTexts label, string family, RectangleF area, float minLeft, float maxRight, float s)
    {
        var text = label.Line!;
        var left = Math.Max(area.X, minLeft);
        var avail = maxRight - left;
        var size = LineFontSize(g, text, family, s, avail - LabelStyle.LinePad * s);
        var width = Math.Min(avail, TextWidth(g, text, family, size, true) + LabelStyle.LinePad * s);
        var pill = new RectangleF(left, area.Y, width, area.Height);
        using (var path = RoundRect(pill, LabelStyle.LinePillRadius * s))
        using (var fill = new SolidBrush(LabelStyle.LinePillFill))
            g.FillPath(fill, path);
        DrawText(g, text, family, size, true, LabelStyle.LineColor(label.LineKind),
            new RectangleF(pill.X + LabelStyle.LinePad * s / 2, pill.Y, pill.Width - LabelStyle.LinePad * s, pill.Height),
            centered: false, middle: true);
    }

    /// <summary>Font size (pixels) of a synergy line: 16 reference px shrinking to 13 to fit; ellipsized only below that.</summary>
    internal static float LineFontSize(Graphics g, string text, string family, float scale, float maxTextWidth)
        => FitSize(g, text, family, LabelStyle.LineSize * scale, maxTextWidth, bold: true, LabelStyle.LineMinSize * scale);

    internal static float TextWidth(Graphics g, string text, string family, float size, bool bold)
    {
        using var font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        return g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width;
    }

    private static RectangleF ToF(Rect r) => new(r.X, r.Y, r.Width, r.Height);

    private static float FitSize(Graphics g, string text, string family, float maxSize, float maxWidth, bool bold, float minSize = 6)
    {
        var size = maxSize;
        while (size > minSize)
        {
            using var font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
            if (g.MeasureString(text, font, int.MaxValue, StringFormat.GenericTypographic).Width <= maxWidth) break;
            size -= 1;
        }
        return size;
    }

    private static void DrawText(Graphics g, string text, string family, float size, bool bold, Color color,
        RectangleF box, bool centered, bool middle = false)
    {
        using var font = new Font(family, size, bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(color);
        using var format = new StringFormat(StringFormat.GenericTypographic)
        {
            Alignment = centered ? StringAlignment.Center : StringAlignment.Near,
            LineAlignment = centered || middle ? StringAlignment.Center : StringAlignment.Near,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap | StringFormatFlags.NoClip,
        };
        g.DrawString(text, font, brush, box, format);
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var d = radius * 2;
        var path = new GraphicsPath();
        path.AddArc(r.X, r.Y, d, d, 180, 90);
        path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        path.CloseFigure();
        return path;
    }
}
