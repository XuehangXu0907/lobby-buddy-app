using System.Diagnostics;
using System.Globalization;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Data;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Mirror;
using LobbyBuddy.Core.Plugin;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Report;
using LobbyBuddy.Core.Ui;
using LobbyBuddy.Ui;
using LobbyBuddy.Windows.Diagnostics;
using LobbyBuddy.Windows.League;
using LobbyBuddy.Windows.Ocr;
using LobbyBuddy.Windows.Overlay;
using LobbyBuddy.Windows.Report;

namespace LobbyBuddy.App;

/// <summary>
/// The tray icon and its menu: open the window, status lines, toggles, language, log folder, About and Exit. Owns the
/// overlay, the game loop, the app window and the lobby tools with their link to the League client. All menu, window
/// and lobby work happens on the UI thread; status and client events arrive from background threads.
/// </summary>
internal sealed class TrayApp : ApplicationContext
{
    private static readonly Lang[] UiLanguages = [Lang.En, Lang.ZhHans, Lang.ZhHant, Lang.Ko];

    private readonly string _settingsPath;
    private readonly string _logFolder;
    private readonly WindowsFormsSynchronizationContext _ui;
    private readonly OverlayWindow _overlay;
    private readonly GameLoop _loop;
    private readonly LobbyHub _hub;
    private readonly PluginWatch _plugin;
    private readonly ClientLink _link;
    private readonly CancellationTokenSource _linkStop = new();
    private readonly MainWindow _window;
    private readonly WindowController _windowController;
    private readonly ChampionRatesFeed _rates;
    // Tuoz1 Bot: the token (encrypted for this Windows user, kept in memory once read) and the game reports.
    private readonly Tuoz1Client _bot = new();
    private readonly IBotTokenStore _botTokens;
    private readonly MatchReporter _reporter;
    private readonly Icon _iconImage = LoadIcon();
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu = new();
    private readonly Font _openFont;
    private volatile Settings _settings;
    private LoopStatus _status;
    private OcrInstallState _ocrInstall = OcrInstallState.Idle;
    private IReadOnlySet<string> _ocrInstalled = new HashSet<string>();
    private (string Locale, bool Available)? _ocrCheckedFor; // the status _ocrInstalled was read for; null: read again
    private bool _stopped;

    private readonly ToolStripMenuItem _open = new();
    private readonly ToolStripMenuItem _gameLine = Status();
    private readonly ToolStripMenuItem _dataLine = Status();
    private readonly ToolStripMenuItem _championLine = Status();
    private readonly ToolStripMenuItem _ocrLine = Status();
    private readonly ToolStripMenuItem _fullscreenLine = Status();
    private readonly ToolStripMenuItem _showLabels = new();
    private readonly ToolStripMenuItem _showSynergy = new();
    private readonly ToolStripMenuItem _diagnostics = new();
    private readonly ToolStripMenuItem _language = new();
    private readonly ToolStripMenuItem _languageAuto = new();
    private readonly Dictionary<Lang, ToolStripMenuItem> _languageItems = new();
    private readonly ToolStripMenuItem _openLog = new();
    private readonly ToolStripMenuItem _about = new();
    private readonly ToolStripMenuItem _exit = new();

    public TrayApp(string dataFolder, string logFolder)
    {
        _ui = new WindowsFormsSynchronizationContext();
        _settingsPath = Path.Combine(dataFolder, "settings.json");
        _logFolder = logFolder;
        _settings = Settings.Load(_settingsPath);
        Log.Info(SettingsLine(_settings));

        _overlay = new OverlayWindow();
        var sink = new OverlaySink(_ui, CurrentLang, _overlay.Show, _overlay.Hide);
        // One folder instance for the sync and the fetcher: its lock is per instance.
        var mirrorFolder = new MirrorFolder(Path.Combine(dataFolder, "mirror"));
        var mirrorSync = new MirrorSync(mirrorFolder);
        var mirrorFetcher = new MirrorFetcher(mirrorFolder, null, TimeProvider.System);
        var store = new ResgStore(mirrorFetcher, Path.Combine(dataFolder, "resg"), TimeProvider.System);
        var clientCache = new ClientInfoCache(Path.Combine(dataFolder, "client.json"),
            e => Log.Warn($"saving the client info failed ({e.GetType().Name}); the fresh copy is used for now"));
        _loop = new GameLoop(store, mirrorSync, clientCache, sink,
            new DiagnosticsWriter(Path.Combine(dataFolder, "diagnostics")), () => _settings, CurrentLang);
        _status = _loop.Status;

        // Whether the Lobby Buddy Pengu plugin runs in the client: checked on connect and every 30 s, only by reading.
        _plugin = new PluginWatch(new PenguPluginProbe(), TimeProvider.System, Log.Info);
        // The lobby tools run on this (the UI) thread; the link hands the client's events over through _ui. They act on
        // the switches the hand-over to the plugin leaves; the saved switches never change.
        _hub = new LobbyHub(TimeProvider.System, CryptoRandom.Next, () => HandOver.Effective(_settings, _plugin.Running),
            CurrentLang, Log.Info);
        _hub.Prompt += ShowBelongIn;
        using (var icon = typeof(TrayApp).Assembly.GetManifestResourceStream(IconResource)) _window = new MainWindow(icon);
        // Champion win rates for the bench in ARAM Mayhem: the plugin's daily file, cached in the data folder.
        _rates = new ChampionRatesFeed(Path.Combine(dataFolder, "rates"), TimeProvider.System, log: Log.Info);
        _botTokens = new CachedTokenStore(new BotTokenStore(Path.Combine(dataFolder, "bot-token.bin")));
        _reporter = new MatchReporter(_bot, TimeProvider.System, () => _settings.BotReport, _botTokens.Load, Log.Info, _ui);
        _windowController = new WindowController(_window, _hub, () => _settings, ChangeSettings, CurrentLang, DataLine, _rates,
            () => _plugin.Running, CurrentTextRecognition, InstallTextRecognition, OpenLanguageSettings, _reporter, _botTokens);
        _link = new ClientLink(LcuConnector.ConnectAsync, TimeProvider.System, _ui, Log.Info);
        _link.EventReceived += _hub.OnEvent;
        _link.StateChanged += _hub.OnLinkState;
        _link.EventReceived += _reporter.OnEvent;
        _link.StateChanged += _reporter.OnLinkState;
        _link.StateChanged += _plugin.OnLinkState;
        // The plugin came or went: the paused switches change for the tools, and the window shows the offer or the note.
        _plugin.Changed += () => PostToUi(() =>
        {
            _hub.SettingsChanged();
            _windowController.Refresh();
        });

        _loop.StatusChanged += status => PostToUi(() =>
        {
            _status = status;
            RefreshTexts();
            _windowController.Refresh();   // the data line
        });

        _openFont = new Font(_menu.Font, FontStyle.Bold);
        BuildMenu();
        _icon = new NotifyIcon { Icon = _iconImage, Text = AppInfo.DisplayName, ContextMenuStrip = _menu };
        _icon.DoubleClick += (_, _) => _windowController.ShowFromTray();
        RefreshTexts();
        _icon.Visible = true;
        _windowController.Refresh();
        _windowController.ShowIfFirstStart();
        _loop.Start();
        _ = _link.RunAsync(_linkStop.Token);   // its own background task; it never throws
    }

    private static ToolStripMenuItem Status() => new() { Enabled = false };

    /// <summary>The app's language: the user's choice, else the League client's, else Windows'.</summary>
    private Lang CurrentLang()
    {
        if (_settings.Language is { } code) return Languages.Pick(code);
        return Languages.Pick(_loop?.Status.ClientLocale ?? CultureInfo.CurrentUICulture.Name);
    }

    private void BuildMenu()
    {
        // The default item: bold, as Windows draws a tray menu's double-click action.
        _open.Font = _openFont;
        _open.Click += (_, _) => _windowController.ShowFromTray();
        _ocrLine.Click += (_, _) => _windowController.ShowFromTray(); // enabled only while an install can help
        _showLabels.Click += (_, _) => ChangeSettings(_settings with { ShowLabels = !_settings.ShowLabels });
        _showSynergy.Click += (_, _) => ChangeSettings(_settings with { ShowSynergy = !_settings.ShowSynergy });
        _diagnostics.Click += (_, _) => ChangeSettings(_settings with { Diagnostics = !_settings.Diagnostics });

        _languageAuto.Click += (_, _) => ChangeSettings(_settings with { Language = null });
        _language.DropDownItems.Add(_languageAuto);
        foreach (var lang in UiLanguages)
        {
            var item = new ToolStripMenuItem(Languages.NativeName(lang));
            item.Click += (_, _) => ChangeSettings(_settings with { Language = Code(lang) });
            _languageItems[lang] = item;
            _language.DropDownItems.Add(item);
        }

        _openLog.Click += (_, _) => OpenLogFolder();
        _about.Click += (_, _) => ShowAbout();
        _exit.Click += (_, _) => ExitThread();

        _menu.Items.AddRange(new ToolStripItem[]
        {
            _open,
            new ToolStripSeparator(),
            _gameLine, _dataLine, _championLine, _ocrLine, _fullscreenLine,
            new ToolStripSeparator(),
            _showLabels, _showSynergy, _diagnostics, _language,
            new ToolStripSeparator(),
            _openLog, _about, _exit,
        });
    }

    private static string Code(Lang lang) => lang switch
    {
        Lang.ZhHans => "zh-Hans",
        Lang.ZhHant => "zh-Hant",
        Lang.Ko => "ko",
        _ => "en",
    };

    /// <summary>Sets every menu text in the current language and shows the status lines that apply.</summary>
    private void RefreshTexts()
    {
        if (_stopped) return;
        var lang = CurrentLang();
        string T(string key, params object[] args) => Strings.T(lang, key, args);
        var s = _status;
        var champion = s.Champion ?? "?";

        _open.Text = T("tray.open", T("app.name"));
        _gameLine.Text = s.InGame ? T("tray.inGame", champion) : T("tray.waiting");
        SetLine(_dataLine, TrayLines.Data(lang, s.Data));
        SetLine(_championLine, TrayLines.Statistics(lang, s.InGame && s.ChampionLookupDone, s.Champion, s.ChampionVersion, s.ChampionLookupFailed));
        SetLine(_ocrLine, s.OcrTag is not { } tag ? null
            : s.OcrAvailable ? T("tray.ocrOk", LanguageName(tag)) : T("tray.ocrMissing", LanguageName(tag)));
        _ocrLine.Enabled = s is { OcrTag: not null, OcrAvailable: false, ClientLocale: { } locale } && OcrLanguages.ForClient(locale) is not null;
        SetLine(_fullscreenLine, s.Fullscreen ? T("tray.fullscreen") : null);

        var settings = _settings;
        _showLabels.Text = T("tray.showLabels");
        _showLabels.Checked = settings.ShowLabels;
        _showSynergy.Text = T("tray.showSynergy");
        _showSynergy.Checked = settings.ShowSynergy;
        _diagnostics.Text = T("tray.diagnostics");
        _diagnostics.Checked = settings.Diagnostics;
        _language.Text = T("tray.language");
        _languageAuto.Text = T("tray.languageAuto");
        _languageAuto.Checked = settings.Language is null;
        foreach (var (itemLang, item) in _languageItems)
            item.Checked = settings.Language is { } code && Languages.Pick(code) == itemLang;
        _openLog.Text = T("tray.openLog");
        _about.Text = T("tray.about");
        _exit.Text = T("tray.exit");

        var tip = T("app.name") + " - " + _gameLine.Text;
        _icon.Text = tip.Length <= 127 ? tip : tip[..127];
    }

    private static void SetLine(ToolStripMenuItem item, string? text)
    {
        item.Visible = text is not null;
        item.Text = text ?? "";
    }

    /// <summary>The OCR language as Windows names it in its language settings, else the tag.</summary>
    private static string LanguageName(string tag)
    {
        try { return CultureInfo.GetCultureInfo(tag).DisplayName; }
        catch (CultureNotFoundException) { return tag; }
    }

    /// <summary>
    /// The install card's input: the client's language, whether Windows reads it, the installed recognizers (read again
    /// when the language or its state changes and after an install) and the latest install. Null before the client's
    /// language is known.
    /// </summary>
    private TextRecognition? CurrentTextRecognition()
    {
        if (_status.ClientLocale is not { } locale) return null;
        if (_status.OcrAvailable) return new TextRecognition(locale, true, new HashSet<string>(), _ocrInstall);
        if (_ocrCheckedFor != (locale, false))
        {
            _ocrInstalled = TextRecognitionInstall.Installed();
            _ocrCheckedFor = (locale, false);
        }
        return new TextRecognition(locale, false, _ocrInstalled, _ocrInstall);
    }

    /// <summary>
    /// The card's install button: Windows asks for administrator rights, then the recognizer installs in the background.
    /// One install at a time; after a success the game loop checks text recognition again.
    /// </summary>
    private async void InstallTextRecognition(string tag)
    {
        if (_ocrInstall.Phase == OcrInstallPhase.Installing) return;
        _ocrInstall = new OcrInstallState(OcrInstallPhase.Installing, tag);
        _windowController.Refresh();
        OcrInstallState result;
        try
        {
            result = await TextRecognitionInstall.InstallAsync(tag);
        }
        catch (Exception e)
        {
            // The type only: a start failure's message can name the program's path, which the log never holds.
            Log.Warn($"text recognition install {tag} could not start: {e.GetType().Name}");
            result = new OcrInstallState(OcrInstallPhase.Failed, tag, e.HResult);
        }
        if (_stopped) return;
        Log.Info($"text recognition install {tag}: " + result.Phase switch
        {
            OcrInstallPhase.Installed when result.Code != 0 => "installed, Windows restart required",
            OcrInstallPhase.Installed => "installed",
            OcrInstallPhase.Cancelled => "cancelled",
            _ => $"failed 0x{(uint)result.Code:X8}",
        });
        _ocrInstall = result;
        _ocrCheckedFor = null;
        if (result.Phase == OcrInstallPhase.Installed) _loop.RecheckTextRecognition();
        _windowController.Refresh();
    }

    private static void OpenLanguageSettings()
    {
        try { Process.Start(new ProcessStartInfo("ms-settings:regionlanguage") { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) { Log.Error("opening Windows language settings failed", e); }
    }

    /// <summary>The window's statistics line: the tray's own data line.</summary>
    private string? DataLine() => TrayLines.Data(CurrentLang(), _status.Data);

    private static string SettingsLine(Settings s) =>
        $"settings: labels {s.ShowLabels}, synergy {s.ShowSynergy}, language {s.Language ?? "auto"}, diagnostics {s.Diagnostics}, " +
        $"auto switch {s.AutoSwitch}, auto accept {s.AutoAccept}, switch prompt {s.SwitchPrompt}, bring to front {s.BringToFront}, " +
        $"hand over {s.PluginHandOver?.ToString() ?? "undecided"}, bot report {s.BotReport}";

    /// <summary>Every settings change, from the tray menu or the window: kept, saved, and passed to the lobby tools and the window.</summary>
    private void ChangeSettings(Settings next)
    {
        var botChanged = next.BotReport != _settings.BotReport;
        _settings = next;
        Log.Info(SettingsLine(next));
        try { next.Save(_settingsPath); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Log.Error("saving settings failed", e); }
        _hub.SettingsChanged();
        if (botChanged) _reporter.SettingsChanged();
        RefreshTexts();
        _windowController.Refresh();
    }

    /// <summary>A new team post puts the user on <paramref name="side"/>: a Windows notification says so.</summary>
    private void ShowBelongIn(Side side)
    {
        if (_stopped) return;
        var lang = CurrentLang();
        string T(string key, params object[] args) => Strings.T(lang, key, args);
        _icon.ShowBalloonTip(5000, T("app.name"), T("notify.belongIn", T(side == Side.Blue ? "lobby.team1" : "lobby.team2")), ToolTipIcon.Info);
    }

    private void OpenLogFolder()
    {
        try { Process.Start(new ProcessStartInfo(_logFolder) { UseShellExecute = true })?.Dispose(); }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or InvalidOperationException) { Log.Error("opening the log folder failed", e); }
    }

    private void ShowAbout()
        => MessageBox.Show(Strings.T(CurrentLang(), "about.text", Strings.T(CurrentLang(), "app.name"), AppInfo.Version), Strings.T(CurrentLang(), "app.name"),
            MessageBoxButtons.OK, MessageBoxIcon.Information);

    private const string IconResource = "LobbyBuddy.app.ico";

    // The tray's size of the app icon (16 px, 24 px at 150 %); the .ico holds a frame for each scale.
    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayApp).Assembly.GetManifestResourceStream(IconResource);
        return stream is null ? (Icon)SystemIcons.Application.Clone() : new Icon(stream, SystemInformation.SmallIconSize);
    }

    private void PostToUi(Action action)
    {
        try { _ui.Post(_ => { if (!_stopped) action(); }, null); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } // shutting down
    }

    protected override void ExitThreadCore()
    {
        if (!_stopped)
        {
            _stopped = true;
            Log.Info("exiting");
            _linkStop.Cancel();
            _plugin.Dispose();
            _hub.Dispose();
            _windowController.Dispose();   // saves the window's last position
            _reporter.Dispose();
            _bot.Dispose();
            _rates.Dispose();
            // WinForms' exit does not close WPF windows.
            _window.AllowClose = true;
            _window.Close();
            _loop.Stop();
            _icon.Visible = false;
        }
        base.ExitThreadCore();
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _icon.Dispose();
            _iconImage.Dispose();
            _menu.Dispose();
            _openFont.Dispose();
            _linkStop.Dispose();
            _overlay.Dispose();
            _ui.Dispose();
        }
        base.Dispose(disposing);
    }
}
