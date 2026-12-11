namespace LobbyBuddy.Core.Screen;

/// <summary>Augment card layout on the 1920x1080 reference screen.</summary>
public static class CardGeometry
{
    public const int RefWidth = 1920;
    public const int RefHeight = 1080;
    public const int CardTop = 194;
    public const int CardBottom = 718;
    public const int CardHalf = 162;
    public const int NameTop = 425;
    public const int NameBottom = 466;
    public const int NameHalf = 160;
    public const int InnerInsetY = 60;
    public const int InnerInsetX = 30;
    public const int BorderRing = 12;

    private static readonly int[] Three = [590, 960, 1330];
    private static readonly int[] Four = [405, 775, 1145, 1515];

    public static Rect RerollBand { get; } = new(0, 740, RefWidth, 50);

    /// <summary>Horizontal card centres for a 3 or 4 card screen.</summary>
    public static IReadOnlyList<int> Centers(int layout) => layout switch
    {
        3 => Three,
        4 => Four,
        _ => throw new ArgumentOutOfRangeException(nameof(layout), layout, "Layout must be 3 or 4."),
    };

    public static Rect Card(int layout, int slot)
    {
        var cx = Centers(layout)[slot];
        return new Rect(cx - CardHalf, CardTop, 2 * CardHalf, CardBottom - CardTop);
    }

    public static Rect Inner(int layout, int slot)
    {
        var c = Card(layout, slot);
        return new Rect(c.X + InnerInsetX, c.Y + InnerInsetY, c.Width - 2 * InnerInsetX, c.Height - 2 * InnerInsetY);
    }

    public static Rect NameStrip(int layout, int slot) =>
        new(Centers(layout)[slot] - NameHalf, NameTop, 2 * NameHalf, NameBottom - NameTop);

    /// <summary>Tier tab sitting on the card's top edge.</summary>
    public static Rect TierTab(int layout, int slot) => new(Centers(layout)[slot] - 27, 156, 54, 34);

    /// <summary>Area of the recommended star line above the tab.</summary>
    public static Rect Star(int layout, int slot) => new(Centers(layout)[slot] - 50, 130, 100, 24);

    /// <summary>Area of the synergy line to the right of the tab.</summary>
    public static Rect LineArea(int layout, int slot) => new(Centers(layout)[slot] + 33, 162, 300, 22);
}
