namespace LobbyBuddy.Core.Resg;

public record VersionInfo(string Version, DateTimeOffset CollectedAt);

public record ChampionTotal(int Id, string Alias, int Games);

/// <summary>WinRate and Delta are percentage points (5418 in the source is 54.18).</summary>
public record AugmentRow(int AugmentId, int Games, double WinRate, double Delta);

/// <summary>A is always smaller than B.</summary>
public record PairRow(int A, int B, int Games, double WinRate);

public record ChampionStats(
    int ChampionId,
    string Version,
    double BaseRate,
    IReadOnlyDictionary<int, AugmentRow> Augments,
    IReadOnlyList<PairRow> Pairs);
