using System.Globalization;
using LobbyBuddy.Core.Data;

namespace LobbyBuddy.Core.Localization;

/// <summary>Tray status lines that depend on more than one fact.</summary>
public static class TrayLines
{
    /// <summary>
    /// The game's statistics line, null until the first lookup finished: the version in use, or why there is none
    /// (the mirror has no data at all, or it has no statistics for the champion yet).
    /// </summary>
    public static string? Statistics(Lang lang, bool lookupDone, string? champion, string? version, bool lookupFailed)
    {
        if (!lookupDone) return null;
        var name = champion ?? "?";
        if (version is not null) return Strings.T(lang, "tray.dataVersion", name, version);
        return lookupFailed ? Strings.T(lang, "tray.dataUnreachable") : Strings.T(lang, "tray.dataMissing", name);
    }

    /// <summary>
    /// The data line: the day (UTC) the newest statistics version was collected, not the time the app last read the
    /// files; the unreachable line when there is no version and the last refresh failed; null before any data.
    /// </summary>
    public static string? Data(Lang lang, StoreStatus data)
    {
        if (data.Versions.Count > 0)
            return Strings.T(lang, "tray.data", data.Versions.Max(v => v.CollectedAt).UtcDateTime.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture));
        return data.Error is null ? null : Strings.T(lang, "tray.dataUnreachable");
    }
}
