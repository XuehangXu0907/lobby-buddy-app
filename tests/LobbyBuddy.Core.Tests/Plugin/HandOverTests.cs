using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Plugin;

namespace LobbyBuddy.Core.Tests.Plugin;

public class HandOverTests
{
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(true, false, false)]   // the plugin is not running
    [InlineData(false, true, false)]   // refused
    [InlineData(null, true, false)]    // not decided
    public void Active_needs_the_running_plugin_and_a_yes(bool? handOver, bool running, bool expected) =>
        Assert.Equal(expected, HandOver.Active(new Settings(PluginHandOver: handOver), running));

    [Fact]
    public void Effective_pauses_the_four_duplicate_switches_and_keeps_the_rest()
    {
        var s = new Settings(ShowLabels: true, ShowSynergy: false, Language: "ko", AutoSwitch: true, AutoAccept: true,
            SwitchPrompt: true, BringToFront: true, PluginHandOver: true);
        Assert.Equal(s with { AutoSwitch = false, AutoAccept = false, SwitchPrompt = false, BringToFront = false },
            HandOver.Effective(s, pluginRunning: true));
        Assert.Same(s, HandOver.Effective(s, pluginRunning: false));
    }
}
