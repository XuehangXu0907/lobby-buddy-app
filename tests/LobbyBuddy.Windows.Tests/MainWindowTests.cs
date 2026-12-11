using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Ui;
using LobbyBuddy.Ui;
using LinkState = LobbyBuddy.Core.Lcu.LinkState;

namespace LobbyBuddy.Windows.Tests;

/// <summary>
/// The window is built, applied, laid out and drawn but never shown, activated or focused: its root element is
/// measured and arranged at the window's size and drawn with RenderTargetBitmap.
/// </summary>
public class MainWindowTests
{
    private const double WindowWidth = 400, WindowHeight = 640;
    private static readonly IReadOnlyList<string> Blue = ["夜雨听风", "SilentWolf", "小鱼干", "蓝色闪电", "一只咸鱼"];
    private static readonly IReadOnlyList<string> Red = ["北极星", "Kiwi", "打野别走", "MidOrFeed", "糖醋排骨"];

    private static readonly (int Id, string ZhHans, string En)[] Champions =
        [(1, "安妮", "Annie"), (86, "盖伦", "Garen"), (99, "拉克丝", "Lux"), (157, "亚索", "Yasuo"), (222, "金克丝", "Jinx"), (63, "布兰德", "Brand")];

    private static MainWindow NewWindow() => new(null);

    [Fact]
    public void The_app_icon_gives_the_window_every_size_to_pick_from() => Sta.Run(() =>
    {
        using var ico = typeof(LobbyBuddy.App.WindowController).Assembly.GetManifestResourceStream("LobbyBuddy.app.ico");
        Assert.NotNull(ico);
        var window = new MainWindow(ico);
        try
        {
            var frame = Assert.IsAssignableFrom<BitmapFrame>(window.Icon);
            var decoder = Assert.IsType<IconBitmapDecoder>(frame.Decoder);
            // The taskbar wants 32 px at 100 % and 48 px at 150 %; the tray 16-24 px; Explorer up to 256 px.
            Assert.Equal([16, 20, 24, 32, 40, 48, 64, 256], decoder.Frames.Select(f => f.PixelWidth).Order());
        }
        finally
        {
            window.AllowClose = true;
            window.Close();
        }
    });

    private static HubSnapshot Hub(string? phase, LobbyState? lobby = null, BenchState? bench = null,
        IReadOnlyDictionary<int, string>? names = null, ReadyState? ready = null)
        => new(LinkState.Socket, phase, lobby ?? LobbyState.None, ready ?? new ReadyState(false, "None", false),
            bench ?? BenchState.None, names ?? new Dictionary<int, string>());

    private static LobbyState Custom(TeamPreview? preview = null, int lockSeconds = 0, Side? belong = null,
        AutoStatus? auto = null)
        => new(true, preview, lockSeconds, false, belong, false, auto, false, SendNote.None, null);

    private static HubSnapshot Bench(params int[] ids) =>
        Hub("ChampSelect", bench: new BenchState(true, ids, false), names: ids.ToDictionary(id => id, id => "Champion " + id));

    private static WindowView View(HubSnapshot hub, Lang lang = Lang.En, Settings? settings = null, string? dataLine = null)
        => WindowViewBuilder.Build(hub, dataLine, settings ?? new Settings(), lang);

    // Synthetic rates: Annie 52.0 (high), Garen 47.9 (low), Lux 52.4, Yasuo 50.0, Jinx 49.1; Brand is missing.
    private static readonly ChampionRates Rates = new("16.23", "2026-12-09", "数据来源：Hexdata（hexdata.com.cn）",
        new Dictionary<int, ChampionRate>
        {
            [1] = new(52.0, 1.0), [86] = new(47.9, 3.0), [99] = new(52.4, 2.2), [157] = new(50.0, 4.1), [222] = new(49.1, 2.0),
        });

    /// <summary>ARAM Mayhem champion select with the six champions on the bench and Lux as the player's own.</summary>
    private static WindowView MayhemView(Lang lang = Lang.ZhHans, bool rates = true, string? dataLine = null)
    {
        var names = Champions.ToDictionary(c => c.Id, c => lang == Lang.En ? c.En : c.ZhHans);
        var hub = Hub("ChampSelect", bench: new BenchState(true, Champions.Select(c => c.Id).Where(id => id != 99).ToList(), false,
            OwnChampionId: 99), names: names) with { Mayhem = true };
        return WindowViewBuilder.Build(hub, dataLine, new Settings(), lang, rates ? Rates : null);
    }

    /// <summary>The same view with <paramref name="me"/> as the player's own name in the team preview.</summary>
    private static WindowView WithMe(WindowView view, string me) =>
        view with { Lobby = view.Lobby! with { Preview = view.Lobby.Preview! with { Me = me } } };

    private static void Click(FrameworkElement element) => element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static string? Text(FrameworkElement element) => (element as ContentControl)?.Content as string;

    private static bool? Checked(MainWindow w, string name) => ((ToggleButton)w.Find(name)).IsChecked;

    /// <summary>Whether the element and every logical parent up to the window are set to Visible.</summary>
    private static bool Shown(DependencyObject element)
    {
        for (var e = element; e is not null and not Window; e = LogicalTreeHelper.GetParent(e))
            if (e is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    private static IEnumerable<string> TextsIn(DependencyObject element)
    {
        if (element is TextBlock { Text: var text }) yield return text;
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            foreach (var t in TextsIn(child)) yield return t;
    }

    /// <summary>
    /// Lays the window's content out at the window's size, as the window does on screen, at this machine's scale or,
    /// with <paramref name="oneX"/>, at 100 % so a 1x picture is pixel-aligned.
    /// </summary>
    private static FrameworkElement Layout(MainWindow w, bool oneX = false)
    {
        var root = (FrameworkElement)w.Content;
        if (oneX) VisualTreeHelper.SetRootDpi(root, new DpiScale(1, 1));
        root.Measure(new Size(WindowWidth, WindowHeight));
        root.Arrange(new Rect(0, 0, WindowWidth, WindowHeight));
        root.UpdateLayout();
        return root;
    }

    [Fact]
    public void Apply_sets_texts_enabled_states_and_sections() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 2), lockSeconds: 12, belong: Side.Red)), Lang.ZhHans,
            dataLine: "数据：resg.top，更新于 2026-12-10"));

        Assert.Equal("开黑助手", w.Title);
        var shuffle = w.Find("shuffle");
        Assert.Equal("随机分队 12s", Text(shuffle));
        Assert.False(shuffle.IsEnabled);
        Assert.Equal("确认", Text(w.Find("confirm")));
        Assert.True(w.Find("confirm").IsEnabled);
        Assert.Equal("放弃", Text(w.Find("cancel")));
        Assert.Equal("换过去", Text(w.Find("switch")));
        Assert.True(w.Find("switch").IsEnabled);
        Assert.True(w.SectionShown("lobby"));
        Assert.True(w.SectionShown("preview"));
        Assert.False(w.SectionShown("ready"));
        Assert.False(w.SectionShown("bench"));
        Assert.False(w.SectionShown("idle"));
        Assert.Equal(WindowWidth, w.Width);
        Assert.Equal(WindowHeight, w.Height);
        Assert.Equal(ResizeMode.CanMinimize, w.ResizeMode);

        // The same window follows the next view: no preview, unlocked, then a ready check, then nothing to do.
        w.Apply(View(Hub("Lobby", Custom()), Lang.ZhHans));
        Assert.Equal("随机分队", Text(w.Find("shuffle")));
        Assert.True(w.Find("shuffle").IsEnabled);
        Assert.False(w.Find("switch").IsEnabled);
        Assert.True(w.SectionShown("lobby"));
        Assert.False(w.SectionShown("preview"));

        w.Apply(View(Hub("ReadyCheck")));
        Assert.False(w.SectionShown("lobby"));
        Assert.False(w.SectionShown("preview"));
        Assert.True(w.SectionShown("ready"));
        Assert.False(w.SectionShown("idle"));
        Assert.Equal("Decline", Text(w.Find("decline")));

        w.Apply(View(HubSnapshot.Disconnected));
        Assert.False(w.SectionShown("ready"));
        Assert.True(w.SectionShown("idle"));
    });

    [Theory]
    [InlineData(Lang.En, "Segoe UI")]
    [InlineData(Lang.ZhHans, "Microsoft YaHei UI")]
    [InlineData(Lang.ZhHant, "Microsoft JhengHei UI")]
    [InlineData(Lang.Ko, "Malgun Gothic")]
    public void Text_uses_the_languages_own_ui_font_at_13_px(Lang lang, string family) => Sta.Run(() =>
    {
        // Segoe UI alone would borrow Chinese glyphs from a Japanese font on a Windows set to English. The language's
        // font comes first; the other UI fonts follow for player names in other scripts.
        var w = NewWindow();
        w.Apply(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 0))), lang));
        var fonts = w.FontFamily.Source.Split(',', StringSplitOptions.TrimEntries);
        Assert.Equal(family, fonts[0]);
        Assert.Contains("Microsoft YaHei UI", fonts);
        Assert.Contains("Malgun Gothic", fonts);
        Assert.Equal(13, w.FontSize);
        Assert.Same(w.FontFamily, ((Control)w.Find("shuffle")).FontFamily);
    });

    [Fact]
    public void Switch_rows_left_out_of_the_view_are_hidden() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(WindowViewBuilder.Build(Hub("Lobby"), null, new Settings(PluginHandOver: false), Lang.En, pluginRunning: true));
        Assert.True(Shown(w.Find("toggle-" + ToggleKey.HandOver)));
        Assert.True(Shown(w.Find("toggle-" + ToggleKey.AutoAccept)));

        // Handed over: the four paused switches leave the card.
        w.Apply(WindowViewBuilder.Build(Hub("Lobby"), null, new Settings(PluginHandOver: true), Lang.En, pluginRunning: true));
        Assert.True(Shown(w.Find("toggle-" + ToggleKey.HandOver)));
        foreach (var key in new[] { ToggleKey.AutoAccept, ToggleKey.AutoSwitch, ToggleKey.SwitchPrompt, ToggleKey.BringToFront })
            Assert.False(Shown(w.Find("toggle-" + key)), key.ToString());

        // The plugin is gone: the hand-over switch leaves and the four come back.
        w.Apply(WindowViewBuilder.Build(Hub("Lobby"), null, new Settings(PluginHandOver: true), Lang.En, pluginRunning: false));
        Assert.False(Shown(w.Find("toggle-" + ToggleKey.HandOver)));
        Assert.True(Shown(w.Find("toggle-" + ToggleKey.AutoAccept)));
    });

    [Fact]
    public void Offer_and_hand_over_cards_follow_the_view() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(WindowViewBuilder.Build(Hub("Lobby"), null, new Settings(), Lang.En, pluginRunning: true));
        Assert.True(w.SectionShown("offer"));
        Assert.False(w.SectionShown("handed-over"));
        Assert.Contains("The Lobby Buddy Pengu plugin is running in the client", TextsIn(w.Find("offer")));
        Assert.Equal("Hand over to the plugin", ((Button)w.Find("handover-accept")).Content);
        Assert.Equal("No thanks", ((Button)w.Find("handover-decline")).Content);

        w.Apply(WindowViewBuilder.Build(Hub("ReadyCheck"), null, new Settings(AutoAccept: true, PluginHandOver: true), Lang.En,
            pluginRunning: true));
        Assert.False(w.SectionShown("offer"));
        Assert.True(w.SectionShown("handed-over"));
        Assert.False(w.SectionShown("ready"));
        Assert.False(w.SectionShown("idle"));
        var texts = TextsIn(w.Find("handed-over"));
        Assert.Contains("Shuffle, Decline and the bench come from the Lobby Buddy Pengu plugin in the client.", texts);
        Assert.Contains(texts, t => t.EndsWith("Auto accept, Decline after accept, ARAM free bench swap", StringComparison.Ordinal));

        w.Apply(View(Hub("Lobby")));
        Assert.False(w.SectionShown("offer"));
        Assert.False(w.SectionShown("handed-over"));
        Assert.True(w.SectionShown("idle"));
    });

    [Fact]
    public void Apply_keeps_one_button_per_bench_champion() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(View(Bench(1, 2, 3)));
        Assert.True(w.SectionShown("bench"));
        var kept = w.Find("bench-2");

        w.Apply(View(Bench(2, 4)));
        Assert.Same(kept, w.Find("bench-2"));
        Assert.Contains("Champion 4", TextsIn(w.Find("bench-4")));
        var tiles = ((Panel)kept.Parent).Children.Cast<FrameworkElement>().ToList();
        Assert.Equal([w.Find("bench-2"), w.Find("bench-4")], tiles);
        Assert.Throws<KeyNotFoundException>(() => w.Find("bench-1"));
        Assert.Throws<KeyNotFoundException>(() => w.Find("bench-3"));

        w.Apply(View(Hub("Lobby")));
        Assert.False(w.SectionShown("bench"));
    });

    [Fact]
    public void A_tile_draws_its_rate_in_the_tone_colour_with_a_tooltip() => Sta.Run(() =>
    {
        var w = NewWindow();
        var view = MayhemView();
        w.Apply(view);
        var annie = w.BenchRate(1);
        Assert.Equal("52.0%", annie.Text);
        Assert.True(Shown(annie));
        Assert.Same(w.FindResource("Green"), annie.Foreground);
        Assert.Same(w.FindResource("Red"), w.BenchRate(86).Foreground);
        Assert.Same(w.FindResource("Text"), w.BenchRate(157).Foreground);
        Assert.Equal("胜率 52.0% · 选取率 1.0%\n版本 16.23 · 2026-12-09", w.Find("bench-1").ToolTip);

        // Brand is not in the file: no rate and no tooltip; the others keep theirs.
        Assert.False(Shown(w.BenchRate(63)));
        Assert.Null(w.Find("bench-63").ToolTip);

        // Without rates the same tiles show none.
        w.Apply(MayhemView(rates: false));
        Assert.False(Shown(w.BenchRate(1)));
        Assert.Null(w.Find("bench-1").ToolTip);
    });

    [Fact]
    public void Own_line_and_credit_show_only_with_rates() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(MayhemView());
        var own = (TextBlock)w.Find("bench-own");
        Assert.True(Shown(own));
        Assert.Equal("当前英雄：拉克丝 52.4%", string.Concat(own.Inlines.OfType<System.Windows.Documents.Run>().Select(r => r.Text)));
        Assert.Equal("胜率 52.4% · 选取率 2.2%\n版本 16.23 · 2026-12-09", own.ToolTip);
        Assert.Same(w.FindResource("Green"), own.Inlines.OfType<System.Windows.Documents.Run>().Last().Foreground);
        var credit = (TextBlock)w.Find("bench-credit");
        Assert.True(Shown(credit));
        Assert.Equal("数据来源：Hexdata（hexdata.com.cn）", credit.Text);

        w.Apply(MayhemView(rates: false));
        Assert.False(Shown(own));
        Assert.False(Shown(credit));
    });

    [Fact]
    public void A_bench_icon_is_decoded_once_and_kept_for_a_champion_that_comes_back() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.SetBenchIcon(2, StandInIcon(0, "A"));   // before its button exists
        w.SetBenchIcon(3, [1, 2, 3]);             // not an image: the placeholder stays
        w.Apply(View(Bench(2, 3)));
        var icon = Icon(w.Find("bench-2"));
        Assert.NotNull(icon);
        Assert.True(icon.IsFrozen);
        Assert.Null(Icon(w.Find("bench-3")));

        w.Apply(View(Bench(3)));
        w.Apply(View(Bench(3, 2)));
        Assert.Same(icon, Icon(w.Find("bench-2")));
    });

    [Fact]
    public void Bad_icon_bytes_keep_the_placeholder_and_never_throw() => Sta.Run(() =>
    {
        // Icons come from the League client: junk and cut-off downloads must not escape on the tray app's UI thread.
        var png = StandInIcon(0, "A");
        var random = new byte[256];
        new Random(7).NextBytes(random);
        byte[][] bad = [png[..40], png[..33], random, [], [1, 2, 3]];
        // Failures inside the decoder surface as many exception types; a stream that fails part-way stands in for them.
        Exception[] failures =
        [
            new InvalidOperationException("decoder state"), new OverflowException("image size"),
            new COMException("codec", unchecked((int)0x80004005)), new UnauthorizedAccessException("stream"),
        ];
        var ids = Enumerable.Range(1, bad.Length + failures.Length).ToArray();

        var w = NewWindow();
        w.SetBenchIcon(ids[0], bad[0]);   // before its button exists
        w.Apply(View(Bench(ids)));
        for (var i = 0; i < bad.Length; i++) w.SetBenchIcon(ids[i], bad[i]);   // onto existing buttons
        for (var i = 0; i < failures.Length; i++) w.SetBenchIcon(ids[bad.Length + i], new FailingStream(png, 100, failures[i]));
        foreach (var id in ids) Assert.Null(Icon(w.Find("bench-" + id)));
    });

    /// <summary>A PNG stream that fails with <paramref name="error"/> once <paramref name="after"/> bytes are read.</summary>
    private sealed class FailingStream(byte[] bytes, int after, Exception error) : MemoryStream(bytes, writable: false)
    {
        // MemoryStream's span Read calls this one for derived types, so only this one is overridden.
        public override int Read(byte[] buffer, int offset, int count) => Position >= after
            ? throw error
            : base.Read(buffer, offset, Math.Min(count, (int)(after - Position)));
    }

    /// <summary>The decoded icon a bench button draws, or null while it shows the placeholder.</summary>
    private static ImageSource? Icon(DependencyObject element)
    {
        if (element is Border { Background: ImageBrush { ImageSource: var source } }) return source;
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            if (Icon(child) is { } found) return found;
        return null;
    }

    [Fact]
    public void Apply_does_not_raise_toggle_events() => Sta.Run(() =>
    {
        var w = NewWindow();
        var raised = new List<string>();
        w.ToggleChanged += (key, on) => raised.Add($"{key}={on}");
        w.LanguageChosen += code => raised.Add($"language={code}");

        w.Apply(View(HubSnapshot.Disconnected, settings: new Settings(AutoAccept: true, Language: "ko")));
        Assert.True(Checked(w, "toggle-AutoAccept"));
        w.Apply(View(HubSnapshot.Disconnected, settings: new Settings(ShowLabels: false, BringToFront: false, Language: "en")));

        Assert.Empty(raised);
        Assert.False(Checked(w, "toggle-AutoAccept"));
        Assert.False(Checked(w, "toggle-Labels"));
        Assert.False(Checked(w, "toggle-BringToFront"));
        Assert.True(Checked(w, "toggle-SwitchPrompt"));
        Assert.Equal(1, ((ComboBox)w.Find("language")).SelectedIndex);
    });

    [Fact]
    public void Clicks_raise_events() => Sta.Run(() =>
    {
        var w = NewWindow();
        var raised = new List<string>();
        w.ShuffleClicked += () => raised.Add("shuffle");
        w.ConfirmClicked += () => raised.Add("confirm");
        w.CancelClicked += () => raised.Add("cancel");
        w.SwitchClicked += () => raised.Add("switch");
        w.DeclineClicked += () => raised.Add("decline");
        w.BenchClicked += id => raised.Add($"bench {id}");
        w.ToggleChanged += (key, on) => raised.Add($"{key}={on}");
        w.LanguageChosen += code => raised.Add($"language={code}");

        w.Apply(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 0), belong: Side.Blue))));
        foreach (var name in new[] { "shuffle", "confirm", "cancel", "switch" }) Click(w.Find(name));
        w.Apply(View(Hub("ReadyCheck")));
        Click(w.Find("decline"));
        w.Apply(View(Bench(7, 8)));
        Click(w.Find("bench-8"));
        ((ToggleButton)w.Find("toggle-AutoAccept")).IsChecked = true;
        ((ToggleButton)w.Find("toggle-Synergy")).IsChecked = false;
        ((ComboBox)w.Find("language")).SelectedIndex = 2;
        ((ComboBox)w.Find("language")).SelectedIndex = 0;

        Assert.Equal(["shuffle", "confirm", "cancel", "switch", "decline", "bench 8", "AutoAccept=True", "Synergy=False",
            "language=zh-Hans", "language="], raised);
    });

    [Fact]
    public void Switch_rows_show_the_title_and_the_description() => Sta.Run(() =>
    {
        static IEnumerable<string> ShownTexts(DependencyObject element)
        {
            if (element is UIElement { Visibility: not Visibility.Visible }) yield break;
            if (element is TextBlock { Text: var text }) yield return text;
            foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
                foreach (var t in ShownTexts(child)) yield return t;
        }

        var w = NewWindow();
        w.Apply(View(HubSnapshot.Disconnected, Lang.ZhHans));
        string[] Row(string name) => [.. ShownTexts(LogicalTreeHelper.GetParent(w.Find(name)))];
        var title = Strings.T(Lang.ZhHans, "tools.autoAccept");
        Assert.Equal([title, Strings.T(Lang.ZhHans, "desc.autoAccept")], Row("toggle-AutoAccept"));
        Assert.Equal([Strings.T(Lang.ZhHans, "tray.showLabels"), Strings.T(Lang.ZhHans, "desc.labels")], Row("toggle-Labels"));
    });

    [Theory]
    [InlineData(Lang.En)]
    [InlineData(Lang.ZhHans)]
    public void Icon_buttons_have_accessible_names_in_the_language(Lang lang) => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(View(HubSnapshot.Disconnected, Lang.Ko));   // the names follow a language change
        var view = View(HubSnapshot.Disconnected, lang);
        w.Apply(view);
        string Name(string id) => AutomationProperties.GetName(w.Find(id));

        foreach (var id in new[] { "minimize", "close" })
            Assert.False(string.IsNullOrWhiteSpace(Name(id)), id);
        Assert.Equal(view.Minimize, Name("minimize"));
        Assert.Equal(view.Close, Name("close"));
        Assert.Equal(view.Minimize, w.Find("minimize").ToolTip);
        Assert.Equal(view.Close, w.Find("close").ToolTip);
    });

    [Fact]
    public void One_page_shows_the_switches_language_and_data_lines_in_every_state() => Sta.Run(() =>
    {
        var w = NewWindow();
        foreach (var view in new[]
        {
            View(HubSnapshot.Disconnected, Lang.ZhHans, dataLine: "数据"),
            View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 2))), Lang.ZhHans, dataLine: "数据"),
            View(Hub("ReadyCheck", ready: new ReadyState(true, "None", true)), Lang.ZhHans, dataLine: "数据"),
            View(Hub("ChampSelect", bench: new BenchState(true, [64], false)), Lang.ZhHans, dataLine: "数据"),
        })
        {
            w.Apply(view);
            // Every switch but the hand-over one, which only shows while the Pengu plugin runs.
            foreach (var key in Enum.GetValues<ToggleKey>().Where(k => k != ToggleKey.HandOver))
                Assert.True(Shown(w.Find("toggle-" + key)), key.ToString());
            Assert.True(Shown(w.Find("language")));
            Assert.Equal("数据", w.DataLine.Text);
            Assert.True(Shown(w.DataLine));
        }

        // The switches card keeps the view's order.
        // Without the Pengu plugin there is no hand-over switch.
        var keys = Enum.GetValues<ToggleKey>().Where(k => k != ToggleKey.HandOver).ToArray();
        var rows = w.SwitchRows.Children.Cast<FrameworkElement>().ToList();
        Assert.Equal(keys.Length, rows.Count);
        Assert.Equal(
            [ToggleKey.AutoAccept, ToggleKey.AutoSwitch, ToggleKey.SwitchPrompt, ToggleKey.BringToFront, ToggleKey.Labels, ToggleKey.Synergy,
             ToggleKey.BotReport],
            rows.Select(r => keys.Single(k => r.IsAncestorOf(w.Find("toggle-" + k)))));
    });

    [Fact]
    public void A_raise_scrolls_the_page_to_the_top() => Sta.Run(() =>
    {
        var w = NewWindow();
        w.Apply(WithMe(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 2), belong: Side.Red, auto: AutoStatus.Waiting)),
            Lang.ZhHans, dataLine: "数据"), "SilentWolf"));
        Layout(w);
        Assert.True(w.PageScroll.ScrollableHeight > 0, "the 5 v 5 lobby and the switches need the scroll bar");
        w.PageScroll.ScrollToBottom();
        Layout(w);
        Assert.True(w.PageScroll.VerticalOffset > 0);

        // A raise (ready check, ARAM champion select) shows the phase's card; a hidden normal window is shown without activation.
        Assert.Equal("Show", w.BeginRaise().ToString());
        Layout(w);
        Assert.Equal(0, w.PageScroll.VerticalOffset);
    });

    [Fact]
    public void Closing_by_the_user_hides_unless_closing_is_allowed()
    {
        Assert.True(MainWindow.CancelsClose(allowClose: false));
        Assert.False(MainWindow.CancelsClose(allowClose: true));
        Sta.Run(() => Assert.False(NewWindow().AllowClose));
    }

    [Fact]
    public void Close_hides_a_window_that_may_not_close_and_closes_one_that_may() => Sta.Run(() =>
    {
        // Never shown: WPF runs OnClosing straight from Close.
        var w = NewWindow();
        var closed = 0;
        w.Closed += (_, _) => closed++;

        w.Close();
        Assert.Equal(0, closed);
        Assert.False(w.IsVisible);
        w.Apply(View(Hub("Lobby", Custom(lockSeconds: 3)), Lang.ZhHans));   // still usable
        Assert.Equal("随机分队 3s", Text(w.Find("shuffle")));

        w.AllowClose = true;
        w.Close();
        Assert.Equal(1, closed);
    });

    [Fact]
    public void Raising_never_activates_the_window()
    {
        Sta.Run(() =>
        {
            var w = NewWindow();
            Assert.False(w.ShowActivated);
            w.BeginRaise();
            Assert.False(w.Topmost);   // raising uses SetWindowPos, never the Topmost property
            w.ReleaseTopmost(hide: false);
            Assert.False(w.Topmost);
            w.ReleaseTopmost(hide: true);
            Assert.False(w.Topmost);
        });
        const uint noActivate = 0x0010;
        Assert.Equal(noActivate, MainWindow.RaiseFlags & noActivate);
        Assert.Equal(0x0002u | 0x0001u | noActivate, MainWindow.RaiseFlags);
        Assert.Equal(4, MainWindow.RestoreCommand);   // SW_SHOWNOACTIVATE: restores a minimised window, never activates
    }

    [Theory]
    // Minimised, then closed from the taskbar (hidden): shown minimised without activation, then restored without it.
    [InlineData(false, WindowState.Minimized, "ShowAndRestore")]
    [InlineData(true, WindowState.Minimized, "Restore")]
    [InlineData(false, WindowState.Normal, "Show")]
    [InlineData(true, WindowState.Normal, "None")]
    public void Raising_restores_a_minimised_window_hidden_or_not_without_activating_it(bool visible, WindowState state,
        string expected) => Assert.Equal(expected, MainWindow.ShowStep(visible, state).ToString());

    [Fact]
    public void Work_posted_to_the_window_runs_under_the_tray_apps_WinForms_loop() => Sta.Run(() =>
    {
        // The app runs the window inside its WinForms Application.Run: WPF's dispatcher must be pumped by that loop.
        var w = NewWindow();
        var seen = new List<string?>();
        using var loop = new System.Windows.Forms.ApplicationContext();
        using var timeout = new System.Windows.Forms.Timer { Interval = 10_000 };
        timeout.Tick += (_, _) => loop.ExitThread();
        timeout.Start();
        w.Dispatcher.InvokeAsync(() =>
        {
            w.Apply(View(Hub("Lobby", Custom(lockSeconds: 3)), Lang.ZhHans));
            seen.Add(Text(w.Find("shuffle")));
            loop.ExitThread();
        });

        System.Windows.Forms.Application.Run(loop);

        Assert.Equal(["随机分队 3s"], seen);
    });

    /// <summary>
    /// Elements whose layout cut them off: their content wanted more room than they were given. At a fractional scale
    /// (this machine runs at 150 %) layout rounding can leave a slot one device pixel short of its content; that pixel
    /// is padding, not text, and is not counted.
    /// </summary>
    private static List<string> Clipped(FrameworkElement root)
    {
        var found = new List<string>();
        void Walk(DependencyObject node)
        {
            if (node is UIElement { Visibility: not Visibility.Visible }) return;
            if (node is FrameworkElement e and not ScrollContentPresenter && LayoutInformation.GetLayoutClip(e) is { } clip)
            {
                var kept = clip.Bounds;
                var dpi = VisualTreeHelper.GetDpi(e);
                var cutX = Math.Max(0, kept.X) + Math.Max(0, e.RenderSize.Width - kept.Right);
                var cutY = Math.Max(0, kept.Y) + Math.Max(0, e.RenderSize.Height - kept.Bottom);
                if (cutX > 1 / dpi.DpiScaleX + 1e-6 || cutY > 1 / dpi.DpiScaleY + 1e-6)
                {
                    var text = e switch { TextBlock t => t.Text, ContentControl { Content: string s } => s, _ => "" };
                    found.Add($"{e.GetType().Name} '{text}' {e.RenderSize} cut by {cutX:0.##} x {cutY:0.##}");
                }
            }
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Walk(VisualTreeHelper.GetChild(node, i));
        }
        Walk(root);
        return found;
    }

    [Theory]
    [InlineData(Lang.En)]
    [InlineData(Lang.ZhHans)]
    [InlineData(Lang.ZhHant)]
    [InlineData(Lang.Ko)]
    public void Every_text_fits(Lang lang) => Sta.Run(() =>
    {
        // Every text either fits its place or is set to wrap or end in an ellipsis: no element is cut off.
        var lobby = new LobbyState(true, new TeamPreview(Blue, ["北极星", "Kiwi", "打野别走", "MidOrFeedMidOrFeedMidOrFeed", "糖醋排骨"], 2),
            9, false, Side.Red, true, AutoStatus.Waiting, true, SendNote.Failed, "timeout");
        var names = Champions.ToDictionary(c => c.Id, c => c.En);
        names[63] = "Nunu & Willump";
        var data = Strings.T(lang, "tray.data", "2026-12-10");
        foreach (var view in new[]
        {
            WithMe(View(Hub("Lobby", lobby), lang, dataLine: data), "SilentWolf"),
            View(Hub("ReadyCheck", ready: new ReadyState(true, "None", true)), lang, dataLine: data),
            View(Hub("ChampSelect", bench: new BenchState(true, names.Keys.ToList(), true), names: names), lang, dataLine: data),
            MayhemView(lang, dataLine: data),
            View(HubSnapshot.Disconnected, lang, dataLine: data),
        })
        foreach (var oneX in new[] { false, true })   // this machine's scale, then 100 %
        {
            var w = NewWindow();
            w.Apply(view);
            foreach (var bottom in new[] { false, true })   // the top of the page, then scrolled to the switches
            {
                if (bottom) w.PageScroll.ScrollToBottom();
                var clipped = Clipped(Layout(w, oneX));
                Assert.True(clipped.Count == 0, $"{(bottom ? "bottom" : "top")}, {(oneX ? "1x" : "system scale")}:\n" + string.Join("\n", clipped));
            }
        }
    });

    private static string Repo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LobbyBuddy.slnx"))) dir = dir.Parent;
        return dir!.FullName;
    }

    /// <summary>A stand-in champion icon as PNG bytes: a coloured square with the name's first letter, like the mockup.</summary>
    private static byte[] StandInIcon(int index, string name)
    {
        string[] colours = ["#4B5A8C", "#5D7A8F", "#6AA39B", "#8A62B8", "#A98BD0", "#4FA9CF"];
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush((Color)ColorConverter.ConvertFromString(colours[index % colours.Length])), null,
                new Rect(0, 0, 64, 64));
            var letter = new FormattedText(name[..1], CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                new Typeface(new FontFamily("Microsoft YaHei UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal),
                28, Brushes.White, 1.0);
            dc.DrawText(letter, new Point((64 - letter.Width) / 2, (64 - letter.Height) / 2));
        }
        var bitmap = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        return Png(bitmap);
    }

    private static byte[] Png(BitmapSource bitmap)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>Draws the window at 1x into artifacts/, with the corners Windows 11 rounds by 8 px.</summary>
    private static string Render(MainWindow w, string file)
    {
        var path = Path.Combine(Repo(), "artifacts", file);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var content = new RenderTargetBitmap((int)WindowWidth, (int)WindowHeight, 96, 96, PixelFormats.Pbgra32);
        content.Render(Layout(w, oneX: true));
        var rounded = new DrawingVisual();
        using (var dc = rounded.RenderOpen())
        {
            dc.PushClip(new RectangleGeometry(new Rect(0, 0, WindowWidth, WindowHeight), 8, 8));
            dc.DrawImage(content, new Rect(0, 0, WindowWidth, WindowHeight));
        }
        var picture = new RenderTargetBitmap((int)WindowWidth, (int)WindowHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(rounded);
        File.WriteAllBytes(path, Png(picture));
        return path;
    }

    /// <summary>True when the lower half of the picture has many colours: the cards were drawn, not only the background.</summary>
    private static bool HasContent(string path)
    {
        var frame = BitmapDecoder.Create(new Uri(path), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
        var bgra = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var stride = bgra.PixelWidth * 4;
        var pixels = new byte[stride * bgra.PixelHeight];
        bgra.CopyPixels(pixels, stride, 0);
        var colours = new HashSet<int>();
        for (var y = bgra.PixelHeight / 2; y < bgra.PixelHeight; y += 2)
            for (var x = 0; x < bgra.PixelWidth; x += 2)
                colours.Add(BitConverter.ToInt32(pixels, y * stride + x * 4));
        return colours.Count > 20;
    }

    [Fact]
    public void Renders_window_previews() => Sta.Run(() =>
    {
        var data = Strings.T(Lang.ZhHans, "tray.data", "2026-12-10");
        var paths = new List<string>();

        // Custom lobby, 5 against 5 with the note, the belong line and two notes; the whole card fits above the fold.
        var w = NewWindow();
        w.Apply(WithMe(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 2), belong: Side.Red, auto: AutoStatus.Waiting)),
            Lang.ZhHans, dataLine: data), "SilentWolf"));
        paths.Add(Render(w, "window-room-lobby.png"));

        // Ready check with auto accept on.
        w = NewWindow();
        w.Apply(View(Hub("ReadyCheck", ready: new ReadyState(true, "None", true)), Lang.ZhHans,
            new Settings(AutoAccept: true), data));
        paths.Add(Render(w, "window-room-ready.png"));

        // ARAM bench, six champions with stand-in icons.
        var ids = Champions.Select(c => c.Id).ToList();
        w = NewWindow();
        w.Apply(View(Hub("ChampSelect", bench: new BenchState(true, ids, false), names: Champions.ToDictionary(c => c.Id, c => c.ZhHans)),
            Lang.ZhHans, dataLine: data));
        foreach (var (c, i) in Champions.Select((c, i) => (c, i))) w.SetBenchIcon(c.Id, StandInIcon(i, c.ZhHans));
        paths.Add(Render(w, "window-room-bench.png"));

        // The same in English; the last two icons have not arrived yet and show the placeholder.
        w = NewWindow();
        w.Apply(View(Hub("ChampSelect", bench: new BenchState(true, ids, false), names: Champions.ToDictionary(c => c.Id, c => c.En)),
            Lang.En, dataLine: Strings.T(Lang.En, "tray.data", "2026-12-10")));
        foreach (var (c, i) in Champions.Select((c, i) => (c, i)).Take(4)) w.SetBenchIcon(c.Id, StandInIcon(i, c.En));
        paths.Add(Render(w, "window-room-bench-en.png"));

        // ARAM Mayhem: win rates under the names, the player's own champion and the credit.
        w = NewWindow();
        w.Apply(MayhemView(dataLine: data));
        foreach (var (c, i) in Champions.Select((c, i) => (c, i))) w.SetBenchIcon(c.Id, StandInIcon(i, c.ZhHans));
        paths.Add(Render(w, "window-room-bench-rates.png"));

        // Nothing to do: the client is not running.
        w = NewWindow();
        w.Apply(View(HubSnapshot.Disconnected, Lang.ZhHans, dataLine: data));
        paths.Add(Render(w, "window-room-idle.png"));

        // The lobby page scrolled down to the switches and the language.
        w = NewWindow();
        w.Apply(WithMe(View(Hub("Lobby", Custom(new TeamPreview(Blue, Red, 2), belong: Side.Red, auto: AutoStatus.Waiting)),
            Lang.ZhHans, new Settings(AutoAccept: true), data), "SilentWolf"));
        Layout(w);
        w.PageScroll.ScrollToBottom();
        paths.Add(Render(w, "window-switches.png"));

        foreach (var path in paths)
        {
            Assert.True(File.Exists(path), path);
            Assert.True(HasContent(path), $"{path} looks blank");
        }
    });
}
