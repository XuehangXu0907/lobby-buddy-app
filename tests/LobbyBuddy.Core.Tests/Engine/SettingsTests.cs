using LobbyBuddy.Core.Engine;

namespace LobbyBuddy.Core.Tests.Engine;

public class SettingsTests
{
    private static string TempFile()
        => Path.Combine(Path.GetTempPath(), "aa-settings-" + Guid.NewGuid().ToString("N"), "sub", "settings.json");

    [Fact]
    public void Settings_from_before_the_window_load_with_the_new_defaults()
    {
        var path = TempFile();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{"showLabels":false}""");
            var loaded = Settings.Load(path);
            Assert.Equal(new Settings(ShowLabels: false), loaded);
            Assert.False(loaded.AutoSwitch);
            Assert.False(loaded.AutoAccept);
            Assert.True(loaded.SwitchPrompt);
            Assert.True(loaded.BringToFront);
            Assert.Null(loaded.WindowLeft);
            Assert.Null(loaded.WindowTop);
            Assert.False(loaded.WindowShownOnce);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(path))!, recursive: true);
        }
    }

    [Fact]
    public void Settings_roundtrip_and_defaults()
    {
        var path = TempFile();
        try
        {
            Assert.Equal(new Settings(), Settings.Load(path)); // missing file

            var custom = new Settings(ShowLabels: false, ShowSynergy: false, Language: "zh-Hans", Diagnostics: true);
            custom.Save(path);
            Assert.Equal(custom, Settings.Load(path));

            new Settings().Save(path); // overwrite
            Assert.Equal(new Settings(), Settings.Load(path));

            foreach (var garbage in new[] { "{ not json", "null", "[]", "", """{"showLabels": "yes"}""" })
            {
                File.WriteAllText(path, garbage);
                Assert.Equal(new Settings(), Settings.Load(path));
            }

            // Keys missing from an older file keep their defaults.
            File.WriteAllText(path, """{"diagnostics": true}""");
            Assert.Equal(new Settings(Diagnostics: true), Settings.Load(path));
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(path))!, recursive: true);
        }
    }

    [Fact]
    public void Plugin_hand_over_is_undecided_in_an_old_file_and_roundtrips()
    {
        var path = TempFile();
        try
        {
            // A settings file written before this version has no pluginHandOver.
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, """{ "autoAccept": true }""");
            Assert.Null(Settings.Load(path).PluginHandOver);

            new Settings(PluginHandOver: true).Save(path);
            Assert.Contains("\"pluginHandOver\": true", File.ReadAllText(path));
            Assert.True(Settings.Load(path).PluginHandOver);
            new Settings(PluginHandOver: false).Save(path);
            Assert.False(Settings.Load(path).PluginHandOver);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(path))!, recursive: true);
        }
    }

    [Fact]
    public void Window_and_lobby_tool_settings_roundtrip_and_default()
    {
        var path = TempFile();
        try
        {
            var custom = new Settings(AutoSwitch: true, AutoAccept: true, SwitchPrompt: false, BringToFront: false,
                WindowLeft: -1200, WindowTop: 80, WindowShownOnce: true);
            custom.Save(path);
            Assert.Equal(custom, Settings.Load(path));

            File.WriteAllText(path, """{"showLabels": false}""");
            var old = Settings.Load(path);
            Assert.False(old.AutoSwitch);
            Assert.False(old.AutoAccept);
            Assert.True(old.SwitchPrompt);
            Assert.True(old.BringToFront);
            Assert.Null(old.WindowLeft);
            Assert.Null(old.WindowTop);
            Assert.False(old.WindowShownOnce);
        }
        finally
        {
            Directory.Delete(Path.GetDirectoryName(Path.GetDirectoryName(path))!, recursive: true);
        }
    }
}
