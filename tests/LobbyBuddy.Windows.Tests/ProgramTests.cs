using System.Windows.Threading;

namespace LobbyBuddy.Windows.Tests;

public class ProgramTests
{
    [Fact]
    public void Helper_arguments_run_the_helper_and_nothing_else()
    {
        var calls = new List<string>();
        int Helper(string tag) { calls.Add(tag); return 7; }

        Assert.Equal(7, Program.RunHelperIfAsked(["--install-text-recognition", "ko-KR"], Helper));
        Assert.Equal(["ko-KR"], calls);
        Assert.Null(Program.RunHelperIfAsked([], Helper));
        Assert.Null(Program.RunHelperIfAsked(["--other"], Helper));
        Assert.Null(Program.RunHelperIfAsked(["--install-text-recognition"], Helper));
        Assert.Single(calls);
    }

    [Fact]
    public void An_exception_from_a_window_message_is_logged_once_and_the_message_loop_runs_on() => Sta.Run(() =>
    {
        var dispatcher = Dispatcher.CurrentDispatcher;
        var logged = new List<(string Message, Exception Error)>();
        Program.CatchWindowErrors(dispatcher, (message, error) => logged.Add((message, error)));

        // A WPF message whose handler throws (a click, a switch, the window hiding), then the next message.
        var frame = new DispatcherFrame();
        var next = false;
        dispatcher.BeginInvoke(new Action(() => throw new InvalidOperationException("thrown by a handler")));
        dispatcher.BeginInvoke(new Action(() =>
        {
            next = true;
            frame.Continue = false;
        }));
        Dispatcher.PushFrame(frame);

        Assert.True(next);
        var (message, error) = Assert.Single(logged);
        Assert.Equal("UI error", message);
        Assert.IsType<InvalidOperationException>(error);
        dispatcher.InvokeShutdown();
    });
}
