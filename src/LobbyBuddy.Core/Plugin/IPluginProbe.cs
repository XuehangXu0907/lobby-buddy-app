namespace LobbyBuddy.Core.Plugin;

/// <summary>Says whether the Lobby Buddy Pengu plugin is loaded in the running League client.</summary>
public interface IPluginProbe
{
    /// <summary>True when a running client has Pengu Loader loaded and the plugin is turned on; never throws.</summary>
    bool IsRunning();
}
