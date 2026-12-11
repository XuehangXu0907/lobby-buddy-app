using LobbyBuddy.Core.Advice;

namespace LobbyBuddy.Core.Engine;

/// <summary>Localized text of one card label. Words only, never a rate or a count.</summary>
public record LabelTexts(
    Badge Badge,
    string BadgeText,
    string? Line,
    LineKind? LineKind,
    bool Recommended,
    string RecommendedText);
