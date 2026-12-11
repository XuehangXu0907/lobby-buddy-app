namespace LobbyBuddy.Core;

/// <summary>Writes files through a temporary file in the same folder, so a crash never leaves half a file.</summary>
public static class AtomicFile
{
    /// <summary>Creates the folder if needed and replaces <paramref name="path"/> with <paramref name="text"/> in one move.</summary>
    public static void WriteAllText(string path, string text)
    {
        var full = Path.GetFullPath(path);
        var dir = Path.GetDirectoryName(full)!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, Path.GetFileName(full) + "." + Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, text);
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp)) File.Delete(temp);
        }
    }
}
