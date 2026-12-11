using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Resg;

public static class ResgModule
{
    private const string Prefix = "export default";

    /// <summary>Parses a resg.top ES module (<c>export default {json};</c>) into a JSON tree.</summary>
    public static JsonNode Parse(string moduleText)
    {
        var text = moduleText.Trim();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
            throw new FormatException("Expected a module starting with 'export default'.");
        text = text[Prefix.Length..].Trim();
        if (text.EndsWith(';')) text = text[..^1].TrimEnd();
        try
        {
            return JsonNode.Parse(text) ?? throw new FormatException("Module value is null.");
        }
        catch (JsonException e)
        {
            throw new FormatException("Module value is not valid JSON.", e);
        }
    }
}
