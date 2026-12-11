using LobbyBuddy.Core.Report;

namespace LobbyBuddy.Core.Tests.Report;

public class CachedTokenStoreTests
{
    private sealed class CountingStore : IBotTokenStore
    {
        public string? Token { get; set; }

        public int Loads { get; private set; }

        public bool Fail { get; set; }

        public string? Load()
        {
            Loads++;
            return Token;
        }

        public void Save(string? token)
        {
            if (Fail) throw new IOException("disk full");
            Token = token;
        }
    }

    [Fact] public void The_inner_store_is_read_once()
    {
        var inner = new CountingStore { Token = "tok" };
        var cached = new CachedTokenStore(inner);

        Assert.Equal("tok", cached.Load());
        Assert.Equal("tok", cached.Load());
        Assert.Equal(1, inner.Loads);
    }

    [Fact] public void Saves_go_through_and_are_remembered()
    {
        var inner = new CountingStore();
        var cached = new CachedTokenStore(inner);

        cached.Save("new");
        Assert.Equal("new", inner.Token);
        Assert.Equal("new", cached.Load());

        cached.Save(null);
        Assert.Null(inner.Token);
        Assert.Null(cached.Load());
        Assert.Equal(0, inner.Loads);
    }

    [Fact] public void A_failed_save_keeps_the_old_token()
    {
        var inner = new CountingStore { Token = "old" };
        var cached = new CachedTokenStore(inner);
        inner.Fail = true;

        Assert.Throws<IOException>(() => cached.Save("new"));

        Assert.Equal("old", cached.Load());
    }
}
