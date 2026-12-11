using System.ComponentModel;
using System.Diagnostics;
using LobbyBuddy.Core.Localization;
using LobbyBuddy.Core.Ui;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace LobbyBuddy.Windows.Ocr;

/// <summary>
/// Installs a Windows text recognizer. The app starts itself elevated with <see cref="HelperArgument"/> (Windows asks
/// the person through its administrator prompt); that run starts DISM with no console window and exits with its code.
/// </summary>
public static class TextRecognitionInstall
{
    public const string HelperArgument = "--install-text-recognition";

    private const int InvalidParameter = 87;   // ERROR_INVALID_PARAMETER: the helper got a tag outside the table
    private const int RestartRequired = 3010;  // ERROR_SUCCESS_REBOOT_REQUIRED: installed
    private const int Cancelled = 1223;        // ERROR_CANCELLED: the administrator prompt was declined

    /// <summary>Whether Windows has a recognizer for <paramref name="tag"/>; needs no elevation.</summary>
    public static bool IsInstalled(string tag)
    {
        try { return OcrEngine.IsLanguageSupported(new Language(tag)); }
        catch (Exception) { return false; }
    }

    /// <summary>The tags of <see cref="OcrLanguages.All"/> Windows can read now.</summary>
    public static IReadOnlySet<string> Installed() => OcrLanguages.All.Select(l => l.Tag).Where(IsInstalled).ToHashSet();

    /// <summary>The elevated helper: runs DISM for a known tag and returns its exit code.</summary>
    /// <param name="run">Starts the process and waits for its exit code; null: the real start.</param>
    public static int RunHelper(string tag, Func<ProcessStartInfo, int>? run = null)
    {
        if (!OcrLanguages.IsKnown(tag)) return InvalidParameter;
        // Elevated: never end in an unhandled exception (a crash dialog); return the Windows error instead.
        try { return (run ?? RunAndWait)(DismStart(tag)); }
        catch (Win32Exception e) { return e.NativeErrorCode; }
        catch (Exception e) { return e.HResult; }
    }

    internal static ProcessStartInfo DismStart(string tag) => new(Path.Combine(Environment.SystemDirectory, "dism.exe"),
        $"/Online /Add-Capability /CapabilityName:{OcrLanguages.CapabilityName(tag)} /NoRestart /Quiet")
    {
        UseShellExecute = false,
        CreateNoWindow = true,
    };

    /// <summary>
    /// Starts this program elevated as the helper for <paramref name="tag"/> and reports how it went: installed (with
    /// code 3010 when Windows must restart to finish), cancelled at the administrator prompt, or failed with the exit
    /// code or the Windows error of the start. The start runs on a pool thread: the prompt holds it until answered.
    /// </summary>
    /// <param name="start">Starts the process and awaits its exit code; null: the real start.</param>
    public static async Task<OcrInstallState> InstallAsync(string tag, Func<ProcessStartInfo, Task<int>>? start = null)
    {
        if (!OcrLanguages.IsKnown(tag)) throw new ArgumentException($"not a text recognition language: {tag}", nameof(tag));
        var exe = Environment.ProcessPath ?? throw new InvalidOperationException("no program path");
        try
        {
            var started = ElevatedStart(exe, tag);
            var code = await Task.Run(() => (start ?? StartAndWaitAsync)(started));
            return code switch
            {
                0 => new OcrInstallState(OcrInstallPhase.Installed, tag),
                RestartRequired => new OcrInstallState(OcrInstallPhase.Installed, tag, RestartRequired),
                _ => new OcrInstallState(OcrInstallPhase.Failed, tag, code),
            };
        }
        catch (Win32Exception e) when (e.NativeErrorCode == Cancelled)
        {
            return new OcrInstallState(OcrInstallPhase.Cancelled, tag);
        }
        catch (Win32Exception e)
        {
            return new OcrInstallState(OcrInstallPhase.Failed, tag, e.NativeErrorCode);
        }
    }

    internal static ProcessStartInfo ElevatedStart(string exePath, string tag)
        => new(exePath, $"{HelperArgument} {tag}") { Verb = "runas", UseShellExecute = true };

    private static int RunAndWait(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("DISM did not start");
        process.WaitForExit();
        return process.ExitCode;
    }

    private static async Task<int> StartAndWaitAsync(ProcessStartInfo start)
    {
        using var process = Process.Start(start) ?? throw new InvalidOperationException("the helper did not start");
        await process.WaitForExitAsync();
        return process.ExitCode;
    }
}
