using System.ComponentModel;
using System.Diagnostics;
using LobbyBuddy.Core.Plugin;

namespace LobbyBuddy.Windows.League;

/// <summary>
/// Reads which files the running League client processes have loaded and looks for the Lobby Buddy Pengu plugin. It
/// only reads: it never opens Pengu Loader's settings or data and never writes anything.
/// </summary>
public sealed class PenguPluginProbe : IPluginProbe
{
    private const string ClientProcess = "LeagueClientUx";

    private readonly Func<IReadOnlyList<IReadOnlyList<string>>> _clientModules;

    /// <param name="clientModules">
    /// One list of loaded module paths per client process; null reads the running clients. Tests pass their own.
    /// </param>
    public PenguPluginProbe(Func<IReadOnlyList<IReadOnlyList<string>>>? clientModules = null)
    {
        _clientModules = clientModules ?? ReadClients;
    }

    /// <summary>True when any client has Pengu Loader loaded and the plugin is there and turned on; never throws.</summary>
    public bool IsRunning()
    {
        try
        {
            var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            foreach (var modules in _clientModules())
            {
                if (PenguPlugin.LoadedFolder(modules, windows, LinkTarget) is { } folder && PenguPlugin.Installed(folder, File.Exists))
                    return true;
            }
            return false;
        }
        catch (Exception) // not knowing means "not running": the app keeps its own tools
        {
            return false;
        }
    }

    private static string? LinkTarget(string path)
    {
        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    // A client the app may not read (for example one running as administrator) is skipped.
    private static IReadOnlyList<IReadOnlyList<string>> ReadClients()
    {
        var clients = new List<IReadOnlyList<string>>();
        foreach (var process in Process.GetProcessesByName(ClientProcess))
        {
            using (process)
            {
                try
                {
                    var paths = new List<string>();
                    foreach (ProcessModule module in process.Modules)
                    {
                        using (module) paths.Add(module.FileName);
                    }
                    clients.Add(paths);
                }
                catch (Exception e) when (e is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                }
            }
        }
        return clients;
    }
}
