using System.Globalization;

namespace LobbyBuddy.Core.Lcu;

/// <summary>The League client API paths the lobby tools use.</summary>
public static class LcuPaths
{
    public const string Phase = "/lol-gameflow/v1/gameflow-phase", Lobby = "/lol-lobby/v2/lobby",
        Conversations = "/lol-chat/v1/conversations", CurrentSummoner = "/lol-summoner/v1/current-summoner",
        ReadyCheck = "/lol-matchmaking/v1/ready-check", ChampSelectSession = "/lol-champ-select/v1/session",
        ChampionSummary = "/lol-game-data/assets/v1/champion-summary.json", EntitlementsToken = "/entitlements/v1/token",
        PlayerPreferences = "/lol-platform-config/v1/namespaces/PlayerPreferences",
        // Read once per champion select for the game mode; never watched or polled.
        GameflowSession = "/lol-gameflow/v1/session",
        // Read after each game for the Tuoz1 Bot report; never watched or polled.
        EndOfGameStats = "/lol-end-of-game/v1/eog-stats-block",
        // Not a client path: the link raises it each polling second in the lobby, so the chat is read without the socket.
        ChatPoll = "lobbybuddy:chat-poll";

    /// <summary>The paths the event socket follows; a path also brings the events of the paths below it.</summary>
    public static readonly IReadOnlyList<string> Watched = [Phase, Lobby, ReadyCheck, ChampSelectSession, Conversations];

    /// <summary>The paths read for a snapshot and while polling.</summary>
    public static readonly IReadOnlyList<string> Polled = [Phase, Lobby, ReadyCheck, ChampSelectSession];

    public static string SummonerByPuuid(string puuid) => "/lol-summoner/v2/summoners/puuid/" + puuid;

    /// <summary>The conversation id goes in as it is, as the plugin sends it.</summary>
    public static string Messages(string conversationId) => Conversations + "/" + conversationId + "/messages";

    public static string BenchSwap(int championId) => Invariant($"/lol-champ-select/v1/session/bench/swap/{championId}");

    public static string ChampionIcon(int championId) => Invariant($"/lol-game-data/assets/v1/champion-icons/{championId}.png");

    public static string MatchList(string puuid) => "/lol-match-history/v1/products/lol/" + puuid + "/matches?begIndex=0&endIndex=99";

    public static string MatchGame(long gameId) => Invariant($"/lol-match-history/v1/games/{gameId}");

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
