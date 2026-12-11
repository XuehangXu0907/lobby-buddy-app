using System.Text.Json.Nodes;
using LobbyBuddy.Core.Session;

namespace LobbyBuddy.Windows.League;

/// <summary>Reads the in-game Live Client Data API (game time, player champion). Never touches the game process.</summary>
public sealed class LiveClientApi
{
    private static readonly Uri Endpoint = new("https://127.0.0.1:2999/liveclientdata/allgamedata");
    private readonly HttpClient _http;

    public LiveClientApi(HttpMessageHandler? handler = null)
        => _http = new HttpClient(handler ?? Loopback.CreateHandler()) { Timeout = Timeout.InfiniteTimeSpan };

    public async Task<LiveSnapshot?> TryGetAsync(CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromMilliseconds(1500));
            using var response = await _http.GetAsync(Endpoint, timeout.Token);
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(timeout.Token);
            return LiveClientParser.Parse(JsonNode.Parse(text)!);
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException or FormatException
            or System.Text.Json.JsonException or NullReferenceException or InvalidOperationException)
        {
            return null;
        }
    }
}
