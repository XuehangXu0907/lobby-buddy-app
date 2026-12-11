# One-page window and champion win rates Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Merge the window's Room / Tools / Settings pages into one page and show Hexdata champion win rates on the
bench card during ARAM Mayhem champion select.

**Architecture:** A Core `ChampionRatesFeed` downloads and caches the plugin's `winrates.json`. The hub learns the
game mode (one gameflow-session GET per champion select) and the player's own champion (from the champ-select
session, next to the bench). `WindowViewBuilder` turns the snapshot plus the rates into tile rates, an own-champion
line, tooltips and a credit line. `WindowController` asks the feed for a refresh in Mayhem champion select and
redraws when it lands. The window's XAML loses the rail and stacks everything in one scrolling column.

**Tech Stack:** .NET 10, C#, WPF (window), xunit.v3 on Microsoft.Testing.Platform,
Microsoft.Extensions.TimeProvider.Testing.

**Spec:** `docs/superpowers/specs/2026-12-11-one-page-window-champion-rates-design.md`

## Global Constraints

- Rates URL: `https://raw.githubusercontent.com/XuehangXu0907/lobby-buddy/data/winrates.json`; the app contacts no
  other new host (never hexdata.com.cn or resg.top). Changed during the build at the user's choice: the copy in the
  `lobby-buddy-data` release (`MirrorSource.BaseUrl` + `winrates.json`), so the app never calls raw.githubusercontent.com.
- Mayhem: gameflow session `gameData.queue.gameMode == "KIWI"`; a failed GET or a missing field means no rates.
- A file with fewer than 100 champions is not used. At most one successful fetch per local day, counted from the
  cache's last successful fetch across restarts; a failed fetch is tried again after 1 hour.
- Tone: win >= 52 → green (`Green`), win < 48 → red (`Red`), otherwise the normal text colour (`Text`).
- Rate text: one decimal, invariant culture, then `%` ("53.1%").
- Own line: "当前英雄：拉克丝 52.4%"; tooltip "胜率 53.1% · 选取率 2.2%" then "版本 16.23 · <date as in the file>".
- Credit line: the file's `credit` text verbatim.
- Switch order: auto accept, auto switch, switch prompt, bring to front, in-game labels, synergy line; then language.
- Window stays 400 x 640 and scrolls; its front behaviour does not change.
- Every user-visible text in En, ZhHans, ZhHant, Ko. TreatWarningsAsErrors. Tests never touch the network, GitHub,
  Hexdata, resg or a League client. Logs never hold puuids, names, chat text or the rates file.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- The rates file arrives but is not JSON, is huge, or has bad entries (`win` missing, a non-numeric key): the feed
  keeps the last good rates and nothing throws. Task 1 pins it.
- The client is already in Mayhem champion select when the app connects: the mode is still checked (the phase
  arrives through the connect poll). Task 2 pins it.
- The player swaps with the bench: the own-champion line follows, and a session change that only changes the own
  champion still raises a change. Task 2 pins it.
- The rates refresh lands after champion select ended: the window redraws without rates and does not come to the
  front. Task 4 pins it.
- A champion on the bench has no entry in the file: its tile shows no rate and no tooltip; the others still do.
  Task 4 pins it.

---

### Task 1: Rates file and feed

**Files:**
- Create: `src/LobbyBuddy.Core/Rates/ChampionRates.cs`, `src/LobbyBuddy.Core/Rates/ChampionRatesFeed.cs`
- Modify: `src/LobbyBuddy.Core/Mirror/MirrorSource.cs` (the comment "the app never calls ... raw.githubusercontent.com"
  becomes "the mirror never calls ..."), `docs/superpowers/specs/2026-12-10-augment-advisor-github-data-design.md`
  (one amendment line: the champion win-rate file is one small raw download a day, 2026-12-11)
- Test: `tests/LobbyBuddy.Core.Tests/Rates/ChampionRatesTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record ChampionRate(double Win, double Pick);`
  - `public sealed record ChampionRates(string Patch, string Date, string Credit, IReadOnlyDictionary<int, ChampionRate> Champions)`
    with `public static ChampionRates? Parse(string json)` (null when not JSON, no `champions` object, or fewer than
    `MinChampions = 100` usable entries; an entry is usable when its key parses as a positive int and `win` and
    `pick` are numbers).
  - `public sealed class ChampionRatesFeed(string folder, TimeProvider time, HttpMessageHandler? handler = null, Action<string>? log = null) : IDisposable`
    - `public static readonly Uri Source` (the URL above); `RetryAfter = 1 h`; `Timeout = 20 s`; `MaxBytes = 1 MiB`.
    - `public ChampionRates? Current { get; }` (loaded from the cache in the constructor).
    - `public event Action? Changed;` (raised when `Current` changes after a fetch).
    - `public Task RefreshAsync(CancellationToken ct)`: does nothing when a fetch runs, when the last success was on
      today's local date, or when the last failure is less than `RetryAfter` ago; otherwise GETs `Source` with the
      app's user agent, parses, and on success writes the cache and raises `Changed`. Never throws.
  - Cache: `<folder>/champion-rates.json` = `{ "fetchedUtc": "<ISO 8601>", "body": "<downloaded text>" }`, written
    with `AtomicFile.WriteAllText`. The folder is `<data folder>/rates`.

- [ ] **Step 1: Write the failing tests** (synthetic files only, a fake handler that counts requests, a temp folder,
  `FakeTimeProvider` with a fixed local time zone):
  - `Parse_reads_rates_by_numeric_id` → `Champions[99].Win == 52.4`, `Patch == "16.23"`, `Credit` verbatim.
  - `Parse_rejects_a_file_with_fewer_than_100_usable_champions` (99 good + bad keys/entries → null).
  - `Parse_skips_bad_entries_and_never_throws` (not JSON, `champions` an array, `win` a string → null or skipped).
  - `Refresh_fetches_once_per_local_day` (two refreshes the same day → 1 request; after local midnight → 2).
  - `A_failed_fetch_is_tried_again_after_an_hour` (500 → retry at 59 min is skipped, at 60 min runs).
  - `A_bad_or_oversized_body_keeps_the_last_good_rates` (`Current` unchanged, no `Changed`).
  - `The_cache_is_used_at_start_and_counts_as_todays_fetch` (new feed on the same folder: `Current` set, no request).
- [ ] **Step 2: Run them to see them fail**
  Run: `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*ChampionRatesTests*"` → build errors.
- [ ] **Step 3: Implement `ChampionRates` and `ChampionRatesFeed`; amend the MirrorSource comment and the 12-10 spec.**
- [ ] **Step 4: Run the tests** (same command) → all pass.
- [ ] **Step 5: Commit** `feat: champion win-rate feed from the plugin's published file`.

### Task 2: Mode and own champion in champion select

**Files:**
- Modify: `src/LobbyBuddy.Core/Lcu/LcuPaths.cs`, `src/LobbyBuddy.Core/Lobby/BenchTool.cs`,
  `src/LobbyBuddy.Core/Lobby/LobbyHub.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Lobby/BenchToolTests.cs`, `tests/LobbyBuddy.Core.Tests/Lobby/LobbyHubTests.cs`

**Interfaces:**
- Produces:
  - `LcuPaths.GameflowSession = "/lol-gameflow/v1/session"` (not watched, not polled).
  - `BenchState(..., bool SessionRead = true, int OwnChampionId = 0)`; `BenchTool.Read` sets it from the `myTeam`
    entry whose `cellId == localPlayerCellId` (0 when absent). `OnSession` raises `Changed` when only the own
    champion changed.
  - `public static bool GameMode.IsMayhem(JsonNode? gameflowSession)` in `src/LobbyBuddy.Core/Lobby/GameMode.cs`
    (`gameData.queue.gameMode == "KIWI"`, ordinal).
  - `HubSnapshot(..., IReadOnlyDictionary<int, string> ChampionNames, bool Mayhem = false)`. The hub sets the set's
    `Mayhem` to false on every phase other than `ChampSelect`; on entering `ChampSelect` it GETs the gameflow
    session once (per champion select) and raises a change when the answer is Mayhem. A stale answer (the set gone
    or the phase left) is dropped.

- [ ] **Step 1: Write the failing tests:**
  - BenchToolTests `Read_takes_the_own_champion_from_my_team_by_cell` (cell 2 → championId 99; no match → 0).
  - BenchToolTests `A_swap_that_changes_only_the_own_champion_raises_a_change`.
  - LobbyHubTests `Champ_select_in_mayhem_marks_the_snapshot` (FakeLcu `Get(LcuPaths.GameflowSession, {gameData:{queue:{gameMode:"KIWI"}}})`
    → `Snapshot.Mayhem` true after the phase event; `ARAM` → false; 404 → false).
  - LobbyHubTests `Leaving_champ_select_clears_mayhem` and `The_mode_is_read_once_per_champ_select` (two
    ChampSelect phase events → one GET; ChampSelect again after `None` → a second GET).
- [ ] **Step 2: Run them to see them fail** (`--filter-class "*BenchToolTests*"`, then `"*LobbyHubTests*"`).
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run Core tests** `dotnet test --project tests/LobbyBuddy.Core.Tests` → all pass.
- [ ] **Step 5: Commit** `feat: read the game mode and the own champion in champion select`.

### Task 3: One page

**Files:**
- Modify: `src/LobbyBuddy.Core/Ui/WindowView.cs`, `src/LobbyBuddy.Core/Ui/WindowViewBuilder.cs`,
  `src/LobbyBuddy.Core/Localization/Strings.cs`, `src/LobbyBuddy.Ui/MainWindow.xaml`,
  `src/LobbyBuddy.Ui/MainWindow.xaml.cs`, `README.md`, `README.zh-CN.md` (window description), the app window
  design doc (one amendment line pointing to the 12-11 spec)
- Test: `tests/LobbyBuddy.Core.Tests/Ui/WindowViewBuilderTests.cs`, `tests/LobbyBuddy.Windows.Tests/MainWindowTests.cs`,
  `tests/LobbyBuddy.Windows.Tests/WindowControllerTests.cs`

**Interfaces:**
- Produces: `WindowView` loses `PageNames`, `QuickTitle`, `Quick`, `ToolsTitle`, `Tools`, `SettingsTitle`,
  `Settings`, and gains `string SwitchesTitle, IReadOnlyList<Toggle> Switches` (six toggles in the order of Global
  Constraints). The title key is `switches.title` (En "Switches", ZhHans "开关", ZhHant "開關", Ko "스위치"). Keys
  that no view uses any more (`page.*`, `room.quick`, `tools.title`, `settings.title`) are removed from all four
  languages. `MainWindow` loses `Page`, the rail and `CrumbText`; one `ScrollViewer` holds status, the phase
  cards, the switches card with the language row, then the data and version lines.

- [ ] **Step 1: Update the tests first:**
  - WindowViewBuilderTests: `Switches_come_in_one_list_in_the_spec_order` (keys `AutoAccept, AutoSwitch,
    SwitchPrompt, BringToFront, Labels, Synergy`, each with its description); replace
    `App_name_page_names_and_title_buttons_follow_the_language`, `Tools_settings_and_languages_show_in_every_state`
    and `Quick_switches_follow_the_tools_values` with one-list equivalents.
  - MainWindowTests: drop `The_rail_switches_pages_and_a_raise_shows_room`; add
    `One_page_shows_the_switches_language_and_data_lines_in_every_state`; adapt the quick/tools tests to one row
    per setting.
- [ ] **Step 2: Run to see them fail** (`dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*WindowViewBuilderTests*"`).
- [ ] **Step 3: Implement the view, builder, strings and XAML.**
- [ ] **Step 4: Run all tests** `dotnet test` (only when `League of Legends.exe` is not running; otherwise Core only)
  and render the window previews (`Renders_window_previews`) to check the page by eye.
- [ ] **Step 5: Commit** `feat: one-page window`.

### Task 4: Rates on the bench card

**Files:**
- Modify: `src/LobbyBuddy.Core/Ui/WindowView.cs`, `src/LobbyBuddy.Core/Ui/WindowViewBuilder.cs`,
  `src/LobbyBuddy.Core/Localization/Strings.cs` (also `about.text`: "win rates are not shown" becomes "in game only
  the tier is shown"), `src/LobbyBuddy.Ui/BenchTile.cs`, `src/LobbyBuddy.Ui/MainWindow.xaml(.cs)`,
  `src/LobbyBuddy/App/WindowController.cs`, `src/LobbyBuddy/App/TrayApp.cs`, the augment advisor design doc (the
  no-win-rate anti-goal amendment from the spec), `README.md`, `README.zh-CN.md`
- Test: `WindowViewBuilderTests.cs`, `MainWindowTests.cs`, `WindowControllerTests.cs`

**Interfaces:**
- Consumes: Task 1 `ChampionRates`, `ChampionRatesFeed`; Task 2 `HubSnapshot.Mayhem`, `BenchState.OwnChampionId`.
- Produces:
  - `public enum RateTone { Normal, High, Low }`; `public sealed record RateView(string Text, RateTone Tone, string Tooltip);`
  - `BenchItem(int ChampionId, string Name, RateView? Rate = null)`;
    `BenchView(string Title, IReadOnlyList<BenchItem> Items, string? Line, string? Own = null, RateView? OwnRate = null, string? Credit = null)`.
  - `WindowViewBuilder.Build(HubSnapshot hub, string? dataLine, Settings settings, Lang lang, ChampionRates? rates = null)`;
    rates, `Own` and `Credit` only when `hub.Mayhem` and `rates` is not null; `Own` only when the own champion has
    a rate.
  - Keys: `bench.own` ("Your champion: {0}" / "当前英雄：{0}" / "目前英雄：{0}" / "현재 챔피언: {0}", the rate drawn
    after it), `rates.tip` ("Win rate {0} · Pick rate {1}\nPatch {2} · {3}" / "胜率 {0} · 选取率 {1}\n版本 {2} · {3}" /
    "勝率 {0} · 選取率 {1}\n版本 {2} · {3}" / "승률 {0} · 픽률 {1}\n패치 {2} · {3}").
  - `WindowController(..., Func<string?> dataLine, ChampionRatesFeed? rates = null)`: in `Refresh`, when
    `hub.Phase == "ChampSelect" && hub.Mayhem`, starts `rates.RefreshAsync` (fire and forget); `rates.Changed`
    redraws through the window's dispatcher. The front decision never looks at rates.
- [ ] **Step 1: Write the failing tests:**
  - WindowViewBuilderTests `Mayhem_bench_shows_rates_with_tones_and_tooltips` (52.0 → High, 47.9 → Low, 50 →
    Normal; text "53.1%"; tooltip in ZhHans "胜率 53.1% · 选取率 2.2%\n版本 16.23 · 2026-12-09"),
    `Own_champion_line_shows_its_rate` ("当前英雄：拉克丝"), `No_rates_outside_mayhem_or_without_data`,
    `A_champion_missing_from_the_file_shows_no_rate`, `Credit_is_the_files_text`.
  - MainWindowTests `A_tile_draws_its_rate_in_the_tone_colour_with_a_tooltip` and `Own_line_and_credit_show_only_with_rates`.
  - WindowControllerTests `Mayhem_champ_select_asks_for_rates_and_redraws_when_they_land` and
    `Rates_landing_after_champ_select_do_not_raise_the_window` (fake handler; no network).
- [ ] **Step 2: Run to see them fail.**
- [ ] **Step 3: Implement**; TrayApp creates `new ChampionRatesFeed(Path.Combine(dataFolder, "rates"), TimeProvider.System, log: Log.Info)`
  and disposes it.
- [ ] **Step 4: Run all tests** and the window previews (add a Mayhem bench preview with rates).
- [ ] **Step 5: Commit** `feat: champion win rates on the bench in ARAM Mayhem`.
