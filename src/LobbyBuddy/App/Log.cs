using System.Globalization;

namespace LobbyBuddy.App;

/// <summary>
/// Plain-text log, one file per day, kept for <see cref="KeepDays"/> days. Thread-safe and never throws.
/// Callers must not pass secrets (the League client token) or pixels.
/// </summary>
internal static class Log
{
    public const int KeepDays = 14;
    private static readonly TimeSpan ThrottleWindow = TimeSpan.FromMinutes(1);
    private static readonly object Gate = new();
    private static readonly Dictionary<string, (DateTime Last, int Suppressed)> Throttled = new();
    private static string? _folder;

    public static string Folder => _folder ?? "";

    public static void Init(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            _folder = folder;
            foreach (var pattern in new[] { "lobby-buddy-*.log", "augment-advisor-*.log" })
                foreach (var file in Directory.GetFiles(folder, pattern))
                    if (File.GetLastWriteTimeUtc(file) < DateTime.UtcNow.AddDays(-KeepDays)) File.Delete(file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    public static void Info(string message) => Write("INFO ", message);

    public static void Warn(string message) => Write("WARN ", message);

    public static void Error(string message, Exception? error = null)
        => Write("ERROR", error is null ? message : $"{message}: {error}");

    /// <summary>Logs an error that may repeat every frame: the first time, then at most once a minute per key.</summary>
    public static void ErrorThrottled(string key, string message, Exception error)
    {
        if (Throttle(key) is { } suppressed) Error(WithCount(message, suppressed), error);
    }

    /// <summary>Logs a warning that may repeat every frame: the first time, then at most once a minute per key.</summary>
    public static void WarnThrottled(string key, string message)
    {
        if (Throttle(key) is { } suppressed) Warn(WithCount(message, suppressed));
    }

    /// <summary>Null while <paramref name="key"/> was reported within the last minute; else the reports dropped since.</summary>
    private static int? Throttle(string key)
    {
        lock (Gate)
        {
            var now = DateTime.UtcNow;
            if (Throttled.TryGetValue(key, out var seen) && now - seen.Last < ThrottleWindow)
            {
                Throttled[key] = (seen.Last, seen.Suppressed + 1);
                return null;
            }
            Throttled[key] = (now, 0);
            return seen.Suppressed;
        }
    }

    private static string WithCount(string message, int suppressed)
        => suppressed > 0 ? $"{message} ({suppressed} more since the last report)" : message;

    private static void Write(string level, string message)
    {
        var folder = _folder;
        if (folder is null) return;
        var now = DateTime.Now;
        var line = $"{now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)} {level} {message}{Environment.NewLine}";
        lock (Gate)
        {
            try { File.AppendAllText(Path.Combine(folder, $"lobby-buddy-{now.ToString("yyyyMMdd", CultureInfo.InvariantCulture)}.log"), line); }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
    }
}
