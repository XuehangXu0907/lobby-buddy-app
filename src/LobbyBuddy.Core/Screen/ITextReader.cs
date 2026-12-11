namespace LobbyBuddy.Core.Screen;

/// <summary>Reads text from a BGRA image. Implementations may block; do not call from the UI thread.</summary>
public interface ITextReader
{
    string LanguageTag { get; }

    string Read(byte[] bgra, int width, int height);
}
