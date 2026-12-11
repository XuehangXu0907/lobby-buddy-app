using System.Globalization;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Plugin;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Report;

namespace LobbyBuddy.Core.Ui;

/// <summary>Turns the hub's snapshot into the plain records the window draws.</summary>
public static class WindowViewBuilder
{
    private static readonly (string? Code, Lang Lang)[] Choices =
        [("en", Lang.En), ("zh-Hans", Lang.ZhHans), ("zh-Hant", Lang.ZhHant), ("ko", Lang.Ko)];

    /// <param name="dataLine">The tray's statistics line, passed in as the tray builds it.</param>
    /// <param name="rates">The champion win-rate table; the bench shows it only in ARAM Mayhem.</param>
    /// <param name="pluginRunning">
    /// Whether the Lobby Buddy Pengu plugin runs in the client: it brings the hand-over offer and switch, and while
    /// handed over the duplicate tools and switches give way to one note.
    /// </param>
    /// <param name="textRecognition">The client's text recognition; the install card shows while its language is missing.</param>
    /// <param name="bot">The Tuoz1 Bot report; its card shows while the switch is on.</param>
    public static WindowView Build(HubSnapshot hub, string? dataLine, Settings settings, Lang lang, ChampionRates? rates = null,
        bool pluginRunning = false, TextRecognition? textRecognition = null, BotInput? bot = null)
    {
        var connected = hub.Link != LinkState.Disconnected;
        var handedOver = HandOver.Active(settings, pluginRunning);
        var customLobby = connected && hub.Lobby.InCustomLobby && !handedOver;
        var lobby = customLobby ? BuildLobby(hub.Lobby, lang) : null;
        var ready = hub.Phase == "ReadyCheck" && !handedOver ? BuildReady(hub.Ready, lang) : null;
        var bench = hub.Phase == "ChampSelect" && hub.Bench.Aram && !handedOver
            ? BuildBench(hub, lang, hub.Mayhem ? rates : null)
            : null;
        var appName = Strings.T(lang, "app.name");
        return new WindowView(
            appName, appName,
            Strings.T(lang, "window.minimize"), Strings.T(lang, "window.close"),
            StatusKey(hub, lang), connected, dataLine,
            lobby, ready, bench,
            lobby is null && ready is null && bench is null && !handedOver ? Strings.T(lang, "window.idle") : null,
            Strings.T(lang, "switches.title"),
            Switches(settings, lang, pluginRunning, handedOver),
            Strings.T(lang, "tray.language"), LanguageChoices(lang),
            Array.FindIndex(Choices, c => c.Code == settings.Language) + 1, lang,
            pluginRunning && settings.PluginHandOver is null
                ? new OfferView(Strings.T(lang, "offer.title"), Strings.T(lang, "offer.body"),
                    Strings.T(lang, "offer.accept"), Strings.T(lang, "offer.decline"))
                : null,
            handedOver ? new HandedOverView(Strings.T(lang, "handover.note"), Hint(settings, lang)) : null,
            textRecognition is null ? null : BuildOcr(textRecognition, lang),
            settings.BotReport && bot is not null ? BuildBot(bot, lang) : null);
    }

    // The status line: a refused paste first (it answers the last click), a missing token, the latest game's report, then
    // the binding check.
    private static BotView BuildBot(BotInput bot, Lang lang)
    {
        var binding = bot.State.Binding;
        var status = bot.TokenRefused ? Strings.T(lang, "bot.refused")
            : !bot.HasToken ? Strings.T(lang, "bot.noToken")
            : bot.State.Last is ReportStatus.BadToken ? Strings.T(lang, "bot.badToken")
            : bot.State.Last is { } last ? Strings.T(lang, "report." + last)
            : binding.Status switch
            {
                BindingStatus.Checking => Strings.T(lang, "bot.checking"),
                BindingStatus.Bound => Strings.T(lang, "bot.bound", binding.Bindings),
                BindingStatus.NoBindings => Strings.T(lang, "bot.noBindings"),
                BindingStatus.NotBound => Strings.T(lang, "bot.notBound"),
                BindingStatus.BadToken => Strings.T(lang, "bot.badToken"),
                BindingStatus.Unreachable => Strings.T(lang, "bot.unreachable"),
                _ => Strings.T(lang, "bot.checking"),
            };
        return new BotView(Strings.T(lang, "bot.title"), Strings.T(lang, bot.HasToken ? "bot.tokenSaved" : "bot.token"),
            Strings.T(lang, "bot.save"), Strings.T(lang, "bot.delete"), bot.HasToken, status);
    }

    // The install card: only while the client's language is missing and Windows has a recognizer for it.
    private static OcrView? BuildOcr(TextRecognition ocr, Lang lang)
    {
        if (ocr.Available || OcrLanguages.ForClient(ocr.ClientLocale) is not { } tag) return null;
        var choices = OcrLanguages.All.Select(l => new OcrChoice(l.Tag, l.Name, ocr.Installed.Contains(l.Tag))).ToList();
        var install = ocr.Install;
        var name = OcrLanguages.Name(install.Tag ?? tag);
        string? note = install.Phase switch
        {
            OcrInstallPhase.Installing => Strings.T(lang, "ocr.installing", name),
            OcrInstallPhase.Installed when install.Code == 3010 => Strings.T(lang, "ocr.reboot"),
            // Windows already sees the new recognizer: the game loop's re-check hides the card. Else the app must restart.
            OcrInstallPhase.Installed when install.Tag == tag && !ocr.Installed.Contains(tag) => Strings.T(lang, "ocr.restart"),
            OcrInstallPhase.Installed => Strings.T(lang, "ocr.done", name),
            OcrInstallPhase.Cancelled => Strings.T(lang, "ocr.cancelled"),
            OcrInstallPhase.Failed => Strings.T(lang, "ocr.failed", $"0x{(uint)install.Code:X8}"),
            _ => null,
        };
        return new OcrView(Strings.T(lang, "ocr.title"), Strings.T(lang, "ocr.body", OcrLanguages.Name(tag)), choices,
            choices.FindIndex(c => c.Tag == tag), Strings.T(lang, "ocr.install"), Strings.T(lang, "ocr.installed"),
            install.Phase == OcrInstallPhase.Installing, note, Strings.T(lang, "ocr.settings"));
    }

    // The hand-over switch comes first while the plugin runs; while handed over the four paused switches are left out.
    private static List<Toggle> Switches(Settings settings, Lang lang, bool pluginRunning, bool handedOver)
    {
        var switches = new List<Toggle>();
        if (pluginRunning)
            switches.Add(Switch(lang, ToggleKey.HandOver, "tools.handOver", "desc.handOver", settings.PluginHandOver == true));
        if (!handedOver)
        {
            switches.Add(Switch(lang, ToggleKey.AutoAccept, "tools.autoAccept", "desc.autoAccept", settings.AutoAccept));
            switches.Add(Switch(lang, ToggleKey.AutoSwitch, "tools.autoSwitch", "desc.autoSwitch", settings.AutoSwitch));
            switches.Add(Switch(lang, ToggleKey.SwitchPrompt, "tools.switchPrompt", "desc.switchPrompt", settings.SwitchPrompt));
            switches.Add(Switch(lang, ToggleKey.BringToFront, "tools.bringToFront", "desc.bringToFront", settings.BringToFront));
        }
        switches.Add(Switch(lang, ToggleKey.Labels, "tray.showLabels", "desc.labels", settings.ShowLabels));
        switches.Add(Switch(lang, ToggleKey.Synergy, "tray.showSynergy", "desc.synergy", settings.ShowSynergy));
        switches.Add(Switch(lang, ToggleKey.BotReport, "tools.botReport", "desc.botReport", settings.BotReport));
        return switches;
    }

    // The plugin's switches that are off by default: auto accept and auto switch when the user had them on in the app,
    // and always the two the app offered as buttons. Named as the plugin names them.
    private static string Hint(Settings settings, Lang lang)
    {
        var names = new List<string>();
        if (settings.AutoAccept) names.Add(Strings.T(lang, "plugin.autoAccept"));
        if (settings.AutoSwitch) names.Add(Strings.T(lang, "plugin.autoSwitch"));
        names.Add(Strings.T(lang, "plugin.declineAfterAccept"));
        names.Add(Strings.T(lang, "plugin.benchSwap"));
        return Strings.T(lang, "handover.hint", string.Join(Strings.T(lang, "list.separator"), names));
    }

    private static Toggle Switch(Lang lang, ToggleKey key, string text, string description, bool on) =>
        new(key, Strings.T(lang, text), on, Strings.T(lang, description));

    private static string StatusKey(HubSnapshot hub, Lang lang)
    {
        var key = hub.Link == LinkState.Disconnected ? "status.clientOff" : hub.Phase switch
        {
            "Lobby" => hub.Lobby.InCustomLobby ? "status.customLobby" : "status.lobby",
            "Matchmaking" => "status.queue",
            "ReadyCheck" => "status.readyCheck",
            "ChampSelect" => "status.champSelect",
            "GameStart" or "InProgress" or "Reconnect" => "status.inGame",
            _ => "status.connected",
        };
        return Strings.T(lang, key);
    }

    private static string TeamWord(Side side, Lang lang) => Strings.T(lang, side == Side.Blue ? "lobby.team1" : "lobby.team2");

    private static LobbyView BuildLobby(LobbyState s, Lang lang)
    {
        var locked = s.LockSeconds > 0;
        var preview = s.Preview is { } p
            ? new PreviewView(Strings.T(lang, "lobby.team1"), p.Team1, Strings.T(lang, "lobby.team2"), p.Team2,
                p.History > 0 ? Strings.T(lang, "lobby.previewNote", p.History) : null,
                Strings.T(lang, "lobby.confirm"), Strings.T(lang, "lobby.cancel"), !s.Busy, p.Me)
            : null;

        var notes = new List<string>();
        if (locked) notes.Add(Strings.T(lang, "lobby.lockedNote", s.LockSeconds));
        switch (s.Note)
        {
            case SendNote.Sent: notes.Add(Strings.T(lang, "lobby.sent")); break;
            case SendNote.NoChat: notes.Add(Strings.T(lang, "lobby.noChat")); break;
            case SendNote.NoSignature: notes.Add(Strings.T(lang, "lobby.noSignature")); break;
            case SendNote.Failed: notes.Add(Strings.T(lang, "lobby.sendFailed", s.NoteDetail ?? "")); break;
        }
        if (s.Auto is { } auto)
            notes.Add(Strings.T(lang, auto switch
            {
                AutoStatus.MovedBlue => "auto.movedBlue",
                AutoStatus.MovedRed => "auto.movedRed",
                AutoStatus.Waiting => "auto.waiting",
                _ => "auto.failed",
            }));
        if (s.IgnoredPost) notes.Add(Strings.T(lang, "lobby.ignoredPost"));
        if (s.TeamFull && s.BelongIn is { } full) notes.Add(Strings.T(lang, "lobby.teamFull", TeamWord(full, lang)));

        return new LobbyView(
            Strings.T(lang, "section.lobby"),
            locked ? Strings.T(lang, "lobby.shuffleLocked", s.LockSeconds) : Strings.T(lang, "lobby.shuffle"),
            !locked && !s.Busy, preview,
            s.BelongIn is { } side ? Strings.T(lang, "lobby.belongIn", TeamWord(side, lang)) : null,
            Strings.T(lang, "lobby.switch"), s.BelongIn != null && !s.Busy && !s.TeamFull, notes);
    }

    private static ReadyView BuildReady(ReadyState r, Lang lang) => new(
        Strings.T(lang, "status.readyCheck"),
        r.PlayerResponse == "Accepted" ? Strings.T(lang, "ready.accepted")
            : r.AutoAcceptPending ? Strings.T(lang, "ready.autoAccepting") : null,
        Strings.T(lang, "ready.decline"));

    private static BenchView BuildBench(HubSnapshot hub, Lang lang, ChampionRates? rates)
    {
        string Name(int id) => hub.ChampionNames.TryGetValue(id, out var n) ? n : "#" + id;
        var items = hub.Bench.ChampionIds.Select(id => new BenchItem(id, Name(id), Rate(rates, id, lang))).ToList();
        var own = hub.Bench.OwnChampionId;
        var ownRate = own > 0 ? Rate(rates, own, lang) : null;
        // The credit belongs to numbers on the card: none is shown when no champion here is in the file.
        var rated = ownRate is not null || items.Any(i => i.Rate is not null);
        return new BenchView(Strings.T(lang, "bench.title"), items,
            hub.Bench.SwapFailed ? Strings.T(lang, "bench.swapFailed")
                : items.Count == 0 ? Strings.T(lang, "bench.empty") : null,
            ownRate is null ? null : Strings.T(lang, "bench.own", Name(own)), ownRate,
            rated && !string.IsNullOrEmpty(rates?.Credit) ? rates.Credit : null);
    }

    // Win >= 52 is high and < 48 low, as the plugin colours them; one decimal with a dot in every language.
    private static RateView? Rate(ChampionRates? rates, int id, Lang lang)
    {
        if (rates is null || !rates.Champions.TryGetValue(id, out var rate)) return null;
        var win = Percent(rate.Win);
        var tone = rate.Win >= 52 ? RateTone.High : rate.Win < 48 ? RateTone.Low : RateTone.Normal;
        return new RateView(win, tone, Strings.T(lang, "rates.tip", win, Percent(rate.Pick), rates.Patch, rates.Date));
    }

    private static string Percent(double value) => value.ToString("0.0", CultureInfo.InvariantCulture) + "%";

    private static List<LanguageChoice> LanguageChoices(Lang lang)
    {
        var list = new List<LanguageChoice> { new(null, Strings.T(lang, "tray.languageAuto")) };
        list.AddRange(Choices.Select(c => new LanguageChoice(c.Code, Languages.NativeName(c.Lang))));
        return list;
    }
}
