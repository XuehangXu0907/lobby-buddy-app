using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Tests.Advice;

internal static class TestStats
{
    public static ChampionStats Stats((int Id, int Games, double WinRate)[]? singles = null, (int A, int B, int Games, double WinRate)[]? pairs = null)
    {
        var rows = (singles ?? []).ToDictionary(s => s.Id, s => new AugmentRow(s.Id, s.Games, s.WinRate, s.WinRate - 50));
        var pairRows = (pairs ?? []).Select(p => new PairRow(Math.Min(p.A, p.B), Math.Max(p.A, p.B), p.Games, p.WinRate)).ToList();
        return new ChampionStats(1, "t", 50, rows, pairRows);
    }
}
