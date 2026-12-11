namespace LobbyBuddy.Core.Advice;

public enum Tier { S, A, B, C }

public enum Badge { S, A, B, C, FewGames, New }

public enum LineKind { StrongSynergy, Synergy, Conflict, BestPartner }

public record SynergyLine(LineKind Kind, int PartnerId);

/// <summary>Advice for one card slot. Games is 0 for a card with no statistics.</summary>
public record CardAdvice(int Slot, int AugmentId, Badge Badge, int Games, SynergyLine? Line, bool Recommended);
