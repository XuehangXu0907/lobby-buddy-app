namespace LobbyBuddy.Core.Lobby;

/// <summary>The bots seated on each side and the seats per team; TeamSize 0 is no limit (the plugin's teamSize || Infinity).</summary>
public sealed record Seats(int BotsBlue = 0, int BotsRed = 0, int TeamSize = 0);

/// <summary>Seat arithmetic for a split (balance.js blueCountOptions and combinations).</summary>
public static class Balance
{
    /// <summary>
    /// The blue human counts a split can use, ascending. Bots stay where they are, so each side gets
    /// as many players as evens out the team sizes, bots included, without going past the seats the
    /// bots leave free. With an odd total either side may get the extra seat: up to two options.
    /// </summary>
    public static IReadOnlyList<int> BlueCountOptions(int humans, Seats seats)
    {
        // In doubles, as in JS, so that no limit is Infinity.
        double botsBlue = seats.BotsBlue;
        double botsRed = seats.BotsRed;
        var teamSize = seats.TeamSize == 0 ? double.PositiveInfinity : seats.TeamSize;
        var total = humans + botsBlue + botsRed;
        var half = Math.Floor(total / 2);
        var most = Math.Min(humans, Math.Max(0, teamSize - botsBlue));
        var least = Math.Max(0, humans - Math.Max(0, teamSize - botsRed));
        double CountFor(double blueTotal) => Math.Min(most, Math.Max(least, blueTotal - botsBlue));
        double[] counts = total % 2 == 1 ? [CountFor(half), CountFor(half + 1)] : [CountFor(half)];
        return [.. counts.Distinct().Order().Select(count => (int)count)];
    }

    /// <summary>Every way to choose <paramref name="count"/> indices out of <paramref name="size"/>, in the plugin's order.</summary>
    public static IReadOnlyList<int[]> Combinations(int size, int count)
    {
        // The plugin would recurse without end on a negative count.
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        var found = new List<int[]>();
        var chosen = new List<int>(count);
        void Walk(int start)
        {
            if (chosen.Count == count)
            {
                found.Add([.. chosen]);
                return;
            }
            for (var i = start; i <= size - (count - chosen.Count); i++)
            {
                chosen.Add(i);
                Walk(i + 1);
                chosen.RemoveAt(chosen.Count - 1);
            }
        }
        Walk(0);
        return found;
    }
}
