using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace LobbyBuddy.Core.Mirror;

/// <summary>
/// Brings the mirror folder up to date with the release assets. Every changed file is downloaded to a
/// <c>.part</c> file and verified first; nothing is installed unless all of them match the manifest.
/// </summary>
public sealed class MirrorSync
{
    public sealed record MirrorSyncResult(bool Ok, IReadOnlyList<string> Updated, string? Error);

    private const int MaxRedirects = 5;
    private static readonly TimeSpan Overall = TimeSpan.FromMinutes(10);

    private readonly MirrorFolder _folder;
    private readonly TimeProvider _time;
    private readonly HttpClient _http;

    public MirrorSync(MirrorFolder folder, HttpMessageHandler? handler = null, TimeProvider? time = null)
    {
        _folder = folder;
        _time = time ?? TimeProvider.System;
        // Redirects (GitHub sends assets to another host) are followed here, so the same limits apply to every hop.
        _http = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
    }

    public async Task<MirrorSyncResult> SyncAsync(CancellationToken ct)
    {
        using var timeout = new CancellationTokenSource(Overall, _time);
        using var overall = CancellationTokenSource.CreateLinkedTokenSource(ct, timeout.Token);
        string? current = null; // the asset being downloaded: its part is unverified
        try
        {
            Directory.CreateDirectory(_folder.Dir);
            _folder.SweepZips(); // dropped versions the last run could not delete
            var manifestText = System.Text.Encoding.UTF8.GetString(await DownloadBytesAsync("manifest.json", MirrorSource.MaxManifestBytes, overall.Token));
            var manifest = MirrorManifest.Parse(manifestText);

            var wanted = new List<MirrorAsset>();
            if (manifest.VersionsFile is { } vf) wanted.Add(vf);
            wanted.AddRange(manifest.Versions.Select(v => new MirrorAsset(v.Asset, v.Size, v.Sha256)));
            _folder.SweepParts(wanted.Select(a => a.Asset)); // parts of assets this manifest no longer names
            foreach (var asset in wanted)
                if (asset.Size > (asset.Asset.EndsWith(".zip", StringComparison.Ordinal) ? MirrorSource.MaxZipBytes : MirrorSource.MaxEntryBytes))
                    throw new InvalidDataException($"{asset.Asset} is larger than allowed ({asset.Size} bytes)");

            var changed = wanted.Where(a => !_folder.Matches(a)).ToList();
            foreach (var asset in changed)
            {
                current = asset.Asset;
                await DownloadVerifiedAsync(asset, overall.Token);
                current = null;
            }

            _folder.Install(changed.Select(a => a.Asset));
            _folder.SaveManifest(manifest);
            _folder.SweepZips(); // only now: the new manifest no longer names the dropped versions
            _folder.SweepParts([]);
            return new MirrorSyncResult(true, changed.Select(a => a.Asset).ToList(), null);
        }
        catch (Exception ex) when (!(ex is OperationCanceledException && ct.IsCancellationRequested))
        {
            // A wrong hash, a 404 or a dropped connection may just be the publish window of the daily job:
            // the previous files stay and the next sync retries. Parts that were verified stay too; only the file that
            // was in flight is dropped.
            if (current is not null)
                try { File.Delete(_folder.PartPath(current)); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
            return new MirrorSyncResult(false, [], ex.Message);
        }
    }

    private async Task<byte[]> DownloadBytesAsync(string asset, long limit, CancellationToken ct)
    {
        using var response = await GetAsync(asset, ct);
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        using var buffer = new MemoryStream();
        await CopyLimitedAsync(body, buffer, limit, ct);
        return buffer.ToArray();
    }

    private async Task DownloadVerifiedAsync(MirrorAsset asset, CancellationToken ct)
    {
        var part = _folder.PartPath(asset.Asset);
        if (_folder.PartMatches(asset))
        {
            // Verified by an earlier attempt that failed later; only the zip's entry sizes are checked again.
            if (asset.Asset.EndsWith(".zip", StringComparison.Ordinal)) CheckZip(part, asset.Asset);
            return;
        }
        using var response = await GetAsync(asset.Asset, ct);
        await using (var body = await response.Content.ReadAsStreamAsync(ct))
        await using (var file = new FileStream(part, FileMode.Create, FileAccess.Write, FileShare.None))
            await CopyLimitedAsync(body, file, asset.Size, ct);

        var info = new FileInfo(part);
        if (info.Length != asset.Size) throw new InvalidDataException($"{asset.Asset} has {info.Length} bytes, the manifest says {asset.Size}");
        string sha;
        await using (var check = File.OpenRead(part)) sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(check, ct));
        if (sha != asset.Sha256) throw new InvalidDataException($"{asset.Asset} does not match the manifest's SHA-256");
        if (asset.Asset.EndsWith(".zip", StringComparison.Ordinal)) CheckZip(part, asset.Asset);
    }

    private static void CheckZip(string path, string name)
    {
        using var zip = ZipFile.OpenRead(path);
        foreach (var entry in zip.Entries)
            if (entry.Length > MirrorSource.MaxEntryBytes)
                throw new InvalidDataException($"{name} has an entry over {MirrorSource.MaxEntryBytes / (1024 * 1024)} MB");
    }

    private static async Task CopyLimitedAsync(Stream from, Stream to, long limit, CancellationToken ct)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await from.ReadAsync(buffer, ct)) > 0)
        {
            total += read;
            if (total > limit) throw new InvalidDataException($"download is larger than the expected {limit} bytes");
            await to.WriteAsync(buffer.AsMemory(0, read), ct);
        }
    }

    /// <summary>GETs a release asset, following up to five https redirects; any status but 200 is a failure.</summary>
    private async Task<HttpResponseMessage> GetAsync(string asset, CancellationToken ct)
    {
        var uri = new Uri(MirrorSource.BaseUrl, asset);
        for (var hop = 0; ; hop++)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
            if (response.StatusCode is HttpStatusCode.Moved or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                var location = response.Headers.Location;
                response.Dispose();
                if (location is null || hop >= MaxRedirects) throw new HttpRequestException($"too many or empty redirects for {asset}");
                uri = location.IsAbsoluteUri ? location : new Uri(uri, location);
                if (uri.Scheme != Uri.UriSchemeHttps) throw new HttpRequestException($"{asset} was redirected to a non-https address");
                continue;
            }
            if (response.StatusCode != HttpStatusCode.OK)
            {
                var status = (int)response.StatusCode;
                response.Dispose();
                throw new HttpRequestException($"GitHub answered HTTP {status} for {asset}");
            }
            return response;
        }
    }
}
