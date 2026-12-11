using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lobby;

/// <summary>
/// JavaScript semantics on parsed JSON values, as the plugin reads the client's and SGP's data:
/// property access, truthiness, figures and strict equality. A null JsonNode is JSON null or an
/// absent property; where JS tells the two apart (===), the property is read with <see cref="TryGet"/>.
/// </summary>
internal static class JsValue
{
    /// <summary>obj[name]; false (undefined) when the property is absent or obj is not an object.</summary>
    public static bool TryGet(JsonNode? obj, string name, out JsonNode? value)
    {
        value = null;
        return obj is JsonObject o && o.TryGetPropertyValue(name, out value);
    }

    /// <summary>obj[name], or null when it is absent, JSON null, or obj is not an object.</summary>
    public static JsonNode? Get(JsonNode? obj, string name) => TryGet(obj, name, out var value) ? value : null;

    /// <summary>
    /// JS truthiness: null or absent false; a bool its value; a number unless 0 or NaN; a string
    /// unless empty; an object or array true.
    /// </summary>
    public static bool IsTruthy(JsonNode? node) => KindOf(node) switch
    {
        JsonValueKind.Null or JsonValueKind.Undefined or JsonValueKind.False => false,
        JsonValueKind.True or JsonValueKind.Object or JsonValueKind.Array => true,
        JsonValueKind.Number => Number(node) is var n && n != 0 && !double.IsNaN(n),
        _ => Text(node) is not { Length: 0 },
    };

    /// <summary>The value of a JSON number, else NaN: only a JSON number is a figure (the plugin's finite()).</summary>
    public static double Number(JsonNode? node)
    {
        if (node is not JsonValue value || value.GetValueKind() != JsonValueKind.Number) return double.NaN;
        // A number too large for a double reads as Infinity, as JSON.parse does.
        return value.TryGetValue<double>(out var number) ? number : double.Parse(value.ToJsonString(), NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    /// <summary>The text of a JSON string, else null.</summary>
    public static string? Text(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// JS <c>a[name] === b[name]</c>: absent equals only absent, null only null; numbers by value,
    /// strings ordinally, booleans by value; an object or array equals only itself.
    /// </summary>
    public static bool StrictEqualProperty(JsonNode? a, JsonNode? b, string name)
    {
        var aDefined = TryGet(a, name, out var x);
        var bDefined = TryGet(b, name, out var y);
        if (!aDefined || !bDefined) return aDefined == bDefined;
        var kind = KindOf(x);
        if (kind != KindOf(y)) return false;
        return kind switch
        {
            JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False => true,
            JsonValueKind.Number => Number(x) == Number(y),
            JsonValueKind.String => string.Equals(Text(x), Text(y), StringComparison.Ordinal),
            _ => ReferenceEquals(x, y),
        };
    }

    private static JsonValueKind KindOf(JsonNode? node) => node?.GetValueKind() ?? JsonValueKind.Null;
}
