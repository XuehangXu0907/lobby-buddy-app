using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace LobbyBuddy.Core.Lobby;

/// <summary>
/// What <see cref="PostCode.VerifyLine"/> found: ok with the signed text, nonce and team
/// (1 or 2), or not ok with a reason: missing-input, no-code, bad-text or bad-code.
/// </summary>
public sealed record VerifyResult(bool Ok, string? Reason = null, string? Text = null, string? Nonce = null, int Team = 0);

/// <summary>
/// The code on every team line (the plugin's post-code.js), byte-compatible both ways, so a
/// line signed by the app verifies in the plugin and the other way round. The code binds the
/// line's text to the sender (puuid), the lobby (partyId), one send (nonce) and the team.
/// </summary>
public static partial class PostCode
{
    /// <summary>Stays 'room-shuffle/v1': part of the protocol shared with every plugin version.</summary>
    public const string Salt = "room-shuffle/v1";
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    private const int NonceLength = 3;
    private const int MacLength = 5;

    // The plugin's /^(.*) 〔([0-9A-HJKMNP-TV-Z]{8})〕$/s.
    [GeneratedRegex(@"\A(.*) 〔([0-9A-HJKMNP-TV-Z]{8})〕\z", RegexOptions.Singleline | RegexOptions.CultureInvariant)]
    private static partial Regex CodeAtEnd();

    /// <summary>Three alphabet characters; <paramref name="random"/> gives numbers in [0, 1).</summary>
    public static string NewNonce(Func<double> random)
    {
        Span<char> nonce = stackalloc char[NonceLength];
        for (var i = 0; i < NonceLength; i++) nonce[i] = Alphabet[Math.Min(31, (int)Math.Floor(random() * 32))];
        return new string(nonce);
    }

    /// <summary>
    /// The trimmed text, one space and 〔nonce + mac〕; null without text, puuid or partyId,
    /// for a team other than 1 or 2, or for a nonce that is not 3 alphabet characters.
    /// </summary>
    public static string? SignLine(string? text, string? puuid, string? partyId, string? nonce, int team)
    {
        var clean = JsText.Trim(text ?? "");
        if (clean.Length == 0 || string.IsNullOrEmpty(puuid) || string.IsNullOrEmpty(partyId) || team is not (1 or 2)) return null;
        if (nonce is not { Length: NonceLength } || !nonce.All(Alphabet.Contains)) return null;
        return $"{clean} 〔{nonce}{Mac(clean, puuid, partyId, nonce, team)}〕";
    }

    /// <summary>
    /// Checks a chat message body against its sender's puuid (as the chat server sets it)
    /// and the lobby's partyId.
    /// </summary>
    public static VerifyResult VerifyLine(string? body, string? fromPuuid, string? partyId)
    {
        if (string.IsNullOrEmpty(fromPuuid) || string.IsNullOrEmpty(partyId)) return new(false, "missing-input");
        var match = CodeAtEnd().Match(JsText.Trim(body ?? ""));
        if (!match.Success) return new(false, "no-code");
        var text = match.Groups[1].Value;
        if (text.Length == 0 || text != JsText.Trim(text)) return new(false, "bad-text");
        var nonce = match.Groups[2].Value[..NonceLength];
        var code = match.Groups[2].Value[NonceLength..];
        for (var team = 1; team <= 2; team++)
        {
            if (Mac(text, fromPuuid, partyId, nonce, team) == code) return new(true, Text: text, Nonce: nonce, Team: team);
        }
        return new(false, "bad-code");
    }

    // The first 25 bits of SHA-256 over the UTF-8 of the joined fields, as 5 alphabet characters.
    private static string Mac(string text, string puuid, string partyId, string nonce, int team)
    {
        var input = string.Join('\n', Salt, puuid, partyId, nonce, team.ToString(CultureInfo.InvariantCulture), text);
        Span<byte> hash = stackalloc byte[SHA256.HashSizeInBytes];
        SHA256.HashData(Encoding.UTF8.GetBytes(input), hash);
        var first = BinaryPrimitives.ReadUInt32BigEndian(hash);
        Span<char> mac = stackalloc char[MacLength];
        for (var i = 0; i < MacLength; i++) mac[i] = Alphabet[(int)((first >> (27 - 5 * i)) & 31)];
        return new string(mac);
    }
}
