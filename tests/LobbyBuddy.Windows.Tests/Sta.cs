using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;

// The classes here run one after another. WPF loads a window's XAML through one shared resource package that is not
// thread-safe, so windows built on several STA threads at once sometimes fail in Application.LoadComponent
// (ArgumentOutOfRangeException in PackagePart.CleanUpRequestedStreamsList); and the capture tests need the screen to
// themselves. The app builds its one window on one thread.
[assembly: CollectionBehavior(CollectionBehavior.CollectionPerAssembly)]

namespace LobbyBuddy.Windows.Tests;

/// <summary>Runs UI code (WinForms or WPF) on its own STA thread.</summary>
internal static class Sta
{
    /// <summary>Runs <paramref name="action"/> on a new STA thread, waits for it and rethrows what it threw.</summary>
    public static void Run(Action action)
    {
        ExceptionDispatchInfo? error = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { error = ExceptionDispatchInfo.Capture(e); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        error?.Throw();
    }

    /// <summary>
    /// Makes the test process per-monitor-v2 DPI aware, as the app's ApplicationConfiguration.Initialize does before
    /// its first window. The setting is process-wide and fixed once set: without this, the first WPF test makes the
    /// process system aware, and the capture tests, which need physical pixels, can no longer switch it.
    /// </summary>
    [ModuleInitializer]
    internal static void UseTheAppsDpiMode() =>
        System.Windows.Forms.Application.SetHighDpiMode(System.Windows.Forms.HighDpiMode.PerMonitorV2);
}
