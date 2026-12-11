using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Rates;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Core.Tests.Ui;

public class WindowViewBuilderTests
{
    private static HubSnapshot Hub(string? phase = "Lobby", LobbyState? lobby = null, ReadyState? ready = null,
        BenchState? bench = null, LinkState link = LinkState.Socket, IReadOnlyDictionary<int, string>? names = null)
        => new(link, phase, lobby ?? LobbyState.None, ready ?? new ReadyState(false, "None", false),
            bench ?? BenchState.None, names ?? new Dictionary<int, string>());

    private static LobbyState Custom(TeamPreview? preview = null, int lockSeconds = 0, bool busy = false, Side? belong = null,
        bool full = false, AutoStatus? auto = null, bool ignored = false, SendNote note = SendNote.None, string? detail = null)
        => new(true, preview, lockSeconds, busy, belong, full, auto, ignored, note, detail);

    private static WindowView Build(HubSnapshot hub, Lang lang = Lang.En, Settings? settings = null, bool pluginRunning = false)
        => WindowViewBuilder.Build(hub, null, settings ?? new Settings(), lang, pluginRunning: pluginRunning);

    private static readonly HubSnapshot Aram = new(LinkState.Socket, "ChampSelect", LobbyState.None,
        new ReadyState(false, "None", false), new BenchState(true, [1], false), new Dictionary<int, string>());

    [Fact]
    public void No_offer_and_no_hand_over_switch_without_the_plugin()
    {
        var view = Build(Hub("Lobby", Custom()), settings: new Settings(PluginHandOver: true));
        Assert.Null(view.Offer);
        Assert.Null(view.HandedOver);
        Assert.DoesNotContain(view.Switches, t => t.Key == ToggleKey.HandOver);
    }

    [Fact]
    public void Offer_shows_only_while_the_plugin_runs_and_nothing_is_decided()
    {
        var offer = Build(Hub(), Lang.ZhHans, new Settings(), pluginRunning: true).Offer;
        Assert.Equal(new OfferView("开黑助手 Pengu 插件正在客户端里运行", "分队、拒绝、替补席和自动功能它都有。", "交给插件", "不用了"), offer);
        Assert.Null(Build(Hub(), settings: new Settings(PluginHandOver: false), pluginRunning: true).Offer);
        Assert.Null(Build(Hub(), settings: new Settings(PluginHandOver: true), pluginRunning: true).Offer);
        Assert.Null(Build(Hub(), settings: new Settings(), pluginRunning: false).Offer);
    }

    [Fact]
    public void Handed_over_hides_the_tools_and_the_four_switches()
    {
        var handedOver = new Settings(AutoAccept: true, PluginHandOver: true);
        foreach (var hub in new[] { Hub("Lobby", Custom()), Hub("ReadyCheck"), Aram, Hub("Lobby") })
        {
            var v = Build(hub, settings: handedOver, pluginRunning: true);
            Assert.Null(v.Lobby);
            Assert.Null(v.Ready);
            Assert.Null(v.Bench);
            Assert.Null(v.IdleText);
            Assert.Equal("Shuffle, Decline and the bench come from the Lobby Buddy Pengu plugin in the client.", v.HandedOver!.Line);
            Assert.Equal([ToggleKey.HandOver, ToggleKey.Labels, ToggleKey.Synergy, ToggleKey.BotReport], v.Switches.Select(t => t.Key));
            Assert.True(v.Switches[0].On);
            Assert.Equal("Hand over to the Pengu plugin", v.Switches[0].Text);
        }
    }

    [Fact]
    public void Refused_keeps_the_tools_and_shows_the_switch_off()
    {
        var v = Build(Hub("Lobby", Custom()), settings: new Settings(PluginHandOver: false), pluginRunning: true);
        Assert.NotNull(v.Lobby);
        Assert.Null(v.HandedOver);
        Assert.Equal([ToggleKey.HandOver, ToggleKey.AutoAccept, ToggleKey.AutoSwitch, ToggleKey.SwitchPrompt,
            ToggleKey.BringToFront, ToggleKey.Labels, ToggleKey.Synergy, ToggleKey.BotReport], v.Switches.Select(t => t.Key));
        Assert.False(v.Switches[0].On);
    }

    [Fact]
    public void Plugin_gone_brings_everything_back()
    {
        var v = Build(Hub("Lobby", Custom()), settings: new Settings(PluginHandOver: true), pluginRunning: false);
        Assert.NotNull(v.Lobby);
        Assert.Null(v.HandedOver);
        Assert.Equal([ToggleKey.AutoAccept, ToggleKey.AutoSwitch, ToggleKey.SwitchPrompt, ToggleKey.BringToFront,
            ToggleKey.Labels, ToggleKey.Synergy, ToggleKey.BotReport], v.Switches.Select(t => t.Key));
    }

    [Fact]
    public void Hint_names_the_switches_the_user_had_on()
    {
        Assert.Equal("插件里这些默认是关的，需要的话在客户端右上角的齿轮里打开：自动接受对局、接受后还能拒绝、大乱斗秒换英雄",
            Build(Hub(), Lang.ZhHans, new Settings(AutoAccept: true, PluginHandOver: true), pluginRunning: true).HandedOver!.Hint);
        Assert.EndsWith("Auto accept, Auto switch sides, Decline after accept, ARAM free bench swap",
            Build(Hub(), settings: new Settings(AutoAccept: true, AutoSwitch: true, PluginHandOver: true), pluginRunning: true).HandedOver!.Hint);
        Assert.EndsWith(": Decline after accept, ARAM free bench swap",
            Build(Hub(), settings: new Settings(PluginHandOver: true), pluginRunning: true).HandedOver!.Hint);
    }

    [Theory]
    [InlineData(LinkState.Disconnected, null, false, "League client is not running")]
    [InlineData(LinkState.Socket, "Lobby", false, "In a lobby")]
    [InlineData(LinkState.Socket, "Lobby", true, "In a custom lobby")]
    [InlineData(LinkState.Polling, "Matchmaking", false, "In queue")]
    [InlineData(LinkState.Socket, "ReadyCheck", false, "Match found")]
    [InlineData(LinkState.Socket, "ChampSelect", false, "Champion select")]
    [InlineData(LinkState.Socket, "GameStart", false, "In game")]
    [InlineData(LinkState.Socket, "InProgress", false, "In game")]
    [InlineData(LinkState.Socket, "Reconnect", false, "In game")]
    [InlineData(LinkState.Socket, "None", false, "Connected to the client")]
    [InlineData(LinkState.Socket, null, false, "Connected to the client")]
    public void Status_line_follows_link_and_phase(LinkState link, string? phase, bool custom, string expected)
    {
        var hub = Hub(phase, custom ? Custom() : LobbyState.None, link: link);
        var v = Build(hub);
        Assert.Equal(expected, v.Status);
        Assert.Equal(link != LinkState.Disconnected, v.Connected);
    }

    [Fact]
    public void Title_data_line_and_language_pass_through()
    {
        var v = WindowViewBuilder.Build(Hub(), "Data: x", new Settings(), Lang.ZhHans);
        Assert.Equal("开黑助手", v.Title);
        Assert.Equal("开黑助手", v.AppName);
        Assert.Equal("Data: x", v.DataLine);
        Assert.Equal(Lang.ZhHans, v.Lang);
    }

    [Theory]
    [InlineData(Lang.En, "Lobby Buddy", "Switches", "Minimize", "Close")]
    [InlineData(Lang.ZhHans, "开黑助手", "开关", "最小化", "关闭")]
    [InlineData(Lang.ZhHant, "開黑助手", "開關", "最小化", "關閉")]
    [InlineData(Lang.Ko, "Lobby Buddy", "스위치", "최소화", "닫기")]
    public void App_name_switches_title_and_title_buttons_follow_the_language(Lang lang, string app, string switches,
        string minimize, string close)
    {
        var v = Build(HubSnapshot.Disconnected, lang);
        Assert.Equal(app, v.AppName);
        Assert.Equal(switches, v.SwitchesTitle);
        Assert.Equal(minimize, v.Minimize);
        Assert.Equal(close, v.Close);
    }

    [Fact]
    public void Idle_text_shows_exactly_when_no_lobby_ready_or_bench_section_shows()
    {
        const string idle = "进入自定义房间、找到对局或大乱斗选英雄时，这里会显示对应的工具";
        var aram = new BenchState(true, [1], false);
        var cases = new (HubSnapshot Hub, bool Idle)[]
        {
            (HubSnapshot.Disconnected, true),
            (Hub(null), true),
            (Hub("Lobby"), true),
            (Hub("Matchmaking"), true),
            (Hub("ChampSelect", bench: BenchState.None), true),
            (Hub("InProgress", bench: aram), true),
            (Hub("Lobby", Custom()), false),
            (Hub("ReadyCheck"), false),
            (Hub("ChampSelect", bench: aram), false),
        };
        foreach (var (hub, isIdle) in cases)
        {
            var v = Build(hub, Lang.ZhHans);
            var sections = v.Lobby is not null || v.Ready is not null || v.Bench is not null;
            Assert.Equal(!sections, v.IdleText is not null);
            Assert.Equal(isIdle ? idle : null, v.IdleText);
        }
    }

    [Fact]
    public void Lobby_section_only_in_a_custom_lobby_while_connected()
    {
        Assert.Null(Build(Hub("Lobby")).Lobby);
        Assert.Null(Build(Hub("Lobby", Custom(), link: LinkState.Disconnected)).Lobby);
        var lobby = Build(Hub("Lobby", Custom())).Lobby;
        Assert.NotNull(lobby);
        Assert.Equal("Custom lobby", lobby.Title);
        Assert.Null(lobby.Preview);
        Assert.Null(lobby.BelongLine);
        Assert.Empty(lobby.Notes);
    }

    [Fact]
    public void Shuffle_counts_down_and_is_disabled_while_locked_or_busy()
    {
        var ready = Build(Hub("Lobby", Custom())).Lobby!;
        Assert.Equal("Shuffle", ready.Shuffle);
        Assert.True(ready.ShuffleEnabled);

        var locked = Build(Hub("Lobby", Custom(lockSeconds: 7))).Lobby!;
        Assert.Equal("Shuffle 7s", locked.Shuffle);
        Assert.False(locked.ShuffleEnabled);

        var busy = Build(Hub("Lobby", Custom(busy: true))).Lobby!;
        Assert.Equal("Shuffle", busy.Shuffle);
        Assert.False(busy.ShuffleEnabled);
    }

    [Fact]
    public void Preview_lists_both_teams_with_confirm_and_cancel()
    {
        var preview = new TeamPreview(["A", "B"], ["C"], 3);
        var p = Build(Hub("Lobby", Custom(preview)), Lang.ZhHans).Lobby!.Preview!;
        Assert.Equal("一队", p.Team1Title);
        Assert.Equal("二队", p.Team2Title);
        Assert.Equal(["A", "B"], p.Team1);
        Assert.Equal(["C"], p.Team2);
        Assert.Equal("已避开最近 3 把自定义的队友", p.Note);
        Assert.Equal("确认", p.Confirm);
        Assert.Equal("放弃", p.Cancel);
        Assert.True(p.ConfirmEnabled);
        Assert.Null(p.Me);   // the player's own name is not read yet

        var none = Build(Hub("Lobby", Custom(new TeamPreview(["A"], ["C"], 0), busy: true))).Lobby!.Preview!;
        Assert.Null(none.Note);
        Assert.False(none.ConfirmEnabled);
    }

    [Fact]
    public void Preview_passes_the_players_own_name_on_for_the_highlight()
    {
        var p = Build(Hub("Lobby", Custom(new TeamPreview(["A", "Me#NA1"], ["C"], 0, Me: "Me#NA1")))).Lobby!.Preview!;
        Assert.Equal(["A", "Me#NA1"], p.Team1);
        Assert.Equal("Me#NA1", p.Me);
    }

    [Fact]
    public void Belong_line_names_the_team_in_the_app_language()
    {
        var red = Build(Hub("Lobby", Custom(belong: Side.Red)), Lang.ZhHans).Lobby!;
        Assert.Equal("你应该去二队", red.BelongLine);
        Assert.Equal("换过去", red.Switch);
        Assert.True(red.SwitchEnabled);
        Assert.Equal("You should be on Team 1", Build(Hub("Lobby", Custom(belong: Side.Blue))).Lobby!.BelongLine);

        Assert.False(Build(Hub("Lobby", Custom())).Lobby!.SwitchEnabled);
        Assert.False(Build(Hub("Lobby", Custom(belong: Side.Red, busy: true))).Lobby!.SwitchEnabled);
        Assert.False(Build(Hub("Lobby", Custom(belong: Side.Red, full: true))).Lobby!.SwitchEnabled);
    }

    [Fact]
    public void Notes_come_in_order()
    {
        var lobby = Custom(lockSeconds: 4, belong: Side.Red, full: true, auto: AutoStatus.Waiting, ignored: true,
            note: SendNote.Failed, detail: "boom");
        var notes = Build(Hub("Lobby", lobby)).Lobby!.Notes;
        Assert.Equal(
        [
            "Teams were just posted — shuffle again in 4s",
            "Send failed: boom",
            "Auto switch: waiting for a seat",
            "Ignored a team message without a valid code (typed by hand?)",
            "Team 2 is full",
        ], notes);

        Assert.Equal(["Sent to lobby chat"], Build(Hub("Lobby", Custom(note: SendNote.Sent))).Lobby!.Notes);
        Assert.Equal(["Lobby chat not found"], Build(Hub("Lobby", Custom(note: SendNote.NoChat))).Lobby!.Notes);
        Assert.Equal(["Cannot sign the teams yet, try again"], Build(Hub("Lobby", Custom(note: SendNote.NoSignature))).Lobby!.Notes);
        Assert.Equal(["Auto switch: moved to Team 1"], Build(Hub("Lobby", Custom(auto: AutoStatus.MovedBlue))).Lobby!.Notes);
        Assert.Equal(["Auto switch: moved to Team 2"], Build(Hub("Lobby", Custom(auto: AutoStatus.MovedRed))).Lobby!.Notes);
        Assert.Equal(["Auto switch: move failed"], Build(Hub("Lobby", Custom(auto: AutoStatus.Failed))).Lobby!.Notes);
    }

    [Fact]
    public void Ready_section_only_in_a_ready_check_and_bench_only_in_aram_select()
    {
        Assert.Null(Build(Hub("Lobby")).Ready);
        Assert.Null(Build(Hub("Lobby")).Bench);

        var plain = Build(Hub("ReadyCheck")).Ready!;
        Assert.Equal("Match found", plain.Title);
        Assert.Null(plain.Line);
        Assert.Equal("Decline", plain.Decline);
        Assert.Equal("You accepted", Build(Hub("ReadyCheck", ready: new ReadyState(true, "Accepted", false))).Ready!.Line);
        Assert.Equal("Accepting automatically…", Build(Hub("ReadyCheck", ready: new ReadyState(true, "None", true))).Ready!.Line);

        Assert.Null(Build(Hub("ChampSelect", bench: BenchState.None)).Bench);
        Assert.Null(Build(Hub("InProgress", bench: new BenchState(true, [1], false))).Bench);
        var bench = Build(Hub("ChampSelect", bench: new BenchState(true, [1], false))).Bench!;
        Assert.Equal("Bench: click to swap at once", bench.Title);
        Assert.Null(bench.Line);
    }

    [Fact]
    public void Bench_names_fall_back_to_the_id()
    {
        var names = new Dictionary<int, string> { [1] = "Annie" };
        var bench = Build(Hub("ChampSelect", bench: new BenchState(true, [1, 99], false), names: names)).Bench!;
        Assert.Equal([new BenchItem(1, "Annie"), new BenchItem(99, "#99")], bench.Items);
        Assert.Null(bench.Line);

        var failed = Build(Hub("ChampSelect", bench: new BenchState(true, [], true))).Bench!;
        Assert.Equal("Swap failed", failed.Line);
        var empty = Build(Hub("ChampSelect", bench: new BenchState(true, [], false))).Bench!;
        Assert.Equal("The bench is empty", empty.Line);
    }

    // A synthetic table: Lux (99) 52.4 %, Annie (1) 52.0 %, Garen (86) 47.9 %, Ashe (22) 50.0 %; Teemo (17) is missing.
    private static readonly ChampionRates Rates = new("16.23", "2026-12-09", "数据来源：Hexdata（hexdata.com.cn）",
        new Dictionary<int, ChampionRate>
        {
            [99] = new(52.4, 2.2), [1] = new(52.0, 1.0), [86] = new(47.9, 3.0), [22] = new(50.0, 0.5),
        });

    private static readonly Dictionary<int, string> ZhNames = new() { [99] = "拉克丝", [1] = "安妮", [86] = "盖伦", [22] = "艾希", [17] = "提莫" };

    private static HubSnapshot MayhemBench(int own = 99, bool mayhem = true, params int[] bench) =>
        Hub("ChampSelect", bench: new BenchState(true, bench.Length > 0 ? bench : [1, 86, 22, 17], false, OwnChampionId: own), names: ZhNames)
            with { Mayhem = mayhem };

    private static BenchView RatedBench(HubSnapshot hub, Lang lang = Lang.ZhHans, ChampionRates? rates = null) =>
        WindowViewBuilder.Build(hub, null, new Settings(), lang, rates ?? Rates).Bench!;

    [Fact]
    public void Mayhem_bench_shows_rates_with_tones_and_tooltips()
    {
        var bench = RatedBench(MayhemBench());
        Assert.Equal(new RateView("52.0%", RateTone.High, "胜率 52.0% · 选取率 1.0%\n版本 16.23 · 2026-12-09"), bench.Items[0].Rate);
        Assert.Equal(new RateView("47.9%", RateTone.Low, "胜率 47.9% · 选取率 3.0%\n版本 16.23 · 2026-12-09"), bench.Items[1].Rate);
        Assert.Equal(RateTone.Normal, bench.Items[2].Rate!.Tone);
        Assert.Equal("50.0%", bench.Items[2].Rate!.Text);

        // Each language words the tooltip; the numbers stay with a dot.
        Assert.Equal("Win rate 52.0% · Pick rate 1.0%\nPatch 16.23 · 2026-12-09", RatedBench(MayhemBench(), Lang.En).Items[0].Rate!.Tooltip);
        Assert.Equal("승률 52.0% · 픽률 1.0%\n패치 16.23 · 2026-12-09", RatedBench(MayhemBench(), Lang.Ko).Items[0].Rate!.Tooltip);
        Assert.Equal("勝率 52.0% · 選取率 1.0%\n版本 16.23 · 2026-12-09", RatedBench(MayhemBench(), Lang.ZhHant).Items[0].Rate!.Tooltip);
    }

    [Fact]
    public void Rate_tones_follow_the_plugins_thresholds()
    {
        foreach (var (win, tone) in new[] { (52.0, RateTone.High), (51.99, RateTone.Normal), (48.0, RateTone.Normal), (47.99, RateTone.Low) })
        {
            var rates = Rates with { Champions = new Dictionary<int, ChampionRate> { [1] = new(win, 1) } };
            Assert.Equal(tone, RatedBench(MayhemBench(bench: [1]), rates: rates).Items[0].Rate!.Tone);
        }
    }

    [Fact]
    public void Own_champion_line_shows_its_rate()
    {
        var bench = RatedBench(MayhemBench(own: 99));
        Assert.Equal("当前英雄：拉克丝", bench.Own);
        Assert.Equal(new RateView("52.4%", RateTone.High, "胜率 52.4% · 选取率 2.2%\n版本 16.23 · 2026-12-09"), bench.OwnRate);
        Assert.Equal("Your champion: 拉克丝", RatedBench(MayhemBench(own: 99), Lang.En).Own);

        // Nothing picked yet, or a champion the file does not have: no line.
        foreach (var own in new[] { 0, 17 })
        {
            var none = RatedBench(MayhemBench(own: own));
            Assert.Null(none.Own);
            Assert.Null(none.OwnRate);
        }

        // A champion without a name yet shows its id, as the tiles do.
        var unnamed = WindowViewBuilder.Build(MayhemBench(own: 99) with { ChampionNames = new Dictionary<int, string>() }, null,
            new Settings(), Lang.ZhHans, Rates).Bench!;
        Assert.Equal("当前英雄：#99", unnamed.Own);
    }

    [Fact]
    public void No_rates_outside_mayhem_or_without_data()
    {
        foreach (var bench in new[]
        {
            RatedBench(MayhemBench(mayhem: false)),
            WindowViewBuilder.Build(MayhemBench(), null, new Settings(), Lang.ZhHans).Bench!,
        })
        {
            Assert.All(bench.Items, item => Assert.Null(item.Rate));
            Assert.Null(bench.Own);
            Assert.Null(bench.OwnRate);
            Assert.Null(bench.Credit);
            // The card looks as it does without rates.
            Assert.Equal(Build(Hub("ChampSelect", bench: new BenchState(true, [1, 86, 22, 17], false, OwnChampionId: 99), names: ZhNames),
                Lang.ZhHans).Bench!.Items, bench.Items);
        }
    }

    [Fact]
    public void A_champion_missing_from_the_file_shows_no_rate()
    {
        var bench = RatedBench(MayhemBench());
        Assert.Null(bench.Items[3].Rate);   // Teemo
        Assert.NotNull(bench.Items[0].Rate);
    }

    [Fact]
    public void Credit_is_the_files_text()
    {
        Assert.Equal("数据来源：Hexdata（hexdata.com.cn）", RatedBench(MayhemBench()).Credit);
        Assert.Equal("数据来源：Hexdata（hexdata.com.cn）", RatedBench(MayhemBench(), Lang.En).Credit);
        Assert.Null(RatedBench(MayhemBench(), rates: Rates with { Credit = "" }).Credit);
        // No credit without a number on the card: Teemo (17) is not in the file.
        Assert.Null(RatedBench(MayhemBench(17, true, 17)).Credit);
        Assert.NotNull(RatedBench(MayhemBench(99, true, 17)).Credit);
    }

    [Fact]
    public void Switches_come_in_one_list_in_the_spec_order_with_the_language()
    {
        var settings = new Settings(ShowLabels: false, AutoSwitch: true, SwitchPrompt: false, Language: "ko");
        var v = Build(HubSnapshot.Disconnected, Lang.ZhHans, settings);
        Assert.Equal("开关", v.SwitchesTitle);
        Assert.Equal(
        [
            new Toggle(ToggleKey.AutoAccept, "自动接受对局", false, "找到对局后 1 到 3 秒内自动接受"),
            new Toggle(ToggleKey.AutoSwitch, "自动换边", true, "房间里有人发了分队，就换到自己那边"),
            new Toggle(ToggleKey.SwitchPrompt, "进错队时提醒我", false, "被分到另一边时弹出 Windows 通知"),
            new Toggle(ToggleKey.BringToFront, "窗口自动到最前面", true, "找到对局和大乱斗选英雄时，不抢键盘焦点"),
            new Toggle(ToggleKey.Labels, "显示标签", false, "在游戏里的海克斯卡片上方显示等级（SSS 到 ZZZ）"),
            new Toggle(ToggleKey.Synergy, "显示联动", true, "在标签旁写出和哪个海克斯联动或冲突"),
            new Toggle(ToggleKey.BotReport, "赛后把战绩发给 Tuoz1 机器人", false, "让机器人在 Discord 播报你打完的对局，海克斯大乱斗也行"),
        ], v.Switches);

        // The same switches in every state.
        foreach (var hub in new[] { Hub("Lobby", Custom()), Hub("ReadyCheck"), Hub("ChampSelect", bench: new BenchState(true, [1], false)) })
            Assert.Equal(v.Switches, Build(hub, Lang.ZhHans, settings).Switches);
        Assert.Equal("语言", v.LanguageLabel);
        Assert.Equal(
        [
            new LanguageChoice(null, "跟随客户端"),
            new LanguageChoice("en", "English"),
            new LanguageChoice("zh-Hans", "简体中文"),
            new LanguageChoice("zh-Hant", "繁體中文"),
            new LanguageChoice("ko", "한국어"),
        ], v.Languages);
        Assert.Equal(4, v.LanguageIndex);
        Assert.Equal(0, Build(HubSnapshot.Disconnected).LanguageIndex);
    }

    [Fact]
    public void Window_copy_is_exact()
    {
        Assert.Equal("Lobby Buddy", Strings.T(Lang.En, "app.name"));
        Assert.Equal("开黑助手", Strings.T(Lang.ZhHans, "app.name"));
        Assert.Equal("開黑助手", Strings.T(Lang.ZhHant, "app.name"));
        Assert.Equal("Lobby Buddy", Strings.T(Lang.Ko, "app.name"));
        Assert.Equal("Shuffle", Strings.T(Lang.En, "lobby.shuffle"));
        Assert.Equal("随机分队", Strings.T(Lang.ZhHans, "lobby.shuffle"));
        Assert.Equal("隨機分隊", Strings.T(Lang.ZhHant, "lobby.shuffle"));
        Assert.Equal("팀 섞기", Strings.T(Lang.Ko, "lobby.shuffle"));
        Assert.Equal("You should be on Team 2", Strings.T(Lang.En, "lobby.belongIn", "Team 2"));
        Assert.Equal("你应该去二队", Strings.T(Lang.ZhHans, "lobby.belongIn", "二队"));
        Assert.Equal("你應該去二隊", Strings.T(Lang.ZhHant, "lobby.belongIn", "二隊"));
        Assert.Equal("2팀으로 가야 해요", Strings.T(Lang.Ko, "lobby.belongIn", "2팀"));
        Assert.Equal("Bring the window to the front", Strings.T(Lang.En, "tools.bringToFront"));
        Assert.Equal("窗口自动到最前面", Strings.T(Lang.ZhHans, "tools.bringToFront"));
    }
}
