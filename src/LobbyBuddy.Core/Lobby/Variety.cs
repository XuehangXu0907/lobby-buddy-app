namespace LobbyBuddy.Core.Lobby;

/// <summary>A past custom game, or a split this app sent: its time in Unix milliseconds and its teams; Teams[0] is team 100.</summary>
public sealed record PastGame(long At, IReadOnlyList<IReadOnlyList<string>> Teams);

/// <summary>A split of the lobby's players with its rating gap (bots count as <see cref="Rating.Neutral"/>) and its repeat cost.</summary>
public sealed record Split(IReadOnlyList<string> Blue, IReadOnlyList<string> Red, double Gap, double Repeat);

/// <summary>
/// Teammate variety (variety.js): how often two players shared a team in recent custom games, and
/// a split that balances ratings while avoiding repeat teammates.
/// </summary>
public static class Variety
{
    /// <summary>How many of the most recent custom games count, the sent splits included.</summary>
    public const int RecentCustomGames = 2;

    private const double RepeatSlack = 0.25;

    private static readonly IReadOnlyDictionary<string, double> NoWeights = new Dictionary<string, double>(StringComparer.Ordinal);

    /// <summary>The same key for (a, b) and (b, a), in ordinal order.</summary>
    public static string PairKey(string a, string b) => string.CompareOrdinal(a, b) < 0 ? $"{a}|{b}" : $"{b}|{a}";

    /// <summary>
    /// The k-th most recent game (k = 0 is the newest; equal times keep the input order) adds
    /// decay^k to every pair that shared a team in it. A player listed twice in a team counts once.
    /// </summary>
    public static IReadOnlyDictionary<string, double> PairWeights(IEnumerable<PastGame>? games, double decay = 0.7)
    {
        var weights = new Dictionary<string, double>(StringComparer.Ordinal);
        var k = 0;
        // OrderByDescending is stable, like Array.prototype.sort.
        foreach (var game in (games ?? []).OrderByDescending(g => g.At))
        {
            var weight = Math.Pow(decay, k++);
            foreach (var team in game.Teams)
            {
                var ids = new List<string>(team.Count);
                var known = new HashSet<string>(StringComparer.Ordinal);
                foreach (var id in team)
                {
                    if (known.Add(id)) ids.Add(id);
                }
                for (var i = 0; i < ids.Count; i++)
                {
                    for (var j = i + 1; j < ids.Count; j++)
                    {
                        var key = PairKey(ids[i], ids[j]);
                        weights[key] = weights.GetValueOrDefault(key) + weight;
                    }
                }
            }
        }
        return weights;
    }

    /// <summary>The sum of the weights of every pair that shares a team in this split.</summary>
    public static double RepeatCost(IReadOnlyList<string> blue, IReadOnlyList<string> red, IReadOnlyDictionary<string, double> weights)
    {
        var cost = 0.0;
        foreach (var team in (IReadOnlyList<string>[])[blue, red])
        {
            for (var i = 0; i < team.Count; i++)
            {
                for (var j = i + 1; j < team.Count; j++) cost += weights.GetValueOrDefault(PairKey(team[i], team[j]));
            }
        }
        return cost;
    }

    /// <summary>
    /// The past splits that count: the games read from the client plus the splits this app sent after
    /// the newest of them (they may not have been played yet); only the <paramref name="limit"/> newest
    /// of all, newest first.
    /// </summary>
    public static IReadOnlyList<PastGame> WithSentSplits(IEnumerable<PastGame>? games, IEnumerable<PastGame>? sent, int limit = RecentCustomGames)
    {
        var list = new List<PastGame>(games ?? []);
        long newest = 0;
        foreach (var game in list) newest = Math.Max(newest, game.At);
        foreach (var split in sent ?? [])
        {
            if (split.At > newest) list.Add(split);
        }
        var ordered = list.OrderByDescending(g => g.At).ToList();
        // Array.prototype.slice(0, limit): a negative limit counts from the end.
        var end = limit < 0 ? Math.Max(0, ordered.Count + limit) : Math.Min(limit, ordered.Count);
        return ordered.GetRange(0, end);
    }

    /// <summary>
    /// Enumerates the splits the seats allow (bots stay; each bot counts as <see cref="Rating.Neutral"/>).
    /// With <paramref name="balance"/>, only splits within <paramref name="tolerance"/> of the best rating
    /// gap stay; among those (or all, without balance), the ones within 0.25 of the least repeat cost
    /// are the choice, and one is picked with a single <paramref name="random"/>() call. No players
    /// give an empty split without a call.
    /// </summary>
    public static Split VariedSplit(IReadOnlyList<string> ids, Func<string, double> ratingOf, IReadOnlyDictionary<string, double>? weights,
        Func<double> random, Seats seats, bool balance = true, double tolerance = 10)
    {
        if (ids.Count == 0) return new Split([], [], 0, 0);
        weights ??= NoWeights;
        var ratings = new double[ids.Count];
        var all = 0.0;
        for (var i = 0; i < ids.Count; i++)
        {
            ratings[i] = ratingOf(ids[i]);
            all += ratings[i];
        }

        var candidates = new List<Split>();
        foreach (var count in Balance.BlueCountOptions(ids.Count, seats))
        {
            foreach (var picked in Balance.Combinations(ids.Count, count))
            {
                var inBlue = new bool[ids.Count];
                var pickedSum = 0.0;
                foreach (var i in picked)
                {
                    inBlue[i] = true;
                    pickedSum += ratings[i];
                }
                var blueSum = pickedSum + Rating.Neutral * seats.BotsBlue;
                var redSum = all - (blueSum - Rating.Neutral * seats.BotsBlue) + Rating.Neutral * seats.BotsRed;
                var blue = new List<string>();
                var red = new List<string>();
                for (var i = 0; i < ids.Count; i++) (inBlue[i] ? blue : red).Add(ids[i]);
                candidates.Add(new Split(blue, red, Math.Abs(blueSum - redSum), RepeatCost(blue, red, weights)));
            }
        }

        var pool = candidates;
        if (balance)
        {
            var bestGap = double.PositiveInfinity;
            foreach (var candidate in candidates) bestGap = Math.Min(bestGap, candidate.Gap);
            pool = [.. candidates.Where(c => c.Gap <= bestGap + tolerance)];
        }
        var least = double.PositiveInfinity;
        foreach (var candidate in pool) least = Math.Min(least, candidate.Repeat);
        var fresh = pool.Where(c => c.Repeat <= least + RepeatSlack + 1e-9).ToList();
        return fresh[(int)Math.Floor(random() * fresh.Count)];
    }
}
