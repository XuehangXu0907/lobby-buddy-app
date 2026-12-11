using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;
using LobbyBuddy.Core.Ui;

namespace LobbyBuddy.Core.Tests.Ui;

public class FrontPolicyTests
{
    /// <param name="read">Whether the champion-select session was read; a snapshot built from a session was.</param>
    private static HubSnapshot Hub(string? phase, bool aram = false, LinkState link = LinkState.Socket, bool read = true)
        => new(link, phase, LobbyState.None, new ReadyState(false, "None", false),
            read ? new BenchState(aram, [], false) : BenchState.None, new Dictionary<int, string>());

    /// <summary>
    /// The policy and the tracker over a window that a raise shows (and restores) and a hide hides. A test plays the
    /// user: it closes or minimises the window by setting <see cref="Visible"/> or <see cref="Minimized"/>.
    /// </summary>
    private sealed class Front(Settings settings)
    {
        private readonly FrontTracker _tracker = new();

        public bool Visible { get; set; }
        public bool Minimized { get; set; }

        public FrontAction See(HubSnapshot hub)
        {
            var action = _tracker.Update(FrontPolicy.Wanted(settings, hub), Visible, Minimized, hub.Phase);
            if (action == FrontAction.Raise) (Visible, Minimized) = (true, false);
            if (action == FrontAction.ReleaseAndHide) Visible = false;
            return action;
        }

        /// <summary>The user opens the window from the tray.</summary>
        public void OpenFromTray()
        {
            _tracker.UserShowed();
            (Visible, Minimized) = (true, false);
        }
    }

    private static List<FrontAction> Track(Settings settings, params HubSnapshot[] steps)
    {
        var front = new Front(settings);
        return [.. steps.Select(front.See)];
    }

    [Fact]
    public void Front_policy_wants_ready_check_and_aram_select_only_when_enabled_and_connected()
    {
        var on = new Settings(BringToFront: true);
        Assert.True(FrontPolicy.Wanted(on, Hub("ReadyCheck")));
        Assert.True(FrontPolicy.Wanted(on, Hub("ChampSelect", aram: true)));
        Assert.True(FrontPolicy.Wanted(on, Hub("ReadyCheck", link: LinkState.Polling)));
        Assert.False(FrontPolicy.Wanted(on, Hub("ChampSelect", aram: false)));
        Assert.False(FrontPolicy.Wanted(on, Hub("Lobby", aram: true)));
        Assert.False(FrontPolicy.Wanted(on, Hub(null)));
        Assert.False(FrontPolicy.Wanted(on, Hub("ReadyCheck", link: LinkState.Disconnected)));
        Assert.False(FrontPolicy.Wanted(new Settings(BringToFront: false), Hub("ReadyCheck")));
    }

    [Fact]
    public void Champion_select_keeps_the_front_as_it_is_until_its_session_is_read()
    {
        var on = new Settings();
        Assert.Null(FrontPolicy.Wanted(on, Hub("ChampSelect", read: false)));
        Assert.False(FrontPolicy.Wanted(new Settings(BringToFront: false), Hub("ChampSelect", read: false)));
        Assert.False(FrontPolicy.Wanted(on, Hub("ChampSelect", read: false, link: LinkState.Disconnected)));
        Assert.False(FrontPolicy.Wanted(on, Hub("InProgress", read: false)));

        // Ready check, champion select before its session, the ARAM session, the game: one raise, one release.
        Assert.Equal([FrontAction.Raise, FrontAction.None, FrontAction.None, FrontAction.ReleaseAndHide],
            Track(on, Hub("ReadyCheck"), Hub("ChampSelect", read: false), Hub("ChampSelect", aram: true), Hub("InProgress")));
        // A session without a bench releases once it is read.
        Assert.Equal([FrontAction.Raise, FrontAction.None, FrontAction.ReleaseAndHide],
            Track(on, Hub("ReadyCheck"), Hub("ChampSelect", read: false), Hub("ChampSelect", aram: false)));
        // Leaving before the session came (a dodge) releases too.
        Assert.Equal([FrontAction.Raise, FrontAction.None, FrontAction.ReleaseAndHide],
            Track(on, Hub("ReadyCheck"), Hub("ChampSelect", read: false), Hub("Lobby", read: false)));
        // Without a ready check (a custom game) nothing is raised before the ARAM session.
        Assert.Equal([FrontAction.None, FrontAction.Raise],
            Track(on, Hub("ChampSelect", read: false), Hub("ChampSelect", aram: true)));
    }

    [Fact]
    public void A_window_the_user_closed_or_minimised_during_the_ready_check_comes_back_for_the_aram_champion_select()
    {
        var on = new Settings();

        // Hidden before, closed during the ready check: raised again once the ARAM session is read, hidden at the end.
        var closed = new Front(on);
        Assert.Equal(FrontAction.Raise, closed.See(Hub("ReadyCheck")));
        closed.Visible = false;
        Assert.Equal(FrontAction.None, closed.See(Hub("ReadyCheck")));                 // the same ready check: as the user left it
        Assert.Equal(FrontAction.None, closed.See(Hub("ChampSelect", read: false)));   // not known yet
        Assert.Equal(FrontAction.Raise, closed.See(Hub("ChampSelect", aram: true)));
        Assert.Equal(FrontAction.None, closed.See(Hub("ChampSelect", aram: true)));
        closed.Visible = false;
        Assert.Equal(FrontAction.None, closed.See(Hub("ChampSelect", aram: true)));    // closed again in the same select: stays closed
        Assert.Equal(FrontAction.ReleaseAndHide, closed.See(Hub("InProgress")));

        // Shown before, closed during the ready check: brought back, then hidden at the end as the user left it.
        var shut = new Front(on) { Visible = true };
        Assert.Equal(FrontAction.Raise, shut.See(Hub("ReadyCheck")));
        shut.Visible = false;
        Assert.Equal(FrontAction.Raise, shut.See(Hub("ChampSelect", aram: true)));
        Assert.Equal(FrontAction.ReleaseAndHide, shut.See(Hub("InProgress")));

        // Shown before, minimised during the ready check: restored by the raise, and only released at the end.
        var minimised = new Front(on) { Visible = true };
        Assert.Equal(FrontAction.Raise, minimised.See(Hub("ReadyCheck")));
        minimised.Minimized = true;
        Assert.Equal(FrontAction.None, minimised.See(Hub("ChampSelect", read: false)));
        Assert.Equal(FrontAction.Raise, minimised.See(Hub("ChampSelect", aram: true)));
        Assert.Equal(FrontAction.Release, minimised.See(Hub("InProgress")));
    }

    [Fact]
    public void A_window_closed_during_the_ready_check_is_never_shown_for_a_champion_select_without_a_bench()
    {
        var front = new Front(new Settings());
        Assert.Equal(FrontAction.Raise, front.See(Hub("ReadyCheck")));
        front.Visible = false;
        Assert.Equal(FrontAction.None, front.See(Hub("ChampSelect", read: false)));
        Assert.Equal(FrontAction.ReleaseAndHide, front.See(Hub("ChampSelect", aram: false)));
        Assert.False(front.Visible);
    }

    [Fact]
    public void A_window_that_stays_up_is_not_raised_again_for_the_aram_champion_select()
    {
        var on = new Settings();
        // The phase first.
        Assert.Equal([FrontAction.Raise, FrontAction.None, FrontAction.None, FrontAction.ReleaseAndHide],
            Track(on, Hub("ReadyCheck"), Hub("ChampSelect", read: false), Hub("ChampSelect", aram: true), Hub("InProgress")));
        // The session first, read during the ready check.
        Assert.Equal([FrontAction.Raise, FrontAction.None, FrontAction.None, FrontAction.ReleaseAndHide],
            Track(on, Hub("ReadyCheck"), Hub("ReadyCheck", aram: true), Hub("ChampSelect", aram: true), Hub("InProgress")));
    }

    [Fact]
    public void A_window_the_user_opened_from_the_tray_during_a_raise_is_not_hidden_at_its_end()
    {
        var front = new Front(new Settings());
        Assert.Equal(FrontAction.Raise, front.See(Hub("ReadyCheck")));   // it was hidden
        front.OpenFromTray();
        Assert.Equal(FrontAction.Release, front.See(Hub("Lobby")));      // declined
        Assert.True(front.Visible);

        // Opened outside a raise, it changes nothing for the next one: a window hidden then is hidden again.
        var tracker = new FrontTracker();
        tracker.UserShowed();
        Assert.Equal(FrontAction.Raise, tracker.Update(true, false));
        Assert.Equal(FrontAction.ReleaseAndHide, tracker.Update(false, true));
    }

    [Fact]
    public void Front_tracker_raises_once_releases_and_hides_a_window_that_was_hidden()
    {
        var hidden = new FrontTracker();
        Assert.Equal(FrontAction.None, hidden.Update(false, false));
        Assert.Equal(FrontAction.Raise, hidden.Update(true, false));
        Assert.Equal(FrontAction.None, hidden.Update(true, true));   // now shown by the raise
        Assert.Equal(FrontAction.None, hidden.Update(true, false));  // user closed it meanwhile
        Assert.Equal(FrontAction.None, hidden.Update(null, true));   // not known yet: as it is
        Assert.Equal(FrontAction.ReleaseAndHide, hidden.Update(false, true));
        Assert.Equal(FrontAction.None, hidden.Update(false, false));
        Assert.Equal(FrontAction.None, hidden.Update(null, false));

        var shown = new FrontTracker();
        Assert.Equal(FrontAction.Raise, shown.Update(true, true));
        Assert.Equal(FrontAction.None, shown.Update(true, true));
        Assert.Equal(FrontAction.Release, shown.Update(false, true));
        Assert.Equal(FrontAction.None, shown.Update(false, true));
    }

    [Fact]
    public void Front_tracker_releases_when_the_client_closes_or_the_select_is_not_aram()
    {
        var settings = new Settings();
        var tracker = new FrontTracker();
        Assert.Equal(FrontAction.Raise, tracker.Update(FrontPolicy.Wanted(settings, Hub("ChampSelect", aram: true)), true));
        Assert.Equal(FrontAction.Release, tracker.Update(FrontPolicy.Wanted(settings, HubSnapshot.Disconnected), true));

        Assert.Equal(FrontAction.Raise, tracker.Update(FrontPolicy.Wanted(settings, Hub("ReadyCheck")), true));
        Assert.Equal(FrontAction.None, tracker.Update(FrontPolicy.Wanted(settings, Hub("ReadyCheck")), true));
        Assert.Equal(FrontAction.Release, tracker.Update(FrontPolicy.Wanted(settings, Hub("ChampSelect", aram: false)), true));
    }
}
