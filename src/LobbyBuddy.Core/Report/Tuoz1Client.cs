using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Report;

/// <summary>
/// Talks to Tuoz1 Bot: the binding check and the game report. Every failure becomes a status; only the caller's own
/// cancellation throws. The token goes in each request's header and is kept nowhere else.
/// </summary>
public sealed class Tuoz1Client(HttpMessageHandler? handler = null) : IDisposable
{
    public static readonly TimeSpan PingTimeout = TimeSpan.FromSeconds(90), MatchTimeout = TimeSpan.FromSeconds(60);

    private readonly HttpClient _http = new(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }, disposeHandler: handler is null)
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>Asks which accounts the token's Discord account has bound; the Riot ID, when given, is checked too.</summary>
    public async Task<BindingCheck> PingAsync(string token, string? gameName, string? tagLine, CancellationToken ct)
    {
        var url = BotProtocol.Server + BotProtocol.PingPath;
        if (!string.IsNullOrEmpty(gameName) && !string.IsNullOrEmpty(tagLine))
            url += "?game_name=" + Uri.EscapeDataString(gameName) + "&tag_line=" + Uri.EscapeDataString(tagLine);
        var answer = await SendAsync(HttpMethod.Get, url, token, null, PingTimeout, ct);
        return answer is { } a ? BotProtocol.ParsePing(a.Status, a.Body) : new BindingCheck(BindingStatus.Unreachable, 0);
    }

    /// <summary>Sends one game report.</summary>
    public async Task<ReportStatus> PostMatchAsync(string token, JsonObject payload, CancellationToken ct)
    {
        var answer = await SendAsync(HttpMethod.Post, BotProtocol.Server + BotProtocol.MatchPath, token,
            payload.ToJsonString(), MatchTimeout, ct);
        return answer is { } a ? BotProtocol.Classify(a.Status, a.Body) : ReportStatus.Failed;
    }

    public void Dispose() => _http.Dispose();

    // The status and body, or null when no answer came (transport failure or timeout).
    private async Task<(int Status, string Body)?> SendAsync(HttpMethod method, string url, string token, string? json,
        TimeSpan timeout, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        using var request = new HttpRequestMessage(method, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        request.Headers.UserAgent.ParseAdd(AppInfo.UserAgent);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, limit.Token);
            var body = await response.Content.ReadAsStringAsync(limit.Token);
            return ((int)response.StatusCode, body);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException && !ct.IsCancellationRequested)
        {
            return null;
        }
    }
}
