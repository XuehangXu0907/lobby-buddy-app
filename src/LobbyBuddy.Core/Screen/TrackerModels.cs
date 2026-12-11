namespace LobbyBuddy.Core.Screen;

/// <summary>One OCR name read: the catalog augment it matched and the match ratio.</summary>
public sealed record NameRead(int AugmentId, double Ratio);

/// <summary>
/// One captured frame. <paramref name="Metrics"/> holds layouts 3 and 4; <paramref name="Names"/> holds the
/// layouts whose names were read this frame (it may be empty), one entry per slot, null where unread.
/// </summary>
public sealed record FrameInput(
    TimeSpan Time,
    IReadOnlyDictionary<int, SlotMetrics[]> Metrics,
    IReadOnlyDictionary<int, NameRead?[]> Names);

/// <summary>The card screen currently on display: its layout and the augment read for each slot (null if unread).</summary>
public sealed record VisibleCards(int Layout, IReadOnlyList<int?> AugmentIds);

/// <summary>A pick: the card screen closed at <see cref="Time"/> and <see cref="Slot"/> was the card kept.</summary>
public sealed record PickEvent(TimeSpan Time, int Layout, int Slot, int AugmentId);
