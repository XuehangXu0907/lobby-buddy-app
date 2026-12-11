using System.Runtime.CompilerServices;

namespace LobbyBuddy.Core.Tests;

/// <summary>Skips the test when a file under testdata/ is missing (the folder is git-ignored).</summary>
[AttributeUsage(AttributeTargets.Method)]
public sealed class LocalDataFactAttribute : FactAttribute
{
    public LocalDataFactAttribute(string file, string? secondFile = null,
        [CallerFilePath] string? sourceFilePath = null, [CallerLineNumber] int sourceLineNumber = -1)
        : base(sourceFilePath, sourceLineNumber)
    {
        string?[] files = [file, secondFile];
        var missing = files.OfType<string>().Where(f => !File.Exists(Path.Combine(TestPaths.TestData, f))).ToList();
        if (missing.Count > 0)
        {
            Skip = "Missing local test data: " + string.Join(", ", missing);
        }
    }
}
