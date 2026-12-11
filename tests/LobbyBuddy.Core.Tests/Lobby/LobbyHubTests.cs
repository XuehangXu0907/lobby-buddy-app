using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Plugin;
using LobbyBuddy.Core.Tests.Lcu;
using Microsoft.Extensions.Time.Testing;
using static LobbyBuddy.Core.Tests.Lobby.HistoryData;

namespace LobbyBuddy.Core.Tests.Lobby;

/// <summary>
/// The hub over fake clients with the real tools. Responses answer at once unless a test holds them, so each event
/// runs to its end on the test's thread, as it does on the app's one synchronization context.
/// </summary>
public class LobbyHubTests
{
    private const string Party = "party", ConversationId = "c1", ChatUri = "/lol-chat/v1/conversations/c1/messages/1";
    private const string Team1Path = "/lol-lobby/v2/lobby/team/TEAM1", Team2Path = "/lol-lobby/v2/lobby/team/TEAM2",
        SpectatorPath = "/lol-lobby/v2/lobby/team/SPECTATOR";
    private const string AcceptPath = LcuPaths.ReadyCheck + "/accept", DeclinePath = LcuPaths.ReadyCheck + "/decline";

    // The Riot IDs of the players; "me" is the local player.
    private static readonly Dictionary<string, (string GameName, string TagLine)> RiotIds = new(StringComparer.Ordinal)
    {
        ["me"] = ("Me", "NA1"),
        ["b1"] = ("Ann", "NA1"),
        ["r1"] = ("Bo", "NA1"),
        ["r2"] = ("Cy", "NA1"),
    };

    private static string Iso(long ms) =>
        DateTimeOffset.FromUnixTimeMilliseconds(ms).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    // A team line as the plugin signs it, for its sender and one send's nonce.
    private static string Signed(string text, string from, string nonce) =>
        PostCode.SignLine(text, from, Party, nonce, TeamLines.Parse(text)!.Team == Side.Blue ? 1 : 2)!;

    /// <summary>A custom lobby as the client sends it; the members carry no name of their own.</summary>
    private static JsonObject LobbyOf(string[] blue, string[] red, string[]? spectators = null)
    {
        static JsonArray Members(string[] ids) => new([.. ids.Select(id => new JsonObject { ["puuid"] = id, ["summonerName"] = "" })]);
        return new JsonObject
        {
            ["partyId"] = Party,
            ["localMember"] = new JsonObject { ["puuid"] = "me" },
            ["gameConfig"] = new JsonObject
            {
                ["isCustom"] = true,
                ["maxTeamSize"] = 5,
                ["customTeam100"] = Members(blue),
                ["customTeam200"] = Members(red),
                ["customSpectators"] = Members(spectators ?? []),
            },
        };
    }

    /// <summary>An ARAM champion-select session with these champions on the bench.</summary>
    private static JsonObject BenchOf(params int[] ids) => new()
    {
        ["benchEnabled"] = true,
        ["benchChampions"] = new JsonArray([.. ids.Select(id => new JsonObject { ["championId"] = id })]),
    };

    private static string[] Ids(int n, string prefix) => [.. Enumerable.Range(0, n).Select(i => prefix + i.ToString(CultureInfo.InvariantCulture))];

    private static List<string> Posts(FakeLcu lcu) => [.. lcu.Calls.Where(c => c.Method == HttpMethod.Post).Select(c => c.Path)];

    private static int ChatReads(FakeLcu lcu) => lcu.Calls.Count(c => c.Method == HttpMethod.Get && c.Path == LcuPaths.Messages(ConversationId));

    /// <summary>A hub over fake clients that know me (Me#NA1), the players' names, the lobby conversation and the match server.</summary>
    private sealed class Harness : IDisposable
    {
        private int _nextId = 1;

        public Harness(Settings? settings = null)
        {
            Settings = settings ?? new Settings();
            // The tools act on the switches the hand-over leaves; PluginRunning is false unless a test sets it.
            Hub = new LobbyHub(Clock, () => 0, () => HandOver.Effective(Settings, PluginRunning), () => Lang.En, Logs.Add, Sgp);
            Hub.Changed += () => Changes++;
            Hub.Prompt += Prompts.Add;
        }

        public FakeTimeProvider Clock { get; } = new(Now);

        // Never the network: the match server fails, so ratings fall back to the fake client's history.
        public FakeSgp Sgp { get; } = FakeSgp.Answering(_ => Status(HttpStatusCode.InternalServerError));
        public Settings Settings { get; set; }
        public bool PluginRunning { get; set; }
        public LobbyHub Hub { get; }
        public List<string> Logs { get; } = [];
        public List<Side> Prompts { get; } = [];
        public int Changes { get; private set; }

        /// <summary>The lobby chat as every client sends it.</summary>
        public List<object> Chat { get; } = [];

        /// <summary>A client with an entitlement token and player preferences, so ratings ask the match server.</summary>
        public FakeLcu NewClient()
        {
            var lcu = Client();
            lcu.Get(LcuPaths.CurrentSummoner, new { puuid = "me", gameName = "Me", tagLine = "NA1" });
            foreach (var (puuid, id) in RiotIds) lcu.Get(LcuPaths.SummonerByPuuid(puuid), new { puuid, gameName = id.GameName, tagLine = id.TagLine });
            lcu.Get(LcuPaths.Conversations, new object[] { new { id = "x", type = "club" }, new { id = ConversationId, type = "customGame" } });
            lcu.Route(HttpMethod.Get, LcuPaths.Messages(ConversationId), _ => Task.FromResult(new LcuResponse(200, FakeLcu.Json(Chat))));
            lcu.Get(LcuPaths.MatchList("me"), Listing());
            foreach (var path in new[] { LcuPaths.Messages(ConversationId), Team1Path, Team2Path, SpectatorPath, AcceptPath, DeclinePath, LcuPaths.BenchSwap(64) })
                lcu.Post(path);
            lcu.Route(HttpMethod.Get, LcuPaths.ChampionIcon(64), _ => Task.FromResult(new LcuResponse(200, [1, 2, 3])));
            return lcu;
        }

        public FakeLcu Connect(LinkState state = LinkState.Polling)
        {
            var lcu = NewClient();
            Hub.OnLinkState(state, lcu);
            return lcu;
        }

        public void Disconnect() => Hub.OnLinkState(LinkState.Disconnected, null);

        /// <summary>An event whose data is parsed JSON text, as the link delivers it.</summary>
        public void Event(string uri, JsonNode? data, string type = "Update") =>
            Hub.OnEvent(new LcuEvent(uri, type, data is null ? null : JsonNode.Parse(data.ToJsonString())));

        public void Phase(string phase) => Event(LcuPaths.Phase, JsonValue.Create(phase));

        public void Lobby(string[] blue, string[] red, string[]? spectators = null) => Event(LcuPaths.Lobby, LobbyOf(blue, red, spectators));

        /// <summary>A second later, <paramref name="from"/> puts one send of team lines in the chat.</summary>
        public void Say(string from, string nonce, params string[] lines)
        {
            Clock.Advance(TimeSpan.FromSeconds(1));
            var at = Iso(Clock.GetUtcNow().ToUnixTimeMilliseconds());
            foreach (var line in lines) Chat.Add(new { id = _nextId++, body = Signed(line, from, nonce), fromPuuid = from, timestamp = at });
        }

        public void Dispose()
        {
            Hub.Dispose();
            Sgp.Dispose();
        }
    }

    [Fact]
    public void Events_are_routed_by_exact_uri_and_deeper_paths_are_ignored()
    {
        using var h = new Harness();
        h.Connect();

        h.Phase("Lobby");
        // Each tool's own change reaches the hub: the window redraws from Changed.
        var changes = h.Changes;
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        Assert.True(h.Changes > changes);
        Assert.Equal("Lobby", h.Hub.Snapshot.Phase);
        Assert.True(h.Hub.Snapshot.Lobby.InCustomLobby);

        // The subscriptions also bring deeper paths; read as the path itself, each would change the state.
        h.Event(LcuPaths.Phase + "/extra", JsonValue.Create("ChampSelect"));
        h.Event(LcuPaths.Lobby + "/members", new JsonArray());
        h.Event(LcuPaths.Lobby + "/invitations", null, "Delete");
        Assert.Equal("Lobby", h.Hub.Snapshot.Phase);
        Assert.True(h.Hub.Snapshot.Lobby.InCustomLobby);

        // The phase reaches the lobby session too: its view is gone outside the Lobby phase.
        h.Phase("ChampSelect");
        Assert.False(h.Hub.Snapshot.Lobby.InCustomLobby);
        h.Phase("Lobby");
        Assert.True(h.Hub.Snapshot.Lobby.InCustomLobby);

        // A Delete carries null data, whatever the event holds.
        h.Event(LcuPaths.Lobby, LobbyOf(["me", "b1"], ["r1", "r2"]), "Delete");
        Assert.False(h.Hub.Snapshot.Lobby.InCustomLobby);

        h.Phase("ReadyCheck");
        Assert.True(h.Hub.Snapshot.Ready.Active);
        changes = h.Changes;
        h.Event(LcuPaths.ReadyCheck, new JsonObject { ["playerResponse"] = "Accepted" });
        Assert.True(h.Changes > changes);
        h.Event(LcuPaths.ReadyCheck + "/extra", new JsonObject { ["playerResponse"] = "Declined" });
        Assert.Equal("Accepted", h.Hub.Snapshot.Ready.PlayerResponse);
        h.Event(LcuPaths.ReadyCheck, new JsonObject { ["playerResponse"] = "Declined" }, "Delete");
        Assert.Equal("None", h.Hub.Snapshot.Ready.PlayerResponse);

        h.Phase("ChampSelect");
        changes = h.Changes;
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64, 75));
        Assert.True(h.Changes > changes);
        h.Event(LcuPaths.ChampSelectSession + "/timer", new JsonObject { ["benchEnabled"] = false });
        Assert.True(h.Hub.Snapshot.Bench.Aram);
        Assert.Equal([64, 75], h.Hub.Snapshot.Bench.ChampionIds);
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64), "Delete");
        Assert.False(h.Hub.Snapshot.Bench.Aram);

        h.Event(LcuPaths.Phase, JsonValue.Create("Lobby"), "Delete");
        Assert.Null(h.Hub.Snapshot.Phase);
        Assert.False(h.Hub.Snapshot.Ready.Active);
    }

    [Fact]
    public void The_phase_reaches_the_bench_so_a_stale_session_never_counts_for_the_next_champion_select()
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("ChampSelect");
        Assert.False(h.Hub.Snapshot.Bench.SessionRead);
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64, 75));
        Assert.True(h.Hub.Snapshot.Bench.SessionRead);

        // The game starts and the session's Delete never comes.
        var changes = h.Changes;
        h.Phase("InProgress");
        Assert.Equal(BenchState.None, h.Hub.Snapshot.Bench);
        Assert.True(h.Changes > changes);

        // The next champion select starts unread, not as the old ARAM bench.
        h.Phase("Lobby");
        h.Phase("ChampSelect");
        Assert.Equal(BenchState.None, h.Hub.Snapshot.Bench);
        h.Event(LcuPaths.ChampSelectSession, new JsonObject { ["benchEnabled"] = false });
        Assert.True(h.Hub.Snapshot.Bench.SessionRead);
        Assert.False(h.Hub.Snapshot.Bench.Aram);
    }

    [Fact]
    public void Chat_events_and_poll_ticks_reach_the_auto_switch()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        var reads = ChatReads(lcu);

        // A poll tick, the link's chat read while the socket is down: r1's post puts me on Team 2.
        h.Say("r1", "AAA", "[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy");
        h.Event(LcuPaths.ChatPoll, null);
        Assert.Equal(reads + 1, ChatReads(lcu));
        Assert.Equal(Side.Red, h.Hub.Snapshot.Lobby.BelongIn);
        Assert.Equal([Side.Red], h.Prompts);

        // A message event of the lobby conversation: b1's post is a new plan.
        h.Say("b1", "BBB", "[Team 1] 1. Bo 2. Ann", "[Team 2] 1. Cy 2. Me");
        h.Event(ChatUri, new JsonObject { ["body"] = "x" }, "Create");
        Assert.Equal(reads + 2, ChatReads(lcu));
        Assert.Equal([Side.Red, Side.Red], h.Prompts);

        // Other chat paths carry no messages.
        h.Event(LcuPaths.Conversations, new JsonArray());
        h.Event(LcuPaths.Conversations + "/c1", new JsonObject());
        Assert.Equal(reads + 2, ChatReads(lcu));
    }

    [Fact]
    public async Task A_new_connection_builds_fresh_tools()
    {
        using var h = new Harness();
        var first = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        Assert.NotNull(h.Hub.Snapshot.Lobby.Preview);
        // Ratings ask the match server through the handler the hub was given, and the history logs through the hub.
        var sgpReads = h.Sgp.Requests.Count;
        Assert.True(sgpReads > 0);
        Assert.Contains(h.Logs, line => line.StartsWith("ratings: match server not used", StringComparison.Ordinal));

        h.Disconnect();
        Assert.False(h.Sgp.Disposed);
        var second = h.Connect();
        var fresh = h.Hub.Snapshot;
        Assert.Equal(LinkState.Polling, fresh.Link);
        Assert.Null(fresh.Phase);
        Assert.Equal(LobbyState.None, fresh.Lobby);
        Assert.Equal(ReadyState.None, fresh.Ready);
        Assert.Equal(BenchState.None, fresh.Bench);
        Assert.Empty(fresh.ChampionNames);

        var firstCalls = first.Calls.Count;
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        Assert.NotNull(h.Hub.Snapshot.Lobby.Preview);
        Assert.Equal(firstCalls, first.Calls.Count);
        Assert.Contains(second.Calls, c => c.Path == LcuPaths.CurrentSummoner);
        Assert.True(h.Sgp.Requests.Count > sgpReads);

        // Another client without a Disconnected in between gets its own tools too.
        h.Hub.OnLinkState(LinkState.Socket, h.NewClient());
        Assert.Equal(LinkState.Socket, h.Hub.Snapshot.Link);
        Assert.Equal(LobbyState.None, h.Hub.Snapshot.Lobby);
        Assert.False(h.Sgp.Disposed);
    }

    [Fact]
    public async Task A_disconnect_clears_the_snapshot()
    {
        using var h = new Harness();
        h.Connect(LinkState.Socket);
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64));
        Assert.Equal(LinkState.Socket, h.Hub.Snapshot.Link);
        Assert.NotNull(h.Hub.Snapshot.Lobby.Preview);
        Assert.True(h.Hub.Snapshot.Bench.Aram);

        var changes = h.Changes;
        h.Disconnect();
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
        Assert.Equal(changes + 1, h.Changes);

        // A second Disconnected changes nothing, and events for the gone client are ignored.
        h.Disconnect();
        h.Phase("Lobby");
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64));
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
        Assert.Equal(changes + 1, h.Changes);
        Assert.False(h.Sgp.Disposed);
    }

    // My team is full, so the auto switch parks me with the spectators; a seat frees 300 ms after that move, inside the
    // 1.5 s gap, so the move to Team 1 waits as a retry.
    private static FakeLcu PendingRetry(Harness h)
    {
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["y", .. Ids(4, "b")], ["me", .. Ids(4, "r")]);
        h.Say("y", "AAA", "[Team 1] 1. Me 2. b0 3. b1 4. b2 5. b3");
        h.Event(ChatUri, null, "Create");
        Assert.Equal([SpectatorPath], Posts(lcu));
        h.Clock.Advance(TimeSpan.FromMilliseconds(150));
        h.Lobby(["y", .. Ids(4, "b")], Ids(4, "r"), ["me"]);
        h.Clock.Advance(TimeSpan.FromMilliseconds(150));
        h.Lobby(Ids(4, "b"), ["y", .. Ids(4, "r")], ["me"]);
        Assert.Equal([SpectatorPath], Posts(lcu));
        return lcu;
    }

    [Fact]
    public void A_disconnect_drops_a_pending_auto_switch_retry()
    {
        // Still connected, the retry moves me once the gap has passed.
        using var connected = new Harness(new Settings(AutoSwitch: true));
        var kept = PendingRetry(connected);
        connected.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal([SpectatorPath, Team1Path], Posts(kept));

        // Disconnected, nothing goes out through the gone client.
        using var h = new Harness(new Settings(AutoSwitch: true));
        var lcu = PendingRetry(h);
        h.Disconnect();
        h.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal([SpectatorPath], Posts(lcu));
    }

    [Fact]
    public void A_disconnect_cancels_a_pending_auto_accept()
    {
        using var h = new Harness(new Settings(AutoAccept: true));
        var lcu = h.Connect();
        h.Phase("ReadyCheck");
        Assert.True(h.Hub.Snapshot.Ready.AutoAcceptPending);

        h.Disconnect();
        lcu.Down = true; // the client is gone
        h.Clock.Advance(TimeSpan.FromSeconds(4)); // past the longest wait, 3 s
        Assert.DoesNotContain(AcceptPath, Posts(lcu));
        Assert.DoesNotContain(h.Logs, line => line.StartsWith("ready check accept failed", StringComparison.Ordinal));
    }

    [Fact]
    public void Handing_over_cancels_a_waiting_auto_accept()
    {
        using var h = new Harness(new Settings(AutoAccept: true, PluginHandOver: true));
        var lcu = h.Connect();
        h.Phase("ReadyCheck");
        Assert.True(h.Hub.Snapshot.Ready.AutoAcceptPending);

        h.PluginRunning = true;
        h.Hub.SettingsChanged();
        Assert.False(h.Hub.Snapshot.Ready.AutoAcceptPending);
        h.Clock.Advance(TimeSpan.FromSeconds(4)); // past the longest wait, 3 s
        Assert.DoesNotContain(AcceptPath, Posts(lcu));
    }

    [Fact]
    public void Handing_over_drops_a_waiting_auto_switch()
    {
        using var h = new Harness(new Settings(AutoSwitch: true, PluginHandOver: true));
        var lcu = PendingRetry(h);
        h.PluginRunning = true;
        h.Hub.SettingsChanged();
        h.Clock.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal([SpectatorPath], Posts(lcu));
    }

    [Fact]
    public async Task A_disposed_hub_builds_no_tools_and_raises_nothing()
    {
        using var h = new Harness();
        h.Connect();
        h.Phase("Lobby");
        var changes = h.Changes;
        h.Hub.Dispose();
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);

        // A link state still queued on the context after the hub was disposed.
        var lcu = h.Connect(LinkState.Socket);
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
        Assert.Equal(changes, h.Changes);
        Assert.Empty(lcu.Calls);
    }

    [Fact]
    public async Task A_state_without_an_api_counts_as_a_disconnect()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        Assert.NotNull(h.Hub.Snapshot.Lobby.Preview);

        var changes = h.Changes;
        h.Hub.OnLinkState(LinkState.Polling, null);
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
        Assert.Equal(changes + 1, h.Changes);
        var calls = lcu.Calls.Count;
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        Assert.Equal(SendNote.None, await h.Hub.ConfirmAsync());
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
        Assert.Equal(calls, lcu.Calls.Count);
    }

    [Fact]
    public async Task Switching_from_socket_to_polling_keeps_the_tools()
    {
        using var h = new Harness();
        var lcu = h.Connect(LinkState.Polling);
        h.Hub.OnLinkState(LinkState.Socket, lcu);
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        var preview = h.Hub.Snapshot.Lobby.Preview;
        Assert.NotNull(preview);

        var changes = h.Changes;
        h.Hub.OnLinkState(LinkState.Polling, lcu);
        Assert.Equal(changes + 1, h.Changes);
        var polling = h.Hub.Snapshot;
        Assert.Equal(LinkState.Polling, polling.Link);
        Assert.Equal("Lobby", polling.Phase);
        Assert.Equal(preview.Team1, polling.Lobby.Preview?.Team1);
        Assert.Equal(preview.Team2, polling.Lobby.Preview?.Team2);

        Assert.Equal(SendNote.Sent, await h.Hub.ConfirmAsync());
        Assert.Equal(20, h.Hub.Snapshot.Lobby.LockSeconds);
        h.Hub.OnLinkState(LinkState.Socket, lcu);
        Assert.Equal(LinkState.Socket, h.Hub.Snapshot.Link);
        Assert.Equal(20, h.Hub.Snapshot.Lobby.LockSeconds);

        // The same state again is no change.
        changes = h.Changes;
        h.Hub.OnLinkState(LinkState.Socket, lcu);
        Assert.Equal(changes, h.Changes);
    }

    [Fact]
    public void Settings_changes_enable_auto_switch_and_arm_auto_accept()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        h.Say("r1", "AAA", "[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy");
        h.Event(ChatUri, null, "Create");
        Assert.Empty(Posts(lcu));

        // Turned on: a post from then on moves me.
        h.Settings = h.Settings with { AutoSwitch = true };
        h.Hub.SettingsChanged();
        h.Say("r1", "BBB", "[Team 1] 1. Bo 2. Ann", "[Team 2] 1. Cy 2. Me");
        h.Event(ChatUri, null, "Create");
        Assert.Equal([Team2Path], Posts(lcu));

        // Auto accept turned on during a ready check arms it.
        h.Phase("ReadyCheck");
        Assert.False(h.Hub.Snapshot.Ready.AutoAcceptPending);
        h.Settings = h.Settings with { AutoAccept = true };
        h.Hub.SettingsChanged();
        Assert.True(h.Hub.Snapshot.Ready.AutoAcceptPending);
        h.Clock.Advance(TimeSpan.FromSeconds(1)); // random() is 0: a 1 s wait
        Assert.Equal([Team2Path, AcceptPath], Posts(lcu));

        // A new connection's tools follow the settings at once.
        h.Disconnect();
        var next = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        h.Say("r2", "CCC", "[Team 1] 1. Ann 2. Cy", "[Team 2] 1. Bo 2. Me");
        h.Event(ChatUri, null, "Create");
        Assert.Equal([Team2Path], Posts(next));
    }

    [Fact]
    public async Task Commands_without_a_connection_do_nothing()
    {
        using var h = new Harness();
        await AssertIdleAsync(h);
        Assert.Equal(0, h.Changes);

        // Nor after the connection is gone: nothing reaches its client.
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        h.Disconnect();
        var calls = lcu.Calls.Count;
        await AssertIdleAsync(h);
        h.Hub.SettingsChanged();
        Assert.Equal(calls, lcu.Calls.Count);
    }

    private static async Task AssertIdleAsync(Harness h)
    {
        await h.Hub.ShuffleAsync();
        Assert.Equal(SendNote.None, await h.Hub.ConfirmAsync());
        h.Hub.Cancel();
        Assert.False(await h.Hub.SwitchAsync());
        Assert.False(await h.Hub.DeclineAsync());
        Assert.False(await h.Hub.SwapAsync(64));
        Assert.Null(await h.Hub.IconAsync(64));
        h.Hub.SettingsChanged();
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
    }

    [Fact]
    public async Task Commands_reach_the_tools_of_the_current_connection()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        await h.Hub.ShuffleAsync();
        Assert.NotNull(h.Hub.Snapshot.Lobby.Preview);
        h.Hub.Cancel();
        Assert.Null(h.Hub.Snapshot.Lobby.Preview);
        await h.Hub.ShuffleAsync();
        Assert.Equal(SendNote.Sent, await h.Hub.ConfirmAsync());
        Assert.Equal(2, Posts(lcu).Count(p => p == LcuPaths.Messages(ConversationId)));

        h.Say("r1", "AAA", "[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy");
        h.Event(ChatUri, null, "Create");
        Assert.True(await h.Hub.SwitchAsync());
        Assert.Contains(Team2Path, Posts(lcu));

        h.Phase("ReadyCheck");
        Assert.True(await h.Hub.DeclineAsync());
        Assert.Contains(DeclinePath, Posts(lcu));

        h.Phase("ChampSelect");
        h.Event(LcuPaths.ChampSelectSession, BenchOf(64));
        Assert.True(await h.Hub.SwapAsync(64));
        Assert.False(await h.Hub.SwapAsync(75));
        Assert.Equal([LcuPaths.BenchSwap(64)], Posts(lcu).Where(p => p.Contains("/bench/swap/", StringComparison.Ordinal)));
        Assert.Equal(new byte[] { 1, 2, 3 }, await h.Hub.IconAsync(64));
    }

    private static object GameflowSession(string mode) => new { gameData = new { queue = new { gameMode = mode } } };

    private static int ModeReads(FakeLcu lcu) => lcu.Calls.Count(c => c.Method == HttpMethod.Get && c.Path == LcuPaths.GameflowSession);

    [Fact]
    public void Champ_select_in_mayhem_marks_the_snapshot()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        lcu.Get(LcuPaths.GameflowSession, GameflowSession("KIWI"));
        h.Phase("Lobby");
        Assert.Equal(0, ModeReads(lcu));
        Assert.False(h.Hub.Snapshot.Mayhem);

        var changes = h.Changes;
        h.Phase("ChampSelect");
        Assert.Equal(1, ModeReads(lcu));
        Assert.True(h.Hub.Snapshot.Mayhem);
        Assert.True(h.Changes > changes);

        // Another ARAM mode, and a client that does not answer: no Mayhem.
        foreach (var (status, body) in new[] { (200, GameflowSession("ARAM")), (404, (object)new { }), (200, (object)new { gameData = new { } }) })
        {
            h.Phase("Lobby");
            lcu.Get(LcuPaths.GameflowSession, body, status);
            h.Phase("ChampSelect");
            Assert.False(h.Hub.Snapshot.Mayhem);
        }
    }

    [Fact]
    public void Leaving_champ_select_clears_mayhem()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        lcu.Get(LcuPaths.GameflowSession, GameflowSession("KIWI"));
        h.Phase("ChampSelect");
        Assert.True(h.Hub.Snapshot.Mayhem);
        h.Phase("InProgress");
        Assert.False(h.Hub.Snapshot.Mayhem);
    }

    [Fact]
    public void The_mode_is_read_once_per_champ_select()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        lcu.Get(LcuPaths.GameflowSession, GameflowSession("KIWI"));
        h.Phase("ChampSelect");
        h.Phase("ChampSelect");   // the connect poll repeats the phase
        Assert.Equal(1, ModeReads(lcu));
        h.Phase("None");
        h.Phase("ChampSelect");
        Assert.Equal(2, ModeReads(lcu));
    }

    [Fact]
    public void A_mode_answer_that_lands_after_champ_select_is_dropped()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        var answer = new TaskCompletionSource<LcuResponse>();
        lcu.Route(HttpMethod.Get, LcuPaths.GameflowSession, _ => answer.Task);
        h.Phase("ChampSelect");
        h.Phase("InProgress");
        var changes = h.Changes;
        answer.SetResult(new LcuResponse(200, FakeLcu.Json(GameflowSession("KIWI"))));
        Assert.False(h.Hub.Snapshot.Mayhem);
        Assert.Equal(changes, h.Changes);

        // Nor does an answer for a connection that is gone.
        var next = new TaskCompletionSource<LcuResponse>();
        lcu.Route(HttpMethod.Get, LcuPaths.GameflowSession, _ => next.Task);
        h.Phase("ChampSelect");
        h.Disconnect();
        var fresh = h.Connect();
        h.Phase("Lobby");
        next.SetResult(new LcuResponse(200, FakeLcu.Json(GameflowSession("KIWI"))));
        Assert.False(h.Hub.Snapshot.Mayhem);
        Assert.Equal(0, ModeReads(fresh));
    }

    [Fact]
    public void A_mode_answer_from_an_earlier_champ_select_does_not_mark_the_next_one()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        var first = new TaskCompletionSource<LcuResponse>();
        lcu.Route(HttpMethod.Get, LcuPaths.GameflowSession, _ => first.Task);
        h.Phase("ChampSelect");
        h.Phase("Lobby");
        lcu.Get(LcuPaths.GameflowSession, GameflowSession("ARAM"));
        h.Phase("ChampSelect");
        Assert.False(h.Hub.Snapshot.Mayhem);

        // The first champion select's answer lands during the second one.
        first.SetResult(new LcuResponse(200, FakeLcu.Json(GameflowSession("KIWI"))));
        Assert.False(h.Hub.Snapshot.Mayhem);
    }

    [Fact]
    public void Champion_names_load_once_per_connection_and_raise_changed()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        var summary = new TaskCompletionSource<LcuResponse>();
        lcu.Route(HttpMethod.Get, LcuPaths.ChampionSummary, _ => summary.Task);
        static int SummaryReads(FakeLcu lcu) => lcu.Calls.Count(c => c.Path == LcuPaths.ChampionSummary);

        h.Phase("Lobby");
        Assert.Equal(0, SummaryReads(lcu));
        h.Phase("ChampSelect");
        Assert.Equal(1, SummaryReads(lcu));
        var changes = h.Changes;
        summary.SetResult(new LcuResponse(200, FakeLcu.Json(new object[] { new { id = -1, name = "None" }, new { id = 64, name = "Lee Sin" } })));
        Assert.Equal(changes + 1, h.Changes);
        Assert.Equal("Lee Sin", Assert.Single(h.Hub.Snapshot.ChampionNames).Value);

        // Champion select again on the same connection: no second read.
        h.Phase("Lobby");
        h.Phase("ChampSelect");
        Assert.Equal(1, SummaryReads(lcu));

        // A new connection reads them again; a read that ends after its connection is gone raises nothing.
        h.Disconnect();
        var next = h.Connect();
        var late = new TaskCompletionSource<LcuResponse>();
        next.Route(HttpMethod.Get, LcuPaths.ChampionSummary, _ => late.Task);
        h.Phase("ChampSelect");
        Assert.Equal(1, SummaryReads(next));
        h.Disconnect();
        changes = h.Changes;
        late.SetResult(new LcuResponse(200, FakeLcu.Json(new object[] { new { id = 64, name = "Lee Sin" } })));
        Assert.Equal(changes, h.Changes);
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
    }

    [Fact]
    public void A_champion_name_load_without_names_is_tried_again_at_the_next_champ_select()
    {
        using var h = new Harness();
        var lcu = h.Connect();
        static int SummaryReads(FakeLcu lcu) => lcu.Calls.Count(c => c.Path == LcuPaths.ChampionSummary);

        // The client has no champion summary yet (404): no names.
        h.Phase("ChampSelect");
        Assert.Equal(1, SummaryReads(lcu));
        Assert.Empty(h.Hub.Snapshot.ChampionNames);

        lcu.Get(LcuPaths.ChampionSummary, new object[] { new { id = 64, name = "Lee Sin" } });
        h.Phase("Lobby");
        h.Phase("ChampSelect");
        Assert.Equal(2, SummaryReads(lcu));
        Assert.Equal("Lee Sin", Assert.Single(h.Hub.Snapshot.ChampionNames).Value);

        // Loaded once, they are not read again on this connection.
        h.Phase("Lobby");
        h.Phase("ChampSelect");
        Assert.Equal(2, SummaryReads(lcu));
    }

    [Fact]
    public void A_throwing_listener_is_logged_and_never_escapes()
    {
        using var h = new Harness();
        h.Hub.Changed += () => throw new InvalidOperationException();
        h.Hub.Prompt += _ => throw new InvalidOperationException();
        h.Connect();
        // The ready check tool raises its change without a guard of its own.
        h.Phase("ReadyCheck");
        Assert.True(h.Hub.Snapshot.Ready.Active);
        h.Phase("Lobby");
        h.Lobby(["me", "b1"], ["r1", "r2"]);
        h.Say("r1", "AAA", "[Team 1] 1. Ann 2. Bo", "[Team 2] 1. Me 2. Cy");
        h.Event(ChatUri, null, "Create");
        Assert.Equal([Side.Red], h.Prompts);
        Assert.Contains("lobby hub: change listener failed (InvalidOperationException)", h.Logs);
        Assert.Contains("lobby hub: prompt listener failed (InvalidOperationException)", h.Logs);
        h.Disconnect();
        Assert.Same(HubSnapshot.Disconnected, h.Hub.Snapshot);
    }
}
