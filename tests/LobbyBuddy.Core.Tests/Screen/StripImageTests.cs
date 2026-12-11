using System.Text.Json.Nodes;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Screen;

public class StripImageTests
{
    private sealed class FakeReader(string rgb, string min) : ITextReader
    {
        public string LanguageTag => "en-US";
        public int Calls { get; private set; }

        public string Read(byte[] bgra, int width, int height)
        {
            Calls++;
            return bgra[0] == bgra[1] && bgra[1] == bgra[2] ? min : rgb;
        }
    }

    private static Png Solid(byte b, byte g, byte r)
    {
        var data = new byte[1920 * 1080 * 4];
        for (var i = 0; i < data.Length; i += 4) { data[i] = b; data[i + 1] = g; data[i + 2] = r; data[i + 3] = 255; }
        return new Png(data, 1920, 1080);
    }

    [Fact]
    public void Prepare_returns_640x82_bgra()
        => Assert.Equal(640 * 82 * 4, StripImage.Prepare(Solid(0, 0, 0).View, new ScreenMap(1920, 1080), 3, 0, StripVariant.Rgb).Length);

    [Fact]
    public void Rgb_keeps_colour()
    {
        var png = Solid(90, 150, 200);
        var o = StripImage.Prepare(png.View, new ScreenMap(1920, 1080), 3, 0, StripVariant.Rgb);
        Assert.Equal(new byte[] { 90, 150, 200, 255 }, o[..4]);
    }

    [Fact]
    public void MinChannel_is_gray()
    {
        var png = Solid(90, 150, 200); // BGRA pixel for RGB (200,150,90)
        var o = StripImage.Prepare(png.View, new ScreenMap(1920, 1080), 3, 0, StripVariant.MinChannel);
        Assert.Equal(new byte[] { 90, 90, 90, 255 }, o[..4]);
    }

    [Fact]
    public void Prepare_scales_with_the_frame()
    {
        var png = Solid(10, 20, 30).Resize(1280, 720);
        var o = StripImage.Prepare(png.View, new ScreenMap(1280, 720), 4, 3, StripVariant.Rgb);
        Assert.Equal(640 * 82 * 4, o.Length);
        Assert.Equal(new byte[] { 10, 20, 30, 255 }, o[^4..]);
    }

    private static AugmentCatalog Catalog()
        => AugmentCatalog.FromLcu(JsonNode.Parse(File.ReadAllText(Path.Combine(TestPaths.Fixtures, "catalog", "en_US.json")))!);

    [Fact]
    public void SlotReader_retries_on_min_channel()
    {
        var catalog = Catalog();
        var png = Solid(90, 150, 200);
        var read = SlotReader.Read(new FakeReader("zzz", "Mystic Punch"), catalog, png.View, new ScreenMap(1920, 1080), 3, 0);
        Assert.NotNull(read);
        Assert.Equal(1058, read.AugmentId);
    }

    [Fact]
    public void SlotReader_skips_retry_when_rgb_matches()
    {
        var reader = new FakeReader("Mystic Punch", "zzz");
        var read = SlotReader.Read(reader, Catalog(), Solid(90, 150, 200).View, new ScreenMap(1920, 1080), 3, 0);
        Assert.Equal(1058, read!.AugmentId);
        Assert.Equal(1, reader.Calls);
    }

    [Fact]
    public void SlotReader_returns_null_when_neither_variant_matches()
        => Assert.Null(SlotReader.Read(new FakeReader("zzz", "qqq"), Catalog(), Solid(1, 2, 3).View, new ScreenMap(1920, 1080), 3, 0));
}
