using System.Globalization;
using System.Text.RegularExpressions;

namespace LobbyBuddy.Core.Lobby;

/// <summary>
/// JavaScript text semantics the plugin's code relies on, so ported code reads and
/// writes text exactly as the plugin does. Use these instead of .NET's string.Trim(),
/// \s, '.' and Date parsing wherever the plugin's meaning applies.
/// </summary>
public static partial class JsText
{
    /// <summary>The body of JS <c>\s</c> (ECMAScript WhiteSpace and LineTerminator), for use inside <c>[...]</c>.</summary>
    public const string Space = "\\t\\n\\v\\f\\r \\u00A0\\u1680\\u2000-\\u200A\\u2028\\u2029\\u202F\\u205F\\u3000\\uFEFF";

    /// <summary>JS <c>.</c> without the s flag: any UTF-16 unit but a line terminator.</summary>
    public const string Dot = "[^\\n\\r\\u2028\\u2029]";

    private const long MsPerDay = 86_400_000;

    /// <summary>ECMAScript String.prototype.trim. Null reads as the empty string, as the plugin's String(x == null ? '' : x).</summary>
    public static string Trim(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        var start = 0;
        var end = s.Length;
        while (start < end && IsSpace(s[start])) start++;
        while (end > start && IsSpace(s[end - 1])) end--;
        return s[start..end];
    }

    // The characters of Space. U+0085 is not one of them.
    private static bool IsSpace(char c) => c switch
    {
        >= '\u0009' and <= '\u000D' => true,
        ' ' or '\u00A0' or '\u1680' => true,
        >= '\u2000' and <= '\u200A' => true,
        '\u2028' or '\u2029' or '\u202F' or '\u205F' or '\u3000' or '\uFEFF' => true,
        _ => false,
    };

    // The ECMAScript date time string format: YYYY[-MM[-DD]][THH:mm[:ss[.fraction]][Z|+HH:mm|-HH:mm]].
    [GeneratedRegex(@"\A([0-9]{4})(?:-([0-9]{2})(?:-([0-9]{2}))?)?(?:T([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]+))?)?(Z|[+-][0-9]{2}:[0-9]{2})?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex DateTimeFormat();

    /// <summary>
    /// Date.parse as V8 reads the ECMAScript date time string format, in Unix milliseconds;
    /// null where JS gives NaN. A time with Z or an offset is exact; a date alone is UTC
    /// midnight; a time without an offset is local time. Fraction digits past the third are
    /// cut off. As in V8, a day up to 31 rolls over into the next month and 24:00 is the
    /// next midnight. Forms only V8's legacy fallback parser accepts (a space for T, a
    /// lower-case t or z, +HHmm offsets, unpadded fields, six-digit years) give null.
    /// </summary>
    public static long? ParseTimeMs(string? text)
    {
        if (text is null) return null;
        var m = DateTimeFormat().Match(text);
        if (!m.Success) return null;
        var year = Number(m.Groups[1], 0);
        var month = Number(m.Groups[2], 1);
        var day = Number(m.Groups[3], 1);
        var hour = Number(m.Groups[4], 0);
        var minute = Number(m.Groups[5], 0);
        var second = Number(m.Groups[6], 0);
        var fraction = m.Groups[7];
        var ms = fraction.Success ? int.Parse((fraction.Value + "00")[..3], CultureInfo.InvariantCulture) : 0;
        if (month is < 1 or > 12 || day is < 1 or > 31 || hour > 24 || minute > 59 || second > 59) return null;
        // V8 refuses 24:00 with any non-zero fraction digit, also past the third.
        if (hour == 24 && (minute != 0 || second != 0 || fraction.Value.Any(c => c != '0'))) return null;

        var wall = (DaysFromCivil(year, month) + day - 1) * MsPerDay + hour * 3_600_000L + minute * 60_000L + second * 1000L + ms;
        if (!m.Groups[4].Success) return wall;
        var zone = m.Groups[8];
        if (!zone.Success) return LocalToUtc(wall);
        if (zone.Value == "Z") return wall;
        var offsetHours = int.Parse(zone.ValueSpan[1..3], CultureInfo.InvariantCulture);
        var offsetMinutes = int.Parse(zone.ValueSpan[4..6], CultureInfo.InvariantCulture);
        if (offsetHours > 23 || offsetMinutes > 59) return null;
        var offset = (offsetHours * 60L + offsetMinutes) * 60_000L;
        return zone.Value[0] == '+' ? wall - offset : wall + offset;
    }

    private static int Number(Group group, int absent) =>
        group.Success ? int.Parse(group.ValueSpan, CultureInfo.InvariantCulture) : absent;

    // Days from 1970-01-01 to the first of the month (proleptic Gregorian, year 0 included).
    private static long DaysFromCivil(long year, int month)
    {
        if (month <= 2) year--;
        var era = (year >= 0 ? year : year - 399) / 400;
        var yearOfEra = year - era * 400;
        var dayOfYear = (153 * (month + (month > 2 ? -3 : 9)) + 2) / 5;
        var dayOfEra = yearOfEra * 365 + yearOfEra / 4 - yearOfEra / 100 + dayOfYear;
        return era * 146_097 + dayOfEra - 719_468;
    }

    // A local wall-clock time as UTC, as V8 resolves it: in a skipped hour the offset
    // before the change, in a repeated hour the earlier instant (the larger offset).
    private static long? LocalToUtc(long wall)
    {
        var minWall = (DateTime.MinValue - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMillisecond;
        var maxWall = (DateTime.MaxValue - DateTime.UnixEpoch).Ticks / TimeSpan.TicksPerMillisecond;
        if (wall < minWall || wall > maxWall) return null;
        var local = DateTime.SpecifyKind(DateTime.UnixEpoch.AddMilliseconds(wall), DateTimeKind.Unspecified);
        var zone = TimeZoneInfo.Local;
        var offset = zone.IsAmbiguousTime(local) ? zone.GetAmbiguousTimeOffsets(local).Max() : zone.GetUtcOffset(local);
        return wall - offset.Ticks / TimeSpan.TicksPerMillisecond;
    }
}
