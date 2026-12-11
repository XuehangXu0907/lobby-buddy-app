namespace LobbyBuddy.Core.Screen;

/// <summary>
/// Decides from per-frame slot metrics and OCR name reads when the augment card screen is visible, when it
/// closes and which card was picked. Rules come from the Python spike (decide.py, gate.py), which found
/// 43 of 43 logged picks.
/// </summary>
public sealed class AugmentScreenTracker
{
    // Presence of a card: it has text or art, or it is playing the gold reroll animation.
    public const double PresentContent = 4.0;
    public const double PresentGold = 0.1;

    // Close detection (the frame where every card empties at once).
    public const int HeldFrames = 5;
    public const double CloseMinPrevContent = 15.0;
    public const double CloseDropRatio = 0.45;
    public const double CloseMaxContent = 6.5;

    // Name reads.
    public const double MinRatio = 0.75;
    public const double StableGold = 0.02;
    public static readonly TimeSpan NameWindow = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan GateFrom = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan GateTo = TimeSpan.FromSeconds(0.1);

    // Visibility. A layout shows once all but one of its names read, and its labels stay while the screen is up:
    // while some names wash out (a hovered card's glow), through a reroll that empties one card (only that card's
    // label goes), and under a cover where no name reads, the TAB scoreboard or a tooltip (the user chose to keep
    // them there on 2026-12-11; a TAB was held for 13 s). They go at a pick, when more than one card is empty (the
    // screen closed), after a gap in frames (the game was not in front, so the player may have picked) and after
    // CoverHold without any read. A layout must have read within VisibleLookback to take over the display.
    public static readonly TimeSpan VisibleLookback = TimeSpan.FromSeconds(0.5);
    public static readonly TimeSpan CoverHold = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan MaxFrameGap = TimeSpan.FromSeconds(1);

    private const int HistoryFrames = 7;
    private static readonly TimeSpan ReadHistory = TimeSpan.FromSeconds(2.5);
    // Frame times are doubles rounded to ticks; boundaries are compared with this slack.
    private static readonly TimeSpan Eps = TimeSpan.FromMilliseconds(10);
    private static readonly int[] Layouts = [3, 4];

    private sealed class LayoutState
    {
        public readonly List<(TimeSpan Time, SlotMetrics[] Slots)> Frames = [];
        public readonly List<(TimeSpan Time, int Slot, int Id, bool Stable)> Reads = [];
        public readonly List<(TimeSpan Time, int Good)> FrameReads = [];
        public int?[] ShowingIds = [];
        // A read that differs from the shown id waits here for a second, agreeing read on the next read frame.
        public int?[] PendingIds = [];
        public bool Active;
        public TimeSpan LastQualified = TimeSpan.MinValue;
        public TimeSpan LastSeen = TimeSpan.MinValue; // the last frame where a shown card still read
        public double LastFraction;
        public bool CardsNow;
    }

    private sealed record PendingClose(int Layout, TimeSpan Time, double[] Border, double GateFraction, int?[] Names);

    private readonly Dictionary<int, LayoutState> _state = Layouts.ToDictionary(l => l, _ => new LayoutState());
    private List<PendingClose> _pending = [];
    private TimeSpan? _lastFrame;
    private int? _shownLayout;

    public VisibleCards? Visible { get; private set; }

    public static bool CardsPresent(SlotMetrics[] slots) => slots.Length > 0 && slots.All(SlotPresent);

    private static bool SlotPresent(SlotMetrics s) => s.Content > PresentContent || s.Gold > PresentGold;

    /// <summary>True when the layout's cards were present in the last frame, so names are worth reading.</summary>
    public bool WantsNames(int layout) => _state.TryGetValue(layout, out var st) && st.CardsNow;

    public void Reset()
    {
        foreach (var st in _state.Values)
        {
            st.Frames.Clear(); st.Reads.Clear(); st.FrameReads.Clear();
            HideLayout(st);
            st.LastQualified = TimeSpan.MinValue; st.CardsNow = false;
        }
        _pending = [];
        _lastFrame = null;
        _shownLayout = null;
        Visible = null;
    }

    public IReadOnlyList<PickEvent> Push(FrameInput frame)
    {
        var events = new List<PickEvent>();
        if (_lastFrame is { } previous && frame.Time - previous > MaxFrameGap)
            foreach (var st in _state.Values) HideLayout(st);
        _lastFrame = frame.Time;

        // A close seen on the previous frame is decided now, with this frame's border as the second sample.
        if (_pending.Count > 0)
        {
            var pick = Decide(frame);
            _pending = [];
            if (pick != null)
            {
                events.Add(pick);
                var st = _state[pick.Layout];
                st.Reads.Clear(); st.FrameReads.Clear(); HideLayout(st);
                st.LastQualified = TimeSpan.MinValue;
            }
        }

        foreach (var layout in Layouts)
        {
            if (!frame.Metrics.TryGetValue(layout, out var slots)) continue;
            var st = _state[layout];

            // Close test uses the frames before this one.
            if (DetectClose(st, frame.Time, slots, layout) is { } close) _pending.Add(close);

            st.Frames.Add((frame.Time, slots));
            if (st.Frames.Count > HistoryFrames) st.Frames.RemoveAt(0);
            st.CardsNow = CardsPresent(slots);
            RecordReads(st, layout, frame, slots);
            UpdateVisibility(st, layout, frame, slots, events.Count > 0);
        }

        Visible = events.Count > 0 ? null : ChooseVisible(frame.Time);
        _shownLayout = Visible?.Layout;
        return events;
    }

    private PendingClose? DetectClose(LayoutState st, TimeSpan time, SlotMetrics[] now, int layout)
    {
        var prior = st.Frames;
        if (prior.Count < HeldFrames) return null;
        for (var k = prior.Count - HeldFrames; k < prior.Count; k++)
            if (!CardsPresent(prior[k].Slots)) return null;
        var before = prior[^1].Slots.Sum(s => s.Content);
        if (before <= CloseMinPrevContent) return null;
        if (now.Sum(s => s.Content) >= CloseDropRatio * before) return null;
        if (now.Max(s => s.Content) >= CloseMaxContent) return null;

        // Gate: the cards must have read as catalog names just before the close.
        var need = layout - 1;
        var gateBest = 0;
        foreach (var (t, good) in st.FrameReads)
            if (t >= time - GateFrom - Eps && t <= time - GateTo + Eps) gateBest = Math.Max(gateBest, good);
        if (gateBest < need) return null;

        // Name: the newest stable read per slot in the two seconds before the close.
        var names = new int?[layout];
        for (var slot = 0; slot < layout; slot++)
        {
            var read = st.Reads.Where(r => r.Slot == slot && r.Stable && r.Time >= time - NameWindow - Eps && r.Time < time - Eps)
                               .OrderByDescending(r => r.Time).Cast<(TimeSpan Time, int Slot, int Id, bool Stable)?>().FirstOrDefault();
            names[slot] = read?.Id;
        }
        return new PendingClose(layout, time, now.Select(s => s.Border).ToArray(), (double)gateBest / layout, names);
    }

    private PickEvent? Decide(FrameInput next)
    {
        // Both layouts closing on one frame is one screen: keep the layout that read its cards better.
        var best = _pending.OrderByDescending(p => p.GateFraction).ThenBy(p => p.Layout).First();
        var border = best.Border;
        if (next.Metrics.TryGetValue(best.Layout, out var after) && after.Length == border.Length)
            border = border.Select((b, i) => (b + after[i].Border) / 2).ToArray();
        var slot = 0;
        for (var i = 1; i < border.Length; i++) if (border[i] > border[slot]) slot = i;
        return best.Names[slot] is { } id ? new PickEvent(best.Time, best.Layout, slot, id) : null;
    }

    private static void RecordReads(LayoutState st, int layout, FrameInput frame, SlotMetrics[] slots)
    {
        var horizon = frame.Time - ReadHistory;
        st.Reads.RemoveAll(r => r.Time < horizon);
        st.FrameReads.RemoveAll(r => r.Time < horizon);
        if (!frame.Names.TryGetValue(layout, out var names)) return;
        var good = 0;
        for (var slot = 0; slot < names.Length && slot < layout; slot++)
        {
            if (names[slot] is not { } read || read.Ratio < MinRatio) continue;
            good++;
            var stable = slot < slots.Length && slots[slot].Gold < StableGold;
            st.Reads.Add((frame.Time, slot, read.AugmentId, stable));
        }
        st.FrameReads.Add((frame.Time, good));
    }

    private static void UpdateVisibility(LayoutState st, int layout, FrameInput frame, SlotMetrics[] slots, bool picked)
    {
        if (picked || slots.Count(SlotPresent) < layout - 1)
        {
            HideLayout(st);
            return;
        }
        if (!st.CardsNow)
        {
            // One card is empty: a reroll. Only its label goes, so the new card's first read shows at once.
            if (!st.Active) { HideLayout(st); return; }
            for (var slot = 0; slot < layout && slot < slots.Length; slot++)
                if (!SlotPresent(slots[slot])) { st.ShowingIds[slot] = null; st.PendingIds[slot] = null; }
            return;
        }
        if (!frame.Names.TryGetValue(layout, out var names)) return; // no read this frame: neither a hit nor a miss

        var good = names.Take(layout).Count(n => n is { } r && r.Ratio >= MinRatio);
        if (good >= layout - 1 || (st.Active && good > 0))
        {
            if (!st.Active) { st.Active = true; st.ShowingIds = new int?[layout]; st.PendingIds = new int?[layout]; }
            for (var slot = 0; slot < layout; slot++)
                Show(st, slot, slot < names.Length && names[slot] is { } r && r.Ratio >= MinRatio ? r.AugmentId : null);
            st.LastSeen = frame.Time;
            if (good >= layout - 1)
            {
                st.LastQualified = frame.Time;
                st.LastFraction = (double)good / layout;
            }
        }
        // No name read: a cover. The labels stay (see Visibility).
    }

    private static void HideLayout(LayoutState st)
    {
        st.Active = false; st.ShowingIds = []; st.PendingIds = [];
        st.LastSeen = TimeSpan.MinValue;
    }

    // A slot's first read shows at once; a different id replaces it only after two agreeing reads in a row, so a
    // transient misread (a faded card) never flashes a wrong label. An unread slot breaks the run.
    private static void Show(LayoutState st, int slot, int? id)
    {
        if (id is null) { st.PendingIds[slot] = null; return; }
        if (st.ShowingIds[slot] is null || st.ShowingIds[slot] == id || st.PendingIds[slot] == id)
        {
            st.ShowingIds[slot] = id;
            st.PendingIds[slot] = null;
        }
        else
        {
            st.PendingIds[slot] = id;
        }
    }

    private VisibleCards? ChooseVisible(TimeSpan now)
    {
        int? best = null;
        foreach (var layout in Layouts)
        {
            var st = _state[layout];
            if (!st.Active || now - st.LastSeen > VisibleLookback + Eps) continue;
            if (best == null || st.LastFraction > _state[best.Value].LastFraction) best = layout; // tie keeps 3
        }
        // Nothing read lately: keep what was shown while its screen is still up.
        if (best == null && _shownLayout is { } shown && _state[shown].Active && now - _state[shown].LastSeen <= CoverHold + Eps)
            best = shown;
        return best is { } l ? new VisibleCards(l, _state[l].ShowingIds.ToArray()) : null;
    }
}
