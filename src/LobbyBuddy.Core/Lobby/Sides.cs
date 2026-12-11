namespace LobbyBuddy.Core.Lobby;

/// <summary>A team in a custom lobby. Blue is Team 1, the client's custom team 100; Red is Team 2, team 200.</summary>
public enum Side { Blue, Red }

/// <summary>Where a lobby member sits: on a team or among the spectators.</summary>
public enum Spot { Blue, Red, Spectator }
