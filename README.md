# Lobby Buddy

[简体中文](README.zh-CN.md)

A small Windows tray app for **League of Legends ARAM Mayhem**. When the augment cards come up, it draws a tier label above each card, so you can see at a glance which augment is strong for the champion you are playing. Its window also has lobby tools that need no Pengu Loader: team shuffle in custom lobbies, side switching, auto accept, decline and the instant bench swap.

## What you see

![Tier labels above three augment cards: S with "Best" and a strong synergy line, C, and C with a clash line](docs/images/cards-en.jpg)

- A label above every card: a tier and how many games it is based on. The ten tiers, **SSS**, **SS**, **S**, **A**, **B**, **C**, **D**, **Z**, **ZZ** and **ZZZ**, rank the card among all augments of your champion: the top 3% are SSS, then 5% SS, 7% S, 15% A, 20% B, 20% C, 15% D, 7% Z, 5% ZZ and the last 3% ZZZ. Synergy with the augments you hold can move a card up or down.
- The best card is marked with a gold border and a "Best" tag.
- A second line names the augment you already hold that the card works well with (strong synergy, synergy) or badly with (conflict). With nothing held, it names the card's best partner.
- A card with too few games shows "few games" instead of a tier and is never marked "Best". An augment that is new in the latest patch shows "new". If your champion has fewer than 20 augments with enough games, every card shows "few games".
- Labels sit above the cards and never cover card names, descriptions, the reroll buttons or the scoreboard's rows. They are only up while the cards are, and they stay steady while TAB is held or a tooltip covers the names.

## Requirements

- Windows 10 (version 2004 or later) or Windows 11, 64-bit. No administrator rights needed.
- The game must run in **Borderless** or **Windowed** mode. An overlay cannot draw over exclusive fullscreen: switch it in the game's Video settings (the tray tells you when it is needed).
- The Windows text-recognition (OCR) language that matches your game client's language. For example, an English client needs English, a Chinese client needs Chinese: simplified Chinese for the Chinese mainland, Malaysian and Singaporean clients, traditional Chinese for the Taiwan and Hong Kong clients. If it is missing, the window shows a Text recognition card: pick the language (your client's is selected) and press Install, then accept Windows' administrator prompt. You can also add it yourself under Settings > Time & language > Language & region.

## Use

Download `LobbyBuddy.exe` from the [latest release](https://github.com/XuehangXu0907/lobby-buddy-app/releases/latest) and run it; nothing needs installing. The exe is not signed, so Windows may warn about an unknown publisher: choose More info > Run anyway. For a new version, exit the old one from the tray and download again.

It sits in the system tray and waits for a game. Right-click the tray icon for Open Lobby Buddy, the status, the switches (show labels, show synergy, save diagnostics), the language, the log folder, About and Exit. Nothing else needs doing.

If you start it in the middle of a game, it cannot know which augments you picked before, so it only shows best-partner hints for that game.

## Window

![The window in a custom lobby with the shuffled teams, when a match is found with Decline, and in ARAM Mayhem champion select with the bench and win rates](docs/images/window-en.png)

*Left to right: a custom lobby after Shuffle, a match found, ARAM Mayhem champion select.*

- Open it by double-clicking the tray icon, or with **Open Lobby Buddy** at the top of the tray menu. It also opens once by itself on the first start. The close button only hides it: the app keeps running in the tray until you choose Exit there. The window remembers where you put it.
- One page, top to bottom: whether the League client runs and what it is doing (lobby, queue, match found, champion select, in game); then the tools for the moment: the custom lobby's teams, Decline when a match is found, or the ARAM bench, else a hint where tools show up; then the **Switches** card: auto accept, auto switch sides, the wrong-team prompt, bring the window to the front, show labels and show synergy, each with a one-line description, and the language. The statistics date and the version stay at the bottom. The page scrolls when it is taller than the window.
- When a match is found and during ARAM champion select, the window comes to the front by itself and scrolls back to the top, **without taking keyboard focus**, so Decline and the bench are one click away. It stays on top until that phase ends, then steps back (and hides again if it was hidden). Turn this off with the **Bring the window to the front** switch.

## Lobby tools

They work through the League client's own local interface on your PC. Nothing is drawn inside the client, and Pengu Loader is not needed. Nothing is posted, accepted, declined, moved or swapped without your click or a switch you turned on.

| Tool | What it does | Default |
|---|---|---|
| Shuffle | In a custom lobby, splits the seated players into two teams and shows them: balanced by recent ARAM Mayhem results (never shown), avoiding teammates from your last two custom games where it can. **Confirm** posts the teams to the lobby chat; **Discard** drops them. For 20 s after any valid team post, Shuffle waits. | a button |
| Auto switch sides | Moves you to the side the newest valid team post gives you. | off |
| Tell me when I am on the wrong team | When a team post puts you on the other side and auto switch is off, a Windows notification appears; the window always shows "You should be on …" and a **Switch** button. It never moves you by itself. | on |
| Auto accept | Accepts a found match after 1 to 3 seconds. | off |
| Decline | When a match is found, declines it, also after you or auto accept accepted. | a button |
| Bench swap | In ARAM champion select, lists the bench champions; a click swaps at once, without the client's cooldown. In ARAM Mayhem each champion shows its win rate (green at 52 % or more, red below 48 %; hover for the pick rate, patch and date), with a line for your own champion. | a button |

Team posts carry the same signature code as the Lobby Buddy Pengu plugin, so app users and plugin users can be in one lobby: each reads and follows the other's posts. A post is written in the app's language.

## With the Lobby Buddy Pengu plugin

If you also use the Lobby Buddy Pengu plugin, the app notices when the plugin runs in the League client. The window then offers **Hand over to the plugin**:

- Shuffle, Decline and the bench leave the window; one note says the plugin in the client provides them. Augment labels, the client status and the switches for labels stay.
- Auto accept, auto switch sides, the wrong-team notification and bring-to-front pause. Your own settings for them do not change.
- The plugin's auto accept, auto switch, "Decline after accept" and "ARAM free bench swap" are off by default; the note names the ones to turn on in the gear at the client's top right.
- The switch **Hand over to the Pengu plugin** undoes it at any time. When the client closes or the plugin is turned off, the app's own tools come back by themselves.

**No thanks** keeps everything in the app, and the offer does not come back.

## Discord announcements with Tuoz1 Bot

Tuoz1 Bot is a Discord bot that announces finished League games in a server's channel. Its own Windows client is [Tuoz1 Companion](https://github.com/juaijuii/Tuoz1Companion); the app can send the same post-game report, so you do not need to run both.

1. In Discord, bind your League account with `/bind`, then get your token with `/companion_token` (Chinese Discord: `/绑定` and `/插件令牌`).
2. Turn on **Send game stats to Tuoz1 Bot after each game** in the window's switches. It is off by default.
3. Paste the token into the card that appears and click **Save**. The card checks the token with the bot and shows how many accounts you have bound.

After each game that ends while the app runs, the app waits up to 150 seconds for the end-of-game stats and sends the report once. When the bot says you are not in a voice channel, the app sends it again every minute for 30 minutes; when the bot cannot be reached, every minute for 2 hours. The card shows how the last report went. ARAM Mayhem games are sent too; the bot decides what it announces.

Only the post-game report is part of the app. Tuoz1 Companion's other features, such as game-start scouting and the blacklist, are not.

## Where the numbers come from

Statistics come from [resg.top](https://resg.top) through a daily mirror on GitHub. The app downloads about 7 MB for each changed version, at start or once a day, never during a game. For statistics the app only contacts GitHub; it never asks resg.top (see Privacy for everything it contacts). Where the mirror has no data for a champion, no labels are shown for it. Everything is cached locally. A tier combines how much better or worse than average the augment does on your champion with how well it combines with what you hold, adjusted so that small samples cannot look better than large ones.

**Tiers are shown instead of win rates** because Riot's developer policy does not allow showing augment win rates. No augment percentage is shown anywhere in the app.

The champion win rates on the window's bench in ARAM Mayhem come from [resg.top](https://resg.top/): the GitHub mirror computes them each day from its copy of resg.top's statistics (`winrates.json`), the same numbers the Lobby Buddy Pengu plugin shows. The app reads it at most once a day, only in ARAM Mayhem champion select, and keeps the last good copy.

A new patch has few games in its first days, so the app keeps using the previous patch's statistics and switches to the new patch on its 7th day. The bench win rates follow the same rule. The tray shows which version is used.

## What it never does

- It never injects into or reads the memory of the game, and never sends it input.
- It reads the game window's picture, the local information League itself offers on your PC (the client and the in-game data service) and the game's settings file.
- It draws its own transparent window on top, which screen capture does not see.
- It never picks for you.
- It never posts to the lobby chat, accepts or declines a match, switches sides or swaps a champion unless you clicked it or turned that switch on.
- To see whether the Lobby Buddy Pengu plugin runs, it reads which files the League client process has loaded and the Pengu Loader plugins folder. It never opens Pengu Loader's settings or data and never writes to them.

## Privacy

The app contacts three things, and a fourth only while you use Tuoz1 Bot:

1. **The GitHub mirror**, for the public statistics files and the champion win-rate table. GitHub sees your IP address and the `LobbyBuddy/<version>` User-Agent; nothing else is sent.
2. **The League client on this PC**, through its local interface (127.0.0.1, never over the network), for the lobby tools.
3. **Riot's match-history service**, which the app asks for the lobby members' recent games, as the client itself does, using the client's own sign-in token (and the same User-Agent). The token is never saved or logged. The games give each player a rating that only balances the shuffle; ratings are never shown.
4. **Tuoz1 Bot** (`api.tuoz1bot.com`), only while its switch is on and a token is saved. The token check sends your Riot ID. Each report sends your account id (puuid), your region, the finished game as the League client gives it (all ten players' Riot IDs, champions and stats), the champion names, and each player's end-of-game healing and shielding numbers and AFK flags. The bot's server uses plain http, so the token and the report cross the network unencrypted, as with Tuoz1 Companion. The token is kept in `bot-token.bin`, encrypted for your Windows account. It is never logged, never written to `settings.json` and never shown again after you save it.

Seeing whether the Pengu plugin runs contacts nothing: it only reads files on this PC. It never contacts resg.top or anything else. Logs never contain chat text, player names, sign-in tokens or the bot token. Saving diagnostics is off by default; when you turn it on, card screenshots (name strips only) and what was read are saved in a local folder, and nothing is uploaded.

## Settings and logs

Everything is in `%LOCALAPPDATA%\LobbyBuddy\` (moved from `AugmentAdvisor` on the first start):

| Item | Purpose |
|---|---|
| `settings.json` | your choices in the tray and the window: the switches, the language, the tool switches and the window position |
| `client.json` | the League client's language, remembered between runs |
| `mirror\` | the statistics mirror downloaded from GitHub |
| `resg\` | cached statistics |
| `rates\` | the last champion win-rate file |
| `bot-token.bin` | the Tuoz1 Bot token, encrypted for your Windows account; only after you save one |
| `logs\` | log files (also opened by "Open log folder" in the tray) |
| `diagnostics\` | only when "Save diagnostics" is on |

To remove the app, exit it from the tray and delete the exe and that folder.

## Languages

English, 简体中文, 繁體中文 and 한국어. The app follows the League client's language unless you choose another in the tray or in the window. Augment names always appear in the game client's language, as on the cards.

## Build from source

You need the .NET 10 SDK.

```powershell
powershell -File build/publish.ps1
```

This writes a single-file, self-contained `artifacts/publish/LobbyBuddy.exe` and prints its size and SHA-256. `dotnet test` runs the tests. The icon can be rebuilt with `python tools/icon/make_icon.py` (needs Pillow).

## License

MIT, see [LICENSE](LICENSE).

The Tuoz1 Bot report follows the protocol of [Tuoz1 Companion](https://github.com/juaijuii/Tuoz1Companion) (MIT). The app identifies itself to the bot as Lobby Buddy.
