using LobbyBuddy.Core.Config;

namespace LobbyBuddy.Core.Tests.Config;

public class ConfigTests
{
    [Fact] public void WindowMode_parses()
        => Assert.Equal(WindowMode.Borderless, GameConfig.ReadWindowMode("[General]\nWidth=2560\nWindowMode=2\n"));

    [Fact] public void WindowMode_ignores_other_sections_and_unknown_values()
    {
        Assert.Equal(WindowMode.Unknown, GameConfig.ReadWindowMode("[HUD]\nWindowMode=1\n"));
        Assert.Equal(WindowMode.Unknown, GameConfig.ReadWindowMode("[General]\nWindowMode=7\n"));
        Assert.Equal(WindowMode.Windowed, GameConfig.ReadWindowMode("[General]\r\nWindowMode=1\r\n"));
    }

    [Fact] public void Locale_parses()
        => Assert.Equal("zh_CN", ClientSettings.ReadLocale("install:\n  globals:\n    locale: \"zh_CN\"\n"));

    [Fact] public void Locale_accepts_unquoted_and_missing()
    {
        Assert.Equal("en_US", ClientSettings.ReadLocale("locale: en_US\n"));
        Assert.Null(ClientSettings.ReadLocale("region: NA\n"));
    }

    [Fact] public void Lockfile_parses()
        => Assert.Equal(new Lockfile(54321, "abc"), Lockfile.Parse("LeagueClient:1234:54321:abc:https"));

    [Fact] public void Lockfile_text_hides_the_password()
    {
        var text = Lockfile.Parse("LeagueClient:1234:54321:s3cret-pw:https")!.ToString();
        Assert.DoesNotContain("s3cret-pw", text);
        Assert.Contains("54321", text);
    }

    [Fact] public void Lockfile_rejects_malformed()
    {
        Assert.Null(Lockfile.Parse("LeagueClient:1234"));
        Assert.Null(Lockfile.Parse("LeagueClient:1:x:abc:https"));
    }
}
