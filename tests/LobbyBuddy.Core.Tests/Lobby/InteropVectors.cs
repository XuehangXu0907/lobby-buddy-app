using System.Text.Json.Nodes;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Tests.Lobby;

/// <summary>
/// The interop test vectors tools/interop/make-vectors.mjs writes from the Lobby Buddy
/// plugin's own modules (tests/fixtures/interop/lobby-buddy-vectors.json).
/// </summary>
internal static class InteropVectors
{
    private static readonly Lazy<string> Json = new(() =>
        File.ReadAllText(Path.Combine(TestPaths.Fixtures, "interop", "lobby-buddy-vectors.json")));

    /// <summary>A top-level section, parsed afresh for each caller (JsonNode is not thread-safe).</summary>
    public static JsonNode Section(string name) =>
        JsonNode.Parse(Json.Value)![name] ?? throw new InvalidOperationException($"The vectors have no section '{name}'.");

    public static Lang LangOf(string code) => code switch
    {
        "en" => Lang.En,
        "zh-Hans" => Lang.ZhHans,
        "zh-Hant" => Lang.ZhHant,
        "ko" => Lang.Ko,
        _ => throw new ArgumentOutOfRangeException(nameof(code), code, "Not a plugin language code."),
    };

    /// <summary>A JSON string, or null for a JSON null.</summary>
    public static string? Text(JsonNode? node) => node?.GetValue<string>();

    public static List<string> Texts(JsonNode? node) => [.. node!.AsArray().Select(n => n!.GetValue<string>())];

    /// <summary>The script's seq(v): the listed numbers in order, as the plugin's random().</summary>
    public static Func<double> Sequence(JsonNode? randoms)
    {
        var values = randoms!.AsArray().Select(n => n!.GetValue<double>()).ToArray();
        var i = 0;
        return () => i < values.Length ? values[i++] : throw new InvalidOperationException("More random numbers drawn than the vector lists.");
    }
}
