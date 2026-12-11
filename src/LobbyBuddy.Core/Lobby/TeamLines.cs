using System.Globalization;
using System.Text.RegularExpressions;
using LobbyBuddy.Core.Localization;

namespace LobbyBuddy.Core.Lobby;

/// <summary>A team line read from the chat: its side and the names as posted (short, or with #tag).</summary>
public sealed record TeamLine(Side Team, IReadOnlyList<string> Names);

/// <summary>
/// The team lines the plugin posts and reads (index.js formatChatMessages and
/// signTeamLines, autoswitch.js parseTeamLine), byte-compatible in every language.
/// These protocol texts live here only, never in Strings.
/// </summary>
public static partial class TeamLines
{
    // Every language's form, whatever the reader's language: 【一队】1. a 2. b, 【一隊】…,
    // [Team 1] 1. a 2. b, [1팀] …, and the older 【一队 均分53】a、b, [Team 1 avg 53] a、b,
    // 【队伍1 平均53】, 【蓝队】, 【藍隊】, [Blue].
    [GeneratedRegex(@"\A(?:【(一[队隊]|二[队隊]|蓝队|红队|藍隊|紅隊|[队隊]伍 ?[12])(?: ?(?:平均|均分)[0-9]+)?】|\[(Blue|Red|Team [12]|[12]팀)(?: avg [0-9]+)?\])(" + JsText.Dot + @"*)\z", RegexOptions.CultureInvariant)]
    private static partial Regex TeamLinePattern();

    [GeneratedRegex(@"\A(?:一[队隊]|蓝队|藍隊|Blue|[队隊]伍 ?1|Team 1|1팀)\z", RegexOptions.CultureInvariant)]
    private static partial Regex BlueLabel();

    [GeneratedRegex(@"\A1\.[" + JsText.Space + "]", RegexOptions.CultureInvariant)]
    private static partial Regex Numbered();

    [GeneratedRegex(@"\A1\.[" + JsText.Space + "]+", RegexOptions.CultureInvariant)]
    private static partial Regex FirstNumber();

    /// <summary>The team line in a chat message body, or null when it is none.</summary>
    public static TeamLine? Parse(string? body)
    {
        var match = TeamLinePattern().Match(JsText.Trim(body ?? ""));
        if (!match.Success) return null;
        var label = match.Groups[1].Success ? match.Groups[1].Value : match.Groups[2].Value;
        return new TeamLine(BlueLabel().IsMatch(label) ? Side.Blue : Side.Red, SplitNames(match.Groups[3].Value));
    }

    public static string TeamWord(Lang lang, Side side) => (lang, side) switch
    {
        (Lang.ZhHans, Side.Blue) => "一队",
        (Lang.ZhHans, _) => "二队",
        (Lang.ZhHant, Side.Blue) => "一隊",
        (Lang.ZhHant, _) => "二隊",
        (Lang.Ko, Side.Blue) => "1팀",
        (Lang.Ko, _) => "2팀",
        (_, Side.Blue) => "Team 1",
        _ => "Team 2",
    };

    /// <summary>The name the plugin shows for a member without a known name.</summary>
    public static string UnknownPlayer(Lang lang) => lang switch
    {
        Lang.ZhHans or Lang.ZhHant => "未知玩家",
        Lang.Ko => "알 수 없는 플레이어",
        _ => "Unknown player",
    };

    /// <summary>The game name: the text before the first '#'.</summary>
    public static string ShortName(string full)
    {
        var hash = full.IndexOf('#');
        return hash < 0 ? full : full[..hash];
    }

    /// <summary>
    /// One line per non-empty team, blue first, in <paramref name="lang"/>. A name keeps its
    /// #tag only when its short name occurs more than once among the split's members and
    /// <paramref name="others"/> (the full names of everyone else in the lobby).
    /// </summary>
    public static IReadOnlyList<string> Format(IReadOnlyList<string> blue, IReadOnlyList<string> red,
        Func<string, string> nameOf, IReadOnlyList<string>? others, Lang lang)
    {
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var full in blue.Concat(red).Select(nameOf).Concat(others ?? []))
        {
            var name = ShortName(full);
            counts[name] = counts.GetValueOrDefault(name) + 1;
        }

        string Label(string id)
        {
            var full = nameOf(id);
            var name = ShortName(full);
            return counts.GetValueOrDefault(name) > 1 ? full : name;
        }

        string Line(Side side, IReadOnlyList<string> ids)
        {
            var names = string.Join(' ', ids.Select((id, i) => string.Create(CultureInfo.InvariantCulture, $"{i + 1}. {Label(id)}")));
            var word = TeamWord(lang, side);
            return lang is Lang.ZhHans or Lang.ZhHant ? $"【{word}】{names}" : $"[{word}] {names}";
        }

        var lines = new List<string>(2);
        if (blue.Count > 0) lines.Add(Line(Side.Blue, blue));
        if (red.Count > 0) lines.Add(Line(Side.Red, red));
        return lines;
    }

    /// <summary>
    /// Signs each team line with one nonce for the whole send: team 1 for a blue line, else 2.
    /// Null without the sender's puuid or the lobby's partyId, or when a line is not a team
    /// line, so nothing unsigned is ever posted.
    /// </summary>
    public static IReadOnlyList<string>? Sign(IReadOnlyList<string> lines, string? puuid, string? partyId, Func<double> random)
    {
        if (string.IsNullOrEmpty(puuid) || string.IsNullOrEmpty(partyId)) return null;
        var nonce = PostCode.NewNonce(random);
        var signed = new List<string>(lines.Count);
        foreach (var text in lines)
        {
            var line = Parse(text);
            if (line is null) return null;
            var output = PostCode.SignLine(text, puuid, partyId, nonce, line.Team == Side.Blue ? 1 : 2);
            if (output is null) return null;
            signed.Add(output);
        }
        return signed;
    }

    // The names after the label: numbered "1. a 2. b", cut at " 2. ", " 3. " and so on in
    // turn (so a name with digits or spaces stays whole), or joined by 、 as older versions
    // posted them. Empty names are dropped.
    private static List<string> SplitNames(string text)
    {
        var body = JsText.Trim(text);
        if (!Numbered().IsMatch(body)) return [.. body.Split('、').Select(n => JsText.Trim(n)).Where(n => n.Length > 0)];
        var names = new List<string>();
        var rest = FirstNumber().Replace(body, "", 1);
        for (var k = 2; ; k++)
        {
            var cut = Regex.Match(rest, string.Create(CultureInfo.InvariantCulture, $"[{JsText.Space}]{k}\\.[{JsText.Space}]+"), RegexOptions.CultureInvariant);
            if (!cut.Success)
            {
                names.Add(JsText.Trim(rest));
                break;
            }
            names.Add(JsText.Trim(rest[..cut.Index]));
            rest = rest[(cut.Index + cut.Length)..];
        }
        return [.. names.Where(n => n.Length > 0)];
    }
}
