using System.Text;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Tests.Lcu;

namespace LobbyBuddy.Core.Tests.Lobby;

public sealed class BenchToolTests
{
    private static JsonNode Session(string json) => JsonNode.Parse(json)!;

    [Fact]
    public void Bench_reads_either_field_and_only_when_bench_is_enabled()
    {
        var withObjects = BenchTool.Read(Session("""{"benchEnabled":true,"benchChampions":[{"championId":11},{"championId":22}]}"""));
        Assert.True(withObjects.Aram);
        Assert.True(withObjects.SessionRead);
        Assert.Equal([11, 22], withObjects.ChampionIds);

        var withIds = BenchTool.Read(Session("""{"benchEnabled":true,"benchChampionIds":[3,4]}"""));
        Assert.Equal([3, 4], withIds.ChampionIds);

        var empty = BenchTool.Read(Session("""{"benchEnabled":true}"""));
        Assert.True(empty.Aram);
        Assert.Empty(empty.ChampionIds);

        foreach (var json in new[]
        {
            """{"benchEnabled":false,"benchChampionIds":[3]}""",
            """{"benchChampionIds":[3]}""",
            """{"benchEnabled":"true","benchChampionIds":[3]}""",
        })
        {
            var state = BenchTool.Read(Session(json));
            Assert.False(state.Aram);
            Assert.Empty(state.ChampionIds);
            Assert.True(state.SessionRead);   // read: this champion select has no bench
        }

        Assert.Equal(BenchState.None, BenchTool.Read(null));
        Assert.False(BenchState.None.Aram);
        Assert.False(BenchState.None.SessionRead);
    }

    [Fact]
    public void Read_takes_the_own_champion_from_my_team_by_cell()
    {
        var mine = BenchTool.Read(Session("""{"benchEnabled":true,"localPlayerCellId":2,"myTeam":[{"cellId":1,"championId":7},{"cellId":2,"championId":99}]}"""));
        Assert.Equal(99, mine.OwnChampionId);

        foreach (var json in new[]
        {
            """{"benchEnabled":true,"localPlayerCellId":5,"myTeam":[{"cellId":2,"championId":99}]}""",
            """{"benchEnabled":true,"myTeam":[{"cellId":2,"championId":99}]}""",
            """{"benchEnabled":true,"localPlayerCellId":2,"myTeam":[{"cellId":2,"championId":0}]}""",
            """{"benchEnabled":true,"localPlayerCellId":2,"myTeam":[{"cellId":2,"championId":"99"}]}""",
            """{"benchEnabled":true,"localPlayerCellId":2,"myTeam":{"cellId":2}}""",
        })
        {
            Assert.Equal(0, BenchTool.Read(Session(json)).OwnChampionId);
        }

        // Outside ARAM the own champion is read too; the window only uses it with a bench.
        Assert.Equal(99, BenchTool.Read(Session("""{"localPlayerCellId":2,"myTeam":[{"cellId":2,"championId":99}]}""")).OwnChampionId);
    }

    [Fact]
    public void A_swap_that_changes_only_the_own_champion_raises_a_change()
    {
        var tool = new BenchTool(new FakeLcu());
        var changes = 0;
        tool.Changed += () => changes++;
        tool.OnSession(Session("""{"benchEnabled":true,"benchChampionIds":[3],"localPlayerCellId":0,"myTeam":[{"cellId":0,"championId":7}]}"""));
        Assert.Equal(1, changes);

        tool.OnSession(Session("""{"benchEnabled":true,"benchChampionIds":[3],"localPlayerCellId":0,"myTeam":[{"cellId":0,"championId":7}]}"""));
        Assert.Equal(1, changes);

        tool.OnSession(Session("""{"benchEnabled":true,"benchChampionIds":[3],"localPlayerCellId":0,"myTeam":[{"cellId":0,"championId":8}]}"""));
        Assert.Equal(2, changes);
        Assert.Equal(8, tool.State.OwnChampionId);
    }

    [Fact]
    public void The_bench_says_when_a_session_was_read_and_is_cleared_at_each_phase_outside_champion_select()
    {
        var tool = new BenchTool(new FakeLcu());
        var changes = 0;
        tool.Changed += () => changes++;
        const string Aram = """{"benchEnabled":true,"benchChampions":[{"championId":11}]}""";
        Assert.False(tool.State.SessionRead);

        // The phase comes before the session: not read yet.
        tool.OnPhase("ChampSelect");
        Assert.False(tool.State.SessionRead);
        tool.OnSession(Session("""{"benchEnabled":false}"""));
        Assert.True(tool.State.SessionRead);
        Assert.False(tool.State.Aram);
        tool.OnSession(Session(Aram));
        Assert.True(tool.State.Aram);

        // The game starts before the session's Delete arrives: the bench is cleared at once, and only once.
        changes = 0;
        tool.OnPhase("GameStart");
        Assert.Equal(BenchState.None, tool.State);
        Assert.Equal(1, changes);
        tool.OnPhase("InProgress");
        Assert.Equal(1, changes);

        // A stale session read after that (a late update, its Delete never seen) lasts only until the next phase change,
        // so it never counts for the next champion select.
        tool.OnSession(Session(Aram));
        Assert.True(tool.State.SessionRead);
        foreach (var phase in new[] { "EndOfGame", "Lobby", "ChampSelect" }) tool.OnPhase(phase);
        Assert.Equal(BenchState.None, tool.State);

        // A session read before its phase (during the ready check) counts for the champion select that follows.
        tool.OnPhase("ReadyCheck");
        tool.OnSession(Session("""{"benchEnabled":true,"benchChampionIds":[22]}"""));
        tool.OnPhase("ChampSelect");
        tool.OnPhase("ChampSelect");
        Assert.True(tool.State.SessionRead);
        Assert.Equal([22], tool.State.ChampionIds);

        // A Delete is no session.
        tool.OnSession(null);
        Assert.False(tool.State.SessionRead);
    }

    [Fact]
    public async Task Swap_posts_for_a_bench_champion_only_and_flags_a_failure()
    {
        var lcu = new FakeLcu();
        lcu.Post(LcuPaths.BenchSwap(11));
        lcu.Post(LcuPaths.BenchSwap(22), 500);
        var log = new List<string>();
        var tool = new BenchTool(lcu, log.Add);
        var changes = 0;
        tool.Changed += () => changes++;

        Assert.False(await tool.SwapAsync(11, CancellationToken.None)); // no session yet
        Assert.Empty(lcu.Calls);

        tool.OnSession(Session("""{"benchEnabled":true,"benchChampions":[{"championId":11},{"championId":22}]}"""));
        Assert.True(changes > 0);
        Assert.False(await tool.SwapAsync(99, CancellationToken.None)); // not on the bench
        Assert.Empty(lcu.Calls);

        Assert.True(await tool.SwapAsync(11, CancellationToken.None));
        Assert.Single(lcu.Calls);
        Assert.False(tool.State.SwapFailed);
        Assert.Contains("bench swap 11", log);

        Assert.False(await tool.SwapAsync(22, CancellationToken.None));
        Assert.True(tool.State.SwapFailed);
        Assert.Contains(log, l => l.Contains("bench swap 22") && l.Contains("failed") && l.Contains("500"));

        tool.OnSession(Session("""{"benchEnabled":true,"benchChampions":[{"championId":22}]}"""));
        Assert.False(tool.State.SwapFailed); // a new session clears it

        tool.OnSession(null); // champion select ended
        Assert.Equal(BenchState.None, tool.State);
        Assert.False(await tool.SwapAsync(22, CancellationToken.None));

        tool.OnSession(Session("""{"benchEnabled":true,"benchChampionIds":[11]}"""));
        lcu.Down = true;
        Assert.False(await tool.SwapAsync(11, CancellationToken.None)); // never throws
        Assert.True(tool.State.SwapFailed);
    }

    [Fact]
    public async Task Catalog_names_champions_and_reads_each_icon_once()
    {
        var lcu = new FakeLcu();
        lcu.Get(LcuPaths.ChampionSummary, new object[]
        {
            new { id = -1, name = "None" }, new { id = 0, name = "Zero" },
            new { id = 1, name = "Annie" }, new { id = 266, name = "Aatrox" },
        });
        var icons = 0;
        lcu.Route(HttpMethod.Get, LcuPaths.ChampionIcon(1), _ =>
        {
            icons++;
            return Task.FromResult(new LcuResponse(200, [1, 2, 3]));
        });
        var catalog = new ChampionCatalog(lcu);
        Assert.Empty(catalog.Names);

        await catalog.LoadAsync(CancellationToken.None);
        Assert.Equal(2, catalog.Names.Count);
        Assert.Equal("Annie", catalog.Names[1]);
        Assert.Equal("Aatrox", catalog.Names[266]);

        Assert.Equal([1, 2, 3], await catalog.IconAsync(1, CancellationToken.None));
        Assert.Equal([1, 2, 3], await catalog.IconAsync(1, CancellationToken.None));
        Assert.Equal(1, icons);

        Assert.Null(await catalog.IconAsync(266, CancellationToken.None)); // 404, not cached
        Assert.Null(await catalog.IconAsync(266, CancellationToken.None));
        Assert.Equal(2, lcu.Calls.Count(c => c.Path == LcuPaths.ChampionIcon(266)));

        lcu.Down = true;
        await catalog.LoadAsync(CancellationToken.None); // never throws, keeps the names
        Assert.Equal(2, catalog.Names.Count);
        Assert.Null(await catalog.IconAsync(5, CancellationToken.None));
    }

    [Fact]
    public async Task A_swap_failure_lasts_through_session_updates_until_the_bench_changes_or_the_session_ends()
    {
        var lcu = new FakeLcu();
        lcu.Post(LcuPaths.BenchSwap(22), 500);
        var tool = new BenchTool(lcu);
        const string Same = """{"benchEnabled":true,"benchChampions":[{"championId":22}]}""";
        tool.OnSession(Session(Same));
        await tool.SwapAsync(22, CancellationToken.None);
        Assert.True(tool.State.SwapFailed);
        tool.OnSession(Session(Same)); // the client's periodic update
        Assert.True(tool.State.SwapFailed);
        tool.OnSession(Session("""{"benchEnabled":true,"benchChampions":[{"championId":33}]}"""));
        Assert.False(tool.State.SwapFailed);
    }

    [Fact]
    public async Task A_swap_that_ends_after_the_session_does_not_flag_a_failure()
    {
        var lcu = new FakeLcu();
        var tool = new BenchTool(lcu);
        tool.OnSession(Session("""{"benchEnabled":true,"benchChampions":[{"championId":22}]}"""));
        lcu.Route(HttpMethod.Post, LcuPaths.BenchSwap(22), _ =>
        {
            tool.OnSession(null); // champion select ends during the swap
            return Task.FromResult(new LcuResponse(500, []));
        });
        Assert.False(await tool.SwapAsync(22, CancellationToken.None));
        Assert.Equal(BenchState.None, tool.State);
    }
}
