namespace LobbyBuddy.Core.Engine;

/// <summary>Capture rate: 10 fps while cards are likely on screen (the pick glow lasts about 0.25 s), 3 fps otherwise.</summary>
public static class CaptureSchedule
{
    public static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(100);
    public static readonly TimeSpan Idle = TimeSpan.FromMilliseconds(333);

    public static TimeSpan Next(bool cardsLikely) => cardsLikely ? Fast : Idle;
}
