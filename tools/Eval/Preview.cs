using System.Drawing;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Overlay;

namespace LobbyBuddy.Eval;

/// <summary>Draws sample 3-card labels over a saved frame, to see what they cover on a given screen.</summary>
public static class Preview
{
    public static int Run(string input, string output)
    {
        var catalog = AugmentCatalog.FromLcu(JsonNode.Parse("""
            [
              {"id":1058,"nameTRA":"秘术冲拳","rarity":"kSilver","augmentNameId":"ARAM_1058"},
              {"id":3078,"nameTRA":"鼓声暴起 低音轰鸣","rarity":"kGold","augmentNameId":"ARAM_3078"},
              {"id":1329,"nameTRA":"史上最大雪球","rarity":"kSilver","augmentNameId":"ARAM_1329"},
              {"id":1225,"nameTRA":"双持","rarity":"kSilver","augmentNameId":"ARAM_1225"}
            ]
            """)!);
        var advice = new CardAdvice?[]
        {
            new(0, 1058, Badge.S, 82941, new SynergyLine(LineKind.StrongSynergy, 3078), true),
            new(1, 1329, Badge.B, 13222, null, false),
            new(2, 1225, Badge.C, 21637, new SynergyLine(LineKind.Conflict, 3078), false),
        };
        var labels = LabelBuilder.Build(Lang.ZhHans, advice, catalog, true);
        using var source = new Bitmap(input);
        using var canvas = new Bitmap(source.Width, source.Height);
        using (var g = Graphics.FromImage(canvas))
        {
            g.DrawImage(source, 0, 0, source.Width, source.Height);
            LabelRenderer.Draw(g, new ScreenMap(source.Width, source.Height), 3, labels, Lang.ZhHans);
        }
        canvas.Save(output, System.Drawing.Imaging.ImageFormat.Png);
        return 0;
    }
}
