using System.Diagnostics;
using LobbyBuddy.Core.Lcu;

namespace LobbyBuddy.Windows.League;

/// <summary>Finds the running League client for the client link.</summary>
public static class LcuConnector
{
    /// <summary>The lookup behind <see cref="LcuClient.Connect"/> (WMI, then the lockfile) can hang on a busy machine.</summary>
    public static readonly TimeSpan ConnectTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Null at once while no LeagueClientUx process runs. Otherwise looks the client up on a worker, for at most
    /// <see cref="ConnectTimeout"/>; a connection that arrives later is disposed.
    /// </summary>
    public static Task<LcuConnection?> ConnectAsync(CancellationToken ct)
        => ConnectAsync(ClientRunning, ConnectClient, TimeProvider.System, ct);

    internal static async Task<LcuConnection?> ConnectAsync(Func<bool> clientRunning, Func<LcuConnection?> connect, TimeProvider time, CancellationToken ct)
    {
        if (!clientRunning()) return null;
        var pending = Task.Run(connect, ct);
        try
        {
            return await pending.WaitAsync(ConnectTimeout, time, ct);
        }
        catch (TimeoutException)
        {
            DisposeLate(pending);
            return null;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            DisposeLate(pending);
            throw;
        }
    }

    private static bool ClientRunning()
    {
        var processes = Process.GetProcessesByName("LeagueClientUx");
        foreach (var process in processes) process.Dispose();
        return processes.Length > 0;
    }

    private static LcuConnection? ConnectClient()
        => LcuClient.Connect() is { } client ? new LcuConnection(client, client.CreateEventSocket, client) : null;

    private static void DisposeLate(Task<LcuConnection?> pending)
        => _ = pending.ContinueWith(static t =>
        {
            if (t.IsCompletedSuccessfully) t.Result?.Dispose();
            else _ = t.Exception; // observed: a late failure is not news
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
}
