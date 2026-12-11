using System.Globalization;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;

namespace LobbyBuddy.Core.Ui;

/// <summary>Turns the hub's snapshot into the plain records the window draws.</summary>
public static class WindowViewBuilder
{
    private static readonly (string? Code, Lang Lang)[] Choices =
        [("en", Lang.En), ("zh-Hans", Lang.ZhHans), ("zh-Hant", Lang.ZhHant), ("ko", Lang.Ko)];

    /// <param name="dataLine">The tray's statistics line, passed in as the tray builds it.</param>
    /// <param name="rates">The champion win-rate table; the bench shows it only in ARAM Mayhem.</param>
    public static WindowView Build(HubSnapshot hub, string? dataLine, Settings settings, Lang lang, ChampionRates? rates = null)
    {
        var connected = hub.Link != LinkState.Disconnected;
        var customLobby = connected && hub.Lobby.InCustomLobby;
        var lobby = customLobby ? BuildLobby(hub.Lobby, lang) : null;
        var ready = hub.Phase == "ReadyCheck" ? BuildReady(hub.Ready, lang) : null;
        var bench = hub.Phase == "ChampSelect" && hub.Bench.Aram ? BuildBench(hub, lang, hub.Mayhem ? rates : null) : null;
        var appName = Strings.T(lang, "app.name");
        return new WindowView(
            appName, appName,
            Strings.T(lang, "window.minimize"), Strings.T(lang, "window.close"),
            StatusKey(hub, lang), connected, dataLine,
            lobby, ready, bench,
            lobby is null && ready is null && bench is null ? Strings.T(lang, "window.idle") : null,
            Strings.T(lang, "switches.title"),
            [
                Switch(lang, ToggleKey.AutoAccept, "tools.autoAccept", "desc.autoAccept", settings.AutoAccept),
                Switch(lang, ToggleKey.AutoSwitch, "tools.autoSwitch", "desc.autoSwitch", settings.AutoSwitch),
                Switch(lang, ToggleKey.SwitchPrompt, "tools.switchPrompt", "desc.switchPrompt", settings.SwitchPrompt),
                Switch(lang, ToggleKey.BringToFront, "tools.bringToFront", "desc.bringToFront", settings.BringToFront),
                Switch(lang, ToggleKey.Labels, "tray.showLabels", "desc.labels", settings.ShowLabels),
                Switch(lang, ToggleKey.Synergy, "tray.showSynergy", "desc.synergy", settings.ShowSynergy),
            ],
            Strings.T(lang, "tray.language"), LanguageChoices(lang),
            Array.FindIndex(Choices, c => c.Code == settings.Language) + 1, lang);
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
