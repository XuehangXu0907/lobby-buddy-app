# Post-game report to the Tuoz1 Discord bot

Short design, approved in conversation on 2026-12-11 ("能把小警察发送dc的功能整合到lobby buddy吗", scope "只做赛后上报",
design "可以，开始").

## Why

Tuoz1 Bot (tuoz1bot.com, run by its owner "托子") announces League games in Discord servers. Its PC client,
Tuoz1 Companion ("小警察", github.com/juaijuii/Tuoz1Companion, MIT, Python), reads each finished game from the League
client and posts it to the bot, which announces it in Discord. Riot's public API cannot see ARAM Mayhem, so without a
client the bot cannot announce those games. The user wants Lobby Buddy to do this report so they need not run a second
program. The protocol below is read from that MIT source (v1.17.0), not guessed.

## Goals

- One switch, off by default: "Report games to Tuoz1 Bot (Discord)" / "赛后把战绩发给 Tuoz1 机器人（Discord 播报）".
- While it is on, a card under the switches holds:
  - a token box: the token the bot gives in Discord with `/插件令牌` after `/绑定`; Save and Delete buttons;
  - one status line: the binding check ("已连接机器人：绑定了 2 个账号", "令牌无效", "连不上机器人",
    "机器人上没有你的绑定") and then the latest game's report ("正在等这局的战绩…", "上一局已播报",
    "你不在语音频道，30 分钟内进语音会补报", "这个模式机器人不播报", …).
- After every game that ends while Lobby Buddy runs and the switch is on:
  1. During the game (phase InProgress) read the game id from `/lol-gameflow/v1/session` (`gameData.gameId`).
  2. From the first end phase (WaitingForStats, PreEndOfGame, EndOfGame), every 5 s for up to 15 min: read
     `/lol-end-of-game/v1/eog-stats-block` until its `gameId` matches, and `/lol-match-history/v1/games/{id}` until it has
     `participantIdentities`. Send once the game is there and the end-of-game stats are in, or 150 s have passed
     without them (Tuoz1 Companion's EOG_WAIT_SECONDS).
  3. POST `http://api.tuoz1bot.com:5016/api/companion/match`, header `Authorization: Bearer <token>`, JSON body
     `{protocol: 1, companion_version, puuid, platformId, game, champions, eog_stats}`:
     `puuid` is the current summoner's, `game` the client's game unchanged, `champions` maps champion id (as text) to
     alias from `/lol-game-data/assets/v1/champion-summary.json` (ids above 0), `eog_stats` maps each player's puuid to
     `totalHealsOnTeammates`, `totalDamageShieldedOnTeammates`, `totalHeal`, `totalUnitsHealed` (numbers present in
     the player's `stats`, camelCase or the UPPER_SNAKE names), `wasAfk`, `leaver`.
  4. The answer: 401 token rejected; 422 account not bound; 400 rejected; 503 retry later; any other failure or no
     answer, failed. A 2xx body: `status` `ignored_mode` (mode not announced) or `puuid_not_in_match`; else
     `guilds[].status`, each `accepted`, `broadcast`, `already_processed`, `not_in_voice`, `analyze_failed` or `error`;
     no guilds means no server to announce in.
  5. Retries, every 60 s: `not_in_voice` and 503 until 30 min after the first send; a failure until 2 h after it; a
     rejected token waits for a new token (Save retries at once) within those 2 h. Everything else ends the report.
- A binding check (`GET /api/companion/ping?game_name=&tag_line=` with the current Riot ID) runs when the switch turns
  on, when a token is saved and once per client connection while on. It reads `bindings` (count) and `current_bound`
  (optional); `require_voice` is not used.
- Four UI languages, like every other text.

## Non-goals

Tuoz1 Companion's other requests (game start, scouting the enemy team, blacklist import, its augment helper, the
`X-Companion-Features` header), games that ended before Lobby Buddy started, and keeping unsent reports across a restart.

## Constraints

- Identify honestly: User-Agent `LobbyBuddy/<version>`, `companion_version` `LobbyBuddy <version>`. Never pose as
  Tuoz1 Companion.
- The token is kept encrypted for the Windows user (DPAPI) in `bot-token.bin` in the data folder, never in
  `settings.json`, never logged, never shown again after Save.
- Logs name only outcomes and counts: no token, game data, puuid, Riot ID, Discord server names.
- The bot only offers plain http, so the token and the game travel unencrypted, as with Tuoz1 Companion. The README says
  so, and says the report sends the whole game (all ten players) to the bot's server.
- Tests never touch the network: a fake HTTP handler stands in for the bot, the fake client for League.
- Running Tuoz1 Companion at the same time is harmless: the bot answers `already_processed`.

## Approaches

- **A report tool inside Lobby Buddy (chosen):** follows the client's phase like the lobby tools, one HTTP client for
  the bot. One program for the user; Lobby Buddy must follow protocol changes.
- Start or control Tuoz1 Companion from Lobby Buddy: still two programs and its own window; rejected.
- Post to a Discord webhook directly: no bot announcements, scores or voice rules; offered earlier, not chosen.

## Left to the builder

Class names and file layout, the exact status wording in the four languages, where the card sits on the page (under the
switches), and how the window's text box handles a pasted token.
