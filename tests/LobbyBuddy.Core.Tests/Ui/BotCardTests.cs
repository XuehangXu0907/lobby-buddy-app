using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Report;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Core.Tests.Ui;

public class BotCardTests
{
    private static readonly HubSnapshot Disconnected = new(LinkState.Disconnected, null, LobbyState.None,
        new ReadyState(false, "None", false), BenchState.None, new Dictionary<int, string>());

    private static WindowView Build(Settings settings, BotInput? bot, Lang lang = Lang.ZhHans)
        => WindowViewBuilder.Build(Disconnected, null, settings, lang, bot: bot);

    private static BotView Card(BotInput bot) => Build(new Settings(BotReport: true), bot).Bot!;

    private static ReportState State(BindingStatus binding = BindingStatus.Unknown, int bindings = 0, ReportStatus? last = null)
        => new(new BindingCheck(binding, bindings), last);

    [Fact] public void The_switch_is_last_and_off_by_default()
    {
        var view = Build(new Settings(), null);

        var last = view.Switches[^1];
        Assert.Equal(ToggleKey.BotReport, last.Key);
        Assert.False(last.On);
        Assert.Equal("赛后把战绩发给 Tuoz1 机器人", last.Text);
        Assert.Null(view.Bot);
    }

    [Fact] public void No_card_while_the_switch_is_off()
        => Assert.Null(Build(new Settings(), new BotInput(true, State(BindingStatus.Bound, 1))).Bot);

    public static TheoryData<BotInput, string> Lines => new()
    {
        { new BotInput(false, State()), Strings.T(Lang.ZhHans, "bot.noToken") },
        { new BotInput(true, State(), TokenRefused: true), Strings.T(Lang.ZhHans, "bot.refused") },
        { new BotInput(false, State(), TokenRefused: true), Strings.T(Lang.ZhHans, "bot.refused") },
        { new BotInput(true, State(BindingStatus.Checking)), Strings.T(Lang.ZhHans, "bot.checking") },
        { new BotInput(true, State(BindingStatus.Bound, 2)), "已连接机器人：绑定了 2 个账号。" },
        { new BotInput(true, State(BindingStatus.Bound, 2, ReportStatus.NotInVoice)), Strings.T(Lang.ZhHans, "report.NotInVoice") },
        { new BotInput(true, State(BindingStatus.Bound, 2, ReportStatus.BadToken)), Strings.T(Lang.ZhHans, "bot.badToken") },
    };

    [Theory, MemberData(nameof(Lines))]
    public void The_status_line_follows_the_state(BotInput bot, string line) => Assert.Equal(line, Card(bot).Status);

    [Fact] public void The_token_label_says_when_one_is_saved()
    {
        Assert.Equal(Strings.T(Lang.ZhHans, "bot.tokenSaved"), Card(new BotInput(true, State())).TokenLabel);
        Assert.Equal(Strings.T(Lang.ZhHans, "bot.token"), Card(new BotInput(false, State())).TokenLabel);
    }

    [Fact] public void Every_bot_string_exists_in_every_language()
    {
        string[] keys =
        [
            "tools.botReport", "desc.botReport", "bot.title", "bot.token", "bot.tokenSaved", "bot.save", "bot.delete",
            "bot.noToken", "bot.refused", "bot.checking", "bot.bound", "bot.noBindings", "bot.notBound", "bot.badToken",
            "bot.unreachable",
            .. new[]
            {
                ReportStatus.Waiting, ReportStatus.Broadcast, ReportStatus.AlreadyProcessed, ReportStatus.NotInVoice,
                ReportStatus.IgnoredMode, ReportStatus.NoServers, ReportStatus.NotInMatch, ReportStatus.NotBound,
                ReportStatus.Rejected, ReportStatus.RetryLater, ReportStatus.Failed, ReportStatus.BotError, ReportStatus.GaveUp,
            }.Select(s => "report." + s),
        ];
        foreach (var key in keys)
        {
            Assert.Contains(key, Strings.Keys);
            foreach (var lang in Enum.GetValues<Lang>())
                Assert.False(string.IsNullOrWhiteSpace(Strings.T(lang, key)), $"{lang} {key}");
        }
        Assert.Contains("/companion_token", Strings.T(Lang.En, "bot.token"));
        Assert.Contains("/bind", Strings.T(Lang.En, "bot.noBindings"));
    }

    [Fact] public void Every_report_status_has_a_line()
    {
        foreach (var status in Enum.GetValues<ReportStatus>())
        {
            var line = Card(new BotInput(true, State(BindingStatus.Bound, 1, status))).Status;
            Assert.DoesNotContain("report.", line);
            Assert.False(string.IsNullOrWhiteSpace(line));
        }
    }
}
