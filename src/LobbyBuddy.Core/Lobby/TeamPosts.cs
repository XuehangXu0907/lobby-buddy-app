using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lobby;

/// <summary>A lobby chat message as the client delivers it. Id is a string as is, a number as integer text.</summary>
public sealed record ChatMessage(string? Id, string? Body, string? FromPuuid, string? Timestamp)
{
    /// <summary>Reads the client's message object (id, body, fromPuuid, timestamp); anything missing or of another type is null.</summary>
    public static ChatMessage FromJson(JsonNode? node)
    {
        if (node is not JsonObject obj) return new(null, null, null, null);
        return new(IdOf(obj["id"]), TextOf(obj["body"]), TextOf(obj["fromPuuid"]), TextOf(obj["timestamp"]));
    }

    private static string? TextOf(JsonNode? node) =>
        node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    private static string? IdOf(JsonNode? node)
    {
        if (node is not JsonValue value) return null;
        if (value.TryGetValue<string>(out var text)) return text;
        if (value.TryGetValue<long>(out var whole)) return whole.ToString(CultureInfo.InvariantCulture);
        return value.TryGetValue<double>(out var number) ? number.ToString("R", CultureInfo.InvariantCulture) : null;
    }
}

/// <summary>A verified team post: the line, the sender's puuid and the nonce of the send it belongs to.</summary>
public sealed record TeamPost(TeamLine Line, string Sender, string Nonce);

/// <summary>The plan a chat describes. Team1 is blue (custom team 100), Team2 is red (200); names as posted.</summary>
public sealed record TeamPlan(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2);

/// <summary>A plan with the puuid of the player who posted it.</summary>
public sealed record PlanRead(TeamPlan Plan, string Sender);

/// <summary>The side a verified post puts a player on, and the post's time in Unix milliseconds.</summary>
public sealed record Assignment(Side Team, long AtMs);

/// <summary>The next step towards a target side.</summary>
public enum Move { Arrived, Team1, Team2, Spectator, Wait }

/// <summary>
/// Which chat posts count as the team plan, where the local player belongs and the next seat move
/// (autoswitch.js teamPostOf, newestPlan, newestIgnoredLine, latestAssignment, nextMove,
/// shouldAttempt, messageKey, isConversationMessageUri).
/// </summary>
public static class TeamPosts
{
    public const int AttemptGapMs = 1500;

    private const string ChatPath = "/lol-chat/v1/conversations";
    private const string MovePrefix = "/lol-lobby/v2/lobby/team/";

    /// <summary>
    /// The team post a message is, or null: its code must verify against the message's own sender
    /// (set by the chat server) and this lobby's partyId, and its text must be a team line of the
    /// side the code was made for.
    /// </summary>
    public static TeamPost? TeamPostOf(ChatMessage? message, string? partyId)
    {
        var checkedLine = PostCode.VerifyLine(message?.Body, message?.FromPuuid, partyId);
        if (!checkedLine.Ok) return null;
        var line = TeamLines.Parse(checkedLine.Text);
        if (line is null || line.Team != (checkedLine.Team == 1 ? Side.Blue : Side.Red)) return null;
        return new TeamPost(line, message!.FromPuuid!, checkedLine.Nonce!);
    }

    /// <summary>
    /// The plan the newest verified team post describes, with its sender, or null without one. The
    /// other side counts when the same sender posted it in the same send (same nonce). Posts without
    /// a parsable time are skipped; equal times go by input order, the later one newer.
    /// </summary>
    public static PlanRead? NewestPlan(IEnumerable<ChatMessage>? messages, string? partyId)
    {
        var posts = new List<(TeamPost Post, long Time, int Order)>();
        var order = 0;
        foreach (var message in messages ?? [])
        {
            if (JsText.ParseTimeMs(message?.Timestamp) is not { } time) continue;
            if (TeamPostOf(message, partyId) is { } post) posts.Add((post, time, order++));
        }
        if (posts.Count == 0) return null;
        posts.Sort((a, b) => a.Time != b.Time ? a.Time.CompareTo(b.Time) : a.Order.CompareTo(b.Order));
        var newest = posts[^1];
        IReadOnlyList<string> team1 = [];
        IReadOnlyList<string> team2 = [];
        void Put(Side side, IReadOnlyList<string> names)
        {
            if (side == Side.Blue) team1 = names;
            else team2 = names;
        }
        Put(newest.Post.Line.Team, newest.Post.Line.Names);
        for (var i = posts.Count - 2; i >= 0; i--)
        {
            var other = posts[i].Post;
            if (other.Sender != newest.Post.Sender || other.Nonce != newest.Post.Nonce || other.Line.Team == newest.Post.Line.Team) continue;
            Put(other.Line.Team, other.Line.Names);
            break;
        }
        return new PlanRead(new TeamPlan(team1, team2), newest.Post.Sender);
    }

    /// <summary>The newest team-looking line in the chat when it carries no valid code, else null.</summary>
    public static ChatMessage? NewestIgnoredLine(IEnumerable<ChatMessage>? messages, string? partyId)
    {
        (ChatMessage Message, long Time, int Order)? newest = null;
        var order = 0;
        foreach (var message in messages ?? [])
        {
            if (JsText.ParseTimeMs(message?.Timestamp) is not { } time || TeamLines.Parse(message?.Body) is null) continue;
            order++;
            if (newest is null || time > newest.Value.Time || (time == newest.Value.Time && order > newest.Value.Order))
                newest = (message!, time, order);
        }
        return newest is { } found && TeamPostOf(found.Message, partyId) is null ? found.Message : null;
    }

    /// <summary>
    /// The latest verified team post newer than <paramref name="sinceMs"/> that names one of
    /// <paramref name="myLabels"/>, with the post's time, or null. Equal times go by input order.
    /// </summary>
    public static Assignment? LatestAssignment(IEnumerable<ChatMessage>? messages, IReadOnlyCollection<string> myLabels, long sinceMs, string? partyId)
    {
        var timed = new List<(ChatMessage Message, long Time)>();
        foreach (var message in messages ?? [])
        {
            if (JsText.ParseTimeMs(message?.Timestamp) is { } time && time > sinceMs) timed.Add((message!, time));
        }
        // OrderBy is stable, like Array.prototype.sort.
        Assignment? found = null;
        foreach (var (message, time) in timed.OrderBy(t => t.Time))
        {
            var post = TeamPostOf(message, partyId);
            if (post is not null && post.Line.Names.Any(name => myLabels.Contains(name, StringComparer.Ordinal))) found = new Assignment(post.Line.Team, time);
        }
        return found;
    }

    /// <summary>Arrived when already on the target; a free target seat; else a spectator seat; else wait.</summary>
    public static Move NextMove(Spot spot, Side target, int blue, int red, int spectators, int teamSize, int spectatorSeats)
    {
        if (spot == (target == Side.Blue ? Spot.Blue : Spot.Red)) return Move.Arrived;
        if ((target == Side.Blue ? blue : red) < teamSize) return target == Side.Blue ? Move.Team1 : Move.Team2;
        if (spot != Spot.Spectator && spectators < spectatorSeats) return Move.Spectator;
        return Move.Wait;
    }

    public static bool ShouldAttempt(long? lastAttemptMs, long nowMs) =>
        lastAttemptMs is null || nowMs - lastAttemptMs.Value >= AttemptGapMs;

    /// <summary>A stable key of a chat message inside the app: its id, else its time and text.</summary>
    public static string MessageKey(ChatMessage message) =>
        message.Id is not null ? $"id:{message.Id}" : $"{message.Timestamp}|{message.Body}";

    /// <summary>
    /// True when <paramref name="uri"/> is a message event of the conversation. The id contains '@',
    /// which an event uri may carry percent-encoded, so the decoded texts are compared too.
    /// </summary>
    public static bool IsConversationMessageUri(string uri, string conversationId)
    {
        if (uri.StartsWith($"{ChatPath}/{conversationId}/messages", StringComparison.Ordinal)) return true;
        return DecodedUri(uri).StartsWith($"{ChatPath}/{DecodedUri(conversationId)}/messages", StringComparison.Ordinal);
    }

    public static string MovePath(Move move) => move switch
    {
        Move.Team1 => MovePrefix + "TEAM1",
        Move.Team2 => MovePrefix + "TEAM2",
        Move.Spectator => MovePrefix + "SPECTATOR",
        _ => throw new ArgumentOutOfRangeException(nameof(move), move, "Only a seat move has a path."),
    };

    // decodeURIComponent, or the text itself where that would throw (a malformed escape or a
    // byte sequence that is not UTF-8), as the plugin's catch does.
    private static string DecodedUri(string text)
    {
        if (!text.Contains('%')) return text;
        var strict = new UTF8Encoding(false, true);
        var output = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] != '%')
            {
                output.Append(text[i]);
                continue;
            }
            if (!TryHexByte(text, i, out var first)) return text;
            i += 2;
            if (first < 0x80)
            {
                output.Append((char)first);
                continue;
            }
            var extra = first >= 0xF0 ? 3 : first >= 0xE0 ? 2 : first >= 0xC0 ? 1 : -1;
            if (extra < 0 || first > 0xF4) return text;
            var bytes = new byte[extra + 1];
            bytes[0] = (byte)first;
            for (var k = 1; k <= extra; k++)
            {
                if (i + 1 >= text.Length || text[i + 1] != '%' || !TryHexByte(text, i + 1, out var next) || (next & 0xC0) != 0x80) return text;
                bytes[k] = (byte)next;
                i += 3;
            }
            try
            {
                output.Append(strict.GetString(bytes));
            }
            catch (DecoderFallbackException)
            {
                return text;
            }
        }
        return output.ToString();
    }

    private static bool TryHexByte(string text, int percentAt, out int value)
    {
        value = 0;
        return percentAt + 2 < text.Length
            && int.TryParse(text.AsSpan(percentAt + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value);
    }
}
