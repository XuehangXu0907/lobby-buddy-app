using System.ComponentModel;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Ui;

/// <summary>
/// The app window, a pure view over <see cref="WindowView"/>: <see cref="Apply"/> sets texts, states and which sections
/// show, reusing its elements; clicks and switches come back out as events. Create and drive it on the UI thread (the
/// tray app's WinForms thread: WPF's dispatcher runs on that thread's message loop).
/// </summary>
public sealed partial class MainWindow : Window
{
    /// <summary>SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE; never the Topmost property.</summary>
    internal const uint RaiseFlags = 0x0002 | 0x0001 | 0x0010;

    /// <summary>SW_SHOWNOACTIVATE: restores a minimised window without activating it.</summary>
    internal const int RestoreCommand = 4;

    /// <summary>
    /// Each language's own UI font first, as the overlay labels use: on a Windows set to English, Segoe UI alone would
    /// draw Chinese with glyphs borrowed from a Japanese font. Player names can be in any script, so the other UI fonts
    /// follow as fallbacks. The language tag steers WPF's own fallback the same way.
    /// </summary>
    private static readonly Dictionary<Lang, (FontFamily Font, XmlLanguage Tag)> Fonts = new()
    {
        [Lang.En] = (new FontFamily("Segoe UI, Microsoft YaHei UI, Malgun Gothic"), XmlLanguage.GetLanguage("en-US")),
        [Lang.ZhHans] = (new FontFamily("Microsoft YaHei UI, Malgun Gothic"), XmlLanguage.GetLanguage("zh-CN")),
        [Lang.ZhHant] = (new FontFamily("Microsoft JhengHei UI, Microsoft YaHei UI, Malgun Gothic"), XmlLanguage.GetLanguage("zh-TW")),
        [Lang.Ko] = (new FontFamily("Malgun Gothic, Microsoft YaHei UI"), XmlLanguage.GetLanguage("ko-KR")),
    };

    private readonly Style _dotOn, _dotOff, _name, _myName, _note;
    private readonly Brush _rateHigh, _rateLow, _rateNormal;
    private readonly Dictionary<string, FrameworkElement> _named = [];
    private readonly Dictionary<string, bool> _shown = [];
    private readonly Dictionary<ToggleKey, SwitchRow> _switchRows = [];
    private readonly Dictionary<int, BenchTile> _tiles = [];
    private readonly Dictionary<int, ImageBrush> _icons = [];
    private IReadOnlyList<LanguageChoice> _languages = [];
    private OcrView? _ocr;
    private string? _ocrPick; // the person's pick by tag, kept across redraws; null: the client's language
    private Lang? _lang;
    private string? _appName;
    private bool _quiet;

    public event Action? ShuffleClicked, ConfirmClicked, CancelClicked, SwitchClicked, DeclineClicked;

    /// <summary>The offer's two buttons: hand the duplicate tools over to the Pengu plugin, or not.</summary>
    public event Action? HandOverClicked, HandOverDeclined;

    /// <summary>The install button, with the picked language's tag; never while installing or for an installed one.</summary>
    public event Action<string>? OcrInstallClicked;

    public event Action? OcrSettingsClicked;

    /// <summary>The bot card's Save button, with the text in the token box (the box is cleared right after).</summary>
    public event Action<string>? BotTokenSaved;

    public event Action? BotTokenDeleted;
    public event Action<int>? BenchClicked;
    public event Action<ToggleKey, bool>? ToggleChanged;
    public event Action<string?>? LanguageChosen;

    /// <summary>False: the close button hides the window instead of closing it.</summary>
    public bool AllowClose { get; set; }

    /// <param name="icon">
    /// The app's .ico with all its sizes. Given as a frame of the icon decoder, WPF picks the best size for the title bar
    /// and for the taskbar (32 px, 48 px at 150 %), instead of stretching one small image; null keeps the default.
    /// </param>
    public MainWindow(Stream? icon)
    {
        InitializeComponent();
        if (icon is not null) Icon = BitmapFrame.Create(icon, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        // The tray app pumps WinForms' message loop; this routes keyboard messages to the window.
        ElementHost.EnableModelessKeyboardInterop(this);

        _dotOn = (Style)FindResource("DotOn");
        _dotOff = (Style)FindResource("DotOff");
        _name = (Style)FindResource("Name");
        _myName = (Style)FindResource("MyName");
        _note = (Style)FindResource("Note");
        _rateHigh = (Brush)FindResource("Green");
        _rateLow = (Brush)FindResource("Red");
        _rateNormal = (Brush)FindResource("Text");
        _named["bench-own"] = BenchOwn;
        _named["bench-credit"] = BenchCredit;

        ShuffleButton.Click += (_, _) => ShuffleClicked?.Invoke();
        ConfirmButton.Click += (_, _) => ConfirmClicked?.Invoke();
        CancelButton.Click += (_, _) => CancelClicked?.Invoke();
        SwitchButton.Click += (_, _) => SwitchClicked?.Invoke();
        DeclineButton.Click += (_, _) => DeclineClicked?.Invoke();
        _named["shuffle"] = ShuffleButton;
        _named["confirm"] = ConfirmButton;
        _named["cancel"] = CancelButton;
        _named["switch"] = SwitchButton;
        _named["decline"] = DeclineButton;
        HandOverAcceptButton.Click += (_, _) => HandOverClicked?.Invoke();
        HandOverDeclineButton.Click += (_, _) => HandOverDeclined?.Invoke();
        _named["offer"] = OfferCard;
        _named["handed-over"] = HandedOverCard;
        _named["handover-accept"] = HandOverAcceptButton;
        _named["handover-decline"] = HandOverDeclineButton;
        OcrInstallButton.Click += (_, _) =>
        {
            if (_ocr is { Busy: false } && OcrPick() is { Installed: false } pick) OcrInstallClicked?.Invoke(pick.Tag);
        };
        OcrSettingsButton.Click += (_, _) => OcrSettingsClicked?.Invoke();
        OcrLanguageBox.SelectionChanged += (_, _) =>
        {
            var index = OcrLanguageBox.SelectedIndex;
            if (_quiet || _ocr is null || index < 0 || index >= _ocr.Choices.Count) return;
            _ocrPick = _ocr.Choices[index].Tag;
            ApplyOcrButton();
        };
        _named["ocr"] = OcrCard;
        _named["ocr-language"] = OcrLanguageBox;
        _named["ocr-install"] = OcrInstallButton;
        _named["ocr-settings"] = OcrSettingsButton;
        _named["ocr-note"] = OcrNote;
        BotSaveButton.Click += (_, _) =>
        {
            var text = BotTokenBox.Password;
            BotTokenBox.Clear();
            BotTokenSaved?.Invoke(text);
        };
        BotDeleteButton.Click += (_, _) => BotTokenDeleted?.Invoke();
        _named["bot"] = BotCard;
        _named["bot-token"] = BotTokenBox;
        _named["bot-token-label"] = BotTokenLabel;
        _named["bot-save"] = BotSaveButton;
        _named["bot-delete"] = BotDeleteButton;
        _named["bot-status"] = BotStatus;
        _named["language"] = LanguageBox;
        _named["minimize"] = MinimizeButton;
        _named["close"] = CloseButton;
        LanguageBox.SelectionChanged += (_, _) =>
        {
            var index = LanguageBox.SelectedIndex;
            if (!_quiet && index >= 0 && index < _languages.Count) LanguageChosen?.Invoke(_languages[index].Code);
        };
        MinimizeButton.Click += (_, _) => SystemCommands.MinimizeWindow(this);
        CloseButton.Click += (_, _) => Close();

        SetShown("lobby", LobbyCard, false);
        SetShown("preview", PreviewPanel, false);
        SetShown("ready", ReadyCard, false);
        SetShown("bench", BenchCard, false);
        SetShown("idle", IdleCard, false);
        SetShown("offer", OfferCard, false);
        SetShown("handed-over", HandedOverCard, false);
        SetShown("ocr", OcrCard, false);
        SetShown("bot", BotCard, false);
    }

    /// <summary>Shows <paramref name="view"/>. Setting switches and the language here raises no events.</summary>
    public void Apply(WindowView view)
    {
        _quiet = true;
        try
        {
            ApplyLanguage(view.Lang);
            Title = view.Title;
            ApplyAppName(view.AppName);
            SetAccessibleName(MinimizeButton, view.Minimize);
            SetAccessibleName(CloseButton, view.Close);
            StatusText.Text = view.Status;
            StatusDot.Style = view.Connected ? _dotOn : _dotOff;
            ApplyLobby(view.Lobby);
            ApplyReady(view.Ready);
            ApplyBench(view.Bench);
            ApplyOffer(view.Offer);
            ApplyHandedOver(view.HandedOver);
            ApplyOcr(view.Ocr);
            ApplyBot(view.Bot);
            SetShown("idle", IdleCard, view.IdleText is not null);
            IdleText.Text = view.IdleText ?? "";
            SwitchesTitle.Text = view.SwitchesTitle;
            ApplySwitches(view.Switches);
            LanguageLabel.Text = view.LanguageLabel;
            ApplyLanguages(view.Languages, view.LanguageIndex);
            SetLine(DataLine, view.DataLine);
        }
        finally
        {
            _quiet = false;
        }
    }

    /// <summary>
    /// Sets a bench champion's icon from PNG bytes, decoded once and frozen; kept for when the champion comes back.
    /// Bytes that cannot be decoded leave the placeholder and never throw.
    /// </summary>
    public void SetBenchIcon(int championId, byte[] png) => SetBenchIcon(championId, new MemoryStream(png, writable: false));

    /// <summary>
    /// <see cref="SetBenchIcon(int, byte[])"/> from a stream, which tests use to make the decoder fail in any way.
    /// </summary>
    internal void SetBenchIcon(int championId, Stream png)
    {
        ImageBrush icon;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.StreamSource = png;
            image.EndInit();
            image.Freeze();
            icon = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
            RenderOptions.SetBitmapScalingMode(icon, BitmapScalingMode.HighQuality);
            icon.Freeze();
        }
        catch (Exception)
        {
            // WPF imaging reports bad data and failing reads as many exception types (FileFormatException,
            // NotSupportedException, IOException, InvalidOperationException, OverflowException, COMException and
            // more). Any of them only means this icon is unusable: keep the placeholder; never let it reach the tray
            // app's UI thread.
            return;
        }
        _icons[championId] = icon;
        if (_tiles.TryGetValue(championId, out var tile)) tile.SetIcon(icon);
    }

    /// <summary>
    /// Scrolls the page to the top and puts the window above all others without activating it; brings it back first when
    /// hidden or minimised.
    /// </summary>
    public void RaiseTopmost()
    {
        var step = BeginRaise();
        if (step is RaiseShow.Show or RaiseShow.ShowAndRestore) Show();   // ShowActivated is false: no activation
        var hwnd = new WindowInteropHelper(this).Handle;
        if (step is RaiseShow.Restore or RaiseShow.ShowAndRestore) Native.ShowWindow(hwnd, RestoreCommand);
        Native.SetWindowPos(hwnd, Native.HwndTopmost, 0, 0, 0, 0, RaiseFlags);
    }

    /// <summary>How <see cref="RaiseTopmost"/> brings the window back before putting it on top; none of these activates it.</summary>
    internal enum RaiseShow { None, Show, Restore, ShowAndRestore }

    /// <summary>
    /// The first half of <see cref="RaiseTopmost"/>: scrolls the page to the top, where the phase's card is, and says how to
    /// bring the window back.
    /// </summary>
    internal RaiseShow BeginRaise()
    {
        PageScroll.ScrollToTop();
        return ShowStep(IsVisible, WindowState);
    }

    /// <summary>
    /// A minimised window is restored with <see cref="RestoreCommand"/>: setting WindowState would use SW_RESTORE, which
    /// activates. A hidden minimised window is first shown (minimised, without activation) so WPF knows it is visible.
    /// </summary>
    internal static RaiseShow ShowStep(bool visible, WindowState state) => state == WindowState.Minimized
        ? visible ? RaiseShow.Restore : RaiseShow.ShowAndRestore
        : visible ? RaiseShow.None : RaiseShow.Show;

    /// <summary>Ends <see cref="RaiseTopmost"/>; hides the window when <paramref name="hide"/>.</summary>
    public void ReleaseTopmost(bool hide)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero) Native.SetWindowPos(hwnd, Native.HwndNoTopmost, 0, 0, 0, 0, RaiseFlags);
        if (hide) Hide();
    }

    /// <summary>Whether the last <see cref="Apply"/> showed "lobby", "preview", "ready", "bench" or "idle".</summary>
    internal bool SectionShown(string name) => _shown.TryGetValue(name, out var shown) && shown;

    /// <summary>
    /// An element by role: "shuffle", "confirm", "cancel", "switch", "decline", "bench-&lt;id&gt;", "bench-own",
    /// "bench-credit", "toggle-&lt;key&gt;", "language", "ocr", "ocr-language", "ocr-install", "ocr-settings", "ocr-note",
    /// "bot", "bot-token", "bot-token-label", "bot-save", "bot-delete", "bot-status",
    /// "minimize", "close".
    /// </summary>
    internal FrameworkElement Find(string name) =>
        _named.TryGetValue(name, out var element) ? element : throw new KeyNotFoundException(name);

    /// <summary>The close button, Alt+F4 and the taskbar hide the window unless closing is allowed (the app is exiting).</summary>
    internal static bool CancelsClose(bool allowClose) => !allowClose;

    protected override void OnClosing(CancelEventArgs e)
    {
        if (CancelsClose(AllowClose))
        {
            e.Cancel = true;
            Hide();
        }
        base.OnClosing(e);
    }

    /// <summary>Asks Windows 11 for rounded corners and a dark frame line; older Windows refuses and keeps square corners.</summary>
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var hwnd = new WindowInteropHelper(this).Handle;
        var dark = 1;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DwmUseDarkMode, ref dark, sizeof(int));
        var round = Native.DwmRoundCorners;
        _ = Native.DwmSetWindowAttribute(hwnd, Native.DwmCornerPreference, ref round, sizeof(int));
    }

    private void ApplyLanguage(Lang lang)
    {
        if (_lang == lang) return;
        _lang = lang;
        var (font, tag) = Fonts[lang];
        FontFamily = font;
        Language = tag;
    }

    private void ApplyAppName(string appName)
    {
        if (appName == _appName) return;
        _appName = appName;
        AppNameText.Text = appName;
        VersionLine.Text = appName + " " + AppInfo.Version;
    }

    /// <summary>Gives an icon-only button its name, for screen readers and as its tooltip.</summary>
    private static void SetAccessibleName(FrameworkElement button, string name)
    {
        if (Equals(button.ToolTip, name)) return;
        AutomationProperties.SetName(button, name);
        button.ToolTip = name;
    }

    private void ApplyLobby(LobbyView? lobby)
    {
        SetShown("lobby", LobbyCard, lobby is not null);
        SetShown("preview", PreviewPanel, lobby?.Preview is not null);
        if (lobby is null) return;
        LobbyTitle.Text = lobby.Title;
        ShuffleButton.Content = lobby.Shuffle;
        ShuffleButton.IsEnabled = lobby.ShuffleEnabled;

        if (lobby.Preview is { } preview)
        {
            Team1Title.Text = preview.Team1Title;
            Team2Title.Text = preview.Team2Title;
            ApplyTeam(Team1Names, preview.Team1, preview.Me);
            ApplyTeam(Team2Names, preview.Team2, preview.Me);
            SetLine(PreviewNote, preview.Note);
            ConfirmButton.Content = preview.Confirm;
            ConfirmButton.IsEnabled = preview.ConfirmEnabled;
            CancelButton.Content = preview.Cancel;
        }

        BelongBanner.Visibility = lobby.BelongLine is null ? Visibility.Collapsed : Visibility.Visible;
        BelongText.Text = lobby.BelongLine ?? "";
        SwitchButton.Content = lobby.Switch;
        SwitchButton.IsEnabled = lobby.SwitchEnabled;
        ApplyLines(LobbyNotes, lobby.Notes);
    }

    /// <summary>One line per name, reused by count; the player's own name is green; a long name ends in an ellipsis.</summary>
    private void ApplyTeam(StackPanel column, IReadOnlyList<string> names, string? me)
    {
        while (column.Children.Count > names.Count) column.Children.RemoveAt(column.Children.Count - 1);
        while (column.Children.Count < names.Count) column.Children.Add(new TextBlock { Style = _name });
        for (var i = 0; i < names.Count; i++)
        {
            var line = (TextBlock)column.Children[i];
            line.Text = names[i];
            line.Style = string.Equals(names[i], me, StringComparison.Ordinal) ? _myName : _name;
        }
    }

    /// <summary>Secondary lines under each other, reused by count; the panel collapses when there are none.</summary>
    private void ApplyLines(StackPanel panel, IReadOnlyList<string> lines)
    {
        while (panel.Children.Count > lines.Count) panel.Children.RemoveAt(panel.Children.Count - 1);
        while (panel.Children.Count < lines.Count)
            panel.Children.Add(new TextBlock { Style = _note, Margin = new Thickness(0, panel.Children.Count == 0 ? 0 : 3, 0, 0) });
        for (var i = 0; i < lines.Count; i++) ((TextBlock)panel.Children[i]).Text = lines[i];
        panel.Visibility = lines.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ApplyOffer(OfferView? offer)
    {
        SetShown("offer", OfferCard, offer is not null);
        if (offer is null) return;
        OfferTitle.Text = offer.Title;
        OfferBody.Text = offer.Body;
        HandOverAcceptButton.Content = offer.Accept;
        HandOverDeclineButton.Content = offer.Decline;
    }

    private void ApplyOcr(OcrView? ocr)
    {
        var previous = _ocr;
        _ocr = ocr;
        SetShown("ocr", OcrCard, ocr is not null);
        if (ocr is null)
        {
            _ocrPick = null;
            return;
        }
        OcrTitle.Text = ocr.Title;
        OcrBody.Text = ocr.Body;
        OcrSettingsButton.Content = ocr.Settings;
        OcrNote.Text = ocr.Note ?? "";
        OcrNote.Visibility = ocr.Note is null ? Visibility.Collapsed : Visibility.Visible;
        // An installed language carries a check mark in the list.
        static string Item(OcrChoice c) => c.Installed ? c.Text + " ✓" : c.Text;
        if (previous is null || !previous.Choices.Select(Item).SequenceEqual(ocr.Choices.Select(Item)))
        {
            OcrLanguageBox.Items.Clear();
            foreach (var choice in ocr.Choices) OcrLanguageBox.Items.Add(Item(choice));
        }
        var picked = ocr.Choices.ToList().FindIndex(c => c.Tag == _ocrPick);
        var index = picked >= 0 ? picked : ocr.Selected;
        if (OcrLanguageBox.SelectedIndex != index) OcrLanguageBox.SelectedIndex = index;
        ApplyOcrButton();
    }

    private void ApplyBot(BotView? bot)
    {
        SetShown("bot", BotCard, bot is not null);
        if (bot is null)
        {
            BotTokenBox.Clear();
            return;
        }
        BotTitle.Text = bot.Title;
        BotTokenLabel.Text = bot.TokenLabel;
        AutomationProperties.SetName(BotTokenBox, bot.TokenLabel);
        BotSaveButton.Content = bot.Save;
        BotDeleteButton.Content = bot.Delete;
        BotDeleteButton.IsEnabled = bot.HasToken;
        BotStatus.Text = bot.Status;
    }

    private OcrChoice? OcrPick()
    {
        if (_ocr is null) return null;
        var index = OcrLanguageBox.SelectedIndex;
        return index >= 0 && index < _ocr.Choices.Count ? _ocr.Choices[index] : null;
    }

    // "Install" for a missing pick; "Installed" and off for an installed one; off while an install runs.
    private void ApplyOcrButton()
    {
        if (_ocr is null) return;
        var pick = OcrPick();
        OcrInstallButton.Content = pick?.Installed == true ? _ocr.InstalledText : _ocr.Install;
        OcrInstallButton.IsEnabled = pick is { Installed: false } && !_ocr.Busy;
    }

    private void ApplyHandedOver(HandedOverView? handedOver)
    {
        SetShown("handed-over", HandedOverCard, handedOver is not null);
        if (handedOver is null) return;
        HandedOverLine.Text = handedOver.Line;
        HandedOverHint.Text = handedOver.Hint;
    }

    private void ApplyReady(ReadyView? ready)
    {
        SetShown("ready", ReadyCard, ready is not null);
        if (ready is null) return;
        ReadyTitle.Text = ready.Title;
        ReadyLine.Text = ready.Line ?? "";
        DeclineButton.Content = ready.Decline;
    }

    /// <summary>One button per champion, kept by id across views and put in the view's order.</summary>
    private void ApplyBench(BenchView? bench)
    {
        SetShown("bench", BenchCard, bench is not null);
        if (bench is null) return;
        BenchTitle.Text = bench.Title;

        foreach (var (id, gone) in _tiles.Where(pair => !bench.Items.Any(item => item.ChampionId == pair.Key)).ToList())
        {
            BenchGrid.Children.Remove(gone.Button);
            _tiles.Remove(id);
            _named.Remove("bench-" + id);
        }
        for (var i = 0; i < bench.Items.Count; i++)
        {
            var item = bench.Items[i];
            if (!_tiles.TryGetValue(item.ChampionId, out var tile)) tile = NewTile(item.ChampionId);
            var at = BenchGrid.Children.IndexOf(tile.Button);
            if (at != i)
            {
                if (at >= 0) BenchGrid.Children.RemoveAt(at);
                BenchGrid.Children.Insert(i, tile.Button);
            }
            tile.SetName(item.Name);
            tile.SetRate(item.Rate?.Text, item.Rate is { } rate ? RateBrush(rate.Tone) : null, item.Rate?.Tooltip);
        }
        BenchGrid.Visibility = bench.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        BenchOwnName.Text = bench.Own ?? "";
        BenchOwnRate.Text = bench.OwnRate?.Text ?? "";
        BenchOwnRate.Foreground = bench.OwnRate is { } own ? RateBrush(own.Tone) : _rateNormal;
        BenchOwn.ToolTip = bench.OwnRate?.Tooltip;
        BenchOwn.Visibility = bench.Own is null ? Visibility.Collapsed : Visibility.Visible;
        SetLine(BenchLine, bench.Line);
        SetLine(BenchCredit, bench.Credit);
    }

    private Brush RateBrush(RateTone tone) => tone switch
    {
        RateTone.High => _rateHigh,
        RateTone.Low => _rateLow,
        _ => _rateNormal,
    };

    /// <summary>A bench tile's rate line, for tests.</summary>
    internal TextBlock BenchRate(int championId) => _tiles[championId].Rate;

    private BenchTile NewTile(int championId)
    {
        var tile = new BenchTile(this);
        tile.SetIcon(_icons.GetValueOrDefault(championId));
        tile.Button.Click += (_, _) => BenchClicked?.Invoke(championId);
        _tiles[championId] = tile;
        _named["bench-" + championId] = tile.Button;
        return tile;
    }

    /// <summary>One row per switch in the switches card, in the view's order.</summary>
    private void ApplySwitches(IReadOnlyList<Toggle> toggles)
    {
        for (var i = 0; i < toggles.Count; i++)
        {
            var toggle = toggles[i];
            if (!_switchRows.TryGetValue(toggle.Key, out var row))
            {
                row = new SwitchRow(this);
                _switchRows[toggle.Key] = row;
                SwitchRows.Children.Add(row.Root);
                _named["toggle-" + toggle.Key] = row.Switch;
                var key = toggle.Key;
                var button = row.Switch;
                button.Checked += (_, _) => OnSwitch(key, button);
                button.Unchecked += (_, _) => OnSwitch(key, button);
            }
            var at = SwitchRows.Children.IndexOf(row.Root);
            if (at != i)
            {
                SwitchRows.Children.RemoveAt(at);
                SwitchRows.Children.Insert(i, row.Root);
            }
            row.Show(toggle, first: i == 0);
        }
        // A row the view leaves out (the hand-over switch without the plugin, the paused switches while handed over) is
        // kept for later but hidden; the shown rows come first.
        var shown = toggles.Select(t => t.Key).ToHashSet();
        foreach (var (key, row) in _switchRows)
            row.Root.Visibility = shown.Contains(key) ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnSwitch(ToggleKey key, ToggleButton source)
    {
        if (_quiet) return;
        ToggleChanged?.Invoke(key, source.IsChecked == true);
    }

    private void ApplyLanguages(IReadOnlyList<LanguageChoice> languages, int index)
    {
        if (!languages.SequenceEqual(_languages))
        {
            _languages = languages;
            LanguageBox.Items.Clear();
            foreach (var language in languages) LanguageBox.Items.Add(language.Text);
        }
        var selected = index >= 0 && index < languages.Count ? index : -1;
        if (LanguageBox.SelectedIndex != selected) LanguageBox.SelectedIndex = selected;
    }

    private void SetShown(string name, UIElement section, bool shown)
    {
        section.Visibility = shown ? Visibility.Visible : Visibility.Collapsed;
        _shown[name] = shown;
    }

    private static void SetLine(TextBlock line, string? text)
    {
        line.Text = text ?? "";
        line.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
    }
}
