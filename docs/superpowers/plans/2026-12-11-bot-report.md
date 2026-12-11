# Post-game report to Tuoz1 Bot Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** After each game that ends while Lobby Buddy runs, send it to Tuoz1 Bot the way Tuoz1 Companion does, so the bot announces it in Discord; one switch (off by default), a token box and a status line.

**Architecture:** Core gets a `Report` folder: pure protocol functions (`BotProtocol`), an HTTP client for the bot (`Tuoz1Client`) and a phase-following tool (`MatchReporter`) wired to `ClientLink` beside `LobbyHub`. The token lives encrypted in `bot-token.bin` (DPAPI, `LobbyBuddy.Windows`). The window shows a `BotReport` switch and, while it is on, a card under the switches.

**Tech Stack:** .NET 10, C#, System.Text.Json, HttpClient, WPF, xunit v3, Microsoft.Extensions.TimeProvider.Testing, System.Security.Cryptography.ProtectedData 10.0.0 (new package, LobbyBuddy.Windows only).

**Spec:** `docs/superpowers/specs/2026-12-11-bot-report-design.md`

## Global Constraints

- Server `http://api.tuoz1bot.com:5016`; ping `GET /api/companion/ping[?game_name=<g>&tag_line=<t>]` (timeout 90 s); report `POST /api/companion/match` (timeout 60 s); header `Authorization: Bearer <token>`; `Accept: application/json`; JSON body UTF-8, `Content-Type: application/json`.
- Body keys exactly `protocol` (1), `companion_version`, `puuid`, `platformId` (upper case), `game`, `champions`, `eog_stats`.
- Identify honestly: User-Agent `AppInfo.UserAgent` (`LobbyBuddy/<version>`), `companion_version` = `"LobbyBuddy " + AppInfo.Version`.
- Timings: check at the first end phase and then every 5 s; wait for end-of-game stats up to 150 s; give up on a game after 15 min; retry every 60 s after the previous send; `not_in_voice` and 503 until 30 min after the first send; failures until 2 h after it (both limits inclusive).
- The token is never logged, never in `settings.json`, never shown after Save; logs name only outcomes and counts (no token, puuid, Riot ID, Discord server names, game data).
- Tests never touch the network or a real client (`FakeLcu`, a fake `HttpMessageHandler`, `FakeTimeProvider`).
- Windows test project only while `League of Legends.exe` is not running (CaptureTests open windows).
- Every user-visible text exists in En, ZhHans, ZhHant and Ko in `Strings.cs`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

- A pasted token with spaces, a trailing newline or surrounding quotes: saved trimmed (quotes too); a token with whitespace or control characters inside is refused with a note, never saved or sent (Task 5 test `A_token_with_inner_spaces_is_refused`).
- The client restarts between the game's end and its stats: the report keeps reading through the newest connection until the 15 min limit (Task 3 test `The_report_survives_a_client_restart`).
- The switch is turned off while a report waits for a retry: no further sends (Task 3 test `Turning_the_switch_off_stops_retries`).
- A gameflow session without a numeric `gameData.gameId`, or a game without `platformId`: no crash; no report without an id, an empty `platformId` without one (Task 3 test `A_session_without_a_game_id_reports_nothing`).
- A 2xx answer whose body is not JSON (a proxy's page): a failure that is retried, not a success (Task 1 classify row `200, "<html>"` → `Failed`).

---

### Task 1: Protocol

**Files:**
- Create: `src/LobbyBuddy.Core/Report/BotProtocol.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Report/BotProtocolTests.cs`

**Interfaces:**
- Produces:
  - `public enum ReportStatus { Waiting, Broadcast, AlreadyProcessed, NotInVoice, IgnoredMode, NoServers, NotInMatch, NotBound, Rejected, BadToken, RetryLater, Failed, BotError, GaveUp }` (Waiting and GaveUp come from Task 3, never from `Classify`).
  - `public enum BindingStatus { Unknown, Checking, Bound, NoBindings, NotBound, BadToken, Unreachable }`
  - `public sealed record BindingCheck(BindingStatus Status, int Bindings)`
  - `public static class BotProtocol` with `Server`, `PingPath`, `MatchPath`, `ProtocolVersion = 1`, `CompanionVersion` (`"LobbyBuddy " + AppInfo.Version`) and:
    - `static (long? GameId, JsonObject Stats) EogStats(JsonNode? eog)`
    - `static JsonObject ChampionAliases(JsonNode? summary)`
    - `static JsonObject MatchPayload(string puuid, string platformId, JsonObject game, JsonObject champions, JsonObject eogStats)`
    - `static ReportStatus Classify(int httpStatus, string body)`
    - `static BindingCheck ParsePing(int httpStatus, string body)`

- [ ] **Step 1: Write the failing tests** in `BotProtocolTests`:
  - `End_of_game_stats_keep_the_four_numbers_and_the_afk_flags`: eog `{gameId: 7, teams: [{players: [{puuid: "p1", stats: {totalHeal: 10, TOTAL_HEAL_ON_TEAMMATES: 5, totalDamageShieldedOnTeammates: "x"}, wasAfk: true}, {stats: {totalHeal: 1}}]}]}` gives GameId 7 and Stats `{"p1": {"totalHealsOnTeammates": 5, "totalHeal": 10, "wasAfk": true, "leaver": false}}` (the string value and the player without puuid are dropped).
  - `Malformed_end_of_game_stats_give_nothing`: `null`, `[]`, `{teams: 3}` each give `(null, {})`.
  - `Champion_aliases_skip_ids_at_or_below_zero`: `[{id: -1, alias: "None"}, {id: 1, alias: "Annie"}, {id: 2}]` gives `{"1": "Annie"}`.
  - `The_payload_has_the_seven_keys`: keys in order `protocol, companion_version, puuid, platformId, game, champions, eog_stats`, `protocol == 1`, `companion_version == "LobbyBuddy " + AppInfo.Version`.
  - Theory `Answers_classify` with rows: `(401, "", BadToken)`, `(422, "", NotBound)`, `(400, "", Rejected)`, `(503, "", RetryLater)`, `(500, "", Failed)`, `(200, "<html>", Failed)`, `(200, "", NoServers)`, `(200, {"status":"ignored_mode"}, IgnoredMode)`, `(200, {"status":"puuid_not_in_match"}, NotInMatch)`, `(200, {"guilds":[]}, NoServers)`, `(200, guilds [broadcast, not_in_voice], NotInVoice)`, `(200, guilds [accepted], Broadcast)`, `(200, guilds [already_processed], AlreadyProcessed)`, `(200, guilds [error], BotError)`, `(200, guilds [already_processed, broadcast], Broadcast)`.
  - Theory `Ping_answers_classify`: `(401, "", BadToken, 0)`, `(500, "", Unreachable, 0)`, `(200, "<html>", Unreachable, 0)`, `(200, {"bindings":[{},{}]}, Bound, 2)`, `(200, {"bindings":[]}, NoBindings, 0)`, `(200, {"bindings":[{}],"current_bound":false}, NotBound, 1)`.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*.BotProtocolTests"`. Expected: build fails (no `BotProtocol`).

- [ ] **Step 3: Implement `BotProtocol`.** Order inside `Classify` for a 2xx JSON object: `status` ignored_mode / puuid_not_in_match first; then guilds: none → NoServers; any `not_in_voice` → NotInVoice; else any `accepted`/`broadcast` → Broadcast; else all `already_processed` → AlreadyProcessed; else BotError. An empty 2xx body counts as `{}`. Non-2xx other than 400/401/422/503 → Failed. `EogStats` reads the UPPER_SNAKE name only when the camelCase one is missing (TOTAL_HEAL_ON_TEAMMATES, TOTAL_DAMAGE_SHIELDED_ON_TEAMMATES, TOTAL_HEAL, TOTAL_UNITS_HEALED) and keeps int or double values only.

- [ ] **Step 4: Run** the same command. Expected: all pass.

- [ ] **Step 5: Commit** `Report: Tuoz1 Bot protocol`.

### Task 2: Bot client

**Files:**
- Create: `src/LobbyBuddy.Core/Report/Tuoz1Client.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Report/Tuoz1ClientTests.cs` (with a `FakeBot : HttpMessageHandler` in `tests/LobbyBuddy.Core.Tests/Report/FakeBot.cs` that records method, URL, headers and body and answers from a settable function; Task 3 reuses it)

**Interfaces:**
- Consumes: Task 1's `BotProtocol`, `ReportStatus`, `BindingCheck`.
- Produces: `public sealed class Tuoz1Client(HttpMessageHandler? handler = null) : IDisposable` with
  - `Task<BindingCheck> PingAsync(string token, string? gameName, string? tagLine, CancellationToken ct)`
  - `Task<ReportStatus> PostMatchAsync(string token, JsonObject payload, CancellationToken ct)`

- [ ] **Step 1: Write the failing tests:**
  - `The_report_posts_json_with_the_token`: one POST to `http://api.tuoz1bot.com:5016/api/companion/match`, `Authorization` `Bearer tok`, `User-Agent` `AppInfo.UserAgent`, `Content-Type` `application/json`, body parses back to the payload; answer `{"guilds":[{"status":"broadcast"}]}` gives `Broadcast`.
  - `The_ping_sends_the_riot_id_as_a_query`: `PingAsync("tok", "Name One", "NA1")` requests `/api/companion/ping?game_name=Name+One&tag_line=NA1` (URL-encoded either `+` or `%20`; assert by decoding); without a name the URL has no query.
  - `A_transport_failure_is_failed`: the handler throws `HttpRequestException` → `Failed`; for ping → `Unreachable`.
  - `A_timeout_is_failed`: the handler throws `TaskCanceledException` (what HttpClient throws on its timeout) → `Failed`; for ping → `Unreachable`.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*.Tuoz1ClientTests"`. Expected: build fails.

- [ ] **Step 3: Implement `Tuoz1Client`:** one `HttpClient` (`handler ?? new SocketsHttpHandler { AllowAutoRedirect = false }`, `Timeout` infinite) with per-request timeouts 90 s (ping) and 60 s (match) through a linked `CancellationTokenSource`; the caller's own cancellation still throws `OperationCanceledException`. Headers set per request, never on `DefaultRequestHeaders` (the token can change). Body through `payload.ToJsonString()`. Map answers with `BotProtocol.Classify` / `ParsePing`.

- [ ] **Step 4: Run** the same command. Expected: all pass.

- [ ] **Step 5: Commit** `Report: Tuoz1 Bot client`.

### Task 3: Match reporter

**Files:**
- Create: `src/LobbyBuddy.Core/Report/MatchReporter.cs`
- Modify: `src/LobbyBuddy.Core/Lcu/LcuPaths.cs` (add `EndOfGameStats = "/lol-end-of-game/v1/eog-stats-block"`; read only, never watched or polled)
- Test: `tests/LobbyBuddy.Core.Tests/Report/MatchReporterTests.cs`

**Interfaces:**
- Consumes: Tasks 1-2; `ILcuApi`, `LcuEvent`, `LinkState`, `LcuPaths.Phase`, `GameflowSession`, `CurrentSummoner`, `ChampionSummary`, `MatchGame(long)`.
- Produces:
  - `public sealed record ReportState(BindingCheck Binding, ReportStatus? Last)` with `static ReportState Initial = new(new(BindingStatus.Unknown, 0), null)`.
  - `public sealed class MatchReporter(Tuoz1Client bot, TimeProvider time, Func<bool> enabled, Func<string?> token, Action<string>? log = null) : IDisposable` with
    - `ReportState State { get; }`, `event Action? Changed`
    - `void OnLinkState(LinkState state, ILcuApi? api)`: keeps the newest API (null when disconnected); a new connection checks the binding when on with a token.
    - `void OnEvent(LcuEvent e)`: only `LcuPaths.Phase`.
    - `void SettingsChanged()`: when it turns on, checks the binding; when it turns off, pending retries stop.
    - `void TokenChanged()`: checks the binding and sends a pending report at once.
    - `internal Task Idle()`: completes when the current collect, send and check work has finished (for tests).
  - Public constants `Tick` 5 s, `EogWait` 150 s, `CollectLimit` 15 min, `RetryEvery` 60 s, `VoiceWindow` 30 min, `FailWindow` 2 h.

- [ ] **Step 1: Write the failing tests** (a helper builds the reporter on `FakeLcu`, `FakeBot`, `FakeTimeProvider`, `enabled` and `token` variables, a `List<string>` log, and drives phases with `new LcuEvent(LcuPaths.Phase, "Update", JsonValue.Create("InProgress"))`; session `{gameData: {gameId: 42}}`, game `{gameId: 42, platformId: "na1", participantIdentities: [{}]}`, summoner `{puuid: "me", gameName: "Me", tagLine: "NA1"}`, champion summary `[{id: 1, alias: "Annie"}]`, eog `{gameId: 42, teams: [...]}`):
  - `A_finished_game_is_reported_with_its_stats`: InProgress then EndOfGame → one POST; body `puuid == "me"`, `platformId == "NA1"`, `game.gameId == 42`, `champions["1"] == "Annie"`, `eog_stats` from the eog; `State.Last == Broadcast`; while collecting `State.Last == Waiting`.
  - `The_report_waits_for_end_of_game_stats_up_to_150_seconds`: eog answers 404; no POST at 145 s after EndOfGame, one POST by 155 s with `eog_stats == {}`.
  - `The_report_gives_up_when_the_game_never_arrives`: the game answers 404; no POST; after 15 min `State.Last == GaveUp`.
  - `Not_in_voice_retries_every_minute_for_30_minutes`: the bot always answers not_in_voice; POST count is 1 at send, 2 at +60 s, and stops: exactly 31 POSTs in total (send plus 30 retries) after advancing 40 min.
  - `A_failed_send_retries_for_two_hours`: the bot throws; 121 POSTs after advancing 3 h; `State.Last == Failed`.
  - `A_rejected_token_waits_for_a_new_token`: 401 → `BadToken`, no POST on later ticks; `token = "new"`, `TokenChanged()` → one POST with `Bearer new`.
  - `Nothing_is_reported_while_the_switch_is_off` and `Nothing_is_reported_without_a_token`: zero POSTs.
  - `Turning_the_switch_off_stops_retries`: not_in_voice once, then `enabled = false; SettingsChanged()`; no POST in the next 10 min.
  - `A_game_is_reported_once`: EndOfGame, Lobby, EndOfGame for the same id → one POST.
  - `A_session_without_a_game_id_reports_nothing`: session `{gameData: {}}` → zero POSTs, no exception; a game without `platformId` sends `platformId == ""`.
  - `The_report_survives_a_client_restart`: after EndOfGame, `OnLinkState(Disconnected, null)` for 30 s, then `OnLinkState(Socket, newLcu)` where only `newLcu` has the game → one POST.
  - `Connecting_checks_the_binding`: on, token set, `OnLinkState(Socket, lcu)` → one ping with `game_name=Me&tag_line=NA1`; `State.Binding == new(Bound, 2)` for `{"bindings":[{},{}]}`.
  - `Logs_name_outcomes_only`: with token `tok-SECRET`, puuid `puuid-XYZ`, Riot ID `RiotName#TAG1` and a broadcast answer whose guild is named `Secret Server`, after a check and a report no log line contains `tok-SECRET`, `puuid-XYZ`, `RiotName`, `TAG1` or `Secret Server`.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*.MatchReporterTests"`. Expected: build fails.

- [ ] **Step 3: Implement `MatchReporter`.** Runs on its caller's synchronization context like `LobbyHub` (no locks). Phase `InProgress` reads `GameflowSession` once per game for `gameData.gameId`. The first of `WaitingForStats`, `PreEndOfGame`, `EndOfGame` for a known, unreported id starts one collect loop: every `Tick`, through the newest API, read the eog (keep the stats once its `gameId` matches) and `MatchGame(id)`; build the payload when the game has a non-empty `participantIdentities` and (stats kept or `EogWait` passed); `GaveUp` at `CollectLimit`. Sending reads `CurrentSummoner` and `ChampionSummary` at that moment. After a send: `NotInVoice`/`RetryLater` keep the payload with deadline first send + `VoiceWindow`, `Failed` with first send + `FailWindow`, `BadToken` with first send + `FailWindow` but sent again only by `TokenChanged`; everything else is final. Retries run every `RetryEvery` while `enabled()` and a token exist. Each send logs `bot report: <ReportStatus>`; each check logs `bot check: <BindingStatus> (<n> bindings)`. Delays use `time.CreateTimer` / `Task.Delay(span, time)`.

- [ ] **Step 4: Run** the same command. Expected: all pass. Then the whole Core suite: `dotnet test --project tests/LobbyBuddy.Core.Tests`. Expected: all pass.

- [ ] **Step 5: Commit** `Report: follow the game and report it to Tuoz1 Bot`.

### Task 4: Switch, token store and window view

**Files:**
- Modify: `src/LobbyBuddy.Core/Engine/Settings.cs` (append `bool BotReport = false`)
- Create: `src/LobbyBuddy.Core/Report/IBotTokenStore.cs` (`string? Load(); void Save(string? token);` null deletes)
- Create: `src/LobbyBuddy.Windows/Report/BotTokenStore.cs`; Modify `src/LobbyBuddy.Windows/LobbyBuddy.Windows.csproj` (add `System.Security.Cryptography.ProtectedData` 10.0.0)
- Modify: `src/LobbyBuddy.Core/Ui/WindowView.cs` (`ToggleKey.BotReport`; `BotInput`; `BotView`; `WindowView` gains `BotView? Bot = null`)
- Modify: `src/LobbyBuddy.Core/Ui/WindowViewBuilder.cs` (switch and card)
- Modify: `src/LobbyBuddy.Core/Localization/Strings.cs` (keys below, four languages)
- Test: `tests/LobbyBuddy.Core.Tests/Ui/BotCardTests.cs`, `tests/LobbyBuddy.Windows.Tests/BotTokenStoreTests.cs`

**Interfaces:**
- Consumes: Task 3's `ReportState`, Task 1's statuses.
- Produces:
  - `public sealed class BotTokenStore(string path) : IBotTokenStore` (DPAPI `CurrentUser`, entropy `"LobbyBuddy.Tuoz1Bot"` UTF-8; written through `AtomicFile`; an unreadable or undecryptable file loads as null).
  - `public sealed record BotInput(bool HasToken, ReportState State, bool TokenRefused = false)`
  - `public sealed record BotView(string Title, string TokenLabel, string Save, string Delete, bool HasToken, string Status)`
  - `WindowViewBuilder.Build(..., TextRecognition? textRecognition = null, BotInput? bot = null)`
  - String keys: `tools.botReport`, `desc.botReport`, `bot.title`, `bot.token`, `bot.tokenSaved`, `bot.save`, `bot.delete`, `bot.noToken`, `bot.refused`, `bot.checking`, `bot.bound`, `bot.noBindings`, `bot.notBound`, `bot.badToken`, `bot.unreachable`, and `report.<status>` for Waiting, Broadcast, AlreadyProcessed, NotInVoice, IgnoredMode, NoServers, NotInMatch, NotBound, Rejected, RetryLater, Failed, BotError, GaveUp (BadToken reuses `bot.badToken`).

- [ ] **Step 1: Write the failing tests** (`BotCardTests`, Lang ZhHans unless named):
  - `The_switch_is_last_and_off_by_default`: `Build` with `new Settings()` lists `ToggleKey.BotReport` last, off, text `赛后把战绩发给 Tuoz1 机器人`; `view.Bot` is null.
  - `No_card_while_the_switch_is_off`: settings off, bot input given → `Bot` null.
  - Theory `The_status_line_follows_the_state` (settings on): no token → `bot.noToken` text; `TokenRefused` → `bot.refused`; token and `Checking` → `bot.checking`; `Bound, 2` → `已连接机器人：绑定了 2 个账号。`; `Last = NotInVoice` → the `report.NotInVoice` text (a report outranks the binding); `Last = BadToken` → `bot.badToken`.
  - `The_token_label_says_when_one_is_saved`: `HasToken` → `TokenLabel` is `bot.tokenSaved`'s text.
  - `Every_bot_string_exists_in_every_language`: each key above resolves to a non-empty, non-key text in En, ZhHans, ZhHant, Ko.
  - `BotTokenStoreTests`: `Saved_tokens_load_back`, `The_file_does_not_hold_the_token_in_plain_text` (bytes do not contain the UTF-8 token), `Saving_null_deletes_the_file`, `A_damaged_file_loads_as_null`.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*.BotCardTests"` (Windows tests only with League closed: `--filter-class "*.BotTokenStoreTests"`). Expected: build fails.

- [ ] **Step 3: Implement** the settings field, store, view records, builder (`BotView` only when `settings.BotReport` and `bot` is given; status precedence: no token, refused, `Last`, binding) and the strings. Wording to start from (ZhHans): `tools.botReport` 赛后把战绩发给 Tuoz1 机器人; `desc.botReport` 让机器人在 Discord 播报你打完的对局，海克斯大乱斗也行; `bot.title` Tuoz1 机器人（Discord 播报）; `bot.token` 令牌：在 Discord 输入 /插件令牌 获取; `bot.tokenSaved` 令牌已保存（粘贴新的可以替换）; `bot.noToken` 粘贴令牌后点保存。; `bot.refused` 这不像令牌：中间不能有空格或换行。; `bot.bound` 已连接机器人：绑定了 {0} 个账号。; `bot.noBindings` 机器人上没有你的绑定，先在 Discord 里 /绑定。; `bot.notBound` 现在登录的账号没有在机器人上绑定。; `bot.badToken` 机器人不认这个令牌，请在 Discord 用 /插件令牌 重新获取。; `bot.unreachable` 连不上机器人。; `report.NotInVoice` 上一局：你不在语音频道，30 分钟内进语音会补报。; `report.Failed` 上一局：机器人没有回应，2 小时内会自动重试。 English uses the Discord command names `/companion_token` and `/bind`.

- [ ] **Step 4: Run** the same commands. Expected: all pass; then the whole Core suite.

- [ ] **Step 5: Commit** `Report: switch, token store and window view`.

### Task 5: Window card, wiring and README

**Files:**
- Modify: `src/LobbyBuddy.Ui/MainWindow.xaml` (a `BotCard` after the switches card: `BotTitle`, `BotTokenLabel`, a `PasswordBox` `BotTokenBox`, `BotSaveButton`, `BotDeleteButton`, `BotStatus`; automation names `bot`, `bot-token`, `bot-save`, `bot-delete`, `bot-status`)
- Modify: `src/LobbyBuddy.Ui/MainWindow.xaml.cs` (`ApplyBot(BotView?)`; events `BotTokenSaved(string)`, `BotTokenDeleted`; the box is cleared after Save)
- Modify: `src/LobbyBuddy/App/WindowController.cs` (optional parameters `MatchReporter? reporter = null, IBotTokenStore? tokens = null` on both constructors; `Toggle` maps `BotReport`; refresh on `reporter.Changed`)
- Modify: `src/LobbyBuddy/App/TrayApp.cs` (store at `<data folder>/bot-token.bin`, `Tuoz1Client`, `MatchReporter` on `_link.EventReceived` / `StateChanged`, `SettingsChanged` and dispose with the app)
- Modify: `README.md`, `README.zh-CN.md` (a "Discord announcements with Tuoz1 Bot" section; Privacy: what is sent where, plain http; credit Tuoz1 Companion, MIT, as the protocol's source)
- Test: `tests/LobbyBuddy.Windows.Tests/WindowControllerTests.cs`

**Interfaces:**
- Consumes: Tasks 3-4.
- Produces: nothing later tasks use.

- [ ] **Step 1: Write the failing tests** in `WindowControllerTests` (the harness gains a `FakeTokenStore` and a `MatchReporter` on `FakeBot`):
  - `Turning_the_bot_switch_on_shows_the_card`: toggle `BotReport` on → settings saved with `BotReport = true`, element `bot` visible.
  - `Saving_a_token_stores_it_trimmed_and_clears_the_box`: save `"  \"abc.def\"\r\n"` → store holds `abc.def`, `bot-token` box empty, `bot-status` shows the checking text, one ping to `FakeBot`.
  - `A_token_with_inner_spaces_is_refused`: save `"abc def"` → store untouched, status `bot.refused` text, no ping.
  - `Deleting_the_token_clears_the_store`: delete → `Load()` null, status `bot.noToken` text.

- [ ] **Step 2: Run** (League closed) `dotnet test --project tests/LobbyBuddy.Windows.Tests -- --filter-class "*.WindowControllerTests"`. Expected: build fails.

- [ ] **Step 3: Implement** the card (same `Card` style as the OCR card), controller and tray wiring. Token cleaning: `Trim()`, then strip one pair of surrounding `"` or `'`, then `Trim()` again; refuse an empty result silently and a result with any `char.IsWhiteSpace` or `char.IsControl` with `TokenRefused`. Save calls `tokens.Save(clean)` then `reporter.TokenChanged()`; Delete calls `tokens.Save(null)` then `reporter.TokenChanged()`.

- [ ] **Step 4: Run** the WindowControllerTests command, then the full suite with League closed: `dotnet test`. Expected: all pass (CaptureTests may need one rerun alone). `dotnet build -c Release`: 0 warnings.

- [ ] **Step 5: Commit** `Report: window card, wiring and README`.
