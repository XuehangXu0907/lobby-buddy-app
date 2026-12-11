using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Catalog;

public sealed record AugmentInfo(int Id, string Name, string Rarity, bool Aram);

public sealed record NameMatch(AugmentInfo Augment, double Ratio);

/// <summary>The League client's augment table, with fuzzy matching of OCR text to augment names.</summary>
public sealed class AugmentCatalog
{
    private readonly Dictionary<int, AugmentInfo> _byId;
    private readonly List<(AugmentInfo Info, string Normalized)> _named;

    private AugmentCatalog(List<AugmentInfo> all)
    {
        _byId = new Dictionary<int, AugmentInfo>();
        foreach (var a in all) _byId.TryAdd(a.Id, a);
        All = _byId.Values.ToList();
        _named = All
            .Select(a => (Info: a, Normalized: TextSimilarity.Normalize(a.Name)))
            .Where(x => x.Normalized.Length > 0)
            .ToList();
    }

    public IReadOnlyCollection<AugmentInfo> All { get; }

    /// <summary>Reads the LCU <c>cherry-augments.json</c> array. Entries without id or nameTRA are skipped; blank names are kept.</summary>
    public static AugmentCatalog FromLcu(JsonNode cherryAugments)
    {
        var list = new List<AugmentInfo>();
        foreach (var n in cherryAugments.AsArray())
        {
            if (n is null) continue;
            var id = n["id"]?.GetValue<int>();
            var name = n["nameTRA"]?.GetValue<string>();
            if (id is null || name is null) continue;
            var nameId = n["augmentNameId"]?.GetValue<string>() ?? "";
            var aram = nameId.StartsWith("ARAM_", StringComparison.Ordinal)
                       || IconIsKiwi(n["augmentSmallIconPath"]) || IconIsKiwi(n["augmentLargeIconPath"]);
            list.Add(new AugmentInfo(id.Value, name, n["rarity"]?.GetValue<string>() ?? "", aram));
        }
        return new AugmentCatalog(list);
    }

    private static bool IconIsKiwi(JsonNode? path)
        => path?.GetValue<string>().Contains("/Kiwi/", StringComparison.Ordinal) == true;

    // Tie-break: ARAM entry first, then the lowest id so the result does not depend on table order
    // (the real table holds Arena 38 "From Beginning to End" and ARAM 1038 "From Beginning To End").
    private static bool Prefer(AugmentInfo candidate, AugmentInfo current)
        => candidate.Aram != current.Aram ? candidate.Aram : candidate.Id < current.Id;

    public AugmentInfo? Get(int id) => _byId.GetValueOrDefault(id);

    public bool IsNamed(int id) => _byId.TryGetValue(id, out var a) && !string.IsNullOrWhiteSpace(a.Name);

    /// <summary>Best augment for noisy OCR text: highest ratio, ties to the ARAM entry; null below <paramref name="minRatio"/>.</summary>
    public NameMatch? Match(string ocrText, double minRatio = 0.75)
    {
        var text = TextSimilarity.Normalize(ocrText);
        if (text.Length == 0) return null;
        AugmentInfo? best = null;
        var bestRatio = 0.0;
        foreach (var (info, normalized) in _named)
        {
            var r = TextSimilarity.Ratio(text, normalized);
            if (best is null || r > bestRatio || (r == bestRatio && Prefer(info, best)))
            {
                best = info;
                bestRatio = r;
            }
        }
        return best is not null && bestRatio >= minRatio ? new NameMatch(best, bestRatio) : null;
    }
}
