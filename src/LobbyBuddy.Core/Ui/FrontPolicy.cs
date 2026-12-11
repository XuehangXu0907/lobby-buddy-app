using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Lcu;
using LobbyBuddy.Core.Lobby;

namespace LobbyBuddy.Core.Ui;

/// <summary>When the window should jump to the front: a ready check, or an ARAM champion select.</summary>
public static class FrontPolicy
{
    /// <summary>
    /// Null while champion select has not been read yet: whether it is ARAM is not known, so the window stays as it is.
    /// The phase often comes before the session, and a ready check followed by a release and a raise again would hide the
    /// window and show it once per game.
    /// </summary>
    public static bool? Wanted(Settings settings, HubSnapshot hub)
    {
        if (!settings.BringToFront || hub.Link == LinkState.Disconnected) return false;
        if (hub.Phase == "ReadyCheck") return true;
        if (hub.Phase != "ChampSelect") return false;
        return hub.Bench.SessionRead ? hub.Bench.Aram : null;
    }
}

public enum FrontAction { None, Raise, Release, ReleaseAndHide }

/// <summary>
/// Turns "wanted" going on and off into one raise and one release; a window that was hidden is hidden again. Null
/// ("not known yet") keeps it as it is. A ready check and the ARAM champion select after it are one raise, with no
/// release in between; a window the user closed or minimised during the ready check is raised again for the select.
/// </summary>
public sealed class FrontTracker
{
    private bool _raised;
    private bool _wasHidden;
    private string? _reason;

    /// <summary>The user opened the window (from the tray): the release at the end of a raise does not hide it.</summary>
    public void UserShowed() => _wasHidden = false;

    /// <param name="known">What <see cref="FrontPolicy.Wanted"/> says: wanted, not wanted, or null for not known yet.</param>
    /// <param name="windowVisible">The window is shown (minimised counts as shown).</param>
    /// <param name="windowMinimized">The window is minimised.</param>
    /// <param name="reason">
    /// What the window is wanted for: the phase. While raised, a new reason brings back a window the user closed or
    /// minimised; within one reason the user's choice stands.
    /// </param>
    public FrontAction Update(bool? known, bool windowVisible, bool windowMinimized = false, string? reason = null)
    {
        if (known is not { } wanted) return FrontAction.None;
        if (wanted && _raised)
        {
            if (reason == _reason) return FrontAction.None;
            _reason = reason;
            if (windowVisible && !windowMinimized) return FrontAction.None;   // still up: no second raise
            _wasHidden |= !windowVisible;                                     // closed: hidden again at the end
            return FrontAction.Raise;
        }
        if (wanted == _raised) return FrontAction.None;
        _raised = wanted;
        if (wanted)
        {
            _wasHidden = !windowVisible;
            _reason = reason;
            return FrontAction.Raise;
        }
        return _wasHidden ? FrontAction.ReleaseAndHide : FrontAction.Release;
    }
}
