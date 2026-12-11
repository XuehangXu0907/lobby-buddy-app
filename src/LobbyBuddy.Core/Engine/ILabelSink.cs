namespace LobbyBuddy.Core.Engine;

/// <summary>
/// Receives the labels to draw over the card screen. <see cref="Show"/> and <see cref="Hide"/> come from the capture
/// thread, and <see cref="Hide"/> also from the game loop's thread at a game's end: implementations must be thread-safe.
/// </summary>
public interface ILabelSink
{
    /// <summary>Labels for the cards of <paramref name="layout"/>, one per slot (null where nothing is shown).</summary>
    void Show(int layout, IReadOnlyList<LabelTexts?> labels);

    void Hide();
}
