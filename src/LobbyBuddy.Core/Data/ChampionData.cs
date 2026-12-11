using LobbyBuddy.Core.Resg;

namespace LobbyBuddy.Core.Data;

/// <summary>A champion's statistics for the chosen version, plus augments that only exist in a newer version.</summary>
public record ChampionData(ChampionStats Stats, IReadOnlySet<int> NewAugments, string Version);

public record StoreStatus(IReadOnlyList<VersionInfo> Versions, DateTimeOffset? LastRefresh, string? Error);

/// <summary>
/// One champion lookup. <see cref="Error"/> is set when it failed (resg unreachable, a broken file): worth trying
/// again. No data and no error is definite: resg has no statistics for the champion.
/// </summary>
public sealed record ChampionLookup(ChampionData? Data, string? Error);
