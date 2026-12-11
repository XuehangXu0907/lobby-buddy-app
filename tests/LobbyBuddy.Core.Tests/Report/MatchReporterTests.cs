using System.Text.Json.Nodes;
using System.Web;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Report;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;

namespace LobbyBuddy.Core.Tests.Report;

public class MatchReporterTests
{
    private static string Guilds(params string[] statuses) =>
        new JsonObject { ["guilds"] = new JsonArray([.. statuses.Select(s => (JsonNode)new JsonObject { ["status"] = s, ["guild_name"] = "Secret Server" })]) }
            .ToJsonString();

    /// <summary>A reporter on a fake client, a fake bot and a fake clock, with a finished game 42 ready to read.</summary>
    private sealed class Rig : IDisposable
    {
        public FakeLcu Lcu { get; } = Client();
        public FakeBot Bot { get; } = new();
        public FakeTimeProvider Time { get; } = new();
        public bool On { get; set; } = true;
        public string? Token { get; set; } = "tok";
        public List<string> Log { get; } = [];
        public MatchReporter Reporter { get; }

        public Rig() => Reporter = new MatchReporter(new Tuoz1Client(Bot), Time, () => On, () => Token, line => { lock (Log) Log.Add(line); });

        /// <summary>A client with game 42 finished: session, game, summoner, champion names and end-of-game stats.</summary>
        public static FakeLcu Client()
        {
            var lcu = new FakeLcu();
            lcu.Get(LcuPaths.GameflowSession, new { gameData = new { gameId = 42 } });
            lcu.Get(LcuPaths.MatchGame(42), new { gameId = 42, platformId = "na1", participantIdentities = new object[] { new { } } });
            lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "me", gameName = "Me", tagLine = "NA1" });
            lcu.Get(LcuPaths.ChampionSummary, new object[] { new { id = 1, alias = "Annie" } });
            lcu.Get(LcuPaths.EndOfGameStats, new { gameId = 42, teams = new[] { new { players = new[] { new { puuid = "p1", stats = new { totalHeal = 10 } } } } } });
            return lcu;
        }

        public async Task Connect(FakeLcu? lcu = null)
        {
            Reporter.OnLinkState(LinkState.Socket, lcu ?? Lcu);
            await Reporter.Idle();
        }

        public async Task Phase(string phase)
        {
            Reporter.OnEvent(new LcuEvent(LcuPaths.Phase, "Update", JsonValue.Create(phase)));
            await Reporter.Idle();
        }

        public async Task FinishGame()
        {
            await Connect();
            await Phase("InProgress");
            await Phase("EndOfGame");
        }

        /// <summary>Lets <paramref name="span"/> pass one tick at a time, letting the reporter finish each tick's work.</summary>
        public async Task Pass(TimeSpan span)
        {
            for (var passed = TimeSpan.Zero; passed < span; passed += MatchReporter.Tick)
            {
                Time.Advance(MatchReporter.Tick);
                await Reporter.Idle();
            }
        }

        public JsonNode Body(int report = 0) => JsonNode.Parse(Bot.Reports[report].Body!)!;

        public void Dispose() => Reporter.Dispose();
    }

    [Fact] public async Task A_finished_game_is_reported_with_its_stats()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.MatchGame(42), null, 404);
        await rig.FinishGame();
        Assert.Equal(ReportStatus.Waiting, rig.Reporter.State.Last);

        rig.Lcu.Get(LcuPaths.MatchGame(42), new { gameId = 42, platformId = "na1", participantIdentities = new object[] { new { } } });
        await rig.Pass(TimeSpan.FromSeconds(5));

        var report = Assert.Single(rig.Bot.Reports);
        Assert.Equal("Bearer tok", report.Authorization);
        var body = rig.Body();
        Assert.Equal("me", body["puuid"]!.GetValue<string>());
        Assert.Equal("NA1", body["platformId"]!.GetValue<string>());
        Assert.Equal(42, body["game"]!["gameId"]!.GetValue<int>());
        Assert.Equal("Annie", body["champions"]!["1"]!.GetValue<string>());
        Assert.Equal("10", body["eog_stats"]!["p1"]!["totalHeal"]!.ToJsonString());
        Assert.Equal(ReportStatus.Broadcast, rig.Reporter.State.Last);
    }

    [Fact] public async Task The_report_waits_for_end_of_game_stats_up_to_150_seconds()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.EndOfGameStats, null, 404);
        await rig.FinishGame();

        await rig.Pass(TimeSpan.FromSeconds(145));
        Assert.Empty(rig.Bot.Reports);

        await rig.Pass(TimeSpan.FromSeconds(10));
        Assert.Single(rig.Bot.Reports);
        Assert.Empty(rig.Body()["eog_stats"]!.AsObject());
    }

    [Fact] public async Task End_of_game_stats_of_another_game_are_not_used()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.EndOfGameStats, new { gameId = 41, teams = Array.Empty<object>() });
        await rig.FinishGame();

        await rig.Pass(TimeSpan.FromSeconds(155));

        Assert.Single(rig.Bot.Reports);
        Assert.Empty(rig.Body()["eog_stats"]!.AsObject());
    }

    [Fact] public async Task The_report_gives_up_when_the_game_never_arrives()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.MatchGame(42), null, 404);
        await rig.FinishGame();

        await rig.Pass(TimeSpan.FromMinutes(16));

        Assert.Empty(rig.Bot.Reports);
        Assert.Equal(ReportStatus.GaveUp, rig.Reporter.State.Last);
    }

    [Fact] public async Task Not_in_voice_retries_every_minute_for_30_minutes()
    {
        using var rig = new Rig();
        rig.Bot.ReportAnswer(200, Guilds("not_in_voice"));
        await rig.FinishGame();
        Assert.Single(rig.Bot.Reports);

        await rig.Pass(TimeSpan.FromSeconds(60));
        Assert.Equal(2, rig.Bot.Reports.Count);

        await rig.Pass(TimeSpan.FromMinutes(39));
        Assert.Equal(31, rig.Bot.Reports.Count);
        Assert.Equal(ReportStatus.NotInVoice, rig.Reporter.State.Last);
    }

    [Fact] public async Task A_failed_send_retries_for_two_hours()
    {
        using var rig = new Rig();
        rig.Bot.Respond = seen => seen.Url.AbsolutePath == BotProtocol.MatchPath
            ? throw new HttpRequestException("down")
            : Task.FromResult(FakeBot.Answer(200, """{"bindings":[{}]}"""));
        await rig.FinishGame();

        await rig.Pass(TimeSpan.FromHours(3));

        Assert.Equal(121, rig.Bot.Reports.Count);
        Assert.Equal(ReportStatus.Failed, rig.Reporter.State.Last);
    }

    [Fact] public async Task A_rejected_token_waits_for_a_new_token()
    {
        using var rig = new Rig();
        rig.Bot.ReportAnswer(401);
        await rig.FinishGame();
        Assert.Equal(ReportStatus.BadToken, rig.Reporter.State.Last);

        await rig.Pass(TimeSpan.FromMinutes(5));
        Assert.Single(rig.Bot.Reports);

        rig.Bot.ReportAnswer(200, Guilds("broadcast"));
        rig.Token = "new";
        rig.Reporter.TokenChanged();
        await rig.Reporter.Idle();

        Assert.Equal(2, rig.Bot.Reports.Count);
        Assert.Equal("Bearer new", rig.Bot.Reports[1].Authorization);
        Assert.Equal(ReportStatus.Broadcast, rig.Reporter.State.Last);
    }

    [Fact] public async Task Nothing_is_reported_while_the_switch_is_off()
    {
        using var rig = new Rig { On = false };
        await rig.FinishGame();
        await rig.Pass(TimeSpan.FromMinutes(5));

        Assert.Empty(rig.Bot.Requests);
        Assert.Null(rig.Reporter.State.Last);
    }

    [Fact] public async Task Nothing_is_reported_without_a_token()
    {
        using var rig = new Rig { Token = null };
        await rig.FinishGame();
        await rig.Pass(TimeSpan.FromMinutes(5));

        Assert.Empty(rig.Bot.Requests);
    }

    [Fact] public async Task Turning_the_switch_off_stops_retries()
    {
        using var rig = new Rig();
        rig.Bot.ReportAnswer(200, Guilds("not_in_voice"));
        await rig.FinishGame();

        rig.On = false;
        rig.Reporter.SettingsChanged();
        await rig.Pass(TimeSpan.FromMinutes(10));

        Assert.Single(rig.Bot.Reports);
    }

    [Fact] public async Task A_game_is_reported_once()
    {
        using var rig = new Rig();
        await rig.FinishGame();
        await rig.Phase("Lobby");
        await rig.Phase("EndOfGame");
        await rig.Pass(TimeSpan.FromMinutes(1));

        Assert.Single(rig.Bot.Reports);
    }

    [Fact] public async Task The_next_game_is_reported_too()
    {
        using var rig = new Rig();
        await rig.FinishGame();
        rig.Lcu.Get(LcuPaths.GameflowSession, new { gameData = new { gameId = 43 } });
        rig.Lcu.Get(LcuPaths.MatchGame(43), new { gameId = 43, platformId = "na1", participantIdentities = new object[] { new { } } });
        rig.Lcu.Get(LcuPaths.EndOfGameStats, new { gameId = 43, teams = Array.Empty<object>() });

        await rig.Phase("InProgress");
        await rig.Phase("PreEndOfGame");

        Assert.Equal(2, rig.Bot.Reports.Count);
        Assert.Equal(43, rig.Body(1)["game"]!["gameId"]!.GetValue<int>());
    }

    [Fact] public async Task A_session_without_a_game_id_reports_nothing()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.GameflowSession, new { gameData = new { } });
        await rig.FinishGame();
        await rig.Pass(TimeSpan.FromMinutes(1));

        Assert.Empty(rig.Bot.Reports);
    }

    [Fact] public async Task A_game_without_a_platform_sends_an_empty_one()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.MatchGame(42), new { gameId = 42, participantIdentities = new object[] { new { } } });
        await rig.FinishGame();

        Assert.Equal("", rig.Body()["platformId"]!.GetValue<string>());
    }

    [Fact] public async Task The_report_survives_a_client_restart()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.MatchGame(42), null, 404);
        await rig.FinishGame();

        rig.Reporter.OnLinkState(LinkState.Disconnected, null);
        await rig.Pass(TimeSpan.FromSeconds(30));
        await rig.Connect(Rig.Client());
        await rig.Pass(TimeSpan.FromSeconds(10));

        Assert.Single(rig.Bot.Reports);
    }

    [Fact] public async Task A_client_that_fails_is_tried_again()
    {
        using var rig = new Rig();
        await rig.Connect();
        await rig.Phase("InProgress");
        rig.Lcu.Down = true;
        await rig.Phase("EndOfGame");
        await rig.Pass(TimeSpan.FromSeconds(10));
        Assert.Empty(rig.Bot.Reports);

        rig.Lcu.Down = false;
        await rig.Pass(TimeSpan.FromSeconds(5));

        Assert.Single(rig.Bot.Reports);
    }

    [Fact] public async Task Connecting_checks_the_binding()
    {
        using var rig = new Rig();
        rig.Bot.Respond = _ => Task.FromResult(FakeBot.Answer(200, """{"bindings":[{},{}]}"""));

        await rig.Connect();
        rig.Reporter.OnLinkState(LinkState.Polling, rig.Lcu);
        await rig.Reporter.Idle();

        var ping = Assert.Single(rig.Bot.Pings);
        var query = HttpUtility.ParseQueryString(ping.Url.Query);
        Assert.Equal("Me", query["game_name"]);
        Assert.Equal("NA1", query["tag_line"]);
        Assert.Equal(new BindingCheck(BindingStatus.Bound, 2), rig.Reporter.State.Binding);
    }

    [Fact] public async Task A_client_timeout_still_checks_the_binding()
    {
        using var rig = new Rig();
        rig.Bot.Respond = _ => Task.FromResult(FakeBot.Answer(200, """{"bindings":[{}]}"""));
        rig.Lcu.Route(HttpMethod.Get, LcuPaths.CurrentSummoner, _ => throw new TaskCanceledException("timeout"));

        await rig.Connect();

        var ping = Assert.Single(rig.Bot.Pings);
        Assert.Equal("", ping.Url.Query);
        Assert.Equal(new BindingCheck(BindingStatus.Bound, 1), rig.Reporter.State.Binding);
    }

    [Fact] public async Task Turning_the_switch_on_checks_the_binding()
    {
        using var rig = new Rig { On = false };
        await rig.Connect();
        Assert.Empty(rig.Bot.Pings);

        rig.On = true;
        rig.Reporter.SettingsChanged();
        await rig.Reporter.Idle();

        Assert.Single(rig.Bot.Pings);
    }

    private static void NextGame(Rig rig, long id)
    {
        rig.Lcu.Get(LcuPaths.GameflowSession, new { gameData = new { gameId = id } });
        rig.Lcu.Get(LcuPaths.MatchGame(id), new { gameId = id, platformId = "na1", participantIdentities = new object[] { new { } } });
        rig.Lcu.Get(LcuPaths.EndOfGameStats, new { gameId = id, teams = Array.Empty<object>() });
    }

    [Fact] public async Task A_second_game_does_not_drop_the_first_ones_retries()
    {
        using var rig = new Rig();
        var down = true;
        rig.Bot.Respond = seen => seen.Url.AbsolutePath != BotProtocol.MatchPath
            ? Task.FromResult(FakeBot.Answer(200, """{"bindings":[{}]}"""))
            : down ? throw new HttpRequestException("down") : Task.FromResult(FakeBot.Answer(200, Guilds("broadcast")));
        await rig.FinishGame();
        await rig.Pass(TimeSpan.FromMinutes(20));

        NextGame(rig, 43);
        await rig.Phase("InProgress");
        await rig.Phase("EndOfGame");
        down = false;
        await rig.Pass(TimeSpan.FromMinutes(2));

        var sent = rig.Bot.Reports.Skip(rig.Bot.Reports.Count - 2)
            .Select(r => JsonNode.Parse(r.Body!)!["game"]!["gameId"]!.GetValue<int>()).Order();
        Assert.Equal([42, 43], sent);
        var before = rig.Bot.Reports.Count;
        await rig.Pass(TimeSpan.FromMinutes(5));
        Assert.Equal(before, rig.Bot.Reports.Count);
    }

    [Fact] public async Task An_unreadable_answer_is_retried_a_minute_later()
    {
        using var rig = new Rig();
        rig.Bot.ReportAnswer(200, """{"status":"a","status":"b"}""");
        await rig.FinishGame();

        await rig.Pass(TimeSpan.FromSeconds(30));

        Assert.Single(rig.Bot.Reports);
        Assert.Equal(ReportStatus.Failed, rig.Reporter.State.Last);
    }

    [Fact] public async Task A_failing_listener_does_not_send_twice()
    {
        using var rig = new Rig();
        await rig.Connect();
        rig.Reporter.Changed += () =>
        {
            if (rig.Reporter.State.Last == ReportStatus.Broadcast) throw new ArgumentException("listener");
        };
        await rig.Phase("InProgress");
        await rig.Phase("EndOfGame");

        await rig.Pass(TimeSpan.FromSeconds(30));

        Assert.Single(rig.Bot.Reports);
    }

    [Fact] public async Task Saving_a_token_shows_its_check_instead_of_the_last_game()
    {
        using var rig = new Rig();
        rig.Bot.ReportAnswer(200, Guilds("broadcast"));
        await rig.FinishGame();
        Assert.Equal(ReportStatus.Broadcast, rig.Reporter.State.Last);

        rig.Token = "other";
        rig.Reporter.TokenChanged();
        await rig.Reporter.Idle();

        Assert.Null(rig.Reporter.State.Last);
        Assert.Equal(BindingStatus.Bound, rig.Reporter.State.Binding.Status);
    }

    [Fact] public async Task Turning_the_switch_off_clears_a_waiting_report()
    {
        using var rig = new Rig();
        rig.Lcu.Get(LcuPaths.MatchGame(42), null, 404);
        await rig.FinishGame();
        Assert.Equal(ReportStatus.Waiting, rig.Reporter.State.Last);

        rig.On = false;
        rig.Reporter.SettingsChanged();

        Assert.Null(rig.Reporter.State.Last);
    }

    [Fact] public async Task Turning_the_switch_off_during_a_read_sends_nothing()
    {
        using var rig = new Rig();
        var gate = new TaskCompletionSource<LcuResponse>();
        rig.Lcu.Route(HttpMethod.Get, LcuPaths.MatchGame(42), _ => gate.Task);
        await rig.Connect();
        await rig.Phase("InProgress");
        rig.Reporter.OnEvent(new LcuEvent(LcuPaths.Phase, "Update", JsonValue.Create("EndOfGame")));

        rig.On = false;
        rig.Reporter.SettingsChanged();
        gate.SetResult(new LcuResponse(200, FakeLcu.Json(new { gameId = 42, platformId = "na1", participantIdentities = new object[] { new { } } })));
        await rig.Reporter.Idle();
        await rig.Pass(TimeSpan.FromMinutes(1));

        Assert.Empty(rig.Bot.Reports);
    }

    [Fact] public async Task Logs_name_outcomes_only()
    {
        using var rig = new Rig { Token = "tok-SECRET" };
        rig.Lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "puuid-XYZ", gameName = "RiotName", tagLine = "TAG1" });
        rig.Bot.ReportAnswer(200, Guilds("broadcast"));

        await rig.FinishGame();

        Assert.Single(rig.Bot.Reports);
        Assert.NotEmpty(rig.Log);
        foreach (var line in rig.Log)
            foreach (var secret in new[] { "tok-SECRET", "puuid-XYZ", "RiotName", "TAG1", "Secret Server" })
                Assert.DoesNotContain(secret, line, StringComparison.Ordinal);
    }
}
