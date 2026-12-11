using LobbyBuddy.Core.Plugin;

namespace LobbyBuddy.Core.Tests.Plugin;

public class PenguPluginTests
{
    private const string Windows = @"C:\Windows";

    [Fact]
    public void LoadedFolder_is_the_folder_of_core_dll() =>
        Assert.Equal(@"D:\Pengu Loader", PenguPlugin.LoadedFolder(
            [@"C:\WINDOWS\SYSTEM32\VERSION.dll", @"D:\Pengu Loader\core.dll"], Windows, _ => null));

    [Fact]
    public void LoadedFolder_follows_a_version_dll_link_outside_windows() =>
        Assert.Equal(@"E:\Pengu", PenguPlugin.LoadedFolder([@"C:\Riot Games\League of Legends\version.dll"], Windows,
            p => p.EndsWith("version.dll", StringComparison.OrdinalIgnoreCase) ? @"E:\Pengu\core.dll" : null));

    [Fact]
    public void LoadedFolder_is_null_without_pengu()
    {
        // Windows' own version.dll is never followed; a version.dll that links nowhere is not Pengu.
        Assert.Null(PenguPlugin.LoadedFolder([@"C:\WINDOWS\SYSTEM32\VERSION.dll"], Windows, _ => @"X:\core.dll"));
        Assert.Null(PenguPlugin.LoadedFolder([@"C:\Riot Games\League of Legends\version.dll"], Windows, _ => null));
        Assert.Null(PenguPlugin.LoadedFolder([@"C:\Riot Games\League of Legends\version.dll"], Windows, _ => @"X:\other.dll"));
        Assert.Null(PenguPlugin.LoadedFolder([], Windows, _ => null));
    }

    [Theory]
    [InlineData(@"D:\P\plugins\lobby-buddy\index.js", true)]
    [InlineData(@"D:\P\plugins\room-shuffle\index.js", true)]   // the plugin's old name
    [InlineData(@"D:\P\plugins\other\index.js", false)]
    public void Installed_needs_the_plugins_index_js(string existing, bool expected) =>
        Assert.Equal(expected, PenguPlugin.Installed(@"D:\P", p => string.Equals(p, existing, StringComparison.OrdinalIgnoreCase)));

    [Fact]
    public void Installed_is_false_for_a_turned_off_plugin() =>
        Assert.False(PenguPlugin.Installed(@"D:\P", p => p.EndsWith("index.js_", StringComparison.Ordinal)));
}
