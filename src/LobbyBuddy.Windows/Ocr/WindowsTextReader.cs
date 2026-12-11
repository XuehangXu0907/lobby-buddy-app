using System.Runtime.InteropServices.WindowsRuntime;
using LobbyBuddy.Core.Screen;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;

namespace LobbyBuddy.Windows.Ocr;

/// <summary>Built-in Windows OCR. Blocks on the recognizer: never call from the UI thread.</summary>
public sealed class WindowsTextReader : ITextReader
{
    private readonly OcrEngine _engine;

    private WindowsTextReader(OcrEngine engine, string languageTag)
    {
        _engine = engine;
        LanguageTag = languageTag;
    }

    public string LanguageTag { get; }

    /// <summary>Null when the OCR language is not installed.</summary>
    public static WindowsTextReader? TryCreate(string languageTag)
    {
        try
        {
            var engine = OcrEngine.TryCreateFromLanguage(new Language(languageTag));
            return engine is null ? null : new WindowsTextReader(engine, languageTag);
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    public string Read(byte[] bgra, int width, int height)
    {
        using var bitmap = new SoftwareBitmap(BitmapPixelFormat.Bgra8, width, height, BitmapAlphaMode.Premultiplied);
        bitmap.CopyFromBuffer(bgra.AsBuffer());
        return _engine.RecognizeAsync(bitmap).AsTask().GetAwaiter().GetResult().Text;
    }
}
