using System.Management;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LobbyBuddy.Core.Config;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Windows.League;

/// <summary>Talks to the League client over its local HTTPS endpoint. The token is never exposed or logged.</summary>
public sealed partial class LcuClient : ILcuApi, IDisposable
{
    /// <summary>Every request gives up after this long, like the plugin's fetchWithTimeout(15000).</summary>
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(15);

    private readonly HttpClient _http;
    private readonly int _port;
    private readonly string _token;

    [GeneratedRegex(@"--app-port=(\d+)")]
    private static partial Regex PortArg();

    [GeneratedRegex(@"--remoting-auth-token=([^\s""]+)")]
    private static partial Regex TokenArg();

    public LcuClient(int port, string token, HttpMessageHandler? handler = null)
    {
        _port = port;
        _token = token;
        _http = new HttpClient(handler ?? Loopback.CreateHandler()) { BaseAddress = new Uri($"https://127.0.0.1:{port}") };
        _http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Basic",
            Convert.ToBase64String(Encoding.ASCII.GetBytes("riot:" + token)));
    }

    public static (int Port, string Token)? ParseCommandLine(string commandLine)
    {
        var port = PortArg().Match(commandLine);
        var token = TokenArg().Match(commandLine);
        if (!port.Success || !token.Success || !int.TryParse(port.Groups[1].Value, out var p)) return null;
        return (p, token.Groups[1].Value);
    }

    /// <summary>Connects via the client's command line, else the lockfile; null when the client is not running.</summary>
    public static LcuClient? Connect()
    {
        var fromProcess = ReadClientCommandLine();
        if (fromProcess is { } c) return new LcuClient(c.Port, c.Token);

        var install = LeagueInstall.Find();
        if (install is null) return null;
        var lockPath = Path.Combine(install, "lockfile");
        try
        {
            using var fs = new FileStream(lockPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(fs);
            return Lockfile.Parse(reader.ReadToEnd()) is { } l ? new LcuClient(l.Port, l.Password) : null;
        }
        catch (IOException) { return null; }
    }

    private static (int Port, string Token)? ReadClientCommandLine()
    {
        try
        {
            using var search = new ManagementObjectSearcher("SELECT CommandLine FROM Win32_Process WHERE Name = 'LeagueClientUx.exe'");
            foreach (var o in search.Get())
            {
                using (o)
                    if (o["CommandLine"] is string line && ParseCommandLine(line) is { } parsed) return parsed;
            }
        }
        catch (Exception e) when (e is ManagementException or System.Runtime.InteropServices.COMException or UnauthorizedAccessException) { }
        return null;
    }

    public async Task<JsonNode> GetAsync(string path, CancellationToken ct)
    {
        using var response = await _http.GetAsync(path, ct);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        return JsonNode.Parse(text) ?? throw new FormatException("Empty LCU response for " + path);
    }

    /// <summary>
    /// Sends a JSON body as UTF-8 application/json. Any status is returned; only a transport failure throws,
    /// and a request the client does not answer within <see cref="RequestTimeout"/> throws <see cref="TimeoutException"/>.
    /// </summary>
    public async Task<LcuResponse> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(RequestTimeout);
        using var request = new HttpRequestMessage(method, path);
        if (jsonBody is not null) request.Content = new StringContent(jsonBody, Encoding.UTF8, "application/json");
        try
        {
            using var response = await _http.SendAsync(request, timeout.Token);
            var body = await response.Content.ReadAsByteArrayAsync(timeout.Token);
            return new LcuResponse((int)response.StatusCode, body);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            // No path in the message: some carry a puuid.
            throw new TimeoutException("The League client did not answer within 15 s.");
        }
    }

    /// <summary>The client's event socket, with this client's port and token.</summary>
    public ILcuEventSocket CreateEventSocket() => new LcuSocket(_port, _token);

    public override string ToString() => nameof(LcuClient);

    public void Dispose() => _http.Dispose();
}

internal static class Loopback
{
    /// <summary>Normal validation, except that certificate errors are accepted for the exact host 127.0.0.1.</summary>
    public static HttpClientHandler CreateHandler() => new()
    {
        ServerCertificateCustomValidationCallback = (request, _, _, errors) =>
            errors == System.Net.Security.SslPolicyErrors.None || request.RequestUri?.Host == "127.0.0.1",
    };
}
