using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Report;

/// <summary>
/// How a game report ended, or where it stands. <see cref="BotProtocol.Classify"/> gives every value except
/// <see cref="Waiting"/> (the game's stats are still being collected) and <see cref="GaveUp"/> (they never arrived).
/// </summary>
public enum ReportStatus
{
    Waiting, Broadcast, AlreadyProcessed, NotInVoice, IgnoredMode, NoServers, NotInMatch, NotBound, Rejected, BadToken,
    RetryLater, Failed, BotError, GaveUp,
}

/// <summary>What the bot says about the token's Discord account; <see cref="Checking"/> while the question runs.</summary>
public enum BindingStatus { Unknown, Checking, Bound, NoBindings, NotBound, BadToken, Unreachable }

/// <summary>A binding check: its status and how many game accounts the token's Discord account has bound.</summary>
public sealed record BindingCheck(BindingStatus Status, int Bindings);

/// <summary>
/// Tuoz1 Bot's companion protocol, version 1, as Tuoz1 Companion (github.com/juaijuii/Tuoz1Companion, MIT) speaks it:
/// the report body and how the bot's answers read.
/// </summary>
public static class BotProtocol
{
    public const string Server = "http://api.tuoz1bot.com:5016", PingPath = "/api/companion/ping",
        MatchPath = "/api/companion/match";

    public const int ProtocolVersion = 1;

    /// <summary>Who sends the report: Lobby Buddy, never posing as Tuoz1 Companion.</summary>
    public static string CompanionVersion => "LobbyBuddy " + AppInfo.Version;

    // The end-of-game numbers the bot reads, with the upper-case names some clients use instead.
    private static readonly (string Name, string Upper)[] EogFields =
    [
        ("totalHealsOnTeammates", "TOTAL_HEAL_ON_TEAMMATES"),
        ("totalDamageShieldedOnTeammates", "TOTAL_DAMAGE_SHIELDED_ON_TEAMMATES"),
        ("totalHeal", "TOTAL_HEAL"),
        ("totalUnitsHealed", "TOTAL_UNITS_HEALED"),
    ];

    /// <summary>
    /// The end-of-game block's game id and, per player puuid, the four numbers present in the player's stats plus
    /// <c>wasAfk</c> and <c>leaver</c>. A block of another shape gives (null, {}).
    /// </summary>
    public static (long? GameId, JsonObject Stats) EogStats(JsonNode? eog)
    {
        var result = new JsonObject();
        if (eog is not JsonObject block) return (null, result);
        if (block["teams"] is JsonArray teams)
        {
            foreach (var team in teams)
            {
                if (team is not JsonObject { } teamObject || teamObject["players"] is not JsonArray players) continue;
                foreach (var player in players)
                {
                    if (player is not JsonObject p || Text(p["puuid"]) is not { Length: > 0 } puuid) continue;
                    var stats = p["stats"] as JsonObject;
                    var entry = new JsonObject();
                    foreach (var (name, upper) in EogFields)
                        if ((Number(stats?[name]) ?? Number(stats?[upper])) is { } value) entry[name] = value;
                    entry["wasAfk"] = Flag(p["wasAfk"]);
                    entry["leaver"] = Flag(p["leaver"]);
                    result[puuid] = entry;
                }
            }
        }
        return (Long(block["gameId"]), result);
    }

    /// <summary>The champion summary as {"&lt;id&gt;": "&lt;alias&gt;"}, ids above 0 with an alias only.</summary>
    public static JsonObject ChampionAliases(JsonNode? summary)
    {
        var result = new JsonObject();
        if (summary is not JsonArray champions) return result;
        foreach (var champion in champions)
            if (champion is JsonObject c && Long(c["id"]) is { } id && id > 0 && Text(c["alias"]) is { Length: > 0 } alias)
                result[id.ToString(System.Globalization.CultureInfo.InvariantCulture)] = alias;
        return result;
    }

    /// <summary>The report body; <paramref name="game"/>, <paramref name="champions"/> and <paramref name="eogStats"/> are taken over.</summary>
    public static JsonObject MatchPayload(string puuid, string platformId, JsonObject game, JsonObject champions, JsonObject eogStats)
        => new()
        {
            ["protocol"] = ProtocolVersion,
            ["companion_version"] = CompanionVersion,
            ["puuid"] = puuid,
            ["platformId"] = platformId,
            ["game"] = game,
            ["champions"] = champions,
            ["eog_stats"] = eogStats,
        };

    /// <summary>
    /// A pasted token without the whitespace and one pair of quotes that copying adds (empty when nothing is left), and
    /// whether it can be a token: it goes in an HTTP header, so only printable ASCII without spaces.
    /// </summary>
    public static (string Token, bool Valid) CleanToken(string text)
    {
        var clean = text.Trim();
        if (clean.Length >= 2 && clean[0] == clean[^1] && clean[0] is '"' or '\'') clean = clean[1..^1];
        clean = clean.Trim();
        return (clean, clean.All(c => c is >= '!' and <= '~'));
    }

    /// <summary>The bot's answer to a report.</summary>
    public static ReportStatus Classify(int httpStatus, string body)
    {
        switch (httpStatus)
        {
            case 401: return ReportStatus.BadToken;
            case 422: return ReportStatus.NotBound;
            case 400: return ReportStatus.Rejected;
            case 503: return ReportStatus.RetryLater;
            case < 200 or > 299: return ReportStatus.Failed;
        }
        if (Body(body) is not { } answer) return ReportStatus.Failed;
        try
        {
            return ClassifyAnswer(answer);
        }
        // A body that parses but cannot be read (a key given twice) is no answer: retried like a failure.
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or JsonException)
        {
            return ReportStatus.Failed;
        }
    }

    private static ReportStatus ClassifyAnswer(JsonObject answer)
    {
        switch (Text(answer["status"]))
        {
            case "ignored_mode": return ReportStatus.IgnoredMode;
            case "puuid_not_in_match": return ReportStatus.NotInMatch;
        }
        var statuses = (answer["guilds"] as JsonArray ?? [])
            .Select(g => g is JsonObject guild ? Text(guild["status"]) : null)
            .ToList();
        if (statuses.Count == 0) return ReportStatus.NoServers;
        if (statuses.Contains("not_in_voice")) return ReportStatus.NotInVoice;
        if (statuses.Any(s => s is "accepted" or "broadcast")) return ReportStatus.Broadcast;
        if (statuses.All(s => s == "already_processed")) return ReportStatus.AlreadyProcessed;
        return ReportStatus.BotError;
    }

    /// <summary>The bot's answer to a binding check.</summary>
    public static BindingCheck ParsePing(int httpStatus, string body)
    {
        if (httpStatus == 401) return new(BindingStatus.BadToken, 0);
        if (httpStatus is < 200 or > 299 || Body(body) is not { } answer) return new(BindingStatus.Unreachable, 0);
        try
        {
            return PingAnswer(answer);
        }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException or JsonException)
        {
            return new(BindingStatus.Unreachable, 0);
        }
    }

    private static BindingCheck PingAnswer(JsonObject answer)
    {
        var bindings = (answer["bindings"] as JsonArray)?.Count ?? 0;
        if (bindings == 0) return new(BindingStatus.NoBindings, 0);
        var currentBound = answer["current_bound"] is JsonValue value && value.TryGetValue<bool>(out var bound) ? bound : (bool?)null;
        return new(currentBound == false ? BindingStatus.NotBound : BindingStatus.Bound, bindings);
    }

    // An empty body reads as {}; anything that is not a JSON object is no answer.
    private static JsonObject? Body(string body)
    {
        if (string.IsNullOrWhiteSpace(body)) return new JsonObject();
        try { return JsonNode.Parse(body) as JsonObject; }
        catch (JsonException) { return null; }
    }

    private static string? Text(JsonNode? node) => node is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static bool Flag(JsonNode? node) => node is JsonValue v && v.TryGetValue<bool>(out var b) && b;

    private static long? Long(JsonNode? node)
    {
        if (node is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        return v.TryGetValue<double>(out var d) && d == Math.Floor(d) && Math.Abs(d) < 1e15 ? (long)d : null;
    }

    // An int or a double, as a JSON number; anything else (a string, a bool) is not a number.
    private static JsonNode? Number(JsonNode? node)
    {
        if (node is not JsonValue v || v.GetValueKind() != JsonValueKind.Number) return null;
        return v.TryGetValue<long>(out var l) ? JsonValue.Create(l) : JsonValue.Create(v.GetValue<double>());
    }
}
