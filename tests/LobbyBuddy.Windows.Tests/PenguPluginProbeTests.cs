using System.ComponentModel;
using LobbyBuddy.Windows.League;

namespace LobbyBuddy.Windows.Tests;

/// <summary>A temporary folder stands in for Pengu Loader; no real process is read.</summary>
public sealed class PenguPluginProbeTests : IDisposable
{
    private readonly string _pengu = Path.Combine(Path.GetTempPath(), "lb-pengu-" + Guid.NewGuid().ToString("N"));

    public PenguPluginProbeTests() => Directory.CreateDirectory(_pengu);

    public void Dispose() => Directory.Delete(_pengu, recursive: true);

    private void Plugin(string file)
    {
        var dir = Path.Combine(_pengu, "plugins", "lobby-buddy");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, file), "");
    }

    private PenguPluginProbe Client(params string[] modules) =>
        new(() => [[@"C:\WINDOWS\SYSTEM32\VERSION.dll", .. modules]]);

    [Fact]
    public void Probe_is_true_when_a_client_loaded_core_dll_and_the_plugin_is_there()
    {
        Plugin("index.js");
        Assert.True(Client(Path.Combine(_pengu, "core.dll")).IsRunning());
    }

    [Fact]
    public void Probe_is_false_for_a_turned_off_plugin()
    {
        Plugin("index.js_");
        Assert.False(Client(Path.Combine(_pengu, "core.dll")).IsRunning());
    }

    [Fact]
    public void Probe_is_false_when_the_client_has_no_pengu()
    {
        Plugin("index.js");
        Assert.False(Client().IsRunning());
    }

    [Fact]
    public void Probe_is_false_without_a_client() => Assert.False(new PenguPluginProbe(() => []).IsRunning());

    [Fact]
    public void Probe_is_false_when_reading_modules_throws() =>
        Assert.False(new PenguPluginProbe(() => throw new Win32Exception(5)).IsRunning());
}
