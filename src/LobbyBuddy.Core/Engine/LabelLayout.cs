using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Engine;

/// <summary>Label rectangles in client pixels (tab, star and line above the cards, clear of names and reroll buttons).</summary>
public static class LabelLayout
{
    public static IReadOnlyList<Rect> Tabs(ScreenMap map, int layout) => Map(map, layout, CardGeometry.TierTab);

    public static IReadOnlyList<Rect> Stars(ScreenMap map, int layout) => Map(map, layout, CardGeometry.Star);

    public static IReadOnlyList<Rect> Lines(ScreenMap map, int layout) => Map(map, layout, CardGeometry.LineArea);

    private static List<Rect> Map(ScreenMap map, int layout, Func<int, int, Rect> reference)
    {
        var list = new List<Rect>();
        for (var slot = 0; slot < CardGeometry.Centers(layout).Count; slot++)
            list.Add(map.ToSource(reference(layout, slot)));
        return list;
    }
}
