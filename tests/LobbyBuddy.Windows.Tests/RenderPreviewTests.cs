using System.Drawing;
using System.Drawing.Drawing2D;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.Windows.Tests;

public class RenderPreviewTests
{
    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LobbyBuddy.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    [Fact]
    public void Renders_preview_without_error()
    {
        var catalog = AugmentCatalog.FromLcu(JsonNode.Parse("""
            [
              {"id":1058,"nameTRA":"秘术冲拳","rarity":"kSilver","augmentNameId":"ARAM_1058"},
              {"id":3078,"nameTRA":"鼓声暴起 低音轰鸣","rarity":"kGold","augmentNameId":"ARAM_3078"},
              {"id":1329,"nameTRA":"史上最大雪球","rarity":"kSilver","augmentNameId":"ARAM_1329"},
              {"id":1225,"nameTRA":"双持","rarity":"kSilver","augmentNameId":"ARAM_1225"},
              {"id":1004,"nameTRA":"回归基本功","rarity":"kSilver","augmentNameId":"ARAM_1004"}
            ]
            """)!);
        var advice = new CardAdvice?[]
        {
            new(0, 1058, Badge.SSS, 82941, new SynergyLine(LineKind.StrongSynergy, 3078), true),
            new(1, 1329, Badge.D, 13222, null, false),
            new(2, 1225, Badge.D, 21637, new SynergyLine(LineKind.Conflict, 3078), false),
        };
        var labels = LabelBuilder.Build(Lang.ZhHans, advice, catalog, true);

        var fixture = Path.Combine(Repo(), "tests", "fixtures", "frames", "5695819464_2_up.png");
        using var source = new Bitmap(fixture);
        using var canvas = new Bitmap(2560, 1440);
        using (var g = Graphics.FromImage(canvas))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(source, 0, 0, 2560, 1440);
            LabelRenderer.Draw(g, new ScreenMap(2560, 1440), 3, labels, Lang.ZhHans);
        }

        var dir = Path.Combine(Repo(), "artifacts");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "label-preview-1440.png");
        canvas.Save(path, System.Drawing.Imaging.ImageFormat.Png);

        Assert.True(File.Exists(path));
        using var saved = new Bitmap(path);
        Assert.Equal((2560, 1440), (saved.Width, saved.Height));
    }

    [Fact]
    public void Long_line_shrinks_to_fit_without_ellipsis_at_1440p()
    {
        const string line = "强联动 鼓声暴起 低音轰鸣";
        var scale = new ScreenMap(2560, 1440).Scale;
        using var bmp = new Bitmap(10, 10);
        using var g = Graphics.FromImage(bmp);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        var maxText = (300 - 12) * scale;
        var size = LabelRenderer.LineFontSize(g, line, "Microsoft YaHei UI", (float)scale, (float)maxText);
        Assert.InRange(size, 13 * scale - 0.01, 16 * scale + 0.01);
        using var font = new Font("Microsoft YaHei UI", size, FontStyle.Bold, GraphicsUnit.Pixel);
        var width = g.MeasureString(line, font, int.MaxValue, StringFormat.GenericTypographic).Width;
        Assert.True(width <= maxText, $"width {width} exceeds {maxText}");
    }

    [Theory]
    [InlineData(2560, 1440, 3)]
    [InlineData(2560, 1080, 4)]
    [InlineData(1920, 1200, 3)]
    public void Labels_are_drawn_where_LabelLayout_puts_them(int width, int height, int layout)
    {
        var map = new ScreenMap(width, height);
        var labels = Enumerable.Range(0, layout)
            .Select(i => (LabelTexts?)new LabelTexts(Badge.S, "S", "Synergy X", LineKind.Synergy, i == 1, "★ Best")).ToArray();
        using var canvas = new Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(canvas))
        {
            g.Clear(Color.Transparent);
            LabelRenderer.Draw(g, map, layout, labels, Lang.En);
        }

        var tabs = LabelLayout.Tabs(map, layout);
        var stars = LabelLayout.Stars(map, layout);
        var lines = LabelLayout.Lines(map, layout);
        var slack = (int)Math.Ceiling(map.Scale) + 1;
        for (var slot = 0; slot < layout; slot++)
        {
            // The tab is drawn to its rectangle's edges.
            var tab = Drawn(canvas, tabs[slot]);
            Assert.NotNull(tab);
            Assert.InRange(tab.Value.X, tabs[slot].X - slack, tabs[slot].X + slack);
            Assert.InRange(tab.Value.Y, tabs[slot].Y - slack, tabs[slot].Y + slack);
            Assert.InRange(tab.Value.Right, tabs[slot].Right - slack, tabs[slot].Right + slack);
            Assert.InRange(tab.Value.Bottom, tabs[slot].Bottom - slack, tabs[slot].Bottom + slack);

            // The line pill starts at the line area's left edge and stays inside it.
            var pill = Drawn(canvas, lines[slot]);
            Assert.NotNull(pill);
            Assert.InRange(pill.Value.X, lines[slot].X - slack, lines[slot].X + slack);
            Assert.True(pill.Value.Right <= lines[slot].Right + slack);
            Assert.InRange(pill.Value.Y, lines[slot].Y - slack, lines[slot].Y + slack);
            Assert.InRange(pill.Value.Bottom, lines[slot].Bottom - slack, lines[slot].Bottom + slack);

            // The star line exists only on the recommended card.
            Assert.Equal(slot == 1, Drawn(canvas, stars[slot]) is not null);

        }
    }

    private static Rect Inflate(Rect r, int by) => new(r.X - by, r.Y - by, r.Width + 2 * by, r.Height + 2 * by);

    private const string LongEn = "Synergy Biggest Snowball Ever Dual Wield Extra";
    private const string LongZh = "强联动 鼓声暴起低音轰鸣鼓声暴起低音轰鸣鼓声暴起低音轰鸣鼓声暴起低音轰鸣";
    private const string LongKo = "강한 시너지 북소리 저음 울림 북소리 저음 울림 북소리 저음 울림 북소리 저음 울림";

    private static Bitmap DrawLabels(ScreenMap map, int layout, Lang lang, Func<int, LabelTexts?> label)
    {
        var canvas = new Bitmap(map.Width, map.Height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.Transparent);
        LabelRenderer.Draw(g, map, layout, Enumerable.Range(0, layout).Select(label).ToArray(), lang);
        return canvas;
    }

    /// <summary>Tab pixels: opaque and light (grey, tier colours), not the dark pill, Ink text or teal line text.</summary>
    private static Rect? DrawnTab(Bitmap b, Rect within) => DrawnWhere(b, within, c => c.A == 255 && c.R >= 140);

    /// <summary>Pill pixels: the dark, translucent fill and the Ink text on a tab are both dark.</summary>
    private static Rect? DrawnPill(Bitmap b, Rect within) => DrawnWhere(b, within, c => c.A >= 150 && c.R < 60 && c.G < 60 && c.B < 60);

    private static Rect? DrawnWhere(Bitmap bitmap, Rect within, Func<Color, bool> match)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (var y = Math.Max(0, within.Y); y < Math.Min(bitmap.Height, within.Bottom); y++)
            for (var x = Math.Max(0, within.X); x < Math.Min(bitmap.Width, within.Right); x++)
            {
                if (!match(bitmap.GetPixel(x, y))) continue;
                x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
            }
        return x1 < 0 ? null : new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }

    [Theory]
    [InlineData(Lang.En, "Few games", LongEn)]
    [InlineData(Lang.Ko, "표본 적음", LongKo)]
    public void A_long_pill_stops_before_the_next_word_tab_in_four_card_layout(Lang lang, string word, string line)
    {
        var map = new ScreenMap(2560, 1080);
        using var canvas = DrawLabels(map, 4, lang, _ => new LabelTexts(Badge.FewGames, word, line, LineKind.Synergy, false, "★"));
        var tabs = LabelLayout.Tabs(map, 4);
        var lines = LabelLayout.Lines(map, 4);
        var gap = (int)Math.Floor(6 * map.Scale) - 2;
        for (var slot = 0; slot < 3; slot++)
        {
            var next = DrawnTab(canvas, Inflate(tabs[slot + 1], (int)(60 * map.Scale)));
            Assert.NotNull(next);
            Assert.True(next.Value.Width >= 54 * map.Scale - 2);
            var pill = DrawnPill(canvas, new Rect(lines[slot].X, lines[slot].Y, next.Value.X - lines[slot].X, lines[slot].Height));
            Assert.NotNull(pill);
            Assert.True(pill.Value.Right <= next.Value.X - gap, $"slot {slot}: pill right {pill.Value.Right} vs next tab {next.Value.X}");
        }
    }

    [Theory]
    [InlineData(Lang.En, Badge.FewGames, "Few games")]
    [InlineData(Lang.En, Badge.New, "New")]
    [InlineData(Lang.ZhHans, Badge.FewGames, "样本少")]
    [InlineData(Lang.ZhHans, Badge.New, "新")]
    [InlineData(Lang.Ko, Badge.FewGames, "표본 적음")]
    [InlineData(Lang.Ko, Badge.New, "신규")]
    public void Word_tab_is_centred_wide_enough_and_the_pill_follows_it(Lang lang, Badge badge, string word)
    {
        var map = new ScreenMap(2560, 1440);
        var s = (float)map.Scale;
        var line = lang == Lang.Ko ? "시너지 북소리" : lang == Lang.ZhHans ? "联动 鼓声暴起" : "Synergy Drums";
        using var canvas = DrawLabels(map, 3, lang, _ => new LabelTexts(badge, word, line, LineKind.Synergy, false, "★"));
        var tabs = LabelLayout.Tabs(map, 3);
        var lines = LabelLayout.Lines(map, 3);
        var slack = (int)Math.Ceiling(s) + 1;
        for (var slot = 0; slot < 3; slot++)
        {
            var tab = DrawnTab(canvas, Inflate(tabs[slot], (int)(50 * s)));
            Assert.NotNull(tab);
            Assert.True(tab.Value.Width >= 54 * s - slack, $"tab width {tab.Value.Width}");
            var centre = tabs[slot].X + tabs[slot].Width / 2.0;
            Assert.InRange(tab.Value.X + tab.Value.Width / 2.0, centre - slack, centre + slack);
            // Look no further than the next tab (its Ink text is dark like the pill).
            var limit = slot < 2 ? DrawnTab(canvas, Inflate(tabs[slot + 1], (int)(50 * s)))!.Value.X - 1 : int.MaxValue;
            var right = Math.Min(lines[slot].Right + slack + 1, limit);
            var pill = DrawnPill(canvas, new Rect(tab.Value.Right + 1, lines[slot].Y, right - tab.Value.Right, lines[slot].Height));
            Assert.NotNull(pill);
            Assert.True(pill.Value.X >= tab.Value.Right + 6 * s - slack, $"pill {pill.Value.X} vs tab right {tab.Value.Right}");
            Assert.True(pill.Value.Right <= lines[slot].Right + slack, $"pill right {pill.Value.Right} vs area {lines[slot].Right} slot {slot}");
        }
    }

    [Theory]
    [InlineData(Lang.ZhHans, LongZh)]
    [InlineData(Lang.Ko, LongKo)]
    public void A_line_too_long_even_at_13px_is_ellipsized_inside_its_area(Lang lang, string line)
    {
        var map = new ScreenMap(2560, 1440);
        var slack = (int)Math.Ceiling(map.Scale) + 1;
        using var canvas = DrawLabels(map, 3, lang, _ => new LabelTexts(Badge.S, "S", line, LineKind.Conflict, false, "★"));
        var lines = LabelLayout.Lines(map, 3);
        for (var slot = 0; slot < 3; slot++)
        {
            var area = lines[slot];
            var pill = DrawnPill(canvas, new Rect(area.X, area.Y, area.Width + 8, area.Height));
            Assert.NotNull(pill);
            Assert.InRange(pill.Value.X, area.X - slack, area.X + slack);
            // The pill is as wide as the area (the text did not fit) and does not go beyond it.
            Assert.InRange(pill.Value.Right, area.Right - slack, area.Right + slack);
        }
    }

    /// <summary>Bounding box of the non-transparent pixels inside <paramref name="within"/>, or null.</summary>
    private static Rect? Drawn(Bitmap bitmap, Rect within)
    {
        int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
        for (var y = Math.Max(0, within.Y); y < Math.Min(bitmap.Height, within.Bottom); y++)
            for (var x = Math.Max(0, within.X); x < Math.Min(bitmap.Width, within.Right); x++)
            {
                if (bitmap.GetPixel(x, y).A == 0) continue;
                x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y);
            }
        return x1 < 0 ? null : new Rect(x0, y0, x1 - x0 + 1, y1 - y0 + 1);
    }
}
