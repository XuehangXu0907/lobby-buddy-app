using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Rates;

/// <summary>A champion's ARAM Mayhem win rate and pick rate, in percent.</summary>
public sealed record ChampionRate(double Win, double Pick);

/// <summary>
/// The champion win-rate table the mirror computes each day from resg.top (the one the plugin shows): its patch, its date as written,
/// its credit line, and the rates by Riot champion id.
/// </summary>
public sealed record ChampionRates(string Patch, string Date, string Credit, IReadOnlyDictionary<int, ChampionRate> Champions)
{
    /// <summary>A file with fewer usable champions than this is not used, as in the plugin.</summary>
    public const int MinChampions = 100;

    /// <summary>
    /// Reads the file's text. An entry counts when its key is a positive integer id and its <c>win</c> and <c>pick</c> are
    /// numbers from 0 to 100; other entries are skipped. Null when the text is not such a file or has fewer than
    /// <see cref="MinChampions"/> usable entries. Never throws.
    /// </summary>
    public static ChampionRates? Parse(string json)
    {
        JsonNode? root;
        try
        {
            root = JsonNode.Parse(json);
        }
        catch (JsonException)
        {
            return null;
        }
        if (root is not JsonObject file || file["champions"] is not JsonObject champions) return null;
        var rates = new Dictionary<int, ChampionRate>();
        foreach (var (key, value) in champions)
        {
            if (!int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0) continue;
            if (value is not JsonObject entry || !TryPercent(entry["win"], out var win) || !TryPercent(entry["pick"], out var pick)) continue;
            rates[id] = new ChampionRate(win, pick);
        }
        return rates.Count < MinChampions ? null : new ChampionRates(Text(file["patch"]), Text(file["date"]), Text(file["credit"]), rates);
    }

    private static bool TryPercent(JsonNode? node, out double percent)
    {
        percent = 0;
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number || !value.TryGetValue(out percent)) return false;
        return double.IsFinite(percent) && percent is >= 0 and <= 100;
    }

    private static string Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : "";
}
