namespace LobbyBuddy.Core.Report;

/// <summary>Keeps the Tuoz1 Bot token outside settings.json, protected for the Windows user.</summary>
public interface IBotTokenStore
{
    /// <summary>The saved token, or null when none is saved or it cannot be read.</summary>
    string? Load();

    /// <summary>Saves <paramref name="token"/>; null deletes it.</summary>
    void Save(string? token);
}
