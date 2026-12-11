using System.Security.Cryptography;
using LobbyBuddy.Core.Screen;

namespace LobbyBuddy.Core.Tests.Engine;

/// <summary>Fake OCR: returns a name for strips it was taught by their exact bytes, empty text for anything else.</summary>
internal sealed class StripReader : ITextReader
{
    private readonly Dictionary<string, string> _names = new();

    public int Calls { get; private set; }

    public string LanguageTag => "en-US";

    /// <summary>Teaches the RGB strips of the given slots of one frame.</summary>
    public static StripReader For(Png frame, int layout, params string[] names)
    {
        var reader = new StripReader();
        var map = new ScreenMap(frame.Width, frame.Height);
        for (var slot = 0; slot < names.Length; slot++)
            reader._names[Key(StripImage.Prepare(frame.View, map, layout, slot, StripVariant.Rgb))] = names[slot];
        return reader;
    }

    public string Read(byte[] bgra, int width, int height)
    {
        Calls++;
        return _names.GetValueOrDefault(Key(bgra), "");
    }

    private static string Key(byte[] bgra) => Convert.ToHexString(SHA256.HashData(bgra));
}
