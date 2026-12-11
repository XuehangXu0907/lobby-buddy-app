using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Media;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Plugin;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Report;
using LobbyBuddy.Core.Ui;
using LobbyBuddy.Ui;
using ScreenRect = LobbyBuddy.Core.Screen.Rect;

namespace LobbyBuddy.App;

/// <summary>
/// Drives the app window from the lobby hub: draws the hub's state, puts the window in front during a ready check and
/// an ARAM champion select without activating it, loads bench icons, hands clicks and switches on, and keeps the
/// window's position; in ARAM Mayhem champion select it asks the champion rate feed for a refresh and draws the rates when
/// they land. Runs on the tray app's UI thread.
/// </summary>
internal sealed class WindowController : IDisposable
{
    private readonly MainWindow _window;
    private readonly LobbyHub _hub;
    private readonly Func<Settings> _settings;
    private readonly Func<bool> _pluginRunning;
    private readonly Func<TextRecognition?> _textRecognition;
    private readonly Action<string> _installTextRecognition;
    private readonly Action _openLanguageSettings;
    private readonly MatchReporter? _reporter;
    private readonly IBotTokenStore? _tokens;
    // The last pasted text was refused as a token; cleared by a saved or deleted token.
    private bool _tokenRefused;
    private readonly Action<Settings> _changeSettings;
    private readonly Func<Lang> _lang;
    private readonly Func<string?> _dataLine;
    private readonly ChampionRatesFeed? _rates;
    private readonly Action<FrontAction> _front;
    private readonly Action<bool> _show;
    private readonly Func<(bool Visible, bool Minimized)> _windowState;
    private readonly FrontTracker _tracker = new();
    // Counts the shuffle lock down; runs only while it is locked.
    private readonly System.Windows.Forms.Timer _lockTimer = new() { Interval = 1000 };
    // Champions whose icon was read or is being read.
    private readonly HashSet<int> _icons = [];
    private (int Left, int Top)? _position;
    private bool _disposed;

    /// <param name="pluginRunning">Whether the Lobby Buddy Pengu plugin runs in the client; null: never.</param>
    public WindowController(MainWindow window, LobbyHub hub, Func<Settings> settings, Action<Settings> changeSettings,
        Func<Lang> lang, Func<string?> dataLine, ChampionRatesFeed? rates = null, Func<bool>? pluginRunning = null,
        Func<TextRecognition?>? textRecognition = null, Action<string>? installTextRecognition = null,
        Action? openLanguageSettings = null, MatchReporter? reporter = null, IBotTokenStore? tokens = null)
        : this(window, hub, settings, changeSettings, lang, dataLine, null, null, null, rates, pluginRunning,
            textRecognition, installTextRecognition, openLanguageSettings, reporter, tokens)
    {
    }

    /// <param name="front">Carries out a front action; null: the window's own raise and release.</param>
    /// <param name="show">
    /// Restores and shows the window, activating it when true (the user asked from the tray); false on the first start.
    /// Null: the window's own Show, which does not activate it, and Activate.
    /// </param>
    /// <param name="windowState">Whether the window is visible and whether it is minimised; null: the window's own.</param>
    /// <param name="rates">The champion rate feed; null: the bench shows no rates.</param>
    /// <param name="pluginRunning">Whether the Lobby Buddy Pengu plugin runs in the client; null: never.</param>
    /// <param name="textRecognition">The client's text recognition, for the install card; null: no card.</param>
    /// <param name="installTextRecognition">Installs a recognizer by tag (the window's install button).</param>
    /// <param name="openLanguageSettings">Opens Windows' language settings (the card's settings button).</param>
    /// <param name="reporter">The Tuoz1 Bot report; with <paramref name="tokens"/> it brings the bot card.</param>
    /// <param name="tokens">Where the bot token is kept; read on each redraw while the bot switch is on.</param>
    /// <remarks>
    /// Tests pass recorders for <paramref name="front"/> and <paramref name="show"/> and a stand-in for
    /// <paramref name="windowState"/>, so no window is ever shown or activated.
    /// </remarks>
    internal WindowController(MainWindow window, LobbyHub hub, Func<Settings> settings, Action<Settings> changeSettings,
        Func<Lang> lang, Func<string?> dataLine, Action<FrontAction>? front, Action<bool>? show,
        Func<(bool Visible, bool Minimized)>? windowState, ChampionRatesFeed? rates = null, Func<bool>? pluginRunning = null,
        Func<TextRecognition?>? textRecognition = null, Action<string>? installTextRecognition = null,
        Action? openLanguageSettings = null, MatchReporter? reporter = null, IBotTokenStore? tokens = null)
    {
        _reporter = reporter;
        _tokens = tokens;
        _textRecognition = textRecognition ?? (() => null);
        _installTextRecognition = installTextRecognition ?? (_ => { });
        _openLanguageSettings = openLanguageSettings ?? (() => { });
        _pluginRunning = pluginRunning ?? (() => false);
        _window = window;
        _hub = hub;
        _settings = settings;
        _changeSettings = changeSettings;
        _lang = lang;
        _dataLine = dataLine;
        _rates = rates;
        _front = front ?? Front;
        _show = show ?? Show;
        _windowState = windowState ?? (() => (window.IsVisible, window.WindowState == WindowState.Minimized));

        Place();
        window.ShuffleClicked += Shuffle;
        window.ConfirmClicked += Confirm;
        window.CancelClicked += Cancel;
        window.SwitchClicked += Switch;
        window.DeclineClicked += Decline;
        window.HandOverClicked += AcceptHandOver;
        window.HandOverDeclined += DeclineHandOver;
        window.BenchClicked += Swap;
        window.ToggleChanged += Toggle;
        window.LanguageChosen += ChooseLanguage;
        window.OcrInstallClicked += InstallTextRecognition;
        window.OcrSettingsClicked += OpenLanguageSettings;
        window.BotTokenSaved += SaveToken;
        window.BotTokenDeleted += DeleteToken;
        window.LocationChanged += OnLocationChanged;
        window.IsVisibleChanged += OnVisibleChanged;
        hub.Changed += Refresh;
        if (rates is not null) rates.Changed += OnRatesChanged;
        if (reporter is not null) reporter.Changed += Refresh;
        _lockTimer.Tick += OnLockTick;
    }

    /// <summary>
    /// Draws the hub's state; puts the window in front or releases it as the phase asks; reads the bench icons the
    /// window does not have yet.
    /// </summary>
    public void Refresh()
    {
        if (_disposed) return;
        var settings = _settings();
        var running = _pluginRunning();
        var hub = _hub.Snapshot;
        var bot = settings.BotReport && _reporter is not null && _tokens is not null
            ? new BotInput(_tokens.Load() is not null, _reporter.State, _tokenRefused)
            : null;
        var view = WindowViewBuilder.Build(hub, _dataLine(), settings, _lang(), _rates?.Current, running, _textRecognition(),
            bot);
        _window.Apply(view);
        // Only due once a day; the feed ignores the rest.
        if (_rates is not null && hub.Phase == "ChampSelect" && hub.Mayhem) _ = _rates.RefreshAsync(CancellationToken.None);
        _lockTimer.Enabled = hub.Lobby.LockSeconds > 0;
        var (visible, minimized) = _windowState();
        // Handed over, bring-to-front is paused: a raised window steps back as when the phase ends.
        var action = _tracker.Update(FrontPolicy.Wanted(HandOver.Effective(settings, running), hub), visible, minimized,
            hub.Phase);
        if (action != FrontAction.None) _front(action);
        foreach (var item in view.Bench?.Items ?? [])
        {
            if (_icons.Add(item.ChampionId)) _ = LoadIconAsync(item.ChampionId);
        }
    }

    private void InstallTextRecognition(string tag) => _installTextRecognition(tag);

    private void SaveToken(string text)
    {
        if (_reporter is null || _tokens is null) return;
        var (token, valid) = BotProtocol.CleanToken(text);
        if (token.Length == 0) return;
        if (!valid)
        {
            _tokenRefused = true;
            Refresh();
            return;
        }
        StoreToken(token);
    }

    private void DeleteToken()
    {
        if (_reporter is null || _tokens is null) return;
        StoreToken(null);
    }

    // Keeps (or deletes) the token, then lets the reporter check it and send a report that waited for it.
    private void StoreToken(string? token)
    {
        try
        {
            _tokens!.Save(token);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or CryptographicException)
        {
            Log.Warn($"bot token not {(token is null ? "deleted" : "saved")} ({e.GetType().Name})");
            return;
        }
        _tokenRefused = false;
        _reporter!.TokenChanged();
        Refresh();
    }

    private void OpenLanguageSettings() => _openLanguageSettings();

    // New rates: draw them. The feed raises this on the thread that asked (the UI thread in the app); any other thread
    // hands it to the window's.
    private void OnRatesChanged()
    {
        if (_disposed) return;
        if (_window.Dispatcher.CheckAccess()) Refresh();
        else _window.Dispatcher.BeginInvoke(Refresh);
    }

    /// <summary>Whether the lock countdown redraws the window every second; it runs only while the shuffle is locked.</summary>
    internal bool LockTicking => _lockTimer.Enabled;

    /// <summary>The user asked for the window (tray double-click or menu): restore, show and activate it.</summary>
    public void ShowFromTray()
    {
        if (_disposed) return;
        _tracker.UserShowed();   // the user wants it: the end of a raise does not hide it
        _show(true);
    }

    /// <summary>Shows the window once, on the app's first start, and remembers that it did.</summary>
    public void ShowIfFirstStart()
    {
        if (_disposed || _settings().WindowShownOnce) return;
        _show(false);
        _changeSettings(_settings() with { WindowShownOnce = true });
    }

    /// <summary>
    /// Keeps the position of a window in the normal state. A minimised window's position is never kept: Windows parks
    /// it at -32000. <paramref name="normalBounds"/> is the window's restore bounds, which stay the normal position
    /// even while the window is being minimised.
    /// </summary>
    internal void Remember(WindowState state, Rect normalBounds)
    {
        if (state != WindowState.Normal || normalBounds.IsEmpty) return;
        _position = ((int)Math.Round(normalBounds.Left), (int)Math.Round(normalBounds.Top));
    }

    /// <summary>
    /// Where the window starts, in its own units (1 unit is <paramref name="scale"/> pixels): the saved position while
    /// it is on a screen, else centred on the primary screen's working area. Screens come in pixels.
    /// </summary>
    internal static (double Left, double Top) StartPosition(int? left, int? top, IReadOnlyList<ScreenRect> workingAreas,
        ScreenRect primary, double scale, double width, double height)
    {
        static int Units(int pixels, double scale) => (int)Math.Round(pixels / scale);
        var areas = workingAreas
            .Select(a => new ScreenRect(Units(a.X, scale), Units(a.Y, scale), Units(a.Width, scale), Units(a.Height, scale)))
            .ToList();
        if (WindowPlacement.Restore(left, top, areas) is { } saved) return (saved.Left, saved.Top);
        return (primary.X / scale + (primary.Width / scale - width) / 2, primary.Y / scale + (primary.Height / scale - height) / 2);
    }

    /// <summary>Stops drawing and listening, and saves the window's last position (the app is exiting).</summary>
    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _hub.Changed -= Refresh;
        if (_rates is not null) _rates.Changed -= OnRatesChanged;
        if (_reporter is not null) _reporter.Changed -= Refresh;
        _window.BotTokenSaved -= SaveToken;
        _window.BotTokenDeleted -= DeleteToken;
        _window.ShuffleClicked -= Shuffle;
        _window.ConfirmClicked -= Confirm;
        _window.CancelClicked -= Cancel;
        _window.SwitchClicked -= Switch;
        _window.DeclineClicked -= Decline;
        _window.HandOverClicked -= AcceptHandOver;
        _window.HandOverDeclined -= DeclineHandOver;
        _window.BenchClicked -= Swap;
        _window.ToggleChanged -= Toggle;
        _window.LanguageChosen -= ChooseLanguage;
        _window.OcrInstallClicked -= InstallTextRecognition;
        _window.OcrSettingsClicked -= OpenLanguageSettings;
        _window.LocationChanged -= OnLocationChanged;
        _window.IsVisibleChanged -= OnVisibleChanged;
        _lockTimer.Dispose();
        SavePosition();
    }

    private void Place()
    {
        var screens = System.Windows.Forms.Screen.AllScreens;
        var primary = System.Windows.Forms.Screen.PrimaryScreen?.WorkingArea ?? screens.FirstOrDefault()?.WorkingArea ?? default;
        var settings = _settings();
        var (left, top) = StartPosition(settings.WindowLeft, settings.WindowTop, [.. screens.Select(s => Pixels(s.WorkingArea))],
            Pixels(primary), VisualTreeHelper.GetDpi(_window).DpiScaleX, _window.Width, _window.Height);
        _window.Left = left;
        _window.Top = top;
    }

    private static ScreenRect Pixels(System.Drawing.Rectangle r) => new(r.X, r.Y, r.Width, r.Height);

    private void Show(bool activate)
    {
        if (_window.WindowState == WindowState.Minimized) _window.WindowState = WindowState.Normal;
        _window.Show();
        if (activate) _window.Activate();   // ShowActivated is false: Show alone would not
    }

    private void Front(FrontAction action)
    {
        if (action == FrontAction.Raise) _window.RaiseTopmost();
        else _window.ReleaseTopmost(hide: action == FrontAction.ReleaseAndHide);
    }

    // An icon the client did not give is asked for again at a later refresh.
    private async Task LoadIconAsync(int championId)
    {
        var png = await _hub.IconAsync(championId);
        if (_disposed) return;
        if (png is null) _icons.Remove(championId);
        else _window.SetBenchIcon(championId, png);
    }

    private void OnLockTick(object? sender, EventArgs e) => Refresh();

    private void OnLocationChanged(object? sender, EventArgs e) => Remember(_window.WindowState, _window.RestoreBounds);

    private void OnVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (!_window.IsVisible) SavePosition();
    }

    private void SavePosition()
    {
        if (_position is not { } p) return;
        var settings = _settings();
        if (settings.WindowLeft == p.Left && settings.WindowTop == p.Top) return;
        _changeSettings(settings with { WindowLeft = p.Left, WindowTop = p.Top });
    }

    private void Shuffle() => _ = _hub.ShuffleAsync();

    private void Confirm() => _ = _hub.ConfirmAsync();

    private void Cancel() => _hub.Cancel();

    private void Switch() => _ = _hub.SwitchAsync();

    private void Decline() => _ = _hub.DeclineAsync();

    // Saves always start from the real settings, never the paused ones.
    private void AcceptHandOver() => _changeSettings(_settings() with { PluginHandOver = true });

    private void DeclineHandOver() => _changeSettings(_settings() with { PluginHandOver = false });

    private void Swap(int championId) => _ = _hub.SwapAsync(championId);

    private void Toggle(ToggleKey key, bool on)
    {
        var s = _settings();
        _changeSettings(key switch
        {
            ToggleKey.AutoSwitch => s with { AutoSwitch = on },
            ToggleKey.AutoAccept => s with { AutoAccept = on },
            ToggleKey.SwitchPrompt => s with { SwitchPrompt = on },
            ToggleKey.BringToFront => s with { BringToFront = on },
            ToggleKey.Labels => s with { ShowLabels = on },
            ToggleKey.Synergy => s with { ShowSynergy = on },
            ToggleKey.HandOver => s with { PluginHandOver = on },
            ToggleKey.BotReport => s with { BotReport = on },
            _ => s,
        });
    }

    private void ChooseLanguage(string? code) => _changeSettings(_settings() with { Language = code });
}
