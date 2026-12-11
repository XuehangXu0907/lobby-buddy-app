namespace LobbyBuddy.Core.Session;

/// <summary>When a game start waits for a fresh read of the League client.</summary>
public static class ClientRefreshPolicy
{
    /// <summary>Only when no client info is known at all (a first install whose client opened after the last refresh).</summary>
    public static bool FreshAtStart(bool hasInfo) => !hasInfo;

    /// <summary>How long a League client connect may stay pending before it is given up and a new one may start.</summary>
    public static readonly TimeSpan ConnectGiveUp = TimeSpan.FromMinutes(5);

    /// <summary>True when a connect that started <paramref name="age"/> ago and has not finished is given up.</summary>
    public static bool GiveUpPendingConnect(TimeSpan age) => age >= ConnectGiveUp;
}
