namespace LobbyBuddy.Core.Screen;

public readonly record struct SlotMetrics(double Gold, double Content, double Border);

/// <summary>
/// Per-slot pixel measurements on the 1080p reference grid (each reference pixel reads the source pixel
/// under its centre), so thresholds hold at every resolution. Same definitions as the spike's analyze.py.
/// </summary>
public static class CardMetrics
{
    public static SlotMetrics Measure(FrameView frame, ScreenMap map, int layout, int slot)
    {
        var card = CardGeometry.Card(layout, slot);
        var inner = CardGeometry.Inner(layout, slot);
        var bgra = frame.Bgra;
        var stride = frame.Stride;

        // Source column and row offsets for every reference pixel of the card.
        Span<int> colOffset = stackalloc int[card.Width];
        Span<int> rowOffset = stackalloc int[card.Height];
        for (var i = 0; i < card.Width; i++) colOffset[i] = map.ToSource(card.X + i + 0.5, 0).X * 4;
        for (var j = 0; j < card.Height; j++) rowOffset[j] = map.ToSource(0, card.Y + j + 0.5).Y * stride;

        long goldCount = 0;
        double borderSum = 0;
        var ring = CardGeometry.BorderRing;
        double gradX = 0, gradY = 0;
        var innerX0 = inner.X - card.X;
        var innerY0 = inner.Y - card.Y;
        Span<float> prev = stackalloc float[inner.Width];
        Span<float> cur = stackalloc float[inner.Width];

        for (var j = 0; j < card.Height; j++)
        {
            var row = rowOffset[j];
            var ringRow = j < ring || j >= card.Height - ring;
            var inInnerRow = j >= innerY0 && j < innerY0 + inner.Height;
            for (var i = 0; i < card.Width; i++)
            {
                var p = row + colOffset[i];
                int b = bgra[p], g = bgra[p + 1], r = bgra[p + 2];
                if (r > 170 && g > 120 && b < 110 && r - b > 80) goldCount++;
                if (ringRow || i < ring || i >= card.Width - ring)
                {
                    var gray = Gray(r, g, b);
                    // Corners belong to two ring strips, as in the spike.
                    var weight = (ringRow ? 1 : 0) + (i < ring || i >= card.Width - ring ? 1 : 0);
                    borderSum += gray * weight;
                }
                if (inInnerRow && i >= innerX0 && i < innerX0 + inner.Width)
                    cur[i - innerX0] = Gray(r, g, b);
            }
            if (inInnerRow)
            {
                for (var k = 1; k < cur.Length; k++) gradX += Math.Abs(cur[k] - cur[k - 1]);
                if (j > innerY0)
                    for (var k = 0; k < cur.Length; k++) gradY += Math.Abs(cur[k] - prev[k]);
                cur.CopyTo(prev);
            }
        }

        var gold = goldCount / (double)(card.Width * card.Height);
        var ringCount = 2 * ring * card.Width + 2 * ring * card.Height;
        var content = gradX / (inner.Height * (inner.Width - 1)) + gradY / ((inner.Height - 1) * inner.Width);
        return new SlotMetrics(gold, content, borderSum / ringCount);
    }

    private static float Gray(int r, int g, int b) => 0.299f * r + 0.587f * g + 0.114f * b;
}
