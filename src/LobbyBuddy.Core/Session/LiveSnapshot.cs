namespace LobbyBuddy.Core.Session;

/// <summary>A player: Riot ID, champion alias (as resg names it) and the champion's name as the game shows it.</summary>
public sealed record LivePlayer(string? RiotId, string ChampionAlias, string? ChampionName = null);

/// <summary>One Live Client Data answer. <paramref name="GameMode"/> is null when the field is missing.</summary>
public sealed record LiveSnapshot(double GameTime, string? ActiveRiotId, IReadOnlyList<LivePlayer> Players, string? GameMode = null);
