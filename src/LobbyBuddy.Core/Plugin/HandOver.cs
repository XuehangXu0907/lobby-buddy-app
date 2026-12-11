using LobbyBuddy.Core.Engine;

namespace LobbyBuddy.Core.Plugin;

/// <summary>
/// The hand-over to the Lobby Buddy Pengu plugin: while the plugin runs in the client and the user chose it, the app's
/// automatic tools that the plugin also has are paused. Pausing never changes the saved switches.
/// </summary>
public static class HandOver
{
    /// <summary>True while the plugin runs and the user handed the duplicate tools over to it.</summary>
    public static bool Active(Settings settings, bool pluginRunning) => pluginRunning && settings.PluginHandOver == true;

    /// <summary>
    /// The settings the tools act on: auto accept, auto switch, the wrong-team prompt and bring-to-front off while
    /// handed over; otherwise <paramref name="settings"/> itself.
    /// </summary>
    public static Settings Effective(Settings settings, bool pluginRunning) =>
        Active(settings, pluginRunning)
            ? settings with { AutoSwitch = false, AutoAccept = false, SwitchPrompt = false, BringToFront = false }
            : settings;
}
