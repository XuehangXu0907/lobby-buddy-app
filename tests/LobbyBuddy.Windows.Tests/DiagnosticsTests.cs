using System.Drawing;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Diagnostics;

namespace LobbyBuddy.Windows.Tests;

public class DiagnosticsTests
{
    private static byte[] Strip(byte value)
    {
        var bgra = new byte[StripImage.OutWidth * StripImage.OutHeight * 4];
        for (var i = 0; i < bgra.Length; i += 4) { bgra[i] = value; bgra[i + 1] = value; bgra[i + 2] = value; bgra[i + 3] = 255; }
        return bgra;
    }

    [Fact]
    public void Diagnostics_write_only_strips()
    {
        var root = Path.Combine(Path.GetTempPath(), "aa-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new DiagnosticsWriter(root);
            writer.SaveScreen("20261210-120000", 3, [Strip(10), Strip(120), Strip(240)],
                new { layout = 3, pick = new { slot = 2, augmentId = 3078 } });

            var files = Directory.GetFiles(root, "*", SearchOption.AllDirectories);
            var pngs = files.Where(f => f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)).ToList();
            var other = files.Except(pngs).ToList();
            Assert.Equal(3, pngs.Count);
            foreach (var png in pngs)
            {
                using var image = new Bitmap(png);
                Assert.Equal(StripImage.OutWidth, image.Width);
                Assert.Equal(StripImage.OutHeight, image.Height);
            }
            var json = Assert.Single(other);
            Assert.EndsWith(".json", json);
            var node = JsonNode.Parse(File.ReadAllText(json))!;
            Assert.Equal(3078, (int)node["decision"]!["pick"]!["augmentId"]!);
            Assert.Equal(3, (int)node["layout"]!);

            // A second screen of the same game gets its own names; a slot that never read a name has no strip.
            writer.SaveScreen("20261210-120000", 4, [Strip(1), null, Strip(3), Strip(4)], new { layout = 4 });
            Assert.Equal(8, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
            var second = JsonNode.Parse(File.ReadAllText(Path.Combine(root, "20261210-120000", "screen-02.json")))!;
            Assert.Null(second["strips"]![1]);
            Assert.Equal("screen-02-slot2.png", (string)second["strips"]![2]!);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Diagnostics_refuse_anything_but_strips_and_unsafe_names()
    {
        var root = Path.Combine(Path.GetTempPath(), "aa-diag-" + Guid.NewGuid().ToString("N"));
        try
        {
            var writer = new DiagnosticsWriter(root);
            var fullFrame = new byte[1920 * 1080 * 4];
            Assert.Throws<ArgumentException>(() => writer.SaveScreen("20261210-120000", 3, [Strip(1), fullFrame, Strip(3)], new { }));
            Assert.Throws<ArgumentException>(() => writer.SaveScreen("..\\outside", 3, [Strip(1)], new { }));
            Assert.False(Directory.Exists(root) && Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories).Any());
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }
}
