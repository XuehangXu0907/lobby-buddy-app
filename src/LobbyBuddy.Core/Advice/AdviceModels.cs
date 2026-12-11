namespace LobbyBuddy.Core.Advice;

/// <summary>Best first; ranked per champion (see <see cref="TierLines"/>).</summary>
public enum Tier { SSS, SS, S, A, B, C, D, Z, ZZ, ZZZ }

/// <summary>The tiers in <see cref="Tier"/>'s order (so a tier casts to its badge), then the word badges.</summary>
public enum Badge { SSS, SS, S, A, B, C, D, Z, ZZ, ZZZ, FewGames, New }

public enum LineKind { StrongSynergy, Synergy, Conflict, BestPartner }

public record SynergyLine(LineKind Kind, int PartnerId);

/// <summary>Advice for one card slot. Games is 0 for a card with no statistics.</summary>
public record CardAdvice(int Slot, int AugmentId, Badge Badge, int Games, SynergyLine? Line, bool Recommended);
