# App window and lobby tools (amends 2026-12-10-augment-advisor-design.md)

## Why

Friends who cannot install Pengu Loader should still get Lobby Buddy's useful functions. The user (2026-12-10):
"需要有lobby buddy的功能 但是不要把lobby buddy 合并进去 … 是为了那些不能装 pengu loader的人用的", and
"原本要在画在客户端里面的东西不要拿过来 只要功能 比如随机分队 自动换边 提示换边 自动接收 接受拒绝 0cd换英雄".
They also found a tray-only app confusing ("AugmentAdvisor 没有界面吗") and want a new name ("名字不能叫 augmentadvisor").

## Goals

The app gets a window and six lobby functions that work through the League client's local interface (LCU, via
the lockfile the app already reads), with no Pengu Loader and nothing drawn inside the client:

1. **Shuffle (随机分队)** in a custom lobby: split the players into two teams, show them in the window, post them
   to the lobby chat only when the user presses Confirm.
2. **Auto switch side (自动换边)**, off by default: move the user to the side the newest valid team post gives them.
3. **Switch prompt (提示换边)**, on by default with its own switch (the plugin always tags a wrong team): when a
   valid post puts the user on the other side and auto switch is off, say so (window line plus a Windows
   notification). It only informs; it never acts.
4. **Auto accept (自动接受)**, off by default: accept a ready check after a random 1-3 s.
5. **Decline after accept (接受后拒绝)**: during a ready check the window offers Decline, also after accepting.
6. **0 cd bench swap (0cd换英雄)** in ARAM champion select: the window lists the bench champions; a click swaps at
   once, without the client's cooldown.

## Non-goals and anti-goals

- Not carried over (user, 2026-12-10): member ratings, KDA and play style shown anywhere; Riot ID search and
  invite; champion-select win and pick rates; anything Lobby Buddy draws in the client (seat names, wrong-team
  tags, banners, buttons in the client).
- Lobby Buddy is not merged and keeps shipping as its own plugin. Leagueforge is untouched.
- Never post to chat without the user's Confirm; never accept, decline, switch or swap unless the user turned that
  on or clicked it. Every tool that acts on the client is off until switched on.

## Interop with the Lobby Buddy plugin (binding)

A lobby may mix app users and plugin users. Team posts must be byte-compatible both ways: same team-line text
forms in all four languages, same signature code (`post-code.js`: `signLine`, `verifyLine`, nonce), same rules for
which post counts (`autoswitch.js`: `teamPostOf`, `planFrom`, newest verified post, same-send pairing), and the
same 20 s shuffle lock after a valid post (`shuffle-lock.js`). Port these as pure C# with test vectors generated
from the JS modules (E:\VideoForCreate\pengu\room-shuffle), so a line signed by either verifies in the other.
A posted line uses the app's language (the user's choice, else the client's), as the plugin does with its own.

## Behaviour, ported from Lobby Buddy

Port the pure logic, not the DOM glue (repo `E:\VideoForCreate\pengu\room-shuffle`, version 1.5.3):

- Teams: `balance.js` (seat arithmetic with bots, `blueCountOptions`) and `variety.js` (`variedSplit`, fewer repeat
  teammates over the last two custom games, `RECENT_CUSTOM_GAMES = 2`). Balance uses the Mayhem rating
  (`rating.js`, `history.js`: last 50 matchmade Mayhem games, two months), computed but never displayed.
- Rating source (Claude's call, so splits match the plugin's): port `history.js` as it is: Riot's match-history
  service (SGP) with the user's own client token from the LCU (`/entitlements/v1/token`, server from
  `PlayerPreferences`), falling back to the client's local history; ratings load when a member enters the lobby.
  The token is never logged or saved. The README's privacy section says the app asks Riot's match-history service
  for the lobby members' recent games, as the client itself does.
- Auto switch: `autoswitch.js` (attempt gap 1.5 s, team 100 = Team 1 / blue).
- Ready check and bench: `tools.js` (accept delay 1000 + random 0-2000 ms; `/lol-matchmaking/v1/ready-check/accept`
  and `/decline`; `/lol-champ-select/v1/session/bench/swap/<championId>`).
- Texts: `i18n.js` strings for these functions, in en, zh-Hans, zh-Hant, ko; the posted line follows the client
  language like the plugin.

## The window

A normal window (not drawn on the client), opened by double-clicking the tray icon, shown once on first start,
remembers its position. Top to bottom:

1. **Status:** client connected / in lobby / champion select / in game; augment data date.
2. **Lobby** (only in a custom lobby): Shuffle, the two-team preview, Confirm / Cancel, the lock countdown, and
   "you belong in Team X" with a Switch button.
3. **Ready check / champion select** (only in those phases): Decline; the bench champions (icon + name) to swap.
4. **Tools:** switches for auto switch, auto accept and the switch prompt.
5. **Settings:** labels on/off, synergy on/off, language.

Claude's call: during a ready check and ARAM champion select the window comes to the front by itself and stays on
top until the phase ends (a setting can turn this off), so Decline and the bench are one click away without
alt-tab. Otherwise the client hides them.

## Approaches considered

- **A window beside the client (chosen):** works without Pengu, survives client updates; costs a glance away
  from the client.
- Drawing over the client like the augment labels: would need the client's pixel layout, which changes with
  patches and scaling; the user ruled out client-drawn things.
- Tray menu only: no room for a team preview or a bench.

## Constraints

Same as the base spec: .NET 10, Windows, localized en/zh-Hans/zh-Hant/ko, logs without secrets (the LCU and Riot
tokens are never logged), no network endpoints beyond the LCU, Riot's match-history service and those already
approved. Client events: the LCU
WebSocket (`OnJsonApiEvent`) with polling as fallback is the builder's choice.

## Left open

- **Name (user, 2026-12-10): Lobby Buddy** ("就叫Lobby Buddy 之前的改名叫 Lobby Buddy pengu plugin"); Chinese name
  开黑助手 (Claude's call). The Pengu plugin becomes "Lobby Buddy Pengu Plugin" in its own repo, keeping its repo
  `lobby-buddy`, folder and zip names. Executable `LobbyBuddy.exe`, window title, tray, README, data folder
  `%LOCALAPPDATA%\LobbyBuddy` (moved once from `AugmentAdvisor`, keeping settings and cache), single-instance mutex
  and User-Agent `LobbyBuddy/<version>` follow it, in this plan. GitHub names (Claude's call): the app repo
  `lobby-buddy-app` (never `lobby-buddy`, which would break the plugin repo's redirect and friends' updates), the
  statistics mirror `lobby-buddy-data` (public since 2026-12-10; the app's mirror URL already points at it).
- Window visuals: mockup for the user before building.

## Window look (user, 2026-12-10, replaces the layout list in "The window")

The user found the first window (system-coloured WinForms, one tall page) "太原始了" and asked to look at League
Akari. From two dark mockups (`artifacts/mockup-dark/mockup.png`) they chose **B** ("Go with B"):

- Dark theme in the mockup's palette: window `#101014`, cards `#1b1b20` with a 1 px `rgba(255,255,255,.08)` border and
  10 px corners, inner panels `#232329`, text 88 % white, secondary text 52 % white, green `#63e2b7` / `#2f9e78`,
  blue `#70c0e8`, red `#e88080`, amber `#f2c97d`. A faint green/blue glow in the background corners.
- Own title bar (36 px): the "LB" logo square, the app name, "· <page>", minimise and close (close hides).
- A 46 px icon rail on the left with three pages; the current one has a green bar and tint:
  1. **Room (房间)**: a status line (coloured dot + status); then the card for the current phase (custom lobby, ready
     check, or ARAM bench), or an idle hint; then a **Quick switches (快捷开关)** card with auto accept and auto switch.
  2. **Tools (工具)**: the four switches, each a row with a bold title, a grey one-line description and a green toggle.
  3. **Settings (设置)** (rail bottom): labels and synergy (same rows), the language box, the data line and version.
- The window opens on Room, and every raise (ready check, ARAM champion select) shows Room.

Amended 2026-12-11 (the user: "独立的lobby buddy 现在没有分页的必要"): the rail, the "· <page>" crumb and the Quick
switches card are gone. One page holds the status, the phase's card, one Switches card with all six switches and the
language, and the data line and version at the bottom; a raise scrolls it to the top. See
`2026-12-11-one-page-window-champion-rates-design.md`.
- Built with WPF (Claude's call: part of .NET, nothing to install; rounded cards, toggles and an own title bar are
  plain styles there). The view model, front policy and placement from Task 12 stay; only the drawing layer changes.
  Cost: the single-file exe grows by the WPF libraries.
