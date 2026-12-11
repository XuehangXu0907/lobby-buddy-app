using System.Security.Cryptography;
using System.Text;
using LobbyBuddy.Core.Lobby;
using static LobbyBuddy.Core.Tests.Lobby.InteropVectors;

namespace LobbyBuddy.Core.Tests.Lobby;

public class PostCodeTests
{
    [Fact]
    public void Vectors_come_from_plugin_1_5_3()
    {
        Assert.Equal("1.5.3", Text(Section("plugin")));
    }

    [Fact]
    public void Sha256_matches_the_plugin()
    {
        // The plugin hashes with its own SHA-256 code. PostCode's MAC uses .NET's SHA256
        // over the UTF-8 bytes of the same text, so this checks that primitive directly.
        var vectors = Section("postCode")["sha256"]!.AsArray();
        Assert.Equal(5, vectors.Count);
        Assert.Equal(
            vectors.Select(v => Text(v!["hex"])),
            vectors.Select(v => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(Text(v!["text"])!)))));
    }

    [Fact]
    public void Nonce_matches_the_plugin()
    {
        var vectors = Section("postCode")["nonce"]!.AsArray();
        Assert.Equal(
            vectors.Select(v => Text(v!["nonce"])),
            vectors.Select(v => PostCode.NewNonce(Sequence(v!["randoms"]))));
    }

    [Fact]
    public void SignLine_matches_the_plugin()
    {
        var vectors = Section("postCode")["sign"]!.AsArray();
        Assert.Contains(vectors, v => v!["line"] is null);
        Assert.Equal(
            vectors.Select(v => Text(v!["line"])),
            vectors.Select(v => PostCode.SignLine(
                Text(v!["text"]), Text(v["puuid"]), Text(v["partyId"]), Text(v["nonce"]), v["team"]!.GetValue<int>())));
    }

    [Fact]
    public void VerifyLine_matches_the_plugin()
    {
        var vectors = Section("postCode")["verify"]!.AsArray();
        var expected = vectors.Select(v =>
        {
            var r = v!["result"]!;
            return new VerifyResult(r["ok"]!.GetValue<bool>(), Text(r["reason"]), Text(r["text"]), Text(r["nonce"]), r["team"]?.GetValue<int>() ?? 0);
        }).ToList();
        Assert.Contains(expected, r => r.Ok);
        Assert.Equal(
            expected,
            vectors.Select(v => PostCode.VerifyLine(Text(v!["body"]), Text(v["fromPuuid"]), Text(v["partyId"]))));
    }

    [Fact]
    public void JsText_trim_keeps_U0085_and_removes_the_BOM()
    {
        Assert.Equal("a\u0085", JsText.Trim("\uFEFFa\u0085"));
    }

    [Fact]
    public void ParseTimeMs_matches_the_plugin()
    {
        var vectors = Section("time")["parse"]!.AsArray();
        Assert.Equal(
            vectors.Select(v => v!["ms"]?.GetValue<long>()),
            vectors.Select(v => JsText.ParseTimeMs(Text(v!["text"]))));
        Assert.Equal(1796889600123, JsText.ParseTimeMs("2026-12-10T08:00:00.123456Z"));
        Assert.Null(JsText.ParseTimeMs("x"));
        Assert.Null(JsText.ParseTimeMs(null));
    }
}
