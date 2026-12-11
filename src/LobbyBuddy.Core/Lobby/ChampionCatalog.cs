using System.Text.Json.Nodes;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Lobby;

/// <summary>Champion names and icons from the client. Runs on the lobby's one synchronization context.</summary>
public sealed class ChampionCatalog(ILcuApi lcu)
{
    private readonly Dictionary<int, byte[]> _icons = [];
    private IReadOnlyDictionary<int, string> _names = new Dictionary<int, string>();

    /// <summary>Champion id to name, from the last successful <see cref="LoadAsync"/>.</summary>
    public IReadOnlyDictionary<int, string> Names => _names;

    /// <summary>Reads champion-summary.json (ids above 0). A failure keeps what was loaded before.</summary>
    public async Task LoadAsync(CancellationToken ct)
    {
        try
        {
            if (await lcu.GetJsonAsync(LcuPaths.ChampionSummary, ct) is not JsonArray list) return;
            Dictionary<int, string> names = [];
            foreach (var item in list)
            {
                if (item is JsonObject obj && obj["id"] is JsonValue id && id.TryGetValue<int>(out var number) && number > 0
                    && obj["name"] is JsonValue name && name.TryGetValue<string>(out var text))
                {
                    names[number] = text;
                }
            }
            _names = names;
        }
        catch (Exception)
        {
            // Offline or cancelled: the old names stay.
        }
    }

    /// <summary>The icon's PNG bytes, read from the client once per champion; null when unavailable.</summary>
    public async Task<byte[]?> IconAsync(int championId, CancellationToken ct)
    {
        if (_icons.TryGetValue(championId, out var cached)) return cached;
        try
        {
            var response = await lcu.SendAsync(HttpMethod.Get, LcuPaths.ChampionIcon(championId), null, ct);
            if (!response.Ok || response.Body.Length == 0) return null;
            _icons[championId] = response.Body;
            return response.Body;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
