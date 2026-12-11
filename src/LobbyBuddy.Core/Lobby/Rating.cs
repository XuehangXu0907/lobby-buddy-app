using System.Text.Json.Nodes;

namespace LobbyBuddy.Core.Lobby;

/// <summary>One game's score (0-100) and the role item left out of it: "damage", "taken", "cc" or "protect".</summary>
public sealed record GameScore(double Score, string Dropped);

/// <summary>A player's rating and the number of games it is made of.</summary>
public sealed record RatingResult(double Rating, int Count);

/// <summary>
/// The Mayhem rating (rating.js itemScore, gameWeights, gameScore, and playerRating's rating and
/// count) from a player's games in the SGP shape. Ratings feed the balance only; they are never shown.
/// </summary>
public static class Rating
{
    public const string MayhemMode = "KIWI", MatchedType = "MATCHED_GAME";
    public const int RatingGames = 50, HalfLifeGames = 20, MinGames = 5;
    public const double Neutral = 50;

    private const double MinDuration = 300;

    // The plugin's WEIGHTS keys, in its order: the order a game's score is summed in.
    private enum Item { Damage, Kp, Taken, Cc, Protect, Win, Structures, Minions }

    private static readonly double[] Weights = [0.18, 0.22, 0.15, 0.15, 0.1, 0.1, 0.05, 0.05];

    // Items that depend on what the champion is built for. Few champions are good at all four, so
    // each game drops the player's lowest one and shares its weight among the other three.
    private static readonly Item[] RoleItems = [Item.Damage, Item.Taken, Item.Cc, Item.Protect];

    // The plugin's FIGURES, in its order: each ratio item's value for a participant.
    private static readonly (Item Item, Func<JsonNode?, double> Of)[] Figures =
    [
        (Item.Damage, p => Figure(p, "totalDamageDealtToChampions")),
        (Item.Taken, p => Figure(p, "totalDamageTaken")),
        (Item.Cc, p => Figure(p, "timeCCingOthers")),
        (Item.Protect, Protection),
        (Item.Structures, p => Figure(p, "damageDealtToBuildings")),
        (Item.Minions, p => Figure(p, "totalMinionsKilled")),
    ];

    /// <summary>
    /// The game's score for the player, or null when the game does not count: not matchmade ARAM
    /// Mayhem, shorter than 300 s, an early surrender, or the player not in it.
    /// </summary>
    public static GameScore? Score(JsonObject game, string puuid)
    {
        var participants = JsValue.Get(game, "participants") is JsonArray list ? [.. list] : new List<JsonNode?>();
        var player = participants.FirstOrDefault(p => JsValue.Text(JsValue.Get(p, "puuid")) == puuid);
        if (player is null || !IsUsable(game, player)) return null;
        var team = participants.Where(p => JsValue.StrictEqualProperty(p, player, "teamId")).ToList();

        var items = new double[Weights.Length];
        items[(int)Item.Kp] = KillParticipationScore(team, player);
        items[(int)Item.Win] = JsValue.IsTruthy(JsValue.Get(player, "win")) ? 100 : 0;
        foreach (var (item, of) in Figures) items[(int)item] = RatioScore(team, player, of);

        // The lowest role item; on a tie the first in RoleItems order.
        var dropped = RoleItems[0];
        foreach (var item in RoleItems.Skip(1))
        {
            if (items[(int)item] < items[(int)dropped]) dropped = item;
        }
        var weights = GameWeights(dropped);
        var score = 0.0;
        for (var i = 0; i < items.Length; i++) score += items[i] * weights[i];
        return new GameScore(score, NameOf(dropped));
    }

    /// <summary>
    /// The rating from the newest 50 games that count, weighted by a half-life of 20 games and pulled
    /// towards <see cref="Neutral"/> below 5 games; <see cref="Neutral"/> without any.
    /// </summary>
    public static RatingResult PlayerRating(IEnumerable<JsonObject>? games, string puuid)
    {
        var scored = new List<double>();
        // Newest first. OrderByDescending is stable, like Array.prototype.sort. A game without a
        // numeric gameCreation (NaN in the plugin's comparator, which then is no consistent order;
        // SGP and the client always send one) sorts last here.
        foreach (var game in (games ?? []).OrderByDescending(g => JsValue.Number(g["gameCreation"])))
        {
            if (Score(game, puuid) is { } gameScore) scored.Add(gameScore.Score);
            if (scored.Count == RatingGames) break;
        }

        var count = scored.Count;
        var weights = new double[count];
        var total = 0.0;
        for (var i = 0; i < count; i++) weights[i] = Math.Pow(0.5, (double)i / HalfLifeGames);
        for (var i = 0; i < count; i++) total += weights[i];
        var average = Neutral;
        if (count > 0)
        {
            var sum = 0.0;
            for (var i = 0; i < count; i++) sum += scored[i] * weights[i];
            average = sum / total;
        }
        return new RatingResult(Shrink(average, count), count);
    }

    private static double Shrink(double mean, int count) =>
        count >= MinGames ? mean : (count * mean + (MinGames - count) * Neutral) / MinGames;

    // The plugin's isUsable. gameDuration counts only as a JSON number.
    private static bool IsUsable(JsonObject game, JsonNode player) =>
        JsValue.Text(game["gameMode"]) == MayhemMode
        && JsValue.Text(game["gameType"]) == MatchedType
        && !JsValue.IsTruthy(JsValue.Get(player, "gameEndedInEarlySurrender"))
        && !JsValue.IsTruthy(JsValue.Get(player, "teamEarlySurrendered"))
        && JsValue.Number(game["gameDuration"]) >= MinDuration;

    // The value against the team average, capped at twice the average, as 0-100; NEUTRAL without both.
    private static double ItemScore(double value, double teamAverage) =>
        !double.IsFinite(value) || !double.IsFinite(teamAverage) || teamAverage <= 0 ? Neutral : Math.Min(value / teamAverage, 2) * 50;

    private static double RatioScore(List<JsonNode?> team, JsonNode player, Func<JsonNode?, double> of) =>
        ItemScore(of(player), TeamMean(team, of));

    private static double TeamMean(List<JsonNode?> team, Func<JsonNode?, double> of)
    {
        var sum = 0.0;
        var count = 0;
        foreach (var p in team)
        {
            var value = of(p);
            if (!double.IsFinite(value)) continue;
            sum += value;
            count++;
        }
        return count > 0 ? sum / count : double.NaN;
    }

    private static double KillParticipationScore(List<JsonNode?> team, JsonNode player)
    {
        var teamKills = 0.0;
        foreach (var p in team)
        {
            var kills = Figure(p, "kills");
            teamKills += double.IsFinite(kills) ? kills : 0;
        }
        if (teamKills == 0) return Neutral;
        double Participation(JsonNode? p)
        {
            var kills = Figure(p, "kills");
            var assists = Figure(p, "assists");
            return double.IsFinite(kills) && double.IsFinite(assists) ? (kills + assists) / teamKills : double.NaN;
        }
        return RatioScore(team, player, Participation);
    }

    private static double Figure(JsonNode? participant, string name) => JsValue.Number(JsValue.Get(participant, name));

    private static double Protection(JsonNode? p)
    {
        var heals = Figure(p, "totalHealsOnTeammates");
        var shields = Figure(p, "totalDamageShieldedOnTeammates");
        return double.IsFinite(heals) && double.IsFinite(shields) ? heals + shields : double.NaN;
    }

    // The weights of a game whose role item `dropped` is left out: it weighs 0 and the other role
    // items share its weight in proportion to theirs.
    private static double[] GameWeights(Item dropped)
    {
        var roleSum = 0.0;
        foreach (var item in RoleItems) roleSum += Weights[(int)item];
        var keptSum = 0.0;
        foreach (var item in RoleItems)
        {
            if (item != dropped) keptSum += Weights[(int)item];
        }
        var scale = roleSum / keptSum;
        var weights = (double[])Weights.Clone();
        foreach (var item in RoleItems) weights[(int)item] = item == dropped ? 0 : Weights[(int)item] * scale;
        return weights;
    }

    private static string NameOf(Item item) => item switch
    {
        Item.Damage => "damage",
        Item.Taken => "taken",
        Item.Cc => "cc",
        Item.Protect => "protect",
        _ => throw new ArgumentOutOfRangeException(nameof(item), item, "Not a role item."),
    };
}
