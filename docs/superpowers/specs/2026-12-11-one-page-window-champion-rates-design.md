# One-page window and champion win rates in champion select

## Intent

The standalone Lobby Buddy window has three pages (Room, Tools, Settings) behind an icon rail. The user
found them unnecessary ("独立的lobby buddy 现在没有分页的必要 这三个页显得很多余"): the Room page already
repeats two of the Tools switches, and the rest is six switches and a language box. They also asked for
champion win rates while choosing champions ("选英雄时显示英雄胜率"), the way the Pengu plugin shows them in
the client. The standalone app cannot draw inside the client, so the user chose to show them in the window's
bench card ("A 窗口板凳席"), which already comes to the front in ARAM champion select.

## Goals

1. **One page.** No icon rail and no "· page" crumb in the title bar. Top to bottom:
   - the status line (unchanged);
   - the current phase's card: lobby, ready check, bench, or the idle hint (unchanged, except the bench
     card below);
   - one switches card with the six switches in this order: auto accept, auto switch, switch prompt,
     bring to front, in-game labels, synergy line; then the language box. Each keeps its description line;
   - the data line and the version at the bottom, as on the Settings page now.
   The Room page's quick card goes (its two switches are in the switches card). The window keeps its size
   (400 x 640) and scrolls when the content is taller.
2. **Champion win rates in ARAM Mayhem champion select.** In the bench card:
   - each bench tile shows its champion's win rate under the name ("53.1%"), coloured like the plugin:
     green at 52 % or more, red below 48 %, the normal text colour between;
   - a line under the tiles names the player's own champion and its win rate
     ("当前英雄：拉克丝 52.4%");
   - hovering a tile (or the line) shows a tooltip: win rate, pick rate, the patch and the data date;
   - one small credit line at the card's bottom, the file's `credit` text ("数据来源：Hexdata（hexdata.com.cn）");
   - a champion without a rate shows no rate; with no usable data at all, the card looks as it does now.
   Rates show only when the game mode is ARAM Mayhem (gameflow session `gameData.queue.gameMode` is `KIWI`).
   In other ARAM modes the bench card shows no rates.

## Data

- The same file the plugin reads: `https://raw.githubusercontent.com/XuehangXu0907/lobby-buddy/data/winrates.json`
  (`{ source, credit, url, patch, date, buildId, note, champions: { "<id>": { win, pick } } }`, percents with
  one decimal), published daily by the plugin repository's GitHub Action from Hexdata.
  Changed during the build (2026-12-11, the user: "lobby-buddy-data 的每日任务把它一并发布到 release 同意"): the
  data repository's daily job copies that file unchanged into its `data` release after a check, and the app reads
  `https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/winrates.json`, like every mirror file,
  so it never calls raw.githubusercontent.com (rate-limited for unauthenticated clients, more so in China). The
  copy may be up to a day behind the plugin's.
- Fetched when an ARAM Mayhem champion select starts, at most once per local day; a failed fetch is tried again
  after an hour. The last good file is kept in the app's data folder and used when a fetch fails. A file with
  fewer than 100 champions is not used.
- The keys of `champions` are numeric Riot champion ids as text ("1" is Annie), the same ids as
  `benchChampions[].championId` and `myTeam[].championId`.
- The player's own champion comes from the champion select session (`localPlayerCellId`, `myTeam[].championId`),
  read with the bench on every session change, so the line follows each bench swap. Id 0 (nothing yet) shows no
  line. (My call.)
- The mode: one GET of `/lol-gameflow/v1/session` when the phase becomes `ChampSelect` (or at connect, when the
  client is already there); `gameData.queue.gameMode == "KIWI"` means Mayhem. A failed GET or a missing field
  means no rates for that champion select. (My call.)
- Cached rates show at once; a refresh runs in the background and the card updates when it lands. The "once a
  day" check counts from the cache file's last successful fetch, across restarts. A plain GET with a timeout,
  no conditional requests. (My call.)
- Tooltip: "胜率 53.1% · 选取率 2.2%", then "版本 16.23 · 12-09" (patch and the file's date as written). (My call.)

## Non-goals

- Rates drawn over the client (option B: it would have to find the client's portraits on screen and break when
  the client's layout, size or language changes).
- Teammates' champions and enemy champions.
- Pick rate on the tile (it is in the tooltip).
- Anything in game: the augment labels stay tiers only.

## Anti-goals

- The app contacting hexdata.com.cn or resg.top: it reads only GitHub.
- A stale table looking current: the tooltip shows the patch and the data date.
- The window taking focus or coming to the front for rates: its front behaviour does not change.

## Changes to earlier decisions

- The augment advisor design's anti-goal "Showing a win rate ... anywhere in the app" is amended: champion win
  and pick rates are shown in the window during ARAM Mayhem champion select, at the user's request
  (2026-12-11). Augment labels in game still show tiers, words and game counts only.
- The app window design's three pages become one (above).

## Approaches considered

- **Where:** A, the window's bench card (chosen by the user: simple and reliable, the window is already in front
  in ARAM champion select); B, tags over the client's portraits (rejected, see Non-goals).
- **Data:** Hexdata's published file (chosen, my call: the same numbers as the plugin, one small file a day,
  pick rate included) or resg's champion base rate from the `lobby-buddy-data` mirror (one file per champion
  with all its augment statistics, and numbers that differ from the plugin's).

## Constraints

- Tests never touch the network, GitHub, Hexdata, resg or a League client.
- Logs hold no puuids, names or chat text; the rates file is not logged.
- Every user-visible text in the four languages (English, 简体中文, 繁體中文, 한국어).
- TreatWarningsAsErrors; the existing window tests keep passing or are updated for the one page.

## Left to the builder

The XAML of the merged page and the tile's rate line, the cache file's name, the string keys, and how the rate
feed is wired into the hub, following the existing patterns (the `lobby-buddy-data` mirror client, `BenchTool`,
`WindowViewBuilder`).
