using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Screen;
using LobbyBuddy.Windows.Ocr;
using StbImageSharp;

namespace LobbyBuddy.Windows.Tests;

public class OcrTests
{
    private static string Fixtures => FindRepoFixtures();

    private static string FindRepoFixtures()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LobbyBuddy.slnx"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "tests", "fixtures");
    }

    [Fact]
    public void Every_picked_strip_reads_to_the_logged_augment()
    {
        var ocr = WindowsTextReader.TryCreate("en-US")!;
        Assert.NotNull(ocr);
        var catalog = AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures, "catalog", "en_US.json")))!);
        var entries = JsonNode.Parse(File.ReadAllText(Path.Combine(Fixtures, "strips", "strips.json")))!.AsArray();
        Assert.Equal(43, entries.Count);

        var misses = new List<string>();
        foreach (var e in entries)
        {
            var layout = (int)e!["layout"]!;
            var slot = (int)e["slot"]!;
            var pick = (string)e["pick"]!;
            var expected = catalog.Match(pick, 0.99)?.Augment.Id;
            Assert.NotNull(expected);

            var frame = new byte[1920 * 1080 * 4];
            using (var stream = File.OpenRead(Path.Combine(Fixtures, "strips", (string)e["file"]!)))
            {
                var img = ImageResult.FromStream(stream, ColorComponents.RedGreenBlueAlpha);
                var rect = CardGeometry.NameStrip(layout, slot);
                for (var y = 0; y < img.Height; y++)
                    for (var x = 0; x < img.Width; x++)
                    {
                        var s = (y * img.Width + x) * 4;
                        var d = ((rect.Y + y) * 1920 + rect.X + x) * 4;
                        frame[d] = img.Data[s + 2];
                        frame[d + 1] = img.Data[s + 1];
                        frame[d + 2] = img.Data[s];
                        frame[d + 3] = 255;
                    }
            }

            var read = SlotReader.Read(ocr, catalog, new FrameView(frame, 1920, 1080, 1920 * 4), new ScreenMap(1920, 1080), layout, slot);
            if (read?.AugmentId != expected) misses.Add($"{e["file"]}: pick '{pick}', got {(read is null ? "nothing" : catalog.Get(read.AugmentId)?.Name)}");
        }
        Assert.True(misses.Count == 0, $"{43 - misses.Count} of 43 read:{Environment.NewLine}{string.Join(Environment.NewLine, misses)}");
    }

    [Fact]
    public void Unknown_ocr_language_returns_null() => Assert.Null(WindowsTextReader.TryCreate("xx-XX"));
}
