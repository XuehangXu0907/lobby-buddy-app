using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core.Mirror;

namespace LobbyBuddy.Core.Rates;

/// <summary>
/// Keeps the champion win-rate table: the last good file from the cache at once, and a fresh one from GitHub at most once
/// per local day (counted from the last successful fetch, across restarts). A failed fetch is tried again after
/// <see cref="RetryAfter"/>; it never replaces good rates. Only the lobby-buddy-data release on GitHub is contacted, never
/// resg.top. Nothing public throws.
/// </summary>
public sealed class ChampionRatesFeed : IDisposable
{
    /// <summary>
    /// The table the data repository's daily job computes from its resg.top mirror into the mirror's release (resg.top
    /// since 2026-12-11, Hexdata before), so the app reads it like every mirror file. The credit line comes from the file.
    /// </summary>
    public static readonly Uri Source = new(MirrorSource.BaseUrl, "winrates.json");

    public static readonly TimeSpan RetryAfter = TimeSpan.FromHours(1);
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);
    public const int MaxBytes = 1024 * 1024;
    public const string CacheFileName = "champion-rates.json";

    private readonly string _cachePath;
    private readonly TimeProvider _time;
    private readonly Action<string> _log;
    private readonly HttpClient _http;
    private readonly CancellationTokenSource _life = new();
    private DateTimeOffset? _lastSuccess, _lastFailure;
    private bool _fetching, _disposed;

    /// <param name="folder">Where the cache lives; created on the first good fetch.</param>
    /// <param name="handler">Tests pass a fake; null: a real handler.</param>
    public ChampionRatesFeed(string folder, TimeProvider time, HttpMessageHandler? handler = null, Action<string>? log = null)
    {
        _cachePath = Path.Combine(folder, CacheFileName);
        _time = time;
        _log = log ?? (_ => { });
        // GitHub sends release assets to another host: a few https redirects are followed (never to http).
        _http = new HttpClient(handler ?? new SocketsHttpHandler { MaxAutomaticRedirections = 5 }, disposeHandler: handler is null)
        {
            Timeout = Timeout,
        };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        LoadCache();
    }

    /// <summary>The last good table, or null when there has never been one.</summary>
    public ChampionRates? Current { get; private set; }

    /// <summary>Raised after a fetch brought a good table.</summary>
    public event Action? Changed;

    /// <summary>
    /// Fetches the table when it is due: not while a fetch runs, not when the last success was today (local), and not
    /// within <see cref="RetryAfter"/> of a failure.
    /// </summary>
    public async Task RefreshAsync(CancellationToken ct)
    {
        if (_disposed || _fetching || !Due()) return;
        _fetching = true;
        try
        {
            // HttpClient.Timeout ends once the headers are in (ResponseHeadersRead), so this deadline also covers a body
            // that stalls; without it one dead connection would block every later refresh.
            using var deadline = new CancellationTokenSource(Timeout, _time);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, _life.Token, deadline.Token);
            var text = await DownloadAsync(linked.Token);
            var rates = text is null ? null : ChampionRates.Parse(text);
            if (rates is null || text is null)
            {
                Fail(text is null ? "no file" : "unusable file");
                return;
            }
            Current = rates;
            _lastSuccess = _time.GetUtcNow();
            _lastFailure = null;
            SaveCache(text);
            RaiseChanged();
        }
        catch (Exception e)
        {
            Fail(e.GetType().Name);
        }
        finally
        {
            _fetching = false;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _life.Cancel();
        _http.Dispose();
        _life.Dispose();
    }

    private bool Due()
    {
        var now = _time.GetUtcNow();
        if (_lastSuccess is { } success && LocalDate(success) == LocalDate(now)) return false;
        return _lastFailure is not { } failure || now - failure >= RetryAfter;
    }

    private DateTime LocalDate(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, _time.LocalTimeZone).Date;

    // The body as text, or null for an answer that is not 2xx or is larger than MaxBytes.
    private async Task<string?> DownloadAsync(CancellationToken ct)
    {
        using var response = await _http.GetAsync(Source, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode || response.Content.Headers.ContentLength > MaxBytes) return null;
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk, ct)) > 0)
        {
            if (buffer.Length + read > MaxBytes) return null;
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    private void Fail(string why)
    {
        _lastFailure = _time.GetUtcNow();
        _log($"champion rates: fetch failed ({why})");
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            if (JsonNode.Parse(File.ReadAllText(_cachePath)) is not JsonObject cache
                || cache["fetchedUtc"] is not JsonValue fetched || !fetched.TryGetValue<DateTimeOffset>(out var at)
                || cache["body"] is not JsonValue body || !body.TryGetValue<string>(out var text)
                || ChampionRates.Parse(text) is not { } rates)
            {
                return;
            }
            Current = rates;
            _lastSuccess = at;
        }
        catch (Exception e)
        {
            _log($"champion rates: cache unreadable ({e.GetType().Name})");
        }
    }

    private void SaveCache(string text)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            var cache = new JsonObject { ["fetchedUtc"] = _lastSuccess, ["body"] = text };
            AtomicFile.WriteAllText(_cachePath, cache.ToJsonString());
        }
        catch (Exception e)
        {
            _log($"champion rates: cache not written ({e.GetType().Name})");
        }
    }

    // A failing listener must not break the feed.
    private void RaiseChanged()
    {
        try
        {
            Changed?.Invoke();
        }
        catch (Exception e)
        {
            _log($"champion rates: listener failed ({e.GetType().Name})");
        }
    }
}
