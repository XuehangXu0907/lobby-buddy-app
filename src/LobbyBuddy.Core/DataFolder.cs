namespace LobbyBuddy.Core;

public enum DataFolderMove { None, Moved, Copied }

/// <param name="Path">The data folder to use.</param>
/// <param name="Move">What happened to the legacy folder.</param>
/// <param name="Error">For a copy: the first skipped file (relative path and exception type); otherwise null.</param>
public sealed record DataFolderResult(string Path, DataFolderMove Move, string? Error);

/// <summary>Finds the data folder and moves the legacy one into place on the first start.</summary>
public static class DataFolder
{
    public static DataFolderResult Resolve(string localAppData)
    {
        var current = Path.Combine(localAppData, AppInfo.DataFolderName);
        var legacy = Path.Combine(localAppData, AppInfo.LegacyDataFolderName);
        if (Directory.Exists(current) || !Directory.Exists(legacy)) return new DataFolderResult(current, DataFolderMove.None, null);

        try
        {
            Directory.Move(legacy, current);
            return new DataFolderResult(current, DataFolderMove.Moved, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return CopyFallback(legacy, current);
        }
    }

    /// <summary>
    /// Copies the legacy tree into a sibling staging folder and renames it to the new name only when every file is copied.
    /// On any failure nothing is left under the new name and the legacy folder keeps being used; the next start tries again.
    /// </summary>
    private static DataFolderResult CopyFallback(string legacy, string current)
    {
        var staging = current + ".copying";
        try
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true);
            Directory.CreateDirectory(staging);
            foreach (var directory in Directory.EnumerateDirectories(legacy, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(Path.Combine(staging, Path.GetRelativePath(legacy, directory)));
            foreach (var file in Directory.EnumerateFiles(legacy, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(legacy, file);
                try { File.Copy(file, Path.Combine(staging, relative)); }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    throw new IOException(relative + ": " + e.GetType().Name, e);
                }
            }
            Directory.Move(staging, current);
            return new DataFolderResult(current, DataFolderMove.Copied, null);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            TryDelete(staging);
            var detail = e is IOException { InnerException: not null } ? e.Message : "staging: " + e.GetType().Name;
            return new DataFolderResult(legacy, DataFolderMove.Copied, detail);
        }
    }

    private static void TryDelete(string folder)
    {
        try { if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
