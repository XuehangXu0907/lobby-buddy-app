namespace LobbyBuddy.Core.Tests;

internal static class TestPaths
{
    public static string Repo { get; } = FindRepo();
    public static string Fixtures => Path.Combine(Repo, "tests", "fixtures");
    public static string TestData => Path.Combine(Repo, "testdata");

    private static string FindRepo()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "LobbyBuddy.slnx")))
            dir = dir.Parent;
        return dir?.FullName ?? throw new InvalidOperationException("LobbyBuddy.slnx not found above " + AppContext.BaseDirectory);
    }
}
