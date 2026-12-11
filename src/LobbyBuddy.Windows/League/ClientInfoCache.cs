using System.Text.Json;
using System.Text.Json.Nodes;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Config;

namespace LobbyBuddy.Windows.League;

public sealed record ClientInfo(string Locale, JsonNode AugmentTable, DateTimeOffset SavedAt);

/// <summary>
/// Keeps the client language and augment table so they are known while the client is closed. Saves no secrets.
/// A failed save (antivirus lock, full disk) is reported to <paramref name="saveFailed"/> and the fresh data is still returned.
/// </summary>
public sealed class ClientInfoCache(string path, Action<Exception>? saveFailed = null)
{
    public async Task<ClientInfo?> RefreshAsync(LcuClient? lcu, string? installDir, CancellationToken ct)
    {
        if (lcu is not null)
        {
            try
            {
                var region = await lcu.GetAsync("/riotclient/region-locale", ct);
                var table = await lcu.GetAsync("/lol-game-data/assets/v1/cherry-augments.json", ct);
                if (region["locale"]?.GetValue<string>() is { Length: > 0 } locale)
                {
                    var fresh = new ClientInfo(locale, table, DateTimeOffset.UtcNow);
                    try { Save(fresh); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException) { saveFailed?.Invoke(e); }
                    return fresh;
                }
            }
            catch (Exception e) when (e is HttpRequestException or FormatException or JsonException or InvalidOperationException) { }
        }

        var saved = Load();
        if (saved is null) return null;
        if (installDir is not null)
        {
            try
            {
                var yaml = Path.Combine(installDir, "Config", "LeagueClientSettings.yaml");
                if (File.Exists(yaml) && ClientSettings.ReadLocale(File.ReadAllText(yaml)) is { } locale)
                    saved = saved with { Locale = locale };
            }
            catch (IOException) { }
        }
        return saved;
    }

    private void Save(ClientInfo info)
    {
        var json = new JsonObject
        {
            ["locale"] = info.Locale,
            ["savedAt"] = info.SavedAt.ToString("O"),
            ["augments"] = info.AugmentTable.DeepClone(),
        };
        AtomicFile.WriteAllText(path, json.ToJsonString());
    }

    private ClientInfo? Load()
    {
        try
        {
            if (!File.Exists(path)) return null;
            var json = JsonNode.Parse(File.ReadAllText(path));
            if (json?["locale"]?.GetValue<string>() is not { } locale || json["augments"] is not { } table) return null;
            var savedAt = DateTimeOffset.TryParse(json["savedAt"]?.GetValue<string>(), out var t) ? t : DateTimeOffset.MinValue;
            return new ClientInfo(locale, table.DeepClone(), savedAt);
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException) { return null; }
    }
}
