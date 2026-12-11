# Augment Advisor: in-game ARAM Mayhem augment advice — design

Date: 2026-12-10. Status: approved by the user on 2026-12-10 ("定了，写计划").
"Augment Advisor" is a working name; the user names the product.

## Intent

When the ARAM Mayhem augment cards come up in a game, the player has a few seconds to
choose. The user wants statistics at that moment, the way stat sites such as Hexdata
show them before a game, but on the cards themselves: "游戏里推荐hks", "同时还要识别
海克斯之间的联动效果". The user and their friends will use it.

Riot's public API does not serve Mayhem games (match-v5 returns 403 for queue 2400 and
lists none), and the game's Live Client Data API (127.0.0.1:2999) gives no augment
information. Everything about the augment screen therefore comes from the screen.
Statistics come from resg.top, which the user chose ("我打算用这个网站的数据"; "只用
resg").

The user decided the shape of the product:

- A separate Windows app, not part of Leagueforge and not merged with Lobby Buddy
  ("league forge还是纯粹一点 不要合并新的功能 把新的app 独立做一下"). Code and logic from
  Leagueforge and Lobby Buddy may be reused ("逻辑和代码可以复用").
- .NET 10, chosen over extending Leagueforge on .NET Framework 4.8 for long-term
  extensibility ("迁移到.net10"). (.NET 8 support ended in November 2026; .NET 10 is the
  current long-term release, supported to November 2028.)
- Display A from three mockups: a label above each card ("卡片上方标签").
  `assets/2026-12-10-augment-overlay-A.png` is the chosen layout; B and C were rejected.
- Tiers instead of win rates ("改成等级"), after hearing that Riot's developer policy bars
  showing augment win rates (see Constraints). The label shows a tier (S/A/B/C), the
  number of games and a synergy line; no percentage appears anywhere in the app.
  `assets/2026-12-10-augment-overlay-tiers.png` shows it on two real Irelia screens.
- Leagueforge stays a plugin manager and changes only where this app needs it ("league
  forge如果有必要升级还是需要升级的").

## Goals

1. While the augment cards are on screen, a label above each card shows, for the champion
   being played, a tier (S/A/B/C) for that augment, counting synergy with what the player
   holds, and the number of games behind it. The best card is marked 推荐.
2. Synergy: a second line on a card's label naming the held augment it works well with
   (联动 / 强联动) or badly with (冲突); with nothing held, the card's best partner for
   this champion.
3. The app knows which augments the player holds by watching each pick, with no help from
   Riot's APIs.
4. Works for the user's friends: one exe with no runtime to install, installed and updated
   by Leagueforge, any client language whose Windows OCR language is available.
5. Localized ("记得做localization"): every word the app shows exists in English,
   简体中文, 繁體中文 and 한국어, as in Lobby Buddy (see Localization).
6. Uses resg.top lightly: a handful of small requests per game and per data update.

## Non-goals (this version)

- Lobby Buddy's lobby features (teams, ratings, chat posts), champ select panels, item
  advice, rank filters (resg's top 40/30/10 %), other data sources (Hexdata, aramzs.cn,
  arammayhem.com).
- Stat shard screens (not augments; no synergy).
- Exclusive fullscreen mode: an overlay cannot draw over it; the app asks the player to
  switch (see Game window).
- macOS.

## Anti-goals (a failure even if it works)

- Touching the game process: no injection, no memory reading, no input sent to the game,
  no automatic picking. The app only captures pixels and draws its own window, like
  OP.GG, Blitz or ARAMLab overlays. Vanguard must have nothing to object to.
- Hiding what the player needs: labels never cover card names, descriptions, the reroll
  buttons or the scoreboard's rows. Amended 2026-12-11: while TAB is held or a tooltip covers
  the names, the labels stay over the card tops instead of flickering (the user's choice,
  "保持显示"); there the middle card's tab covers only the scoreboard's centre crest.
- Showing a win rate, or any number derived from one (points above average, synergy
  points), anywhere in the app: labels, tray or settings. Tiers, words and game counts
  only. Local logs and diagnostics may hold the numbers. Amended 2026-12-11 at the user's
  request ("选英雄时显示英雄胜率"): champion win and pick rates are shown on the window's bench
  during ARAM Mayhem champion select (`2026-12-11-one-page-window-champion-rates-design.md`);
  augment labels in game still show tiers, words and game counts only.
- Confident-looking tiers from tiny samples. Small samples are marked, never ranked.
- Hammering resg.top (one request per second at most, nothing re-fetched unchanged) or
  republishing its data anywhere.
- Sending anything about the player anywhere.

## Constraints

- Windows 10/11 x64, no admin rights, runs beside Vanguard.
- Single-file, self-contained .NET 10 exe (expected 60-80 MB). It is downloaded by
  Leagueforge (net48) from a GitHub release.
- resg.top has no license or terms. The app reads resg's public CDN directly on each
  player's PC, the same files its pages load. Nothing in the game shows the source (the
  user: "显示时不需要显示 resg来源在界面上"); the tray's status and About, and the README,
  name resg.top and the data version. The user can ask resg for permission through the site's 联系我们
  dialog if the app is ever shared beyond friends.
- The game must run in borderless or windowed mode for the overlay to show.
- **Riot's developer policy** (https://developer.riotgames.com/docs/lol, "Game Policy" >
  "Examples of Unapproved Use Cases"): products may not show win rates for augments or
  Arena items, and this covers websites, apps and overlays. Riot's general policy expects
  every product that serves players to register, API or not; the stated penalties are
  against the product (API access, legal action), none against players. It does not name
  ARAM Mayhem and says nothing about tiers or recommendations for League augments
  (TFT's section also bars real-time in-game recommendations). Compliant overlays show
  tiers or their own scores instead of percentages. resg.top and Hexdata show win rates
  on their sites anyway. **The user chose tiers ("改成等级")** over showing win rates or
  showing advice only outside the game.

## Approaches considered

- **A. Extend Leagueforge (net48 WinForms).** Friends already have it and it already runs
  in the background. Rejected: the user wants Leagueforge kept pure, and net48 is frozen.
- **B. New .NET 10 app (chosen).** Modern APIs for capture (Windows.Graphics.Capture) and
  OCR (Windows.Media.Ocr); room to grow. Costs a bigger exe and new install plumbing,
  which Leagueforge provides.
- **C. Electron/JS reusing Lobby Buddy code; Python packaged as an exe.** Dropped: little
  of Lobby Buddy applies, capture and OCR are awkward, large runtimes, antivirus false
  positives for packaged Python.

## How it works

### Evidence the design rests on (spikes, 2026-12-10)

Two throwaway tests on the user's recordings (1920×1080, 60 fps, English client, 12 games,
12 champions; truth from the Insights Capture pick log):

- **Card names:** Windows OCR on each card's name strip, fuzzy-matched to the client's
  augment catalog, read 132 of 136 cards; the picked augment was among the names on 41 of
  43 screens; about 5 ms a screen. Matching icons does not work (top match right on 18 of
  38): champion-specific augments show the champion's ability icon and many augments share
  icons. Misses: the hovered card (its gold glow washes out the text), cards still sliding
  in, a reroll in the last second, the TAB scoreboard over the cards.
- **Which card was picked:** at the frame where the screen closes, every other card goes
  empty at once and the picked card plays its rarity animation (bright border for about
  0.2-0.3 s). That slot plus the newest name read for it in the two seconds before gave
  43 of 43 picks; over two whole games (14 and 22 minutes, 3- and 4-card screens) it found
  8 of 8 picks with no false events once gated by "all but one slot read as catalog names
  0.2-0.4 s before the close". About 9 ms per frame to measure the cards, 1.4 ms per OCR
  strip. The card under the mouse just before the click was the pick only 30 of 43 times.
  The HUD's held-augment grid shows only with the expanded stats panel: not a reliable
  signal.

Not yet verified: live capture of a running game, resolutions other than 1080p, other
aspect ratios and HUD/UI scales, a Chinese or Korean client, 5 fps sampling.

### Screen layout (1920×1080; scale for other sizes)

- 3 cards (usual) or 4 cards (when the game's guest is Jhin — the user: "这并不少见").
  Decide per screen.
- Cards 324 px wide, y 194-718. Centres x 590 / 960 / 1330 (3 cards) or 405 / 775 / 1145 /
  1515 (4 cards). Name strip y 425-466, ±160 px around the centre. Reroll buttons near
  y 762. The label goes above the card, outside every card: the pill at y 110-184, the
  推荐 tag at y 72-104. Multikill banners also appear in that band for a moment; the
  labels stay (they are only up while the cards are).
- Other resolutions: positions are expected to scale with the window height around the
  centre; to be confirmed live (see Verification).
- The user's own game runs at 2560×1440 borderless (`D:\Riot Games\League of Legends\
  Config\game.cfg`: `Width=2560`, `Height=1440`, `WindowMode=2`, `GlobalScale=0`); the
  spike's 1080p frames were OBS recordings scaled down. So the first live test is already
  a scaling test. Whether the HUD scale (`GlobalScale`) moves or resizes the cards is
  unknown.

### Parts

1. **Game watcher.** Polls the Live Client Data API. A game is running when it answers;
   the player's champion comes from `activePlayer` matched in `allPlayers`. Take the
   champion seen most often across polls (Viego's live championName changes while he
   possesses, as the montage game agent found). Map to resg's champion id through the
   client's champion catalog or resg's `alias`.
2. **Capture.** Windows.Graphics.Capture of the game window (`League of Legends.exe`),
   which captures the game's own content without our overlay on top. Idle sampling at
   2-4 fps to notice the card screen; 10 fps while cards are up (the pick glow lasts about
   0.25 s). Capture stops when the game ends. No visible capture border: on Windows 11
   turn it off (`IsBorderRequired = false`); on Windows 10, where that is not possible,
   use desktop duplication with the overlay excluded from capture
   (`SetWindowDisplayAffinity(WDA_EXCLUDEFROMCAPTURE)`, Windows 10 2004+). The builder
   picks the exact method.
3. **Card reader.** Detects the card screen and its layout (3 or 4), reads each name strip
   with Windows OCR in the client's language, retries a weak read on the darkest colour
   channel, fuzzy-matches to the augment catalog of that language, and keeps the newest
   good read per slot (rerolls and hover changes update it). Shows nothing for a slot it
   cannot read rather than a guess.
4. **Pick tracker.** Detects the close frame as in the spike and records the picked
   augment as held, gated as in the spike. A new game starts an empty list. If the app
   started mid-game, the held list is unknown: say so in the label and show only the
   "best partner" synergy form.
5. **Data store.** See Data.
6. **Overlay.** A transparent, top-most, click-through, non-activating window over the
   game window's client area, per-monitor DPI aware. Draws the labels only while cards
   are up; nothing else in game.
7. **Tray app.** Status (data version and date, OCR language found or missing, game window
   mode), on/off, show synergy on/off, language, open the log. Light theme in the spirit
   of Leagueforge's palette B.
8. **Diagnostics (Claude's call).** An opt-in tray switch saves, per card screen, the
   card name strips (never the HUD, chat or player names), what was read, and the pick
   decision, in a local folder. That is how live games at other resolutions, HUD scales
   and client languages become test fixtures: the user's own games first, a friend's
   folder when one reports a problem.

### Data (resg.top)

Files (all `export default <json>` modules on `cdn.resg.top`, which sends
`Access-Control-Allow-Origin: *`; Riot's servers and some CDNs reject Python's default
User-Agent, so send a client name):

- `api/v1/versions.js`: versions with `collectedAt`; only the last three are kept.
- `api/v1/versions/<v>/champions.js`, `augments.js`: per champion `tm` games, `wm` wins,
  `wr`; per augment the same plus Chinese names.
- `api/v1/versions/<v>/champions/<id>.js`: field `ra` = rows `[augmentId, quality, games,
  wins, wr, pr, awr, delta, ciLow, ciHigh, confidenceLabel]` (rates ×10 000), the
  champion's own augment rows. In 16.24, `ciLow`/`ciHigh` were always `wr` ∓ 200 (±2
  points, not an interval from the sample size) and `confidenceLabel` was 中 or 观察:
  neither is used for ranking. `<id>.ac.js`: `{"1": singles, "2": pairs}`, rows `[rank,
  augmentIds, games, wins, wr, delta, ts, builds]`. The decoders are in the site's bundle
  (`wh`, `Mj`).
- Cache tags `?v=` come from the bundle's asset manifest; whether the CDN serves fresh
  data without them is not checked.

Rules:

- **Which version:** the newest version for a champion once that champion has at least
  20 000 games in it, otherwise the previous version. On the day after 16.24 came out,
  16.24 had about 95 000 games in total (Irelia 3 506) while 16.23 had about 12.5 million
  (Irelia 492 254); the user: "现在数据少是因为昨天新版本 你可以用resg 16.23的". The tray
  shows the version used per champion; the label does not. An augment new in the newest version has no older data: its
  label says 新 instead of a tier.
- **Card inputs:** the champion's `ra` row for that augment: games `n`, win rate, `delta`
  from the champion's average (base rate `b = wr − delta`). Fewer than 30 games: grey
  "样本少" instead of a tier, never recommended. resg's `.ac.js` singles match the site's
  阶段海克斯 list (Irelia 16.24 命运之武器 150 games, 62.67 %, +11.73) but count fewer
  games than `ra` (312 for the same augment): confirm on the site which one the site calls
  what before choosing; if `ra` turns out wrong for this purpose, use the singles.
- **Augments without a name** in the client catalog (16.23 Irelia's most common pair was
  3170 HEAVY with 3176, whose name is blank) are probably granted rather than offered:
  never named as a best partner. They still count as held if the pick tracker sees them.
- **Synergy means lift, not the pair's win rate (Claude's call).** A pair's raw win rate
  mostly reflects how strong the held augment already is: holding a 60 % augment, almost
  any partner shows about 60 %. So for champion base rate `b`, held augment `H` and card
  `X`, the expected pair rate without synergy is `wr(H) + wr(X) − b`, and synergy is
  `s(H,X) = wr(H,X) − expected`. It is shrunk for sample size:
  `s' = s × n / (n + k)`, where `n` is the pair's games and `k` about 200 (builder may
  tune). A pair counts only with at least 100 games. In 16.23, ten sampled champions had
  359-2 388 pairs with 30+ games.
- **Synergy line (Claude's call), words only:** the held augment with the largest `|s'|`
  is named: `s' ≥ +4` "强联动 X", `+2 ≤ s' < +4` "联动 X", `s' ≤ −2` "冲突 X" (red).
  When no held augment reaches ±2 (or nothing is held, or the held list is unknown
  because the app started mid-game), the line shows the card's best named partner by
  `s'`, at least +2, not by pair win rate: "最佳搭配 X". No line otherwise.
- **Score and tier (Claude's call):** score = shrunk delta (`delta × n / (n + k)`) plus the
  sum of `s'` over held augments, in win-rate points. Tier: S ≥ +3, A ≥ +1, B > −2,
  C ≤ −2. Without shrinking, a 31-game card at 65 % would beat a 5 000-game card at 58 %.
  The highest-scoring card with 30+ games gets 推荐; ties go to more games. The builder may
  tune `k` and the cut-offs after looking at the spread over all champions; the words
  and tiers stay.

Worked example (resg 16.23, Irelia, base 49.9 %; the two screens of the mockup, from the
recording of game 5695819464; held augments from the Insights log):

| Screen | Card | Games | Delta | Synergy with held | Score | Shown |
|---|---|---|---|---|---|---|
| 2nd pick, held 回归基本功 (Back To Basics) | 自然即是治愈 Nature is Healing | 1 898 | −4.7 | none | −4.3 | C |
| | 贪欲束缚 Ravenous Bind | 4 991 | −4.2 | none | −4.0 | C |
| | 鼓声暴起 低音轰鸣 The Boom and the Bass | 74 285 | +6.3 | −0.8 (206 games) | +5.5 | S 推荐, 最佳搭配 秘术冲拳 (+5.4) |
| 3rd pick, held 回归基本功 + 鼓声暴起 | 秘术冲拳 Mystic Punch | 82 941 | +4.3 | +3.5, +5.4 | +13.1 | S 推荐, 强联动 鼓声暴起 低音轰鸣 |
| | 史上最大雪球 Biggest Snowball Ever | 13 222 | −4.1 | none | −4.0 | C |
| | 双刀流 Dual Wield | 21 637 | −2.4 | −3.0 with 鼓声暴起 | −5.4 | C, 冲突 鼓声暴起 低音轰鸣 |

The player picked 鼓声暴起 and then 秘术冲拳, the cards the app would have marked.
- **Fetching:** on start and then once a day, read `versions.js`; fetch `champions.js` and
  `augments.js` for the newest two versions when their `collectedAt` changed. When a game
  starts, fetch the champion's `<id>.js` and `<id>.ac.js` for the chosen version unless
  cached for that `collectedAt`. At most one request per second, retries with backoff
  (the CDN's TLS handshake sometimes times out). Cache in `%LOCALAPPDATA%\<App>\data`.
  With no data, labels do not show and the tray says why.
- **Catalogs:** augment names in the client's language from the League client
  (`/lol-game-data/assets/v1/cherry-augments.json` via the lockfile, as Lobby Buddy and
  the montage tools do), cached for when the client is closed; some resg rows lack names
  (shown as "海克斯 #3176"), so ids join on the client's catalog.

### Label (draft A with tiers, `assets/2026-12-10-augment-overlay-tiers.png`)

A dark pill above each card: on the left a coloured square with the tier letter (S amber,
A teal, B light grey, C red; grey 样本少 or 新 when there is no tier); on the right the
games ("7.4万场") and, when there is one, the synergy line (联动/强联动 teal, 冲突 red,
最佳搭配 white). Gold border and a 推荐 tag above the recommended card. Nothing else is
drawn in game: no source, version or logo. No labels for a slot whose name is
not read yet. Words follow the app's language; augment names stay in the game client's
language (see Localization).

### Localization

- **Languages:** `en`, `zh-Hans`, `zh-Hant`, `ko`, mapped from the League client's locale
  the way Lobby Buddy's `pickLanguage` does (`zh_CN`/`zh_SG`/`zh_MY` → zh-Hans,
  `zh_TW`/`zh_HK` → zh-Hant, `ko_*` → ko, anything else English). The player can choose
  another in the tray. A missing string falls back to English.
- **Everything the app shows is localized:** the label words (推荐, 强联动, 联动, 冲突,
  最佳搭配, 样本少, 新, the games count), tray menu and status, the fullscreen and missing-OCR
  messages, errors, notifications, the app's entry text in Leagueforge's catalog, and the
  README (English and 简体中文, like Lobby Buddy's). No user-visible string is written
  inline in code.
- **Games count** per language: "7.4万场", "7.4萬場", "7.4만 판", "74k games". Tier
  letters S/A/B/C are the same in every language.
- **Augment names** on a label (the X in 联动 X) are in the game client's language, as
  printed on the cards and in the HUD, whatever the app's language; they come from the
  client's own catalog, so no other name source is needed.
- **OCR language** follows the game client's language, not the app's. When Windows lacks
  that OCR language, the tray says so in the app's language and how to add it (a Windows
  language with its OCR feature; adding it may need an administrator).
- **The client's locale** comes from the League client when it runs (LCU) and otherwise
  from the install's `Config/LeagueClientSettings.yaml`, cached between runs (builder
  verifies both).
- Tests fail when a key is missing in any language, as Lobby Buddy's `missingKeys` does.

### Game window

Read `WindowMode` in the League install's `Config/game.cfg` (expected: 0 fullscreen,
1 windowed, 2 borderless; verify). In fullscreen the tray says to switch to borderless
in the game's video settings; the overlay is not shown.

## Changes to Leagueforge (the "necessary upgrade")

Leagueforge installs and updates this app for friends; it stays a plugin manager otherwise.

- The catalog gains an entry kind for a standalone app: a GitHub release asset to download
  into `%LOCALAPPDATA%\Programs\<App>\`, a Start-up shortcut, start after install, stop
  before update, uninstall that removes both.
- Pengu Loader becomes optional in the guide and main window, so a friend can install only
  this app.
- Friends still on 插件管家 1.0 reach this through the existing self-update: 1.0 downloads
  `PluginManager.exe` from the latest lol-plugin-manager release when opened.

This gets its own short spec in the Leagueforge repo before it is built.

## Verification

- Unit tests for the card reader and pick tracker on recorded fixtures: cropped card
  regions only (no HUD, chat or player names), with ground truth from the Insights log.
  Target: the spike's numbers or better.
- Localization tests: every key in every language, locale mapping, games-count format.
- Data decoding and scoring tests against saved resg files, with the worked example above
  as the expected output.
- Live checks the spikes could not do, on the user's own games first: borderless at
  2560×1440; another window size; the Chinese client (OCR language pack installed and
  missing); a 4-card game; capture and OCR cost while the game runs (target well under
  5 % CPU idle). The diagnostics switch saves what these runs need for fixtures.
- Leagueforge: install, update and uninstall of the app on fake folders, as its existing
  smoke tests do; the 1.0 → latest self-update path with the larger download.

## Left to the builder

- Project structure, libraries, how Windows.Graphics.Capture and OCR are wrapped, test
  layout.
- Exact detection thresholds, re-read timing, fuzzy-match method, label sizes and fonts,
  as long as the results meet the spike numbers and the look follows the tiers mockup.
- The capture method per Windows version, within the no-visible-border rule.
- Tray menu details and log format.
- Whether to reuse code from Leagueforge (HTTP, logging, theme, shortcuts) or Lobby Buddy
  (LCU lockfile access, i18n strings) by copying.

## Calls Claude made (for the user to check)

- Synergy as lift over what the two augments do separately, shrunk for small samples,
  instead of the pair's raw win rate (builder check, 2026-12-10).
- Ranking and tiers on a sample-size-shrunk score; tier cut-offs S ≥ +3, A ≥ +1, B > −2,
  C ≤ −2 points; synergy words at ±2 and +4.
- Use the previous version until a champion has 20 000 games in the newest one.
- An opt-in diagnostics switch that saves card name strips locally, for fixtures.
- Live testing happens in the user's normal games, starting at 2560×1440 borderless.
- No visible capture border on Windows 10 or 11.
- Augment names on labels stay in the game client's language (what the cards show), even
  when the app's own language is set differently.
- "最佳搭配" also shows when the held augments give a card no synergy reaching ±2, not
  only when nothing is held.

## Open for the user

- The product name (and so the exe, repo and install folder names).
- Whether the repo is public under XuehangXu0907 with the MIT licence like Lobby Buddy and
  Leagueforge.
