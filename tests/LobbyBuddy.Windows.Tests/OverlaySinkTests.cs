using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.Windows.Tests;

public class OverlaySinkTests
{
    /// <summary>Runs posted work at once, as if the UI thread were idle.</summary>
    private sealed class InlineContext : SynchronizationContext
    {
        public override void Post(SendOrPostCallback d, object? state) => d(state);
    }

    private sealed class Overlay
    {
        public List<string> Calls { get; } = [];
        public void Show(Rect rect, int layout, IReadOnlyList<LabelTexts?> labels, Lang lang) => Calls.Add($"show {rect.X},{rect.Width} L{layout} {lang} {labels.Count}");
        public void Hide() => Calls.Add("hide");
    }

    private static readonly Rect Client = new(0, 0, 2560, 1440);

    private static LabelTexts?[] Labels(string line) =>
    [
        new LabelTexts(Badge.S, "S", line, LineKind.Synergy, true, "★ Best"),
        null,
        new LabelTexts(Badge.C, "C", null, null, false, "★ Best"),
    ];

    private static (OverlaySink Sink, Overlay Overlay, Action<Lang> ChangeLang) Create()
    {
        var overlay = new Overlay();
        var lang = Lang.En;
        var sink = new OverlaySink(new InlineContext(), () => lang, overlay.Show, overlay.Hide);
        return (sink, overlay, l => lang = l);
    }

    [Fact]
    public void Show_is_passed_on_only_when_something_changed()
    {
        var (sink, overlay, changeLang) = Create();
        sink.SetTarget(Client, enabled: true);

        sink.Show(3, Labels("2k games"));
        sink.Show(3, Labels("2k games")); // equal labels, new list
        Assert.Single(overlay.Calls);

        sink.Show(3, Labels("3k games"));
        sink.Show(4, Labels("3k games"));
        changeLang(Lang.Ko);
        sink.Show(4, Labels("3k games"));
        sink.SetTarget(Client with { X = 100 }, enabled: true); // the window moved: redraw there
        sink.SetTarget(Client with { X = 100 }, enabled: true);
        Assert.Equal(["show 0,2560 L3 En 3", "show 0,2560 L3 En 3", "show 0,2560 L4 En 3", "show 0,2560 L4 Ko 3", "show 100,2560 L4 Ko 3"],
            overlay.Calls);
    }

    [Fact]
    public void Hide_is_passed_on_only_when_labels_are_shown()
    {
        var (sink, overlay, _) = Create();
        sink.SetTarget(Client, enabled: true);
        sink.Hide();
        Assert.Empty(overlay.Calls);

        sink.Show(3, Labels("2k games"));
        sink.Hide();
        sink.Hide();
        Assert.Equal(["show 0,2560 L3 En 3", "hide"], overlay.Calls);
    }

    [Fact]
    public void A_disabled_target_hides_and_shows_nothing_until_enabled()
    {
        var (sink, overlay, _) = Create();
        sink.SetTarget(Client, enabled: true);
        sink.Show(3, Labels("2k games"));
        sink.SetTarget(Client, enabled: false);
        sink.Show(3, Labels("2k games"));
        Assert.Equal(["show 0,2560 L3 En 3", "hide"], overlay.Calls);

        sink.SetTarget(Client, enabled: true);
        sink.Show(3, Labels("2k games"));
        Assert.Equal(3, overlay.Calls.Count);
    }
}
