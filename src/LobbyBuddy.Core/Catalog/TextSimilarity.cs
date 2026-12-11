using System.Text;

namespace LobbyBuddy.Core.Catalog;

public static class TextSimilarity
{
    private const string KeptPunctuation = "!'&-:";

    /// <summary>NFKC, lower-case, keep letters, digits and <c>! ' &amp; - :</c>; spaces and other characters are dropped.</summary>
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Normalize(NormalizationForm.FormKC).ToLowerInvariant())
            if (char.IsLetterOrDigit(c) || KeptPunctuation.Contains(c))
                sb.Append(c);
        return sb.ToString();
    }

    /// <summary>
    /// Ratcliff/Obershelp ratio, identical to Python's
    /// <c>difflib.SequenceMatcher(None, a, b, autojunk=False).ratio()</c>.
    /// </summary>
    public static double Ratio(string a, string b)
    {
        var total = a.Length + b.Length;
        if (total == 0) return 1.0;
        return 2.0 * MatchCount(a, 0, a.Length, b, 0, b.Length) / total;
    }

    private static int MatchCount(string a, int alo, int ahi, string b, int blo, int bhi)
    {
        var (i, j, k) = LongestMatch(a, alo, ahi, b, blo, bhi);
        if (k == 0) return 0;
        return k + MatchCount(a, alo, i, b, blo, j) + MatchCount(a, i + k, ahi, b, j + k, bhi);
    }

    // Longest block; ties go to the earliest start in a, then the earliest in b (as difflib).
    private static (int I, int J, int K) LongestMatch(string a, int alo, int ahi, string b, int blo, int bhi)
    {
        int bestI = alo, bestJ = blo, bestK = 0;
        var prev = new int[bhi - blo + 1];
        var cur = new int[bhi - blo + 1];
        for (var i = alo; i < ahi; i++)
        {
            Array.Clear(cur);
            for (var j = blo; j < bhi; j++)
            {
                if (a[i] != b[j]) continue;
                var k = prev[j - blo] + 1; // prev[x] holds the run ending at b[x - 1]
                cur[j - blo + 1] = k;
                if (k > bestK)
                {
                    bestI = i - k + 1;
                    bestJ = j - k + 1;
                    bestK = k;
                }
            }
            (prev, cur) = (cur, prev);
        }
        return (bestI, bestJ, bestK);
    }
}
