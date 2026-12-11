namespace LobbyBuddy.Core.Tests;

public sealed class DataFolderTests : IDisposable
{
    private readonly string _local = Path.Combine(Path.GetTempPath(), "lobby-buddy-datafolder-" + Guid.NewGuid().ToString("N"));

    public DataFolderTests() => Directory.CreateDirectory(_local);

    public void Dispose()
    {
        try { Directory.Delete(_local, true); } catch (IOException) { }
    }

    private string Old => Path.Combine(_local, AppInfo.LegacyDataFolderName);
    private string New => Path.Combine(_local, AppInfo.DataFolderName);

    private static void Write(string root, string relative, string content)
    {
        var path = Path.Combine(root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
    }

    [Fact]
    public void Resolve_moves_the_old_folder_once_keeping_settings_and_cache()
    {
        Write(Old, "settings.json", "{\"language\":\"ko\"}");
        Write(Old, "client.json", "client");
        Write(Old, "mirror/manifest.json", "manifest");
        Write(Old, "resg/16.24/x.js", "script");

        var first = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.Moved, first.Move);
        Assert.Equal(New, first.Path);
        Assert.Null(first.Error);
        Assert.False(Directory.Exists(Old));
        Assert.Equal("{\"language\":\"ko\"}", File.ReadAllText(Path.Combine(New, "settings.json")));
        Assert.Equal("client", File.ReadAllText(Path.Combine(New, "client.json")));
        Assert.Equal("manifest", File.ReadAllText(Path.Combine(New, "mirror", "manifest.json")));
        Assert.Equal("script", File.ReadAllText(Path.Combine(New, "resg", "16.24", "x.js")));

        var second = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.None, second.Move);
        Assert.Equal(New, second.Path);
        Assert.Equal("script", File.ReadAllText(Path.Combine(New, "resg", "16.24", "x.js")));
        Assert.False(Directory.Exists(Old));
    }

    [Fact]
    public void Resolve_keeps_an_existing_new_folder_and_leaves_the_old_one()
    {
        Write(Old, "settings.json", "old");
        Write(New, "settings.json", "new");

        var result = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.None, result.Move);
        Assert.Equal(New, result.Path);
        Assert.Equal("new", File.ReadAllText(Path.Combine(New, "settings.json")));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Old, "settings.json")));
    }

    [Fact]
    public void Resolve_without_an_old_folder_moves_nothing()
    {
        var result = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.None, result.Move);
        Assert.Equal(New, result.Path);
        Assert.Null(result.Error);
        Assert.False(Directory.Exists(Old));
    }

    [Fact]
    public void Resolve_copies_when_a_file_is_locked()
    {
        Write(Old, "settings.json", "settings");
        Write(Old, "resg/x.js", "script");

        // Read sharing without delete sharing: the folder cannot be renamed, but the file can still be read.
        using var held = File.Open(Path.Combine(Old, "resg", "x.js"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var result = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.Copied, result.Move);
        Assert.Equal(New, result.Path);
        Assert.Equal("settings", File.ReadAllText(Path.Combine(New, "settings.json")));
        Assert.Equal("script", File.ReadAllText(Path.Combine(New, "resg", "x.js")));
        Assert.True(Directory.Exists(Old));
    }

    [Fact]
    public void Resolve_removes_a_leftover_staging_folder_before_copying()
    {
        Write(Old, "settings.json", "settings");
        Write(Old, "resg/x.js", "script");
        Write(_local, "LobbyBuddy.copying/stale.txt", "stale");

        using var held = File.Open(Path.Combine(Old, "resg", "x.js"), FileMode.Open, FileAccess.Read, FileShare.Read);
        var result = DataFolder.Resolve(_local);

        Assert.Equal(DataFolderMove.Copied, result.Move);
        Assert.Null(result.Error);
        Assert.False(File.Exists(Path.Combine(New, "stale.txt")));
        Assert.False(Directory.Exists(New + ".copying"));
    }

    [Fact]
    public void Resolve_leaves_no_new_folder_when_the_copy_fails_and_retries_next_start()
    {
        Write(Old, "settings.json", "settings");
        Write(Old, "resg/x.js", "script");

        // No sharing at all: the folder cannot be renamed and the file cannot be read.
        var held = File.Open(Path.Combine(Old, "resg", "x.js"), FileMode.Open, FileAccess.Read, FileShare.None);
        try
        {
            var result = DataFolder.Resolve(_local);

            Assert.Equal(DataFolderMove.Copied, result.Move);
            Assert.Equal(Old, result.Path);
            Assert.NotNull(result.Error);
            Assert.Contains("x.js", result.Error);
            Assert.Contains(nameof(IOException), result.Error);
            Assert.False(Directory.Exists(New));
            Assert.False(Directory.Exists(New + ".copying"));
            Assert.Equal("settings", File.ReadAllText(Path.Combine(Old, "settings.json")));
        }
        finally { held.Dispose(); }

        var retry = DataFolder.Resolve(_local);
        Assert.Equal(DataFolderMove.Moved, retry.Move);
        Assert.Equal("settings", File.ReadAllText(Path.Combine(New, "settings.json")));
    }
}
