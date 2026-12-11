using System.Net;
using System.Text;

namespace LobbyBuddy.Core.Tests.Report;

/// <summary>
/// Tuoz1 Bot for tests: records every request and answers from <see cref="Respond"/> (200 with
/// <c>{"guilds":[{"status":"broadcast"}]}</c> by default). Nothing reaches the network.
/// </summary>
internal sealed class FakeBot : HttpMessageHandler
{
    public sealed record Seen(HttpMethod Method, Uri Url, string? Authorization, string UserAgent, string? ContentType, string? Body);

    private readonly List<Seen> _requests = [];

    public Func<Seen, Task<HttpResponseMessage>> Respond { get; set; } =
        _ => Task.FromResult(Answer(200, """{"guilds":[{"status":"broadcast"}]}"""));

    public IReadOnlyList<Seen> Requests { get { lock (_requests) return [.. _requests]; } }

    public IReadOnlyList<Seen> Reports => Requests.Where(r => r.Url.AbsolutePath == "/api/companion/match").ToList();

    public IReadOnlyList<Seen> Pings => Requests.Where(r => r.Url.AbsolutePath == "/api/companion/ping").ToList();

    public static HttpResponseMessage Answer(int status, string body = "") =>
        new((HttpStatusCode)status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    /// <summary>Answers every report with <paramref name="body"/> and every ping with two bindings.</summary>
    public void ReportAnswer(int status, string body = "") => Respond = seen => Task.FromResult(
        seen.Url.AbsolutePath == "/api/companion/ping" ? Answer(200, """{"bindings":[{},{}]}""") : Answer(status, body));

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(ct);
        var seen = new Seen(request.Method, request.RequestUri!, request.Headers.Authorization?.ToString(),
            request.Headers.UserAgent.ToString(), request.Content?.Headers.ContentType?.MediaType, body);
        lock (_requests) _requests.Add(seen);
        return await Respond(seen);
    }
}
