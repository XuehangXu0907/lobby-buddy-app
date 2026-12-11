using LobbyBuddy.Core.Catalog;

namespace LobbyBuddy.Core.Screen;

/// <summary>Reads one card's name and matches it to the catalog.</summary>
public static class SlotReader
{
    public const double MinRatio = 0.75;

    /// <summary>RGB first; the darkest-channel retry only when that is below the threshold. Null when neither reaches it.</summary>
    public static NameRead? Read(ITextReader ocr, AugmentCatalog catalog, FrameView frame, ScreenMap map, int layout, int slot)
    {
        var first = Try(ocr, catalog, frame, map, layout, slot, StripVariant.Rgb);
        if (first is not null) return first;
        return Try(ocr, catalog, frame, map, layout, slot, StripVariant.MinChannel);
    }

    private static NameRead? Try(ITextReader ocr, AugmentCatalog catalog, FrameView frame, ScreenMap map, int layout, int slot, StripVariant variant)
    {
        var bgra = StripImage.Prepare(frame, map, layout, slot, variant);
        var match = catalog.Match(ocr.Read(bgra, StripImage.OutWidth, StripImage.OutHeight), MinRatio);
        return match is null ? null : new NameRead(match.Augment.Id, match.Ratio);
    }
}
