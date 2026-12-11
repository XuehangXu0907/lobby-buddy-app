namespace LobbyBuddy.Core.Screen;

public enum StripVariant { Rgb, MinChannel }

/// <summary>Cuts a card name strip out of a frame and enlarges it for OCR.</summary>
public static class StripImage
{
    public const int OutWidth = 640;
    public const int OutHeight = 82;

    /// <summary>The strip of <paramref name="slot"/> as a 640x82 BGRA image (bilinear); MinChannel writes min(r, g, b) to all channels.</summary>
    public static byte[] Prepare(FrameView frame, ScreenMap map, int layout, int slot, StripVariant variant)
    {
        var src = map.ToSource(CardGeometry.NameStrip(layout, slot));
        var bgra = frame.Bgra;
        var output = new byte[OutWidth * OutHeight * 4];
        if (src.Width <= 0 || src.Height <= 0) return output;

        double xRatio = src.Width / (double)OutWidth, yRatio = src.Height / (double)OutHeight;
        for (var y = 0; y < OutHeight; y++)
        {
            var fy = Math.Clamp((y + 0.5) * yRatio - 0.5, 0, src.Height - 1);
            var y0 = (int)fy;
            var y1 = Math.Min(y0 + 1, src.Height - 1);
            var wy = fy - y0;
            for (var x = 0; x < OutWidth; x++)
            {
                var fx = Math.Clamp((x + 0.5) * xRatio - 0.5, 0, src.Width - 1);
                var x0 = (int)fx;
                var x1 = Math.Min(x0 + 1, src.Width - 1);
                var wx = fx - x0;
                var i00 = (src.Y + y0) * frame.Stride + (src.X + x0) * 4;
                var i10 = (src.Y + y0) * frame.Stride + (src.X + x1) * 4;
                var i01 = (src.Y + y1) * frame.Stride + (src.X + x0) * 4;
                var i11 = (src.Y + y1) * frame.Stride + (src.X + x1) * 4;
                var o = (y * OutWidth + x) * 4;
                for (var c = 0; c < 3; c++)
                {
                    var top = bgra[i00 + c] * (1 - wx) + bgra[i10 + c] * wx;
                    var bottom = bgra[i01 + c] * (1 - wx) + bgra[i11 + c] * wx;
                    output[o + c] = (byte)Math.Round(top * (1 - wy) + bottom * wy);
                }
                output[o + 3] = 255;
                if (variant == StripVariant.MinChannel)
                {
                    var min = Math.Min(output[o], Math.Min(output[o + 1], output[o + 2]));
                    output[o] = output[o + 1] = output[o + 2] = min;
                }
            }
        }
        return output;
    }
}
