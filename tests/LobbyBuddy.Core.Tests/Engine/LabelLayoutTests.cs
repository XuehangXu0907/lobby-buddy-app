using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Engine;

public class LabelLayoutTests
{
    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3440, 1440)]
    [InlineData(1280, 720)]
    [InlineData(2560, 1080)]
    [InlineData(1920, 1200)]
    public void Labels_avoid_cards_names_and_rerolls(int w, int h)
    {
        var map = new ScreenMap(w, h);
        var client = new Rect(0, 0, w, h);
        foreach (var layout in new[] { 3, 4 })
        {
            var tabs = LabelLayout.Tabs(map, layout);
            var stars = LabelLayout.Stars(map, layout);
            var lines = LabelLayout.Lines(map, layout);
            Assert.Equal(layout, tabs.Count);
            Assert.Equal(layout, stars.Count);
            Assert.Equal(layout, lines.Count);
            var reroll = map.ToSource(CardGeometry.RerollBand);
            var all = new List<Rect>();
            for (var slot = 0; slot < layout; slot++)
            {
                var card = map.ToSource(CardGeometry.Card(layout, slot));
                var name = map.ToSource(CardGeometry.NameStrip(layout, slot));
                foreach (var r in new[] { tabs[slot], stars[slot], lines[slot] })
                {
                    Assert.True(client.Contains(r));
                    Assert.False(r.IntersectsWith(card));
                    Assert.False(r.IntersectsWith(name));
                    Assert.False(r.IntersectsWith(reroll));
                    all.Add(r);
                }
            }
            for (var i = 0; i < all.Count; i++)
                for (var j = i + 1; j < all.Count; j++)
                    Assert.False(all[i].IntersectsWith(all[j]), $"{i} vs {j}");
        }
    }
}
