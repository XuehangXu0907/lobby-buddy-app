using System.ComponentModel;
using System.Diagnostics;
using LobbyBuddy.Core.Ui;
using LobbyBuddy.Windows.Ocr;

namespace LobbyBuddy.Windows.Tests;

/// <summary>Every process start is a recorder: these tests never start DISM and never raise the administrator prompt.</summary>
public class TextRecognitionInstallTests
{
    [Fact] public void Helper_refuses_an_unknown_tag()
    {
        var started = false;
        Assert.Equal(87, TextRecognitionInstall.RunHelper("ko-KR /x", _ => { started = true; return 0; }));
        Assert.False(started);
    }

    [Fact] public void Helper_runs_dism_without_a_window()
    {
        ProcessStartInfo? captured = null;
        Assert.Equal(0, TextRecognitionInstall.RunHelper("ko-KR", psi => { captured = psi; return 0; }));
        Assert.NotNull(captured);
        Assert.Equal("dism.exe", Path.GetFileName(captured.FileName), ignoreCase: true);
        Assert.Equal(Environment.SystemDirectory, Path.GetDirectoryName(captured.FileName), ignoreCase: true);
        Assert.Equal("/Online /Add-Capability /CapabilityName:Language.OCR~~~ko-KR~0.0.1.0 /NoRestart /Quiet", captured.Arguments);
        Assert.False(captured.UseShellExecute);
        Assert.True(captured.CreateNoWindow);
    }

    [Fact] public async Task Install_starts_this_program_elevated_with_the_tag()
    {
        ProcessStartInfo? captured = null;
        await TextRecognitionInstall.InstallAsync("ko-KR", psi => { captured = psi; return Task.FromResult(0); });
        Assert.NotNull(captured);
        Assert.Equal(Environment.ProcessPath, captured.FileName);
        Assert.Equal("--install-text-recognition ko-KR", captured.Arguments);
        Assert.Equal("runas", captured.Verb);
        Assert.True(captured.UseShellExecute);
    }

    [Theory] [InlineData(0, OcrInstallPhase.Installed)] [InlineData(3010, OcrInstallPhase.Installed)]
    [InlineData(unchecked((int)0x800F0954), OcrInstallPhase.Failed)]
    public async Task Install_results_map_from_exit_codes(int exitCode, OcrInstallPhase phase)
    {
        var result = await TextRecognitionInstall.InstallAsync("ko-KR", _ => Task.FromResult(exitCode));
        Assert.Equal(phase, result.Phase);
        Assert.Equal("ko-KR", result.Tag);
        Assert.Equal(exitCode, result.Code); // 3010 is kept: Windows must restart to finish
    }

    [Fact] public void Helper_returns_the_error_when_dism_cannot_start()
        => Assert.Equal(2, TextRecognitionInstall.RunHelper("ko-KR", _ => throw new Win32Exception(2)));

    [Fact] public async Task The_elevated_start_never_runs_on_the_callers_thread()
    {
        // Windows' administrator prompt holds Process.Start until it is answered; the UI thread must not wait for it.
        var caller = Environment.CurrentManagedThreadId;
        var startedOn = caller;
        await TextRecognitionInstall.InstallAsync("ko-KR", _ => { startedOn = Environment.CurrentManagedThreadId; return Task.FromResult(0); });
        Assert.NotEqual(caller, startedOn);
    }

    [Fact] public async Task A_start_failure_reports_the_windows_error()
    {
        var result = await TextRecognitionInstall.InstallAsync("ko-KR", _ => throw new Win32Exception(2));
        Assert.Equal(OcrInstallPhase.Failed, result.Phase);
        Assert.Equal(2, result.Code);
    }

    [Fact] public async Task Declining_the_administrator_prompt_is_cancelled()
    {
        var result = await TextRecognitionInstall.InstallAsync("ko-KR", _ => throw new Win32Exception(1223));
        Assert.Equal(OcrInstallPhase.Cancelled, result.Phase);
    }

    [Fact] public async Task Install_refuses_an_unknown_tag_before_starting_anything()
    {
        var started = false;
        await Assert.ThrowsAsync<ArgumentException>(() =>
            TextRecognitionInstall.InstallAsync("ko-KR /x", _ => { started = true; return Task.FromResult(0); }));
        Assert.False(started);
    }
}
