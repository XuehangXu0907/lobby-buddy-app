using System.Security.Cryptography;
using System.Text;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Report;

namespace LobbyBuddy.Windows.Report;

/// <summary>
/// Keeps the Tuoz1 Bot token in <paramref name="path"/>, encrypted with Windows data protection for the current user
/// (only this Windows account can read it back). The file holds the protected bytes as base64; a file that cannot be
/// read or decrypted loads as no token.
/// </summary>
public sealed class BotTokenStore(string path) : IBotTokenStore
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("LobbyBuddy.Tuoz1Bot");

    public string? Load()
    {
        try
        {
            var blob = Convert.FromBase64String(File.ReadAllText(path).Trim());
            var token = Encoding.UTF8.GetString(ProtectedData.Unprotect(blob, Entropy, DataProtectionScope.CurrentUser));
            return token.Length == 0 ? null : token;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or FormatException or CryptographicException)
        {
            return null;
        }
    }

    public void Save(string? token)
    {
        if (string.IsNullOrEmpty(token))
        {
            File.Delete(path);
            return;
        }
        var blob = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy, DataProtectionScope.CurrentUser);
        AtomicFile.WriteAllText(path, Convert.ToBase64String(blob));
    }
}
