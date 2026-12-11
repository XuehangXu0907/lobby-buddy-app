using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lcu;

/// <summary>
/// The League client's local API. An answer with any status is returned, not thrown;
/// only a transport failure or a timeout throws.
/// </summary>
public interface ILcuApi
{
    Task<LcuResponse> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct);
}

public sealed record LcuResponse(int Status, byte[] Body)
{
    public bool Ok => Status is >= 200 and <= 299;

    public string Text => Encoding.UTF8.GetString(Body);

    /// <summary>The body as JSON; null when it is empty or not JSON.</summary>
    public JsonNode? Json()
    {
        if (Body.Length == 0) return null;
        try { return JsonNode.Parse(Body); }
        catch (JsonException) { return null; }
    }

    // Only the status and the body's size: a body may carry a token (/entitlements/v1/token) or chat text.
    private bool PrintMembers(StringBuilder builder)
    {
        builder.Append(CultureInfo.InvariantCulture, $"Status = {Status}, Body = {Body.Length} bytes");
        return true;
    }
}

public static class LcuApiExtensions
{
    /// <summary>The JSON of a 2xx answer; null for any other status or a body that is not JSON.</summary>
    public static async Task<JsonNode?> GetJsonAsync(this ILcuApi api, string path, CancellationToken ct)
    {
        var response = await api.SendAsync(HttpMethod.Get, path, null, ct);
        return response.Ok ? response.Json() : null;
    }

    public static Task<LcuResponse> PostAsync(this ILcuApi api, string path, CancellationToken ct, string? jsonBody = null)
        => api.SendAsync(HttpMethod.Post, path, jsonBody, ct);
}
