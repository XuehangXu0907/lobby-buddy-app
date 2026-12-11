using System.Text;
using LobbyBuddy.Windows.Report;

namespace LobbyBuddy.Windows.Tests;

public sealed class BotTokenStoreTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "lb-token-" + Guid.NewGuid().ToString("N"));

    private string File_ => Path.Combine(_root, "bot-token.bin");

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }

    [Fact] public void Saved_tokens_load_back()
    {
        new BotTokenStore(File_).Save("tok-123");

        Assert.Equal("tok-123", new BotTokenStore(File_).Load());
    }

    [Fact] public void The_file_does_not_hold_the_token_in_plain_text()
    {
        new BotTokenStore(File_).Save("tok-PLAINTEXT-CHECK");

        var bytes = File.ReadAllBytes(File_);
        Assert.NotEmpty(bytes);
        foreach (var encoding in new Encoding[] { Encoding.UTF8, Encoding.Unicode })
            Assert.False(Contains(bytes, encoding.GetBytes("tok-PLAINTEXT-CHECK")), encoding.WebName);
        Assert.DoesNotContain("tok-PLAINTEXT-CHECK", File.ReadAllText(File_));
    }

    [Fact] public void Saving_null_deletes_the_file()
    {
        var store = new BotTokenStore(File_);
        store.Save("tok");

        store.Save(null);

        Assert.False(File.Exists(File_));
        Assert.Null(store.Load());
    }

    [Fact] public void A_missing_file_loads_as_null() => Assert.Null(new BotTokenStore(File_).Load());

    [Fact] public void A_damaged_file_loads_as_null()
    {
        Directory.CreateDirectory(_root);
        File.WriteAllText(File_, "not a protected token");

        Assert.Null(new BotTokenStore(File_).Load());

        File.WriteAllText(File_, Convert.ToBase64String([1, 2, 3, 4]));
        Assert.Null(new BotTokenStore(File_).Load());
    }

    private static bool Contains(byte[] haystack, byte[] needle)
    {
        for (var i = 0; i + needle.Length <= haystack.Length; i++)
            if (haystack.AsSpan(i, needle.Length).SequenceEqual(needle)) return true;
        return false;
    }
}
