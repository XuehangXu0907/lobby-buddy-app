using System.Reflection;

namespace LobbyBuddy.Core;

public static class AppInfo
{
    public const string DisplayName = "Lobby Buddy";
    public const string DataFolderName = "LobbyBuddy";
    public const string LegacyDataFolderName = "AugmentAdvisor";

    public static string UserAgent => "LobbyBuddy/" + Version;

    public static string Version { get; } = ReadVersion();

    private static string ReadVersion()
    {
        var v = typeof(AppInfo).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? "0.1.0";
        var plus = v.IndexOf('+');
        return plus >= 0 ? v[..plus] : v;
    }
}
