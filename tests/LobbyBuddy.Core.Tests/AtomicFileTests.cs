namespace LobbyBuddy.Core.Tests;

public sealed class AtomicFileTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "aa-atomic-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    [Fact]
    public void Writes_and_replaces_without_leaving_temporary_files()
    {
        var path = Path.Combine(_dir, "sub", "file.json");
        AtomicFile.WriteAllText(path, "first");
        AtomicFile.WriteAllText(path, "second");
        Assert.Equal("second", File.ReadAllText(path));
        Assert.Equal([path], Directory.GetFiles(Path.Combine(_dir, "sub")));
    }

    [Fact]
    public void A_failed_write_keeps_the_target_and_leaves_no_temporary_file()
    {
        // The target is a folder: the final move fails after the temporary file was written.
        var path = Path.Combine(_dir, "taken");
        Directory.CreateDirectory(path);
        Assert.ThrowsAny<Exception>(() => AtomicFile.WriteAllText(path, "text"));
        Assert.True(Directory.Exists(path));
        Assert.Empty(Directory.GetFiles(_dir));
    }
}
