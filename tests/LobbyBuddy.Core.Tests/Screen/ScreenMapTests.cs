using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Screen;

public class ScreenMapTests
{
    [Fact] public void Map_1080p_is_identity() => Assert.Equal(new Rect(428, 194, 324, 524), new ScreenMap(1920, 1080).ToSource(CardGeometry.Card(3, 0)));

    [Fact] public void Map_1440p_scales_by_height() => Assert.Equal(new Rect(570, 258, 432, 699), new ScreenMap(2560, 1440).ToSource(CardGeometry.Card(3, 0)));

    [Theory]
    [InlineData(2560, 1080)]
    [InlineData(3440, 1440)]
    [InlineData(1920, 1200)]
    [InlineData(1280, 720)]
    public void Cards_stay_centred_and_inside(int w, int h)
    {
        var m = new ScreenMap(w, h);
        foreach (var layout in new[] { 3, 4 })
            for (var slot = 0; slot < layout; slot++)
                Assert.True(new Rect(0, 0, w, h).Contains(m.ToSource(CardGeometry.Card(layout, slot))));
        var mid = m.ToSource(CardGeometry.Card(3, 1));
        Assert.InRange(mid.X + mid.Width / 2.0 - w / 2.0, -1, 1);
    }

    [Fact] public void Rect_helpers()
    {
        var a = new Rect(0, 0, 10, 10);
        Assert.True(a.IntersectsWith(new Rect(5, 5, 10, 10)));
        Assert.False(a.IntersectsWith(new Rect(10, 0, 5, 5)));
        Assert.True(a.Contains(new Rect(2, 2, 8, 8)));
        Assert.False(a.Contains(new Rect(2, 2, 9, 8)));
    }

    [Fact] public void Point_mapping_is_clamped()
    {
        var m = new ScreenMap(1920, 1080);
        Assert.Equal((1919, 1079), m.ToSource(5000, 5000));
        Assert.Equal((0, 0), m.ToSource(-5, -5));
    }
}
