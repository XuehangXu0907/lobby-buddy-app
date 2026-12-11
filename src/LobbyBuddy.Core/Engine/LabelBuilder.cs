using LobbyBuddy.Core.Advice;
using LobbyBuddy.Core.Catalog;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Engine;

public static class LabelBuilder
{
    /// <summary>
    /// Turns per-slot advice into label texts. Partner names come from <paramref name="clientCatalog"/>
    /// (the game client's language), the rest from <paramref name="lang"/>. A null advice gives a null label.
    /// </summary>
    public static IReadOnlyList<LabelTexts?> Build(
        Lang lang, IReadOnlyList<CardAdvice?> advice, AugmentCatalog clientCatalog, bool showSynergy)
    {
        var result = new List<LabelTexts?>(advice.Count);
        foreach (var a in advice)
        {
            if (a is null)
            {
                result.Add(null);
                continue;
            }

            string? line = null;
            LineKind? kind = null;
            if (showSynergy && a.Line is { } l && clientCatalog.Get(l.PartnerId) is { } partner)
            {
                var key = l.Kind switch
                {
                    LineKind.StrongSynergy => "line.strong",
                    LineKind.Synergy => "line.synergy",
                    LineKind.Conflict => "line.conflict",
                    _ => "line.bestPartner",
                };
                line = Strings.T(lang, key, partner.Name);
                kind = l.Kind;
            }

            result.Add(new LabelTexts(a.Badge, BadgeText(lang, a.Badge), line, kind,
                a.Recommended, "★ " + Strings.T(lang, "label.recommended")));
        }
        return result;
    }

    private static string BadgeText(Lang lang, Badge badge) => badge switch
    {
        Badge.S => "S",
        Badge.A => "A",
        Badge.B => "B",
        Badge.C => "C",
        Badge.FewGames => Strings.T(lang, "label.fewGames"),
        _ => Strings.T(lang, "label.new"),
    };
}
