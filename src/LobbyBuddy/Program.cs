using System.Globalization;
using System.Windows.Threading;
using LobbyBuddy.App;
using LobbyBuddy.Core;
using LobbyBuddy.Core.Engine;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Windows;
using LobbyBuddy.Windows.Ocr;

namespace LobbyBuddy;

internal static class Program
{
    public const string MutexName = @"Local\LobbyBuddy";
    public const string LegacyMutexName = @"Local\AugmentAdvisor";

    /// <summary>The helper's exit code when <paramref name="args"/> ask for the text-recognition install; else null.</summary>
    internal static int? RunHelperIfAsked(string[] args, Func<string, int> helper)
        => args is [TextRecognitionInstall.HelperArgument, var tag] ? helper(tag) : null;

    [STAThread]
    private static int Main(string[] args)
    {
        // The elevated text-recognition install runs before anything else: no window, no tray, no single-instance lock.
        if (RunHelperIfAsked(args, tag => TextRecognitionInstall.RunHelper(tag)) is { } helperExit) return helperExit;

        ApplicationConfiguration.Initialize();
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        using var instance = SingleInstance.TryAcquire(MutexName);
        if (instance is null)
        {
            Warn("error.alreadyRunning", local);
            return 1;
        }
        using var legacyInstance = SingleInstance.TryAcquire(LegacyMutexName);
        if (legacyInstance is null)
        {
            Warn("error.oldRunning", local);
            return 1;
        }

        var data = DataFolder.Resolve(local);
        var dataFolder = data.Path;
        Log.Init(Path.Combine(dataFolder, "logs"));
        Log.Info($"started {AppInfo.DisplayName} {AppInfo.Version} (process {Environment.ProcessId})");
        switch (data.Move)
        {
            case DataFolderMove.Moved:
                Log.Info($"data folder moved from {AppInfo.LegacyDataFolderName}");
                break;
            case DataFolderMove.Copied:
                Log.Info(data.Error is null
                    ? $"data folder copied from {AppInfo.LegacyDataFolderName}"
                    : $"data folder copy failed, still using {AppInfo.LegacyDataFolderName} (skipped {data.Error})");
                break;
        }
        Application.ThreadException += (_, e) => Log.Error("UI error", e.Exception);
        CatchWindowErrors(Dispatcher.CurrentDispatcher, (message, error) => Log.Error(message, error));
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("fatal error", e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            Log.Error("background task error", e.Exception);
            e.SetObserved();
        };

        try
        {
            using var app = new TrayApp(dataFolder, Log.Folder);
            Application.Run(app);
        }
        catch (Exception e)
        {
            Log.Error("fatal error", e);
            return 2;
        }
        Log.Info("exited");
        return 0;
    }

    /// <summary>
    /// Logs an exception thrown while the window handles a WPF message (a click, a switch, the window hiding) and keeps
    /// the app running, as <see cref="Application.ThreadException"/> does for WinForms. Unhandled, it would end
    /// Application.Run: the tray icon and the overlay with it.
    /// </summary>
    internal static void CatchWindowErrors(Dispatcher dispatcher, Action<string, Exception> log) =>
        dispatcher.UnhandledException += (_, e) =>
        {
            log("UI error", e.Exception);
            e.Handled = true;
        };

    /// <summary>Shows a start-up refusal in the saved language (new data folder first, then the legacy one).</summary>
    private static void Warn(string key, string local)
    {
        var settingsFile = new[] { AppInfo.DataFolderName, AppInfo.LegacyDataFolderName }
            .Select(name => Path.Combine(local, name, "settings.json"))
            .FirstOrDefault(File.Exists) ?? Path.Combine(local, AppInfo.DataFolderName, "settings.json");
        var lang = Languages.Pick(Settings.Load(settingsFile).Language ?? CultureInfo.CurrentUICulture.Name);
        var name = Strings.T(lang, "app.name");
        MessageBox.Show(Strings.T(lang, key, name), name, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }
}
