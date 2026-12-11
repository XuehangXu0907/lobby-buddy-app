using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lcu;

/// <summary>A change in the client: <see cref="EventType"/> is "Create", "Update" or "Delete".</summary>
public sealed record LcuEvent(string Uri, string EventType, JsonNode? Data)
{
    // Only the event type: the data may carry chat text or a token, and the uri can name a player
    // (a conversation id, a summoner by puuid).
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append("EventType = ").Append(EventType);
        return true;
    }
}

/// <summary>The WAMP frames of the client's event socket.</summary>
public static class Wamp
{
    private const int SubscribeCode = 5, EventCode = 8;

    /// <summary>The path-filtered event name: "/lol-lobby/v2/lobby" gives "OnJsonApiEvent_lol-lobby_v2_lobby".</summary>
    public static string EventName(string path) => "OnJsonApiEvent" + path.Replace('/', '_');

    public static string Subscribe(string eventName) => new JsonArray(SubscribeCode, eventName).ToJsonString();

    /// <summary>The event in <c>[8,"&lt;name&gt;",{"data":..,"eventType":..,"uri":..}]</c>; null for any other frame.</summary>
    public static LcuEvent? TryParse(string frame)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(frame); }
        catch (JsonException) { return null; }

        if (root is not JsonArray { Count: >= 3 } array
            || array[0] is not JsonValue code || !code.TryGetValue<int>(out var opcode) || opcode != EventCode
            || array[2] is not JsonObject payload
            || payload["uri"] is not JsonValue uriValue || !uriValue.TryGetValue<string>(out var uri)
            || payload["eventType"] is not JsonValue typeValue || !typeValue.TryGetValue<string>(out var eventType))
            return null;

        var data = payload["data"];
        payload.Remove("data"); // detached, so a handler may keep it or add it elsewhere
        return new LcuEvent(uri, eventType, data);
    }
}

/// <summary>The client's event socket.</summary>
public interface ILcuEventSocket
{
    /// <summary>Subscribes, reports events until the socket closes (returns) or fails (throws).</summary>
    Task RunAsync(IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct);
}
