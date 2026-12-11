using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Core.Lobby;

/// <summary>A player's matchmade ARAM Mayhem games in the SGP shape, and where they were read: "sgp" or "client".</summary>
public sealed record MayhemGames(IReadOnlyList<JsonObject> Games, string Source);

/// <summary>
/// Match history (history.js): a player's matchmade ARAM Mayhem games from Riot's match-history service (SGP),
/// asked with the user's own entitlement token, with the client's local history as the fallback; and the teams
/// of the player's recent custom games. Game details read from the client are cached by game id and shared.
/// A handler passed in is not disposed with this history: the hub shares one between tool sets. <paramref name="log"/>
/// gets why the match server was not used and why custom-game history failed, never a token or a puuid.
/// </summary>
public sealed class MatchHistory(ILcuApi lcu, HttpMessageHandler? sgpHandler = null, TimeProvider? time = null, Action<string>? log = null)
    : IDisposable
{
    public const int PageSize = 50, MaxHistoryGames = 1000, ClientListEnd = 99, DetailConcurrency = 4, MaxCachedGames = 1000;

    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(60), TeamsTtl = TimeSpan.FromMinutes(5), RequestTimeout = TimeSpan.FromSeconds(15);

    private const string SgpSource = "sgp", ClientSource = "client", CustomType = "CUSTOM_GAME";
    private const int MaxReasonLength = 200, BlueTeam = 100, RedTeam = 200;

    // JS /i on an ASCII pattern folds ASCII letters only, so the letters are spelled as classes, not with IgnoreCase.
    private static readonly Regex SgpEndpoint = new(
        @"\A" + AnyCase("https://player-preferences-") + "([A-Za-z0-9]+)" + AnyCase(".pp.sgp.pvp.net") + @"/?\z",
        RegexOptions.CultureInvariant);
    private static readonly Regex Url = new(AnyCase("http") + "[Ss]?://[^" + JsText.Space + "]+", RegexOptions.CultureInvariant);
    private static readonly Regex Bearer = new(AnyCase("bearer") + "[" + JsText.Space + "]+[^" + JsText.Space + "]+", RegexOptions.CultureInvariant);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly HttpClient _http = CreateClient(sgpHandler);
    private readonly Lock _gate = new();
    // Client game details by game id, the oldest first; a read still running is in here too.
    private readonly OrderedDictionary<long, Task<JsonObject?>> _games = new();
    private readonly Dictionary<string, (DateTimeOffset At, IReadOnlyList<PastGame> Games)> _teams = new(StringComparer.Ordinal);

    /// <summary>The SGP base of a PlayerPreferences.ServiceEndpoint ("https://usw2-red.pp.sgp.pvp.net"), else null.</summary>
    public static string? SgpBaseFrom(string? endpoint)
    {
        var match = SgpEndpoint.Match(endpoint ?? "");
        return match.Success ? $"https://{match.Groups[1].Value}-red.pp.sgp.pvp.net" : null;
    }

    /// <summary>
    /// A client-API game (/lol-match-history/v1/games/&lt;id&gt;) in the SGP shape the rating reads, with each
    /// participant's puuid from participantIdentities and damageDealtToTurrets as damageDealtToBuildings. A field
    /// absent in the input is absent in the output; a null stays null. A list that is neither an array nor
    /// falsy, or a member of it that is not an object, throws <see cref="FormatException"/>, as the plugin fails.
    /// </summary>
    public static JsonObject FromClientGame(JsonObject game)
    {
        // The plugin's Map keyed by participantId: a later identity with the same id wins, also with no puuid.
        var puuids = new Dictionary<string, JsonNode?>(StringComparer.Ordinal);
        foreach (var identity in Members(game["participantIdentities"]))
        {
            if (KeyOf(identity, "participantId") is not { } key) continue;
            if (PuuidOf(identity, out var puuid)) puuids[key] = puuid;
            else puuids.Remove(key);
        }

        var participants = new JsonArray();
        foreach (var p in Members(game["participants"]))
        {
            // p.stats || {}: a stats value that is not an object has none of the fields.
            var stats = p["stats"];
            var row = new JsonObject();
            if (KeyOf(p, "participantId") is { } key && puuids.TryGetValue(key, out var puuid)) row["puuid"] = puuid?.DeepClone();
            Copy(p, "teamId", row);
            Copy(stats, "win", row);
            Copy(p, "championId", row);
            Copy(stats, "kills", row);
            Copy(stats, "deaths", row);
            Copy(stats, "assists", row);
            Copy(stats, "totalDamageDealtToChampions", row);
            Copy(stats, "totalDamageTaken", row);
            Copy(stats, "timeCCingOthers", row);
            Copy(stats, "damageDealtToTurrets", row, "damageDealtToBuildings");
            Copy(stats, "totalMinionsKilled", row);
            Copy(stats, "gameEndedInEarlySurrender", row);
            Copy(stats, "teamEarlySurrendered", row);
            participants.Add(row);
        }

        var result = new JsonObject();
        Copy(game, "gameMode", result);
        Copy(game, "gameType", result);
        Copy(game, "gameCreation", result);
        Copy(game, "gameDuration", result);
        result["participants"] = participants;
        return result;
    }

    /// <summary>
    /// The error text for a log line or an exception: the message with <paramref name="secret"/> as &lt;token&gt;,
    /// every http(s) URL as &lt;url&gt; and every "Bearer x" as "Bearer &lt;token&gt;", cut to 200 characters.
    /// </summary>
    public static string ReasonOf(Exception e, string? secret) => ReasonOf(e, secret, null);

    /// <summary><see cref="ReasonOf(Exception, string?)"/> that also writes <paramref name="puuid"/> as &lt;puuid&gt;, so a reason never names the player.</summary>
    internal static string ReasonOf(Exception e, string? secret, string? puuid)
    {
        var text = e.Message.Length > 0 ? e.Message : e.GetType().Name;
        if (!string.IsNullOrEmpty(secret)) text = text.Replace(secret, "<token>", StringComparison.Ordinal);
        if (!string.IsNullOrEmpty(puuid)) text = text.Replace(puuid, "<puuid>", StringComparison.Ordinal);
        text = Url.Replace(text, "<url>");
        text = Bearer.Replace(text, "Bearer <token>");
        return text.Length > MaxReasonLength ? text[..MaxReasonLength] : text;
    }

    /// <summary>
    /// The player's newest matchmade Mayhem games of the last 60 days, at most 50: from SGP, else (logged) from the
    /// client's history. Throws, with a message cleaned by <see cref="ReasonOf(Exception, string?)"/>, when both fail.
    /// </summary>
    public async Task<MayhemGames> FetchMayhemGamesAsync(string puuid, CancellationToken ct)
    {
        var cutoff = _time.GetUtcNow().ToUnixTimeMilliseconds() - (long)MaxAge.TotalMilliseconds;
        try
        {
            return new MayhemGames(await SgpGamesAsync(puuid, cutoff, ct), SgpSource);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            log?.Invoke($"ratings: match server not used ({ReasonOf(e, null, puuid)}), reading client history");
        }
        try
        {
            return new MayhemGames(await ClientGamesAsync(puuid, cutoff, ct), ClientSource);
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            throw new HttpRequestException(ReasonOf(e, null, puuid));
        }
    }

    /// <summary>
    /// The player's newest two custom games, newest first, each with the puuids of team 100 then team 200; a game
    /// whose details cannot be read is skipped, one with fewer than two players dropped. Cached for 5 minutes per
    /// player; a failure gives [] (logged) and is not cached.
    /// </summary>
    public async Task<IReadOnlyList<PastGame>> RecentCustomTeamsAsync(string puuid, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_teams.TryGetValue(puuid, out var hit) && _time.GetUtcNow() - hit.At < TeamsTtl) return hit.Games;
        }
        try
        {
            var entries = Listed(await LcuJsonAsync(LcuPaths.MatchList(puuid), ct))
                .Where(g => JsValue.Text(JsValue.Get(g, "gameType")) == CustomType && double.IsFinite(CreationOf(g)))
                .OrderByDescending(CreationOf) // stable, like Array.prototype.sort
                .Take(Variety.RecentCustomGames)
                .ToList();
            var details = await MapLimitAsync(entries, DetailConcurrency, entry => ClientGameAsync(GameIdOf(entry), ct));
            var games = new List<PastGame>();
            for (var i = 0; i < entries.Count; i++)
            {
                if (details[i] is not { } detail) continue;
                IReadOnlyList<string>[] teams = [TeamOf(detail, BlueTeam), TeamOf(detail, RedTeam)];
                if (teams[0].Count + teams[1].Count < 2) continue;
                // Number(detail.gameCreation) || the list's time.
                var at = CreationOf(detail);
                if (double.IsNaN(at) || at == 0) at = CreationOf(entries[i]);
                games.Add(new PastGame((long)at, teams));
            }
            lock (_gate) _teams[puuid] = (_time.GetUtcNow(), games);
            return games;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            return [];
        }
        catch (Exception e)
        {
            log?.Invoke($"custom games: history not read ({ReasonOf(e, null, puuid)})");
            return [];
        }
    }

    public void Dispose() => _http.Dispose();

    /// <summary>The match server's own handler. It follows no redirect: that would make the app contact another host.</summary>
    internal static SocketsHttpHandler CreateSgpHandler() => new() { AllowAutoRedirect = false };

    private static HttpClient CreateClient(HttpMessageHandler? handler)
    {
        var http = new HttpClient(handler ?? CreateSgpHandler(), disposeHandler: handler is null) { Timeout = RequestTimeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd(AppInfo.UserAgent);
        http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        return http;
    }

    private async Task<List<JsonObject>> SgpGamesAsync(string puuid, long cutoff, CancellationToken ct)
    {
        // The token stays in this variable; it goes out only in the header of each SGP request.
        var token = JsValue.Text(JsValue.Get(await LcuJsonAsync(LcuPaths.EntitlementsToken, ct), "accessToken"));
        try
        {
            var prefs = await LcuJsonAsync(LcuPaths.PlayerPreferences, ct);
            var sgpBase = SgpBaseFrom(JsValue.Text(JsValue.Get(prefs, "ServiceEndpoint")));
            if (sgpBase is null || string.IsNullOrEmpty(token)) throw new HttpRequestException("No match server available");
            var found = new List<JsonObject>();
            for (var start = 0; start < MaxHistoryGames; start += PageSize)
            {
                var url = string.Create(CultureInfo.InvariantCulture,
                    $"{sgpBase}/match-history-query/v1/products/lol/player/{puuid}/SUMMARY?startIndex={start}&count={PageSize}");
                var answer = await SgpJsonAsync(url, token, ct) ?? throw new FormatException("The match server answered null.");
                var page = ArrayOrEmpty(JsValue.Get(answer, "games"));
                var reachedOld = false;
                foreach (var entry in page)
                {
                    var game = JsValue.Get(entry, "json");
                    if (!JsValue.IsTruthy(game)) continue;
                    if (IsOld(game, cutoff)) reachedOld = true;
                    else if (IsRated(game)) found.Add((JsonObject)game!);
                }
                if (found.Count >= Rating.RatingGames || reachedOld || page.Count < PageSize) break;
            }
            return found.Count > Rating.RatingGames ? found.GetRange(0, Rating.RatingGames) : found;
        }
        catch (Exception e) when (e is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // An error from here may echo the request: never let the token or the puuid out, nor the original exception.
            throw new HttpRequestException(ReasonOf(e, token, puuid));
        }
    }

    private async Task<List<JsonObject>> ClientGamesAsync(string puuid, long cutoff, CancellationToken ct)
    {
        var ids = Listed(await LcuJsonAsync(LcuPaths.MatchList(puuid), ct))
            .Where(g => IsRated(g) && !IsOld(g, cutoff))
            .Take(Rating.RatingGames)
            .Select(GameIdOf)
            .ToList();
        var games = await MapLimitAsync(ids, DetailConcurrency, id => ClientGameAsync(id, ct));
        return [.. games.OfType<JsonObject>()];
    }

    /// <summary>
    /// One game's details in the SGP shape, or null when they cannot be read. A game shared by several players is
    /// read once; a failed or cancelled read leaves the cache, so a later load tries it again, and a caller waiting
    /// on a read whose own caller was cancelled reads the game itself. The oldest game leaves a full cache.
    /// </summary>
    private async Task<JsonObject?> ClientGameAsync(long? gameId, CancellationToken ct)
    {
        if (gameId is not { } id) return null;
        var read = new TaskCompletionSource<JsonObject?>();
        Task<JsonObject?>? cached;
        lock (_gate)
        {
            if (!_games.TryGetValue(id, out cached))
            {
                if (_games.Count >= MaxCachedGames) _games.RemoveAt(0);
                _games.Add(id, read.Task);
            }
        }
        if (cached is not null)
        {
            try
            {
                return await cached;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                // The caller that was reading the game was cancelled (the read has left the cache); this caller still
                // wants it.
                return await ClientGameAsync(gameId, ct);
            }
        }

        try
        {
            var detail = await LcuJsonAsync(LcuPaths.MatchGame(id), ct) as JsonObject ?? throw new FormatException("The game is not an object.");
            var game = FromClientGame(detail);
            read.SetResult(game);
            return game;
        }
        catch (Exception e)
        {
            lock (_gate)
            {
                if (_games.TryGetValue(id, out var current) && current == read.Task) _games.Remove(id);
            }
            if (e is OperationCanceledException && ct.IsCancellationRequested)
            {
                read.SetCanceled(ct);
                throw;
            }
            read.SetResult(null);
            return null;
        }
    }

    /// <summary>The JSON of a 2xx client answer (null for JSON null); another status or a body that is not JSON throws, as the plugin's getJson.</summary>
    private async Task<JsonNode?> LcuJsonAsync(string path, CancellationToken ct)
    {
        var response = await lcu.SendAsync(HttpMethod.Get, path, null, ct);
        if (!response.Ok) throw StatusFailure(response.Status);
        return JsonNode.Parse(response.Body);
    }

    private async Task<JsonNode?> SgpJsonAsync(string url, string token, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw StatusFailure((int)response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsByteArrayAsync(ct));
    }

    private static HttpRequestException StatusFailure(int status) =>
        new(string.Create(CultureInfo.InvariantCulture, $"Request failed with status {status}"));

    /// <summary>Runs <paramref name="read"/> over <paramref name="items"/> with at most <paramref name="limit"/> at once; results keep their order.</summary>
    private static async Task<TResult[]> MapLimitAsync<TItem, TResult>(IReadOnlyList<TItem> items, int limit, Func<TItem, Task<TResult>> read)
    {
        var results = new TResult[items.Count];
        var next = -1;
        async Task WorkAsync()
        {
            int i;
            while ((i = Interlocked.Increment(ref next)) < items.Count) results[i] = await read(items[i]);
        }
        var workers = new Task[Math.Min(limit, items.Count)];
        for (var w = 0; w < workers.Length; w++) workers[w] = WorkAsync();
        await Task.WhenAll(workers);
        return results;
    }

    // A game the rating counts: matchmade ARAM Mayhem.
    private static bool IsRated(JsonNode? game) =>
        JsValue.Text(JsValue.Get(game, "gameMode")) == Rating.MayhemMode && JsValue.Text(JsValue.Get(game, "gameType")) == Rating.MatchedType;

    // Known to be older than the cutoff; a game without a numeric creation time is kept.
    private static bool IsOld(JsonNode? game, long cutoff) => CreationOf(game) < cutoff;

    private static double CreationOf(JsonNode? game) => JsValue.Number(JsValue.Get(game, "gameCreation"));

    private static long? GameIdOf(JsonNode? game) =>
        JsValue.Get(game, "gameId") is JsonValue value && value.TryGetValue<long>(out var id) ? id : null;

    // The games of a match list answer (list.games.games).
    private static List<JsonNode?> Listed(JsonNode? list) => ArrayOrEmpty(JsValue.Get(JsValue.Get(list, "games"), "games"));

    // The puuids of one team in an SGP-shaped game, each once, in order.
    private static List<string> TeamOf(JsonObject game, int teamId)
    {
        var team = new List<string>();
        foreach (var p in ArrayOrEmpty(game["participants"]))
        {
            var id = JsValue.Get(p, "teamId");
            if (id?.GetValueKind() != JsonValueKind.Number || JsValue.Number(id) != teamId) continue;
            if (JsValue.Text(JsValue.Get(p, "puuid")) is { Length: > 0 } puuid && !team.Contains(puuid, StringComparer.Ordinal)) team.Add(puuid);
        }
        return team;
    }

    // JS `value || []` iterated: an array's items, nothing for a falsy value; anything else fails, as the plugin does.
    private static List<JsonNode?> ArrayOrEmpty(JsonNode? value)
    {
        if (value is JsonArray array) return [.. array];
        if (!JsValue.IsTruthy(value)) return [];
        throw new FormatException("A list is not an array.");
    }

    // The members of a list as objects; a member that is not an object fails, as reading its fields does in the plugin.
    private static IEnumerable<JsonObject> Members(JsonNode? list) =>
        ArrayOrEmpty(list).Select(m => m as JsonObject ?? throw new FormatException("A list member is not an object."));

    // identity.player && identity.player.puuid: false when that is undefined; a falsy player is the value itself.
    private static bool PuuidOf(JsonObject identity, out JsonNode? puuid)
    {
        puuid = null;
        if (!JsValue.TryGet(identity, "player", out var player)) return false;
        if (JsValue.IsTruthy(player)) return JsValue.TryGet(player, "puuid", out puuid);
        puuid = player;
        return true;
    }

    // A Map key for obj[name] with SameValueZero semantics; null for an object or array, which equals no other value.
    private static string? KeyOf(JsonNode? obj, string name)
    {
        if (!JsValue.TryGet(obj, name, out var value)) return "undefined";
        return value?.GetValueKind() switch
        {
            null or JsonValueKind.Null => "null",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Number => "n:" + (JsValue.Number(value) is var n && n == 0 ? 0 : n).ToString("R", CultureInfo.InvariantCulture),
            JsonValueKind.String => "s:" + JsValue.Text(value),
            _ => null,
        };
    }

    private static void Copy(JsonNode? from, string name, JsonObject to, string? toName = null)
    {
        if (JsValue.TryGet(from, name, out var value)) to[toName ?? name] = value?.DeepClone();
    }

    // The pattern for an ASCII literal whose letters match either case.
    private static string AnyCase(string literal)
    {
        var pattern = new StringBuilder();
        foreach (var c in literal)
        {
            if (char.IsAsciiLetter(c)) pattern.Append('[').Append(char.ToUpperInvariant(c)).Append(char.ToLowerInvariant(c)).Append(']');
            else pattern.Append(Regex.Escape(c.ToString()));
        }
        return pattern.ToString();
    }
}
