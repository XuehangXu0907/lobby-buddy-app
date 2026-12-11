using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Overlay;

/// <summary>
/// Passes labels from the capture thread to the overlay window on the UI thread (<paramref name="ui"/>). Each
/// overlay Show renders a full-client bitmap, so it is posted only when the labels, layout, language or client
/// rectangle changed, and Hide only when something is shown.
/// </summary>
public sealed class OverlaySink(
    SynchronizationContext ui,
    Func<Lang> lang,
    Action<Rect, int, IReadOnlyList<LabelTexts?>, Lang> show,
    Action hide) : ILabelSink
{
    private readonly object _gate = new();
    private Rect _target;
    private bool _enabled;
    private bool _shown;
    private Rect _shownRect;
    private int _shownLayout;
    private Lang _shownLang;
    private IReadOnlyList<LabelTexts?> _shownLabels = [];

    /// <summary>Where the game's client area is and whether labels may be drawn there now (the overlay policy).</summary>
    public void SetTarget(Rect clientOnScreen, bool enabled)
    {
        lock (_gate)
        {
            _target = clientOnScreen;
            _enabled = enabled;
            if (!enabled) HideLocked();
            else if (_shown && _shownRect != clientOnScreen) Present(_shownLayout, _shownLabels); // window moved or resized
        }
    }

    public void Show(int layout, IReadOnlyList<LabelTexts?> labels)
    {
        lock (_gate)
        {
            if (!_enabled)
            {
                HideLocked();
                return;
            }
            if (_shown && layout == _shownLayout && _target == _shownRect && lang() == _shownLang && labels.SequenceEqual(_shownLabels))
                return;
            Present(layout, labels);
        }
    }

    public void Hide()
    {
        lock (_gate) HideLocked();
    }

    private void Present(int layout, IReadOnlyList<LabelTexts?> labels)
    {
        var rect = _target;
        var language = lang();
        var copy = labels.ToArray();
        _shown = true;
        _shownRect = rect;
        _shownLayout = layout;
        _shownLang = language;
        _shownLabels = copy;
        Post(() => show(rect, layout, copy, language));
    }

    private void HideLocked()
    {
        if (!_shown) return;
        _shown = false;
        _shownLabels = [];
        Post(hide);
    }

    // Errors inside the posted work surface on the UI thread (Application.ThreadException).
    private void Post(Action action)
    {
        try { ui.Post(_ => action(), null); }
        catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException) { } // the UI thread is shutting down
    }
}
