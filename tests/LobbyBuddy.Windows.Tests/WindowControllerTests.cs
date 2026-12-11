using System.IO;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LobbyBuddy.App;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Plugin;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Report;
using LobbyBuddy.Core.Ui;
using LobbyBuddy.Ui;
using Microsoft.Extensions.Time.Testing;
using LinkState = LobbyBuddy.Core.Lcu.LinkState;
using ScreenRect = LobbyBuddy.Core.Screen.Rect;

namespace LobbyBuddy.Windows.Tests;

/// <summary>
/// The window controller over a real lobby hub and a window that is built and drawn but never shown, activated or
/// focused: front actions and the first-start show go to recorders instead. The fake client answers at once, so each
/// client event runs to its end on the test's thread.
/// </summary>
public class WindowControllerTests
{
    /// <summary>The League client: answers set per path, 404 for everything else; every call is recorded.</summary>
    private sealed class FakeClient : ILcuApi
    {
        public Dictionary<string, LcuResponse> Answers { get; } = new(StringComparer.Ordinal);

        public List<(HttpMethod Method, string Path)> Calls { get; } = [];

        public Task<LcuResponse> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct)
        {
            Calls.Add((method, path));
            return Task.FromResult(Answers.TryGetValue(path, out var answer) ? answer : new LcuResponse(404, []));
        }

        public int Count(HttpMethod method, string path) => Calls.Count(c => c.Method == method && c.Path == path);
    }

    /// <summary>Riot's match-history service: never reached here (the fake client gives no token); a request would fail.</summary>
    private sealed class NoNetwork : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            => throw new InvalidOperationException("No network in tests.");
    }

    /// <summary>Tuoz1 Bot: answers every binding check with one binding, after <see cref="Gate"/> when set; never the network.</summary>
    private sealed class BotServer : HttpMessageHandler
    {
        public TaskCompletionSource? Gate { get; set; }

        public int Pings { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.RequestUri!.AbsolutePath == BotProtocol.PingPath) Pings++;
            if (Gate is { } gate) await gate.Task;
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("""{"bindings":[{}]}""", Encoding.UTF8) };
        }
    }

    /// <summary>The token store in memory.</summary>
    private sealed class FakeTokenStore : IBotTokenStore
    {
        public string? Token { get; set; }

        public int Saves { get; private set; }

        public string? Load() => Token;

        public void Save(string? token)
        {
            Saves++;
            Token = token;
        }
    }

    private sealed class Harness : IDisposable
    {
        private readonly NoNetwork _sgp = new();

        public Harness(Settings? settings = null, ChampionRatesFeed? rates = null)
        {
            Settings = settings ?? new Settings();
            Window = new MainWindow(null);
            // random() is 0.99: a shuffle of four players picks the last of the six splits.
            // As the tray app does: the hub acts on the switches the hand-over leaves.
            Hub = new LobbyHub(Clock, () => 0.99, () => HandOver.Effective(Settings, PluginRunning), () => Lang.En, null, _sgp);
            Reporter = new MatchReporter(new Tuoz1Client(Bot), Clock, () => Settings.BotReport, Tokens.Load);
            Controller = new WindowController(Window, Hub, () => Settings, Change, () => Lang.En, () => DataLine, Front, Show,
                () => (Visible, Minimized), rates, () => PluginRunning, () => TextRecognition, Installs.Add,
                () => SettingsOpened++, Reporter, Tokens);
        }

        public BotServer Bot { get; } = new();

        public FakeTokenStore Tokens { get; } = new();

        public MatchReporter Reporter { get; }

        public FakeTimeProvider Clock { get; } = new();

        public MainWindow Window { get; }

        public LobbyHub Hub { get; }

        public WindowController Controller { get; }

        public FakeClient Client { get; } = new();

        public Settings Settings { get; private set; }

        /// <summary>Whether the Lobby Buddy Pengu plugin runs in the client.</summary>
        public bool PluginRunning { get; set; }

        /// <summary>The client's text recognition as the tray app reports it; null: not known.</summary>
        public TextRecognition? TextRecognition { get; set; }

        /// <summary>Every text-recognition install the window asked for, by tag; nothing is installed.</summary>
        public List<string> Installs { get; } = [];

        /// <summary>How often the window asked for Windows' language settings; nothing is opened.</summary>
        public int SettingsOpened { get; private set; }

        /// <summary>Every settings change, in order.</summary>
        public List<Settings> Saved { get; } = [];

        public List<FrontAction> Fronts { get; } = [];

        public int Shows { get; private set; }

        /// <summary>The shows the user asked for (from the tray), which activate the window.</summary>
        public int Activations { get; private set; }

        /// <summary>
        /// The window as the controller sees it: never really shown, so a raise or a show makes it "visible" and a hide
        /// hides it. A test plays the user by setting these.
        /// </summary>
        public bool Visible { get; set; }

        public bool Minimized { get; set; }

        private void Front(FrontAction action)
        {
            Fronts.Add(action);
            if (action == FrontAction.Raise) (Visible, Minimized) = (true, false);
            if (action == FrontAction.ReleaseAndHide) Visible = false;
        }

        private void Show(bool activate)
        {
            Shows++;
            if (activate) Activations++;
            (Visible, Minimized) = (true, false);
        }

        public string? DataLine { get; set; } = "Data: resg.top, updated 2026-12-10";

        public void Connect() => Hub.OnLinkState(LinkState.Socket, Client);

        public void Phase(string phase) => Event(LcuPaths.Phase, JsonValue.Create(phase));

        /// <summary>An event as the socket brings it: the data is parsed JSON text.</summary>
        public void Event(string uri, JsonNode? data) =>
            Hub.OnEvent(new LcuEvent(uri, "Update", data is null ? null : JsonNode.Parse(data.ToJsonString())));

        public void Flip(string name)
        {
            var toggle = (ToggleButton)Window.Find(name);
            toggle.IsChecked = toggle.IsChecked != true;
        }

        // As the tray app does: keep, tell the hub, draw again.
        private void Change(Settings next)
        {
            Settings = next;
            Saved.Add(next);
            Hub.SettingsChanged();
            Controller.Refresh();
        }

        public void Dispose()
        {
            Controller.Dispose();
            Reporter.Dispose();
            Hub.Dispose();
            _sgp.Dispose();
        }
    }

    /// <summary>The rates file on GitHub: a synthetic table of 120 champions, Annie (1) at 52.0 %; never the network.</summary>
    private sealed class RatesServer : HttpMessageHandler
    {
        public TaskCompletionSource? Gate { get; set; }

        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests++;
            if (Gate is { } gate) await gate.Task;
            var champions = new JsonObject();
            for (var id = 1; id <= 120; id++) champions[id.ToString(System.Globalization.CultureInfo.InvariantCulture)] = new JsonObject { ["win"] = id == 1 ? 52.0 : 50.0, ["pick"] = 1.0 };
            var file = new JsonObject { ["patch"] = "16.23", ["date"] = "2026-12-09", ["credit"] = "数据来源：Test", ["champions"] = champions };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(file.ToJsonString(), Encoding.UTF8) };
        }
    }

    /// <summary>A rates feed over <see cref="RatesServer"/> with its cache in a fresh temporary folder.</summary>
    private sealed class Rates : IDisposable
    {
        private readonly string _folder = Path.Combine(Path.GetTempPath(), "lb-rates-" + Guid.NewGuid().ToString("N"));

        public Rates() => Feed = new ChampionRatesFeed(_folder, new FakeTimeProvider(), Server);

        public RatesServer Server { get; } = new();

        public ChampionRatesFeed Feed { get; }

        public void Dispose()
        {
            Feed.Dispose();
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
    }

    /// <summary>Runs the window's queued work until <paramref name="done"/>, for at most five seconds.</summary>
    private static void WaitFor(Func<bool> done)
    {
        var until = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        while (!done())
        {
            if (DateTime.UtcNow > until) throw new TimeoutException();
            Pump();
            Thread.Sleep(5);
        }
    }

    /// <summary>Runs the work queued on the window's dispatcher.</summary>
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, () => frame.Continue = false);
        Dispatcher.PushFrame(frame);
    }

    private static LcuResponse GameflowSession(string mode) =>
        new(200, JsonSerializer.SerializeToUtf8Bytes(new { gameData = new { queue = new { gameMode = mode } } }));

    /// <summary>A custom lobby with me (puuid "me") on Team 1; each member's name in the lobby data is "Name &lt;puuid&gt;".</summary>
    private static JsonObject Lobby(string[] blue, string[] red)
    {
        static JsonArray Members(string[] ids) =>
            new([.. ids.Select(id => new JsonObject { ["puuid"] = id, ["summonerName"] = "Name " + id })]);
        return new JsonObject
        {
            ["partyId"] = "party",
            ["localMember"] = new JsonObject { ["puuid"] = "me" },
            ["gameConfig"] = new JsonObject
            {
                ["isCustom"] = true, ["maxTeamSize"] = 5,
                ["customTeam100"] = Members(blue), ["customTeam200"] = Members(red), ["customSpectators"] = new JsonArray(),
            },
        };
    }

    /// <summary>An ARAM champion-select session with these bench champions.</summary>
    private static JsonObject Bench(params int[] ids) => new()
    {
        ["benchEnabled"] = true,
        ["benchChampions"] = new JsonArray([.. ids.Select(id => new JsonObject { ["championId"] = id })]),
    };

    private static LcuResponse Json(object body) => new(200, JsonSerializer.SerializeToUtf8Bytes(body));

    private static void Click(FrameworkElement element) => element.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    private static List<string> Lines(Panel panel) => [.. panel.Children.OfType<TextBlock>().Select(line => line.Text)];

    /// <summary>The decoded icon a bench button draws, or null while it shows the placeholder.</summary>
    private static ImageSource? Icon(DependencyObject element)
    {
        if (element is Border { Background: ImageBrush { ImageSource: var source } }) return source;
        foreach (var child in LogicalTreeHelper.GetChildren(element).OfType<DependencyObject>())
            if (Icon(child) is { } found) return found;
        return null;
    }

    private static byte[] Png()
    {
        var bitmap = BitmapSource.Create(2, 2, 96, 96, PixelFormats.Bgra32, null, new byte[16], 8);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    private static TextRecognition KoreanMissing(string[]? installed = null, OcrInstallState? install = null)
        => new("ko_KR", false, new HashSet<string>(installed ?? []), install ?? OcrInstallState.Idle);

    private static int Index(string tag) => OcrLanguages.All.ToList().FindIndex(l => l.Tag == tag);

    private static string BotStatus(Harness h) => ((TextBlock)h.Window.Find("bot-status")).Text;

    private static void SaveToken(Harness h, string text)
    {
        ((PasswordBox)h.Window.Find("bot-token")).Password = text;
        Click(h.Window.Find("bot-save"));
    }

    [Fact]
    public void Turning_the_bot_switch_on_shows_the_card() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Controller.Refresh();
        Assert.False(h.Window.SectionShown("bot"));

        h.Flip("toggle-BotReport");

        Assert.True(h.Saved[^1].BotReport);
        Assert.True(h.Window.SectionShown("bot"));
        Assert.Equal(Strings.T(Lang.En, "bot.noToken"), BotStatus(h));
    });

    [Fact]
    public void Saving_a_token_stores_it_trimmed_and_clears_the_box() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(BotReport: true));
        h.Bot.Gate = new TaskCompletionSource();
        h.Controller.Refresh();

        SaveToken(h, "  \"abc.def\"\r\n");

        Assert.Equal("abc.def", h.Tokens.Token);
        Assert.Equal("", ((PasswordBox)h.Window.Find("bot-token")).Password);
        Assert.Equal(Strings.T(Lang.En, "bot.checking"), BotStatus(h));
        Assert.Equal(1, h.Bot.Pings);

        h.Bot.Gate.SetResult();
        WaitFor(() => BotStatus(h) == Strings.T(Lang.En, "bot.bound", 1));
        Assert.Equal(Strings.T(Lang.En, "bot.tokenSaved"), ((TextBlock)h.Window.Find("bot-token-label")).Text);
    });

    [Fact]
    public void A_token_with_inner_spaces_is_refused() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(BotReport: true));
        h.Controller.Refresh();

        SaveToken(h, "abc def");

        Assert.Null(h.Tokens.Token);
        Assert.Equal(0, h.Tokens.Saves);
        Assert.Equal(Strings.T(Lang.En, "bot.refused"), BotStatus(h));
        Assert.Equal(0, h.Bot.Pings);
    });

    // A header carries only ASCII: the bot's whole message line or curly quotes would only ever fail to send.
    [Theory]
    [InlineData("令牌：abc123")]
    [InlineData("“abc123”")]
    public void A_token_with_other_than_ascii_characters_is_refused(string text) => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(BotReport: true));
        h.Controller.Refresh();

        SaveToken(h, text);

        Assert.Equal(0, h.Tokens.Saves);
        Assert.Equal(Strings.T(Lang.En, "bot.refused"), BotStatus(h));
        Assert.Equal(0, h.Bot.Pings);
    });

    [Fact]
    public void An_empty_token_changes_nothing() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(BotReport: true));
        h.Controller.Refresh();

        SaveToken(h, "  \"\"  ");

        Assert.Equal(0, h.Tokens.Saves);
        Assert.Equal(Strings.T(Lang.En, "bot.noToken"), BotStatus(h));
    });

    [Fact]
    public void Deleting_the_token_clears_the_store() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(BotReport: true));
        h.Tokens.Token = "abc";
        h.Controller.Refresh();

        Click(h.Window.Find("bot-delete"));

        Assert.Null(h.Tokens.Load());
        Assert.Equal(Strings.T(Lang.En, "bot.noToken"), BotStatus(h));
    });

    [Fact]
    public void Missing_text_recognition_shows_the_card_and_installs_the_pick() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = KoreanMissing();
        h.Controller.Refresh();
        Assert.True(h.Window.SectionShown("ocr"));
        var box = (ComboBox)h.Window.Find("ocr-language");
        Assert.Equal("한국어", box.SelectedItem);
        Assert.Equal("Install", ((Button)h.Window.Find("ocr-install")).Content);

        box.SelectedIndex = Index("ja-JP");
        Click(h.Window.Find("ocr-install"));
        Assert.Equal(["ja-JP"], h.Installs);
    });

    [Fact]
    public void No_card_while_the_client_language_is_readable() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = new TextRecognition("ko_KR", true, new HashSet<string> { "ko-KR" }, OcrInstallState.Idle);
        h.Controller.Refresh();
        Assert.False(h.Window.SectionShown("ocr"));
    });

    [Fact]
    public void The_pick_survives_a_refresh() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = KoreanMissing();
        h.Controller.Refresh();
        var box = (ComboBox)h.Window.Find("ocr-language");
        box.SelectedIndex = Index("ja-JP");

        h.TextRecognition = KoreanMissing(install: new OcrInstallState(OcrInstallPhase.Cancelled, "ja-JP"));
        h.Controller.Refresh();
        Assert.Equal("日本語", box.SelectedItem);
    });

    [Fact]
    public void An_installed_pick_disables_the_button() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = KoreanMissing(installed: ["ko-KR"], install: new OcrInstallState(OcrInstallPhase.Installed, "ko-KR"));
        h.Controller.Refresh();
        var button = (Button)h.Window.Find("ocr-install");
        Assert.False(button.IsEnabled);
        Assert.Equal("Installed", button.Content);
        Assert.Equal("한국어 ✓", ((ComboBox)h.Window.Find("ocr-language")).SelectedItem);
        Assert.Equal("한국어 is installed.", ((TextBlock)h.Window.Find("ocr-note")).Text);

        ((ComboBox)h.Window.Find("ocr-language")).SelectedIndex = Index("ja-JP");
        Assert.True(button.IsEnabled);
        Assert.Equal("Install", button.Content);
    });

    [Fact]
    public void A_second_install_while_one_runs_is_ignored() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = KoreanMissing(install: new OcrInstallState(OcrInstallPhase.Installing, "ko-KR"));
        h.Controller.Refresh();
        var button = (Button)h.Window.Find("ocr-install");
        Assert.False(button.IsEnabled);
        Click(button);
        Assert.Empty(h.Installs);
        Assert.Contains("한국어", ((TextBlock)h.Window.Find("ocr-note")).Text);
    });

    [Fact]
    public void The_settings_link_opens_language_settings() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.TextRecognition = KoreanMissing();
        h.Controller.Refresh();
        Click(h.Window.Find("ocr-settings"));
        Assert.Equal(1, h.SettingsOpened);
    });

    [Fact]
    public void Hand_over_from_the_offer_saves_yes_and_shows_the_note() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.PluginRunning = true;
        h.Controller.Refresh();
        Assert.True(h.Window.SectionShown("offer"));

        Click(h.Window.Find("handover-accept"));
        Assert.True(h.Settings.PluginHandOver);
        Assert.False(h.Window.SectionShown("offer"));
        Assert.True(h.Window.SectionShown("handed-over"));
    });

    [Fact]
    public void No_thanks_saves_no_and_the_offer_does_not_come_back() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.PluginRunning = true;
        h.Controller.Refresh();
        Click(h.Window.Find("handover-decline"));
        Assert.False(h.Settings.PluginHandOver);
        Assert.False(h.Window.SectionShown("offer"));

        h.Controller.Refresh();
        Assert.False(h.Window.SectionShown("offer"));
        Assert.False(h.Window.SectionShown("handed-over"));
        Assert.False(((ToggleButton)h.Window.Find("toggle-" + ToggleKey.HandOver)).IsChecked);
    });

    [Fact]
    public void Turning_the_hand_over_switch_off_brings_the_tools_back() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(PluginHandOver: true));
        h.PluginRunning = true;
        h.Connect();
        h.Phase("ReadyCheck");
        Assert.False(h.Window.SectionShown("ready"));
        Assert.True(h.Window.SectionShown("handed-over"));

        h.Flip("toggle-" + ToggleKey.HandOver);
        Assert.False(h.Settings.PluginHandOver);
        Assert.True(h.Window.SectionShown("ready"));
        Assert.False(h.Window.SectionShown("handed-over"));
    });

    [Fact]
    public void Handing_over_in_a_ready_check_releases_the_raised_window() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ReadyCheck");
        Assert.Equal([FrontAction.Raise], h.Fronts);

        // The plugin is found; the user hands over from the offer: the window steps back and hides again.
        h.PluginRunning = true;
        h.Controller.Refresh();
        Click(h.Window.Find("handover-accept"));
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);
    });

    [Fact]
    public void A_switch_flipped_while_handed_over_keeps_the_paused_switches_saved() => Sta.Run(() =>
    {
        using var h = new Harness(new Settings(AutoAccept: true, BringToFront: true, PluginHandOver: true));
        h.PluginRunning = true;
        h.Controller.Refresh();
        h.Flip("toggle-" + ToggleKey.Labels);
        Assert.False(h.Settings.ShowLabels);
        Assert.True(h.Settings.AutoAccept);
        Assert.True(h.Settings.BringToFront);
    });

    [Fact]
    public void Refresh_draws_the_hub_and_every_hub_change_draws_again() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Controller.Refresh();
        Assert.True(h.Window.SectionShown("idle"));
        Assert.Equal("League client is not running", h.Window.StatusText.Text);
        Assert.Equal("Data: resg.top, updated 2026-12-10", h.Window.DataLine.Text);

        h.Connect();
        Assert.Equal("Connected to the client", h.Window.StatusText.Text);
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal("Champion select", h.Window.StatusText.Text);
        Assert.True(h.Window.SectionShown("bench"));
        Assert.False(h.Window.SectionShown("idle"));
        Assert.NotNull(h.Window.Find("bench-86"));

        h.Hub.OnLinkState(LinkState.Disconnected, null);
        Assert.Equal("League client is not running", h.Window.StatusText.Text);
        Assert.True(h.Window.SectionShown("idle"));
    });

    [Fact]
    public void Mayhem_champ_select_asks_for_rates_and_redraws_when_they_land() => Sta.Run(() =>
    {
        using var rates = new Rates();
        using var h = new Harness(rates: rates.Feed);
        h.Connect();
        h.Client.Answers[LcuPaths.GameflowSession] = GameflowSession("KIWI");
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        WaitFor(() => h.Window.BenchRate(1).Visibility == Visibility.Visible);
        Assert.Equal("52.0%", h.Window.BenchRate(1).Text);
        Assert.Equal(1, rates.Server.Requests);
        Assert.Equal([FrontAction.Raise], h.Fronts);

        // More changes the same day ask nothing more.
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86, 22));
        h.Controller.Refresh();
        Assert.Equal(1, rates.Server.Requests);
    });

    [Fact]
    public void Other_aram_modes_ask_for_no_rates() => Sta.Run(() =>
    {
        using var rates = new Rates();
        using var h = new Harness(rates: rates.Feed);
        h.Connect();
        h.Client.Answers[LcuPaths.GameflowSession] = GameflowSession("ARAM");
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        h.Controller.Refresh();
        Assert.Equal(0, rates.Server.Requests);
        Assert.Equal(Visibility.Collapsed, h.Window.BenchRate(1).Visibility);
        Assert.True(h.Window.SectionShown("bench"));
    });

    [Fact]
    public void Rates_landing_after_champ_select_do_not_raise_the_window() => Sta.Run(() =>
    {
        using var rates = new Rates();
        rates.Server.Gate = new TaskCompletionSource();
        using var h = new Harness(rates: rates.Feed);
        h.Connect();
        h.Client.Answers[LcuPaths.GameflowSession] = GameflowSession("KIWI");
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal(1, rates.Server.Requests);
        h.Phase("InProgress");
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);

        rates.Server.Gate.SetResult();
        WaitFor(() => rates.Feed.Current is not null);
        Pump();   // the redraw, when the rates landed on another thread
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);
        Assert.False(h.Window.SectionShown("bench"));
        Assert.False(h.Visible);
    });

    [Fact]
    public void A_ready_check_and_the_aram_champion_select_after_it_raise_the_window_once_whichever_event_comes_first() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ReadyCheck");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Event(LcuPaths.ReadyCheck, new JsonObject { ["playerResponse"] = "Accepted" });
        h.Controller.Refresh();
        Assert.Equal([FrontAction.Raise], h.Fronts);

        // The phase first, as polling always brings it: champion select before its session keeps the window up.
        h.Phase("ChampSelect");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal([FrontAction.Raise], h.Fronts);
        // The window was hidden before the raise, so the release hides it again.
        h.Phase("InProgress");
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);

        // The session first, still in the ready check, as the socket may bring it.
        h.Fronts.Clear();
        h.Phase("Lobby");
        h.Phase("ReadyCheck");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Phase("ChampSelect");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Phase("InProgress");
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);

        // Bring to front off: nothing raises.
        h.Fronts.Clear();
        h.Flip("toggle-" + ToggleKey.BringToFront);
        Assert.False(h.Settings.BringToFront);
        h.Phase("ReadyCheck");
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Empty(h.Fronts);
    });

    [Fact]
    public void A_window_closed_or_minimised_during_the_ready_check_comes_back_for_the_aram_champion_select_only() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ReadyCheck");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Visible = false;   // the user closes it
        h.Event(LcuPaths.ReadyCheck, new JsonObject { ["playerResponse"] = "Accepted" });
        h.Phase("ChampSelect");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal([FrontAction.Raise, FrontAction.Raise], h.Fronts);
        Assert.True(h.Visible);
        h.Phase("InProgress");
        Assert.Equal([FrontAction.Raise, FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);

        // Minimised during the ready check, the session first: restored when champion select starts.
        h.Fronts.Clear();
        h.Phase("Lobby");
        h.Phase("ReadyCheck");
        h.Minimized = true;
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Phase("ChampSelect");
        Assert.Equal([FrontAction.Raise, FrontAction.Raise], h.Fronts);
        Assert.False(h.Minimized);
        h.Phase("InProgress");

        // Closed during the ready check of a champion select without a bench: never shown again.
        h.Fronts.Clear();
        h.Phase("Lobby");
        h.Phase("ReadyCheck");
        h.Visible = false;
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, new JsonObject { ["benchEnabled"] = false });
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);
        Assert.False(h.Visible);
        Assert.Equal(0, h.Shows);
    });

    [Fact]
    public void A_window_opened_from_the_tray_during_a_raise_is_not_hidden_when_the_raise_ends() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ReadyCheck");                 // the window was hidden
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Controller.ShowFromTray();
        Assert.Equal(1, h.Activations);
        h.Phase("Lobby");                      // the match was declined
        Assert.Equal([FrontAction.Raise, FrontAction.Release], h.Fronts);
        Assert.True(h.Visible);
    });

    [Fact]
    public void A_champion_select_without_a_bench_releases_once_its_session_is_read_and_an_old_session_never_counts() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ReadyCheck");
        h.Phase("ChampSelect");
        Assert.Equal([FrontAction.Raise], h.Fronts);
        h.Event(LcuPaths.ChampSelectSession, new JsonObject { ["benchEnabled"] = false });
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);

        // An ARAM game whose session's Delete never comes, then a custom champion select without a ready check: the
        // old bench neither raises the window nor shows.
        h.Fronts.Clear();
        h.Phase("ReadyCheck");
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        h.Phase("InProgress");
        Assert.Equal([FrontAction.Raise, FrontAction.ReleaseAndHide], h.Fronts);
        h.Fronts.Clear();
        h.Phase("Lobby");
        h.Phase("ChampSelect");
        Assert.Empty(h.Fronts);
        Assert.False(h.Window.SectionShown("bench"));
        h.Event(LcuPaths.ChampSelectSession, new JsonObject { ["benchEnabled"] = false });
        Assert.Empty(h.Fronts);
    });

    [Fact]
    public void Switches_and_the_language_change_the_settings() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Controller.Refresh();

        // Each switch changes its own setting and no other.
        var expected = new Settings();
        foreach (var (key, next) in new (ToggleKey, Func<Settings, Settings>)[]
        {
            (ToggleKey.AutoSwitch, s => s with { AutoSwitch = true }),
            (ToggleKey.AutoAccept, s => s with { AutoAccept = true }),
            (ToggleKey.SwitchPrompt, s => s with { SwitchPrompt = false }),
            (ToggleKey.BringToFront, s => s with { BringToFront = false }),
            (ToggleKey.Labels, s => s with { ShowLabels = false }),
            (ToggleKey.Synergy, s => s with { ShowSynergy = false }),
        })
        {
            h.Flip("toggle-" + key);
            expected = next(expected);
            Assert.Equal(expected, h.Settings);
        }
        Assert.Equal(6, h.Saved.Count);

        // Flipping a switch back changes it back.
        h.Flip("toggle-" + ToggleKey.AutoAccept);
        Assert.False(h.Settings.AutoAccept);

        var language = (ComboBox)h.Window.Find("language");
        language.SelectedIndex = 2;
        Assert.Equal("zh-Hans", h.Settings.Language);
        language.SelectedIndex = 0;
        Assert.Null(h.Settings.Language);
        Assert.Equal(9, h.Saved.Count);
    });

    [Fact]
    public void Clicks_reach_the_hub() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("Lobby");
        h.Event(LcuPaths.Lobby, Lobby(["me", "b1"], ["r1", "r2"]));
        Assert.True(h.Window.SectionShown("lobby"));

        Click(h.Window.Find("shuffle"));
        Assert.True(h.Window.SectionShown("preview"));
        Click(h.Window.Find("cancel"));
        Assert.False(h.Window.SectionShown("preview"));

        // The last split puts r1 and r2 on Team 1, me on Team 2. The client gives no puuid, so Confirm signs and posts
        // nothing, but the split stands and says I belong on Team 2.
        Click(h.Window.Find("shuffle"));
        Click(h.Window.Find("confirm"));
        Assert.Contains(Strings.T(Lang.En, "lobby.noSignature"), Lines(h.Window.LobbyNotes));
        Assert.Equal(0, h.Client.Count(HttpMethod.Post, LcuPaths.Messages("c1")));
        Assert.Equal(Strings.T(Lang.En, "lobby.belongIn", Strings.T(Lang.En, "lobby.team2")), h.Window.BelongText.Text);
        Click(h.Window.Find("switch"));
        Assert.Equal(1, h.Client.Count(HttpMethod.Post, "/lol-lobby/v2/lobby/team/TEAM2"));

        h.Phase("ReadyCheck");
        Click(h.Window.Find("decline"));
        Assert.Equal(1, h.Client.Count(HttpMethod.Post, LcuPaths.ReadyCheck + "/decline"));

        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Click(h.Window.Find("bench-86"));
        Assert.Equal(1, h.Client.Count(HttpMethod.Post, LcuPaths.BenchSwap(86)));
    });

    [Fact]
    public void The_lock_countdown_ticks_only_while_the_shuffle_is_locked() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Client.Answers[LcuPaths.CurrentSummoner] = Json(new { puuid = "me" });
        h.Client.Answers[LcuPaths.Conversations] = Json(new[] { new { id = "c1", type = "customGame" } });
        h.Client.Answers[LcuPaths.Messages("c1")] = new LcuResponse(200, []);
        h.Connect();
        h.Phase("Lobby");
        h.Event(LcuPaths.Lobby, Lobby(["me", "b1"], ["r1", "r2"]));
        Assert.False(h.Controller.LockTicking);

        Click(h.Window.Find("shuffle"));
        Click(h.Window.Find("confirm"));
        Assert.Equal(2, h.Client.Count(HttpMethod.Post, LcuPaths.Messages("c1")));   // posted: locked for 20 s
        Assert.True(h.Controller.LockTicking);
        Assert.Equal("Shuffle 20s", ((Button)h.Window.Find("shuffle")).Content);

        h.Clock.Advance(TimeSpan.FromSeconds(19));
        h.Controller.Refresh();   // what a tick does
        Assert.Equal("Shuffle 1s", ((Button)h.Window.Find("shuffle")).Content);
        Assert.True(h.Controller.LockTicking);
        h.Clock.Advance(TimeSpan.FromSeconds(1));
        h.Controller.Refresh();
        Assert.Equal("Shuffle", ((Button)h.Window.Find("shuffle")).Content);
        Assert.False(h.Controller.LockTicking);
    });

    [Fact]
    public void Bench_icons_are_read_from_the_client_once_each_and_drawn() => Sta.Run(() =>
    {
        using var h = new Harness();
        h.Client.Answers[LcuPaths.ChampionIcon(1)] = new LcuResponse(200, Png());
        h.Connect();
        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, Bench(1, 86));
        Assert.NotNull(Icon(h.Window.Find("bench-1")));
        Assert.Null(Icon(h.Window.Find("bench-86")));   // the client has none: the placeholder stays

        var missing = h.Client.Count(HttpMethod.Get, LcuPaths.ChampionIcon(86));
        Assert.Equal(1, missing);
        h.Controller.Refresh();
        h.Controller.Refresh();
        Assert.Equal(1, h.Client.Count(HttpMethod.Get, LcuPaths.ChampionIcon(1)));
        // One the client did not give is asked for again at a later refresh.
        Assert.Equal(3, h.Client.Count(HttpMethod.Get, LcuPaths.ChampionIcon(86)));
    });

    [Fact]
    public void Only_a_normal_windows_position_is_kept_and_it_is_saved_on_exit_when_it_moved() => Sta.Run(() =>
    {
        using (var h = new Harness())
        {
            h.Controller.Remember(WindowState.Normal, new Rect(300, 200, 400, 640));
            h.Controller.Remember(WindowState.Normal, new Rect(120.4, 80.6, 400, 640));
            h.Controller.Remember(WindowState.Minimized, new Rect(-32000, -32000, 160, 28));
            h.Controller.Remember(WindowState.Normal, Rect.Empty);
            h.Controller.Dispose();   // the app exits
            var saved = Assert.Single(h.Saved);
            Assert.Equal(120, saved.WindowLeft);
            Assert.Equal(81, saved.WindowTop);
            h.Controller.Dispose();
            Assert.Single(h.Saved);
        }
        using (var h = new Harness(new Settings(WindowLeft: 120, WindowTop: 81)))
        {
            h.Controller.Remember(WindowState.Normal, new Rect(120.4, 80.6, 400, 640));
            h.Controller.Dispose();
            Assert.Empty(h.Saved);   // saved there already
        }
        using (var h = new Harness(new Settings(WindowLeft: 120, WindowTop: 81)))
        {
            h.Controller.Dispose();   // never moved
            Assert.Empty(h.Saved);
        }
    });

    [Fact]
    public void The_first_start_shows_the_window_once() => Sta.Run(() =>
    {
        using (var h = new Harness())
        {
            h.Controller.ShowIfFirstStart();
            Assert.Equal(1, h.Shows);
            Assert.Equal(0, h.Activations);   // shown, not activated
            Assert.True(Assert.Single(h.Saved).WindowShownOnce);
            h.Controller.ShowIfFirstStart();
            Assert.Equal(1, h.Shows);
            Assert.Single(h.Saved);
        }
        using (var h = new Harness(new Settings(WindowShownOnce: true)))
        {
            h.Controller.ShowIfFirstStart();
            Assert.Equal(0, h.Shows);
            Assert.Empty(h.Saved);
        }
    });

    [Fact]
    public void The_window_starts_where_it_was_left_while_that_is_on_a_screen_else_centred_on_the_primary_screen()
    {
        ScreenRect primary = new(0, 0, 1920, 1050);
        ScreenRect[] areas = [primary, new(-1280, 100, 1280, 900)];
        Assert.Equal((100.0, 50.0), WindowController.StartPosition(100, 50, areas, primary, 1, 400, 640));
        Assert.Equal((-1200.0, 200.0), WindowController.StartPosition(-1200, 200, areas, primary, 1, 400, 640));
        Assert.Equal((760.0, 205.0), WindowController.StartPosition(null, null, areas, primary, 1, 400, 640));
        Assert.Equal((760.0, 205.0), WindowController.StartPosition(3000, 50, areas, primary, 1, 400, 640));

        // At 150 % the window counts in units of 1.5 px: the 1920 x 1050 px primary screen is 1280 x 700 units.
        Assert.Equal((1000.0, 50.0), WindowController.StartPosition(1000, 50, areas, primary, 1.5, 400, 640));
        Assert.Equal((440.0, 30.0), WindowController.StartPosition(1300, 50, areas, primary, 1.5, 400, 640));
        Assert.Equal((-800.0, 100.0), WindowController.StartPosition(-800, 100, areas, primary, 1.5, 400, 640));
    }
}
