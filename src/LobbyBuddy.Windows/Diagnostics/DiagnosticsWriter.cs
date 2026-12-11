using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Windows.Diagnostics;

/// <summary>
/// Saves one card screen per call under <c>root\gameStamp\</c>: the 640x82 name strip PNGs (a null slot is left
/// out) and one JSON of the decision. Anything that is not a name strip is refused, so a full frame can never be written.
/// </summary>
public sealed partial class DiagnosticsWriter(string root)
{
    private const int StripBytes = StripImage.OutWidth * StripImage.OutHeight * 4;

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
    };

    [GeneratedRegex("^[0-9A-Za-z_-]{1,64}$")]
    private static partial Regex SafeName();

    public void SaveScreen(string gameStamp, int layout, IReadOnlyList<byte[]?> strips, object decision)
    {
        if (!SafeName().IsMatch(gameStamp)) throw new ArgumentException("unsafe game stamp", nameof(gameStamp));
        if (strips.Any(s => s is not null && s.Length != StripBytes))
            throw new ArgumentException($"only {StripImage.OutWidth}x{StripImage.OutHeight} name strips are saved", nameof(strips));

        var dir = Path.Combine(root, gameStamp);
        Directory.CreateDirectory(dir);
        var index = 1;
        while (File.Exists(Path.Combine(dir, Name(index) + ".json"))) index++;
        var name = Name(index);

        for (var slot = 0; slot < strips.Count; slot++)
            if (strips[slot] is { } strip) WritePng(Path.Combine(dir, $"{name}-slot{slot}.png"), strip);
        var document = new
        {
            app = AppInfo.Version,
            savedAt = DateTimeOffset.Now.ToString("O", CultureInfo.InvariantCulture),
            layout,
            strips = Enumerable.Range(0, strips.Count).Select(slot => strips[slot] is null ? null : $"{name}-slot{slot}.png").ToArray(),
            decision,
        };
        File.WriteAllText(Path.Combine(dir, name + ".json"), JsonSerializer.Serialize(document, Json));
    }

    private static string Name(int index) => "screen-" + index.ToString("D2", CultureInfo.InvariantCulture);

    private static void WritePng(string path, byte[] bgra)
    {
        using var bitmap = new Bitmap(StripImage.OutWidth, StripImage.OutHeight, PixelFormat.Format32bppArgb);
        var data = bitmap.LockBits(new Rectangle(0, 0, bitmap.Width, bitmap.Height), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try
        {
            var row = StripImage.OutWidth * 4;
            for (var y = 0; y < StripImage.OutHeight; y++)
                Marshal.Copy(bgra, y * row, data.Scan0 + y * data.Stride, row);
        }
        finally { bitmap.UnlockBits(data); }
        bitmap.Save(path, ImageFormat.Png);
    }
}
