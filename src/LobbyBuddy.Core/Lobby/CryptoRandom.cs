using System.Buffers.Binary;
using System.Security.Cryptography;

namespace LobbyBuddy.Core.Lobby;

/// <summary>The plugin's cryptoRandom(): a random uint32 from the OS generator over 2^32, in [0, 1).</summary>
public static class CryptoRandom
{
    public static double Next()
    {
        Span<byte> bytes = stackalloc byte[sizeof(uint)];
        RandomNumberGenerator.Fill(bytes);
        return BinaryPrimitives.ReadUInt32LittleEndian(bytes) / 4294967296.0;
    }
}
