# Lobby Buddy: Window and Lobby Tools Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Rename Augment Advisor to Lobby Buddy, give it a window, and add six lobby tools that work through the League client's local API and interoperate byte for byte with the Lobby Buddy Pengu plugin.

**Architecture:**
- The plugin's pure logic is ported to C# in `LobbyBuddy.Core/Lobby`: signatures, team lines, team posts, the shuffle lock, balance, variety, rating, match history, auto switch, ready check and bench. A committed node script runs the plugin's own modules and writes JSON test vectors; the C# tests read them.
- A `ClientLink` (`LobbyBuddy.Core/Lcu`) keeps one LCU connection. It reads a snapshot, then follows the LCU WebSocket's `OnJsonApiEvent_<path>` events, and polls every second when the socket fails.
- A `LobbyHub` routes the events to the tools on the UI thread's synchronization context, which matches the plugin's single JS thread.
- `WindowViewBuilder` (`LobbyBuddy.Core/Ui`) turns the hub's snapshot into a plain view record. `MainWindow` (WinForms) displays it and raises click events. `TrayApp` wires everything.

**Tech Stack:**
- .NET 10 with WinForms, `System.Net.WebSockets.ClientWebSocket` and `System.Text.Json`.
- Tests: xunit.v3 on Microsoft.Testing.Platform, with `Microsoft.Extensions.TimeProvider.Testing`.
- Vector script: Node 22, `node:` built-ins only.

**Spec:**
- `docs/superpowers/specs/2026-12-10-app-window-lobby-tools-design.md`, which amends `docs/superpowers/specs/2026-12-10-augment-advisor-design.md`.
- The mirror's "No resg fallback" rule is in `docs/superpowers/specs/2026-12-10-augment-advisor-github-data-design.md`.
- The plugin being ported is `E:\VideoForCreate\pengu\room-shuffle`, version 1.5.3. It is read only: this plan never changes it.

**Starting point:**
- Branch `feature/v1` at a6fa85e or later.
- Already committed, and not part of this plan:
  - the compact card labels change (3881987, 7e90e76);
  - the "no resg fallback" change (bc3f357): `ResgHttpFetcher` is gone and the README says the app contacts only GitHub and the local client;
  - the mirror URL `https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/` (a6fa85e).
- The data repo is already `lobby-buddy-data`. It is public, its User-Agent is `lobby-buddy-data-mirror/1`, and its README names Lobby Buddy. This plan does not touch that repo.
- Do not rely on any label, `Strings` or tray-data detail those changes touched, beyond what this plan names.

## Global Constraints

**Names**
- App name, key `app.name`:
  - en `Lobby Buddy`
  - zh-Hans `开黑助手`
  - zh-Hant `開黑助手`
  - ko `Lobby Buddy`
- The window title, tray tooltip and message box titles use `app.name`.
- Exe `LobbyBuddy.exe`.
- Projects and namespaces: `LobbyBuddy`, `LobbyBuddy.Core`, `LobbyBuddy.Windows`, `LobbyBuddy.Core.Tests`, `LobbyBuddy.Windows.Tests`. Solution: `LobbyBuddy.slnx`. The local repo folders keep their names.
- Data folder `%LOCALAPPDATA%\LobbyBuddy`, moved once from `%LOCALAPPDATA%\AugmentAdvisor`.
- Mutex `Local\LobbyBuddy`. The app also takes the old `Local\AugmentAdvisor`, so the old and new apps never run together.
- User-Agent `LobbyBuddy/<version>`, sent to the GitHub mirror and to Riot's match-history service.
- Log files are named `lobby-buddy-yyyyMMdd.log`.
- Already in place, so do not change them: the mirror URL `https://github.com/XuehangXu0907/lobby-buddy-data/releases/download/data/<asset>` and the data repo `lobby-buddy-data`.

**Network**
- The app contacts exactly three things:
  - the GitHub mirror;
  - the local LCU at 127.0.0.1, over HTTPS and WSS, with the token from the client's command line or lockfile;
  - Riot's match-history service (SGP), for lobby ratings.
- It never contacts resg.top and nothing else.
- SGP base URL: `PlayerPreferences.ServiceEndpoint` must match `^https://player-preferences-([a-z0-9]+)\.pp\.sgp\.pvp\.net/?$` (case-insensitive). The base is then `https://<group 1>-red.pp.sgp.pvp.net`.
- SGP request: `GET <base>/match-history-query/v1/products/lol/player/<puuid>/SUMMARY?startIndex=<n>&count=50`. Its headers are `Authorization: Bearer <accessToken from /entitlements/v1/token>`, the User-Agent and `Accept: application/json`.
- Every LCU and SGP request times out after 15 s, like the plugin's `fetchWithTimeout(15000)`.

**Secrets and logs**
- The LCU token and the entitlement token are never logged, saved, shown, or carried in an exception message that gets logged.
- Logs never contain chat text, player names or puuids.

**Interop with the plugin (byte-exact)**
- Signatures: salt `room-shuffle/v1`, alphabet `0123456789ABCDEFGHJKMNPQRSTVWXYZ`, a 3-character nonce, a 5-character MAC. Code format: `<text> 〔<nonce><mac>〕`.
- Team lines:
  - en and ko: `[<team>] 1. a 2. b`
  - zh-Hans and zh-Hant: `【<team>】1. a 2. b`
- Team words:
  - en `Team 1` / `Team 2`
  - zh-Hans `一队` / `二队`
  - zh-Hant `一隊` / `二隊`
  - ko `1팀` / `2팀`
- These protocol texts live only in `TeamLines`, never in `Strings`.
- A posted line uses the app's language, which is the user's choice, else the client's. The plugin does the same with its own language.
- Ported code reproduces JS text semantics through `JsText` (Task 3). It never uses .NET `string.Trim()`, `\s`, `\d`, `.` or `$` where JS semantics apply.
- Sums of doubles use plain loops in the JS order, not LINQ `Sum`. String comparisons are ordinal. `Date.parse` becomes `JsText.ParseTimeMs`.
- Vectors:
  - Command, run from the app repo root: `node tools/interop/make-vectors.mjs ../room-shuffle tests/fixtures/interop/lobby-buddy-vectors.json`.
  - The output file is committed. Running the command again changes no byte.

**Behaviour values** (from the spec and the plugin)
- Shuffle lock: 20 000 ms after a valid post, shown as whole seconds rounded up.
- Auto switch:
  - attempt gap 1500 ms;
  - custom team 100 is Team 1, blue;
  - spectator seats are 0 when `spectatorPolicy` is `NotAllowed`, else `maxLobbySpectatorCount`, else 4.
- Auto accept waits `1000 + floor(random() * 2000)` ms.
- `RECENT_CUSTOM_GAMES = 2`.
- Ratings:
  - from the newest 50 matchmade (`MATCHED_GAME`) ARAM Mayhem (`KIWI`) games of the last 60 days, read at most 1000 games back;
  - each rating is cached 30 min; custom-team history is cached 5 min;
  - a shuffle waits at most 2.5 s for that history;
  - ratings are used for balance and never displayed.
- Defaults: switch prompt on, auto switch off, auto accept off, bring to front on. Decline and bench swap are buttons.
- Nothing posts, accepts, declines, moves or swaps without a click or a switch the user turned on.

**Threading and errors**
- The `Lobby` classes and `LobbyHub` run on one `SynchronizationContext`: the UI thread's in the app, none in tests. This matches the plugin's single JS thread.
  - They never use `ConfigureAwait(false)`, `Task.Run` or timer callbacks.
  - They wait with `Task.Delay(delay, timeProvider, ct)`.
- `ClientLink` alone runs on a background task. It hands every event and state change to that context through `Post`.
- Their public async entry points never throw. They catch, log the exception type, and leave the state consistent, as the plugin's try/catch with `console.warn` does.

**Repo and tests**
- Tests never touch the network or a real League client. They use a fake `ILcuApi` (`FakeLcu`, Task 6), fake `HttpMessageHandler`s and `FakeTimeProvider`.
- Window tests run on an STA thread and never call `Show`, `Activate` or `Focus`, so they cannot steal focus and do not need League closed.
- No new test needs League closed. The one existing test that does (`CaptureTests`) skips itself through `Assert.SkipWhen` while `League of Legends.exe` runs. So the whole suite can run at any time; report skipped tests as skipped.
- Commands:
  - `dotnet test --project <proj> -- --filter-class "*X*"`
  - the full run: `dotnet test`
- TreatWarningsAsErrors stays on.
- Code and comments are in English.
- Every user-visible string goes through `Strings.T` in en, zh-Hans, zh-Hant and ko. The existing completeness test covers new keys.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Commits are local only: no push.

## Review Focus

1. **Text that JS and .NET read differently.** Cases: a BOM or U+0085 at the ends, a CR or U+2028 inside, non-ASCII digits in an average, NBSP or ideographic spaces between numbered names, a trailing newline after the code. Each must get the plugin's verdict in both directions. Pinned by the edge cases in the Task 3 vectors.
2. **Two lobby members share a game name with different tags.** The posted line keeps `#tag`, and the prompt and Switch find the right person. Pinned by `roster.pendingMoves` vectors (Task 5) and `Belong_in_matches_the_full_name_when_game_names_repeat` (Task 10).
3. **Confirm clicked twice, during a send, or after another player's post replaced the plan.** The result is exactly one post or none. Pinned by `Confirm_twice_posts_once` and `A_post_by_someone_else_drops_the_candidate` (Task 10).
4. **The client UI restarts or the socket drops mid-lobby.** Polling takes over within about a second. The lock, the plan and the preview survive the switch from socket to polling. A closed client clears everything. Pinned by the `Link_*` tests (Task 6), plus `Switching_from_socket_to_polling_keeps_the_tools` and `A_disconnect_clears_the_snapshot` (Task 11).
5. **The window raised for a ready check.** It never takes keyboard focus from the client. It drops topmost, and hides again if it was hidden, however the phase ends: champion select of another mode, a decline sending everyone back to the queue, or the client closing. Pinned by the `FrontPolicy` and `FrontTracker` tests (Task 12) and `Raising_never_activates_the_window` (Task 13).

---

### Task 1: Rename projects and namespaces (mechanical)

**Files:**
- Rename with `git mv`:
  - `AugmentAdvisor.slnx` → `LobbyBuddy.slnx`
  - `src/AugmentAdvisor/` → `src/LobbyBuddy/`, with `AugmentAdvisor.csproj` → `LobbyBuddy.csproj`
  - `src/AugmentAdvisor.Core/` → `src/LobbyBuddy.Core/`, with its csproj
  - `src/AugmentAdvisor.Windows/` → `src/LobbyBuddy.Windows/`, with its csproj
  - `tests/AugmentAdvisor.Core.Tests/` → `tests/LobbyBuddy.Core.Tests/`, with its csproj
  - `tests/AugmentAdvisor.Windows.Tests/` → `tests/LobbyBuddy.Windows.Tests/`, with its csproj
- Modify:
  - Every `.cs`: `namespace` and `using` from `AugmentAdvisor` to `LobbyBuddy`.
  - Every `.csproj`:
    - `ProjectReference` paths;
    - `RootNamespace` and `AssemblyName` set to `LobbyBuddy`;
    - `InternalsVisibleTo LobbyBuddy.Windows.Tests`;
    - the icon's `LogicalName="LobbyBuddy.app.ico"`.
  - The resource name in `TrayApp.LoadIcon`.
  - The capture thread's name in `CaptureLoop.cs` (`LobbyBuddy capture`).
  - `tools/Eval/*`, and the icon path in `tools/icon/make_icon.py` (`src/LobbyBuddy/app.ico`).
  - `build/publish.ps1`: the project path and `LobbyBuddy.exe`.
  - Every test that looks for `AugmentAdvisor.slnx`: `TestPaths.cs`, `LeagueTests.cs`, `OcrTests.cs`, `RenderPreviewTests.cs`, and any others `git grep` finds.
  - The test mutex prefix in `SingleInstanceTests.cs` (`Local\LobbyBuddyTest-`).

**Out of scope:** this task changes no behaviour except the exe name. Class names such as `AdvisorEngine` stay. Task 2 handles:
- user-visible text and `AppInfo.DisplayName`;
- the data folder name, the mutex and the User-Agent;
- log file names and READMEs.
- The mirror URL is already done (a6fa85e).

**Interfaces:**
- Produces the `LobbyBuddy.*` paths and namespaces that every later task uses.

- [ ] **Step 1: Check the tree is clean.** `git status --short` must print nothing; otherwise stop and report.
- [ ] **Step 2: Move the six paths with `git mv`.** Then delete the untracked `bin/` and `obj/` folders left under the old folder names. Delete only after `git ls-files <old folder>` prints nothing.
- [ ] **Step 3: Replace the identifiers and the paths listed above.**
  - Scope: tracked `*.cs`, `*.csproj`, `*.slnx`, `*.ps1` and `*.py` files under `src`, `tests`, `tools` and `build`.
  - Leave these literals for Task 2: the mutex and the data folder name in `Program.cs`, the User-Agent in `MirrorSync.cs`, and the two `p.Product?.Name == "AugmentAdvisor"` checks in `MirrorTests.cs`.
- [ ] **Step 4: Build.** Run `dotnet build LobbyBuddy.slnx`. Expected: 0 warnings, 0 errors.
- [ ] **Step 5: Check what still names the old app.** Run `git grep -n "AugmentAdvisor" -- src tests tools build`. Expected: exactly the five literals Step 3 left for Task 2.
- [ ] **Step 6: Run the tests.** Run `dotnet test --project tests/LobbyBuddy.Core.Tests`, then `dotnet test --project tests/LobbyBuddy.Windows.Tests`. Expected: all pass, or skipped where a test skips itself.
- [ ] **Step 7: Check git sees renames.** Run `git add -A` and `git diff --cached -M --stat`. Expected: renames (`R`), and no delete/add pairs for moved files.
- [ ] **Step 8: Commit** with the message `refactor: rename projects and namespaces to LobbyBuddy`.

### Task 2: Product rename and the one-time data folder move

**Files:**
- Create:
  - `src/LobbyBuddy.Core/DataFolder.cs`
  - `tests/LobbyBuddy.Core.Tests/DataFolderTests.cs`
- Modify:
  - `src/LobbyBuddy.Core/AppInfo.cs`
  - `src/LobbyBuddy.Core/Localization/Strings.cs`
  - `src/LobbyBuddy.Core/Mirror/MirrorSync.cs`: the User-Agent becomes `AppInfo.UserAgent`. It is the only User-Agent the app sets today.
  - `src/LobbyBuddy/Program.cs`, `src/LobbyBuddy/App/Log.cs`, `src/LobbyBuddy/App/TrayApp.cs`
  - `README.md`, `README.zh-CN.md`
  - `tests/.../Localization/LocalizationTests.cs`
  - `tests/.../Mirror/MirrorTests.cs`: the two User-Agent checks expect the product name `LobbyBuddy`.
- Not here: the mirror URL (done in a6fa85e) and the data repo (already `lobby-buddy-data`).

**Interfaces:**
- Produces in `AppInfo`:
  - `DisplayName = "Lobby Buddy"`
  - `UserAgent` (`"LobbyBuddy/" + Version`)
  - `DataFolderName = "LobbyBuddy"`
  - `LegacyDataFolderName = "AugmentAdvisor"`
- Produces `Strings` keys `app.name` and `error.oldRunning`.
- Produces `DataFolder.Resolve(string localAppData) -> DataFolderResult`:
  - `record DataFolderResult(string Path, DataFolderMove Move, string? Error)`
  - `enum DataFolderMove { None, Moved, Copied }`

**Resolve rule:**
1. If `<local>\LobbyBuddy` exists, it is used and nothing moves, even when the old folder exists.
2. If the old `<local>\AugmentAdvisor` is missing, the new path is used: `None`.
3. Otherwise `Directory.Move(old, new)`: `Moved`.
4. If the move throws `IOException` or `UnauthorizedAccessException`, copy the old tree into the new folder file by file and leave the old folder in place: `Copied`.
   - Files that cannot be read are skipped.
   - `Error` holds the first skipped file's relative path and exception type name.

**Program order:**
1. Take `Local\LobbyBuddy`.
   - If it is held, show `error.alreadyRunning` with `app.name`.
2. Take `Local\AugmentAdvisor`.
   - If it is held, show `error.oldRunning`.
3. Both messages use the language from `settings.json` in the new folder, else the old folder.
4. Run `DataFolder.Resolve`, then `Log.Init(<path>\logs)`.
5. Log one line:
   - `data folder moved from AugmentAdvisor`, or
   - `data folder copied from AugmentAdvisor (skipped <file>: <Type>)`.

**Log:**
- File prefix `lobby-buddy-`.
- Pruning after 14 days also deletes old `augment-advisor-*.log` files.

**Strings:**
- `app.name` as in the Global Constraints.
- `error.oldRunning`:
  - en: `Augment Advisor, the earlier version of {0}, is still running. Exit it from its tray icon, then start {0} again.`
  - zh-Hans: `旧版 Augment Advisor 还在运行。请先从托盘图标退出它，再重新启动{0}。`
  - zh-Hant: `舊版 Augment Advisor 仍在執行。請先從系統匣圖示結束它，再重新啟動{0}。`
  - ko: `이전 버전인 Augment Advisor가 아직 실행 중입니다. 트레이 아이콘에서 종료한 뒤 {0}을(를) 다시 시작하세요.`
- `about.text` and `error.alreadyRunning` get `T(lang, "app.name")` as `{0}`.
- These use `T(lang, "app.name")` in place of `AppInfo.DisplayName`:
  - the tray tooltip (`TrayApp`, the `tip` line);
  - the About box text and title;
  - both message boxes in `Program`.
- `AppInfo.DisplayName` stays in the English log line `started Lobby Buddy <version>`.

**READMEs** (both languages):
- Title `Lobby Buddy` (zh: `开黑助手（Lobby Buddy）`).
- Drop the "working name" note.
- `LobbyBuddy.exe`.
- Data folder `%LOCALAPPDATA%\LobbyBuddy\`, moved from `AugmentAdvisor` on the first start.
- User-Agent `LobbyBuddy/<version>`.
- `artifacts/publish/LobbyBuddy.exe` in the build section.
- The lobby tools and the privacy rewrite are Task 14's.

- [ ] **Step 1: Write the failing tests.**
  - `Resolve_moves_the_old_folder_once_keeping_settings_and_cache`:
    - The old folder holds `settings.json`, `client.json`, `mirror/manifest.json` and `resg/16.24/x.js`.
    - After the call, the new folder holds the same bytes, the old one is gone, and `Move == Moved`.
    - A second call returns `None` and changes nothing.
  - `Resolve_keeps_an_existing_new_folder_and_leaves_the_old_one`
  - `Resolve_without_an_old_folder_moves_nothing`
  - `Resolve_copies_when_a_file_is_locked`:
    - During the call, `old/resg/x.js` stays open through `File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read)`. The handle allows no delete sharing, so the folder cannot be renamed, but the file can still be read.
    - Expected: `Copied`; the new folder has `settings.json` and `resg/x.js`; the old folder still exists.
  - `App_name_is_localized`: the four values from the Global Constraints.
  - `User_agent_is_LobbyBuddy`: `AppInfo.UserAgent` starts with `LobbyBuddy/`.
  - The two existing User-Agent checks in `MirrorTests` expect the product name `LobbyBuddy`.
- [ ] **Step 2: Run them.** Run `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*DataFolder*"`, then `"*Localization*"` and `"*Mirror*"`. Expected: they fail.
- [ ] **Step 3: Implement** the files and the Program order above.
- [ ] **Step 4: Run all Core tests.** Run `dotnet test --project tests/LobbyBuddy.Core.Tests`. Expected: all pass. Then run `git grep -n "AugmentAdvisor" -- src tests tools build`. Expected: only the deliberate legacy references, which are the old folder name (`LegacyDataFolderName`), the old mutex, the migration log lines and their tests.
- [ ] **Step 5: Commit** with the message `feat: the app is Lobby Buddy (name, data folder, mutex, user agent)`.

### Task 3: Interop vectors, post code and team lines

**Files:**
- Create:
  - `tools/interop/make-vectors.mjs`
  - `tests/fixtures/interop/lobby-buddy-vectors.json` (generated)
  - In `src/LobbyBuddy.Core/Lobby/`: `JsText.cs`, `Sides.cs`, `CryptoRandom.cs`, `PostCode.cs`, `TeamLines.cs`
- Test, in `tests/LobbyBuddy.Core.Tests/Lobby/`: `InteropVectors.cs` (the loader), `PostCodeTests.cs`, `TeamLinesTests.cs`.

**Interfaces:**
- Produces in namespace `LobbyBuddy.Core.Lobby`:

```csharp
public enum Side { Blue, Red }               // Blue = Team 1 = custom team 100
public enum Spot { Blue, Red, Spectator }

public static class JsText
{
    public static string Trim(string? s);     // ECMAScript String.prototype.trim
    public const string Space = "\\t\\n\\v\\f\\r \\u00A0\\u1680\\u2000-\\u200A\\u2028\\u2029\\u202F\\u205F\\u3000\\uFEFF"; // body of JS \s, for [..]
    public const string Dot = "[^\\n\\r\\u2028\\u2029]";   // JS '.' without the s flag
    public static long? ParseTimeMs(string? text);
}

public static class CryptoRandom { public static double Next(); }   // uint32 from RandomNumberGenerator / 2^32

public sealed record VerifyResult(bool Ok, string? Reason = null, string? Text = null, string? Nonce = null, int Team = 0);

public static class PostCode
{
    public const string Salt = "room-shuffle/v1";
    public const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";
    public static string NewNonce(Func<double> random);
    public static string? SignLine(string? text, string? puuid, string? partyId, string? nonce, int team);
    public static VerifyResult VerifyLine(string? body, string? fromPuuid, string? partyId);
}

public sealed record TeamLine(Side Team, IReadOnlyList<string> Names);

public static class TeamLines
{
    public static TeamLine? Parse(string? body);
    public static string TeamWord(Lang lang, Side side);
    public static string UnknownPlayer(Lang lang);
    public static string ShortName(string full);
    public static IReadOnlyList<string> Format(IReadOnlyList<string> blue, IReadOnlyList<string> red,
        Func<string, string> nameOf, IReadOnlyList<string>? others, Lang lang);
    public static IReadOnlyList<string>? Sign(IReadOnlyList<string> lines, string? puuid, string? partyId, Func<double> random);
}
```

**Decisions the plugin's JS fixes:**
- `JsText.Trim` removes these from both ends: U+0009–U+000D, U+0020, U+00A0, U+1680, U+2000–U+200A, U+2028, U+2029, U+202F, U+205F, U+3000 and U+FEFF. It does not remove U+0085.
- `ParseTimeMs`:
  - ISO 8601 with `Z` or an offset becomes Unix milliseconds. Fraction digits past the third are cut off, not rounded (`.123456Z` gives `…123`).
  - A date-only string is UTC midnight, as `Date.parse` reads it. A date-time without an offset is local time, also as `Date.parse` reads it.
  - Anything else gives null, where JS gives `NaN`.
  - The LCU sends `Z` times; the other forms are only there to keep the JS meaning.
- `PostCode` MAC:
  - SHA-256 (`System.Security.Cryptography`) of the UTF-8 of `string.Join("\n", Salt, puuid, partyId, nonce, team, text)`.
  - Take the first 4 bytes as a big-endian `uint`.
  - Character `i` (0–4) is `Alphabet[(first >> (27 - 5*i)) & 31]`.
- `NewNonce`: each of the 3 characters is `Alphabet[Math.Min(31, (int)Math.Floor(random() * 32))]`.
- `SignLine`:
  - The text is `JsText.Trim(text ?? "")`.
  - It returns null when the text is empty, `puuid` or `partyId` is null or empty, `team` is not 1 or 2, or the nonce is not exactly 3 alphabet characters.
  - Otherwise it returns `<text> 〔<nonce><mac>〕`.
- `VerifyLine`:
  - `missing-input` when `fromPuuid` or `partyId` is null or empty.
  - Then it matches `\A(.*) 〔([0-9A-HJKMNP-TV-Z]{8})〕\z` against `JsText.Trim(body ?? "")`, with `RegexOptions.Singleline | RegexOptions.CultureInvariant`. No match gives `no-code`.
  - `bad-text` when the captured text is empty or differs from `JsText.Trim` of itself.
  - Then it tries team 1, then team 2. No match gives `bad-code`.
- `Parse` matches `JsText.Trim(body ?? "")` against this pattern:

  ```
  \A(?:【(一[队隊]|二[队隊]|蓝队|红队|藍隊|紅隊|[队隊]伍 ?[12])(?: ?(?:平均|均分)[0-9]+)?】|\[(Blue|Red|Team [12]|[12]팀)(?: avg [0-9]+)?\])(<Dot>*)\z
  ```

  - `<Dot>` stands for `JsText.Dot`.
  - It is blue when the label matches `\A(?:一[队隊]|蓝队|藍隊|Blue|[队隊]伍 ?1|Team 1|1팀)\z`.
- Names in a team line (`splitNames`):
  - Start from `JsText.Trim` of the text after the label.
  - When it does not match `\A1\.[<Space>]`, split it on `、`, trim each part with `JsText.Trim`, and drop empty parts.
  - Otherwise strip `\A1\.[<Space>]+`. Then, for k = 2, 3, … in turn, cut at the first match of `[<Space>]k\.[<Space>]+`; with no match, the rest is the last name. Trim each name and drop empty names.
- `Format`:
  - The short name is the text before the first `#`.
  - A name keeps its `#tag` only when its short name occurs more than once among the split's members plus `others`.
  - Output: one line per non-empty team, blue first.
  - en and ko: `"[" + word + "] " + names`. zh: `"【" + word + "】" + names`. The names part is `"1. a 2. b"`: `"{i+1}. {label}"` items joined by one space.
- `UnknownPlayer`:
  - en `Unknown player`
  - zh-Hans and zh-Hant `未知玩家`
  - ko `알 수 없는 플레이어`
- `Sign`:
  - It draws one nonce for the whole send.
  - It returns null when `puuid` or `partyId` is empty, or when any line does not parse.
  - Each line is signed with team 1 when it parses as blue, else 2.

**Vector file:**
- It is written with `JSON.stringify(data, null, 1)` plus `\n`.
- Top level: `{"plugin": <VERSION from index.js>, "postCode": {...}, "teamLines": {...}, "time": {...}}`. Later tasks add sections.
- The script:
  - imports the plugin modules through `pathToFileURL(join(pluginDir, '<module>.js'))`;
  - uses no clock, time zone or `Math.random`;
  - feeds `random` from fixed lists: `seq = v => { let i = 0; return () => v[i++] }`;
  - calls `setLanguage(<code>)` from `i18n.js` before each language's `formatChatMessages`.
- Sections:
  - `postCode.sha256`: `[{text, hex}]`.
    - Texts: `abc`, an empty string, 100 × `a`, `【一队】1. Ann#NA1`, `😀`.
  - `postCode.nonce`: `[{randoms:[a,b,c], nonce}]`.
    - Randoms: `[0,0,0]`, `[0.999999,0.999999,0.999999]`, `[1,1,1]`, `[0.5,0.03125,0.96875]`, `[0.0312499,0.0625,0.9]`.
  - `postCode.sign`: `[{text, puuid, partyId, nonce, team, line}]`, where `line` is null when refused.
    - Base: `{text:'【一队】1. Ann 2. Bob#NA1', puuid:'p1', partyId:'party-1', nonce:'ABC', team:1}`.
    - Variants:
      - team 2;
      - text `'  x  '`, `'\uFEFFx\uFEFF'`, `'x\u0085'`, `'\u00A0x'`, `'a\nb'`, `''`, `' '`;
      - puuid `''`; partyId `null`; team 3;
      - nonce `'ab'`, `'abc'`, `'ILO'`, `'AB\n'`;
      - texts with Korean, Traditional Chinese and an emoji.
  - `postCode.verify`: `[{body, fromPuuid, partyId, result:{ok, reason?, text?, nonce?, team?}}]`.
    - Bodies:
      - every non-null signed line from `sign`;
      - that line with `Ann` changed to `Amn`;
      - the line checked with fromPuuid `p2`, and with partyId `party-2`;
      - the bare text;
      - the last code character replaced; the code in lower case;
      - `[ ]` instead of `〔〕`; the space before `〔` removed;
      - surrounding spaces;
      - a trailing `\n`; a trailing `\u0085`; a leading `\uFEFF`;
      - a text that ends in a space before the code (`bad-text`);
      - a signed text containing `\n`;
      - body `null`; fromPuuid `''`.
  - `teamLines.parse`: `[{body, parsed:null|{team:'blue'|'red', names}}]`.
    - Every label form: `【一队】`, `【一隊】`, `【二队】`, `【二隊】`, `【蓝队】`, `【红队】`, `【藍隊】`, `【紅隊】`, `【队伍1】`, `【隊伍 2】`, `【一队 均分53】`, `【一队平均53】`, `[Blue]`, `[Red]`, `[Team 1]`, `[Team 2]`, `[1팀]`, `[2팀]`, `[Team 1 avg 53]`.
    - Each label with `1. Player 23 2. Bo b 3. 小狐狸` and with `Ann、Bob#NA1、 Cy `.
    - Edge cases:
      - `【一队】`
      - `hello`
      - `【三队】a`
      - `[Team 3] a`
      - `\uFEFF[Team 1] 1. a`
      - `[Team 1] 1. a\u0085`
      - `[Team 1] 1. a\r\n`
      - `[Team 1] 1. a\rb`
      - `[Team 1] 1. a\u2028b`
      - `【一队 均分٣】a`
      - `[Team 1]1. a 2. b`
      - `[Team 1] 1.a`
      - `[Team 1] 1. a\u00A02. b`
      - `[Team 1] 1. a\u30002. b`
      - `[Team 1] 1. a\u00852. b`
  - `teamLines.format`: `[{lang, blue, red, names:{id:full}, others, lines}]`, for each of `en`, `zh-Hans`, `zh-Hant`, `ko`.
    - Names `{a:'Ahri Main#NA1', b:'小狐狸Fox#0507', c:'Yuumi Cat#NA1'}`.
    - The duplicate case `{a:'Same#NA1', b:'Other#NA1', c:'Same#EUW', d:<that language's unknownPlayer>}`.
    - The others case, with others `['Me#EUW','Zed#NA1']` and the same split without others.
    - An empty red team; both teams empty.
  - `teamLines.unknownPlayer`: `{<lang>: t('unknownPlayer')}`.
  - `teamLines.sign`: `[{lines, puuid, partyId, randoms, signed|null}]`.
    - Two zh-Hans lines; two en lines.
    - Refusals: partyId `''`, puuid `null`, a line `hello`.
  - `time.parse`: `[{text, ms|null}]` from `Date.parse`, with `NaN` written as null.
    - Only forms that do not depend on the time zone: `2026-12-10T08:00:00.123Z`, `…00.123456Z`, `…00Z`, `…00.1+02:00`, `…00-05:00`, `2026-12-10`, `x`, an empty string, `2026-13-01T00:00:00Z`.

- [ ] **Step 1: Write the generator** with the `postCode`, `teamLines` and `time` sections, then run it. Command: `node tools/interop/make-vectors.mjs ../room-shuffle tests/fixtures/interop/lobby-buddy-vectors.json`. Expected output: `wrote tests/fixtures/interop/lobby-buddy-vectors.json (plugin 1.5.3)`. Run it a second time; `git diff --exit-code` on the file after `git add` shows no change.
- [ ] **Step 2: Write the failing tests.** `InteropVectors.Section(string name) -> JsonNode` reads `tests/fixtures/interop/lobby-buddy-vectors.json` through `TestPaths.Fixtures`. Map the language codes `en`/`zh-Hans`/`zh-Hant`/`ko` to `Lang`. Tests:
  - `Vectors_come_from_plugin_1_5_3`
  - `Sha256_matches_the_plugin`
  - `Nonce_matches_the_plugin`
  - `SignLine_matches_the_plugin`: the line is equal, or both are null.
  - `VerifyLine_matches_the_plugin`: ok, reason, text, nonce and team are all equal.
  - `Parse_matches_the_plugin`
  - `Format_matches_the_plugin_in_every_language`
  - `UnknownPlayer_matches_the_plugin`
  - `Sign_matches_the_plugin`
  - `JsText_trim_keeps_U0085_and_removes_the_BOM`: `Trim("\uFEFFa\u0085")` is `"a\u0085"`.
  - `ParseTimeMs_matches_the_plugin`: the `time.parse` vectors. Among them, `"2026-12-10T08:00:00.123456Z"` gives 1796889600123 and `"x"` gives null; null input also gives null.
- [ ] **Step 3: Run them.** Run `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*PostCode*"`, then `"*TeamLines*"`. Expected: the build fails, because the types are missing.
- [ ] **Step 4: Implement** the five source files.
- [ ] **Step 5: Run them.** Expected: they pass. Then run all Core tests.
- [ ] **Step 6: Commit** with the message `feat: post code and team lines, byte-compatible with the plugin`.

### Task 4: Team posts and the shuffle lock

**Files:**
- Create in `src/LobbyBuddy.Core/Lobby/`: `TeamPosts.cs`, `ShuffleLock.cs`.
- Modify: `tools/interop/make-vectors.mjs`, adding the sections `teamPosts` and `shuffleLock`, then regenerate.
- Test: `tests/.../Lobby/TeamPostsTests.cs`, `ShuffleLockTests.cs`.

**Interfaces:**
- Consumes Task 3: `PostCode`, `TeamLines`, `TeamLine`, `Side`, `Spot`, `JsText`.
- Produces:

```csharp
public sealed record ChatMessage(string? Id, string? Body, string? FromPuuid, string? Timestamp)
{ public static ChatMessage FromJson(JsonNode? node); }      // id: a string as is, a number as invariant integer text
public sealed record TeamPost(TeamLine Line, string Sender, string Nonce);
public sealed record TeamPlan(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2);   // Team1 = blue
public sealed record PlanRead(TeamPlan Plan, string Sender);
public sealed record Assignment(Side Team, long AtMs);
public enum Move { Arrived, Team1, Team2, Spectator, Wait }

public static class TeamPosts
{
    public const int AttemptGapMs = 1500;
    public static TeamPost? TeamPostOf(ChatMessage? message, string? partyId);
    public static PlanRead? NewestPlan(IEnumerable<ChatMessage>? messages, string? partyId);
    public static ChatMessage? NewestIgnoredLine(IEnumerable<ChatMessage>? messages, string? partyId);
    public static Assignment? LatestAssignment(IEnumerable<ChatMessage>? messages, IReadOnlyCollection<string> myLabels, long sinceMs, string? partyId);
    public static Move NextMove(Spot spot, Side target, int blue, int red, int spectators, int teamSize, int spectatorSeats);
    public static bool ShouldAttempt(long? lastAttemptMs, long nowMs);
    public static string MessageKey(ChatMessage message);          // "id:<id>", else "<timestamp>|<body>"
    public static bool IsConversationMessageUri(string uri, string conversationId);
    public static string MovePath(Move move);                       // "/lol-lobby/v2/lobby/team/TEAM1" | TEAM2 | SPECTATOR
}

public sealed class ShuffleLock(TimeProvider time)
{
    public const int LockMs = 20000;
    public static long PostStart(long firstSeenMs, long? timestampMs, bool live);
    public static int Remaining(long lockedUntilMs, long nowMs);
    public void PostedAt(long startMs);        // never moves the lock earlier; ignores a start already 20 s old
    public int Remaining();
    public bool Locked { get; }
    public void Clear();
    public event Action? Changed;              // when a lock starts or is cleared (the window redraws the countdown)
}
```

**Port rules:**
- Port line by line:
  - from `autoswitch.js`: `teamPostOf`, `newestPlan` (behind `planFrom`), `newestIgnoredLine`, `latestAssignment`, `nextMove`, `shouldAttempt`, `messageKey`, `isConversationMessageUri`;
  - from `shuffle-lock.js`: `postStart`, `lockRemaining`, and the factory's `postedAt` and `clear`.
- A message without a parsable time is skipped where the JS skips it. Time ties resolve by input order exactly as in the JS.
- `IsConversationMessageUri`:
  - It first compares the raw uri. Then it compares both sides decoded with `Uri.UnescapeDataString`.
  - When `decodeURIComponent` would throw on a malformed escape (for example `%E0%A4%A`), it uses the raw text, as the JS catch does.
- The plugin does not export `newestPlan`, `messageKey` or `isConversationMessageUri`:
  - The vectors pin the plan content through `planFrom`.
  - Plain unit tests pin the sender, the message key and the uri match.

**Vector sections:**
- `teamPosts.scenarios`: `[{name, partyId, messages:[{id, body, fromPuuid, timestamp}], posts:[per message null|{team, names, sender, nonce}], plan:null|{team1, team2}, ignoredIndex:null|n, assignments:[{labels, since, result:null|{team, at}}]}]`.
  - `plan` comes from `planFrom`.
  - `ignoredIndex` is the position of the message `newestIgnoredLine` returns.
  - Messages are built with the plugin's `signLine`, `formatChatMessages` and `signTeamLines`.
  - Timestamps are ISO `Z` strings from `2026-12-10T08:00:00.000Z` on.
  - Scenarios:
    - same-send pairing;
    - a newer send from another player wins;
    - same sender, different nonce: not paired;
    - different sender, same nonce: not paired;
    - a hand-typed line newest, so it is ignored;
    - a line signed for another party;
    - a label that disagrees with the signed team;
    - an edited name, which is also the newest ignored line;
    - an invalid timestamp;
    - two posts with equal timestamps;
    - the old forms `【一队 均分53】Ann、Bob#NA1`;
    - one send mixing an en line and a ko line;
    - an unsigned line older than a valid post, so nothing is ignored;
    - assignments with labels `["Ann","Ann#NA1"]` against plans holding `Ann`, `Ann#NA1` and `Ann#KR1`, with `since` values 0, the post's time and later.
- `teamPosts.nextMove`: `[{spot, target, counts:{blue,red,spectators}, teamSize, spectatorSeats, move}]`.
  - It covers every branch: arrived, a free target, a full target with spectator room, a full target from the spectators, and no spectator seats.
- `shuffleLock.postStart` and `shuffleLock.remaining`: case lists. Include 0, exact boundaries, 1 ms left and 19 001 ms left.
- `shuffleLock.sequences`: `[{ops:[{now, op:'postedAt'|'clear', start?}], remaining:[...after each op]}]`.
  - The plugin's `createShuffleLock` runs with an injected `now` and no-op ticks.

- [ ] **Step 1: Add the two sections to the generator and regenerate.** Expected: only the new sections appear in `git diff`.
- [ ] **Step 2: Write the failing tests:**
  - `TeamPostOf_matches_the_plugin`
  - `NewestPlan_matches_the_plugin`: plan content.
  - `NewestPlan_names_the_sender_of_the_newest_post`, including the equal-timestamp case, where the later message wins.
  - `NewestIgnoredLine_matches_the_plugin`
  - `LatestAssignment_matches_the_plugin`
  - `NextMove_matches_the_plugin`
  - `ShouldAttempt_keeps_1_5_s_between_attempts`
  - `Conversation_uri_matches_raw_and_percent_encoded_ids`: a raw `@` id, `%40` encoded, another conversation, a malformed escape.
  - `MessageKey_uses_the_id_else_time_and_body`. The key stays inside the app, so it need not match the plugin byte for byte.
  - `ChatMessage_reads_string_and_number_ids`
  - `PostStart_and_Remaining_match_the_plugin`
  - `Lock_sequences_match_the_plugin`: with `FakeTimeProvider`.
  - `Lock_raises_changed_on_start_and_clear_only`
- [ ] **Step 3: Run** `--filter-class "*TeamPosts*"` and `"*ShuffleLock*"`. Expected: build fails.
- [ ] **Step 4: Implement.**
- [ ] **Step 5: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 6: Commit** with the message `feat: team posts and shuffle lock ported from the plugin`.

### Task 5: Teams: balance, variety, rating and roster

**Files:**
- Create in `src/LobbyBuddy.Core/Lobby/`: `Balance.cs`, `Variety.cs`, `Rating.cs`, `Roster.cs`.
- Modify the generator, adding the sections `teams`, `rating` and `roster`, then regenerate.
- Test: `tests/.../Lobby/TeamsTests.cs`, `RatingTests.cs`, `RosterTests.cs`.

**Interfaces:**
- Consumes Task 3: `Side`, `Spot`, `TeamLines.ShortName`, `TeamPlan` (from Task 4).
- Produces:

```csharp
public sealed record Seats(int BotsBlue = 0, int BotsRed = 0, int TeamSize = 0);     // TeamSize 0 = no limit (JS teamSize || Infinity)
public static class Balance
{
    public static IReadOnlyList<int> BlueCountOptions(int humans, Seats seats);
    public static IReadOnlyList<int[]> Combinations(int size, int count);
}
public sealed record PastGame(long At, IReadOnlyList<IReadOnlyList<string>> Teams);   // Teams[0] = team 100
public sealed record Split(IReadOnlyList<string> Blue, IReadOnlyList<string> Red, double Gap, double Repeat);
public static class Variety
{
    public const int RecentCustomGames = 2;
    public static string PairKey(string a, string b);                       // ordinal order
    public static IReadOnlyDictionary<string, double> PairWeights(IEnumerable<PastGame>? games, double decay = 0.7);
    public static double RepeatCost(IReadOnlyList<string> blue, IReadOnlyList<string> red, IReadOnlyDictionary<string, double> weights);
    public static IReadOnlyList<PastGame> WithSentSplits(IEnumerable<PastGame>? games, IEnumerable<PastGame>? sent, int limit = RecentCustomGames);
    public static Split VariedSplit(IReadOnlyList<string> ids, Func<string, double> ratingOf, IReadOnlyDictionary<string, double>? weights,
        Func<double> random, Seats seats, bool balance = true, double tolerance = 10);
}
public sealed record GameScore(double Score, string Dropped);
public sealed record RatingResult(double Rating, int Count);
public static class Rating
{
    public const string MayhemMode = "KIWI", MatchedType = "MATCHED_GAME";
    public const int RatingGames = 50, HalfLifeGames = 20, MinGames = 5;
    public const double Neutral = 50;
    public static GameScore? Score(JsonObject game, string puuid);
    public static RatingResult PlayerRating(IEnumerable<JsonObject>? games, string puuid);
}
public sealed record Member(string Puuid, long? SummonerId, Spot Spot, string FallbackName);
public sealed record Roster(string? LobbyKey, IReadOnlyList<Member> Players, IReadOnlyList<Member> Spectators, int BotsBlue, int BotsRed, int TeamSize)
{
    public static Roster? Read(JsonNode? lobby);          // null unless gameConfig.isCustom is true; TeamSize = maxTeamSize or 5
    public static string? LocalPuuid(JsonNode? lobby);    // lobby.localMember.puuid
    public IEnumerable<Member> All { get; }               // Players then Spectators
}
public sealed record SplitRef(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2, bool ByName);   // puuids, or names as posted
public sealed record Misplaced(string Puuid, string Name, Side Team, Spot From);
public static class Placement
{
    public static string DisplayName(string? gameName, string? tagLine, string? fallback, string unknown);
    public static bool Outdated(Roster roster, IReadOnlyList<string> blue, IReadOnlyList<string> red);   // comparePlacement(...).outdated
    public static IReadOnlyList<Misplaced> PendingMoves(SplitRef? split, Roster? roster, Func<string, string> nameOf);
    public static string Label(string puuid, Roster roster, Func<string, string> nameOf);   // short unless two members share it
}
```

**Port rules:**
- `balance.js` (`blueCountOptions`, `combinations`), `variety.js` (all of it), `rating.js` (`itemScore`, `gameWeights`, `gameScore`, `playerRating`'s `rating` and `count` only), and from `index.js`: `readRoster`, `displayName`, `comparePlacement`'s `outdated`, and `matchMisplaced`/`pendingMoves`.
- KDA, champions, mates and the item averages are not ported: nothing displays them.
- JS truthiness on JSON values (`IsTruthy`):
  - null or absent: false;
  - bool: its value;
  - number: true unless 0 or NaN;
  - string: true unless empty;
  - object or array: true.
- A figure is "finite" only when it is a JSON number.
- Candidate enumeration order, the single `random()` call and every sum follow the JS order. `decay ** k` becomes `Math.Pow(decay, k)`.

**Vector sections:**
- `teams.blueCountOptions`: humans 0–10 × blue bots 0–2 × red bots 0–2 × teamSize 5 or null.
- `teams.pairWeights`, `teams.repeatCost`, `teams.withSentSplits`: cases from `variety.test.js`.
- `teams.variedSplit`: `[{ids, ratings, games, sent, randoms:[r], seats, balance, tolerance, split:{blue, red, gap, repeat}}]`. Cases:
  - 10 players rated 30–75, with r of 0, 0.5 and 0.999;
  - 6 equal players with 2 past games;
  - 8 humans and 2 red bots, teamSize 5;
  - 5 humans (odd);
  - balance false with history;
  - no players.
- `rating.games`: synthetic SGP-shaped games from a seeded LCG (`s = (s * 1103515245 + 12345) % 2**31`).
  - 3 players × 60 games each, mixing:
    - mode `KIWI`/`ARAM` and type `MATCHED_GAME`/`CUSTOM_GAME`;
    - durations 200/900 and the surrender flags;
    - figures left out, and teams without kills.
  - Expected: `playerRating(...).rating` and `.count`, and `gameScore` (`score`, `dropped`, or null) for each player's first 10 games.
- `roster.read`: lobby JSONs, mapped to `readRoster` output (or null).
  - Cases: a custom lobby with bots and spectators, a matchmade lobby, `maxTeamSize` absent.
- `roster.outdated`: `comparePlacement` cases.
- `roster.pendingMoves`: `[{lobby, names:{puuid:full}, split:{blue,red}|{team1,team2}, moves:[{name, team}]}]`.
  - Cases:
    - full names;
    - unique short names;
    - an ambiguous short name with `Me#NA1` and `Me#EUW` in the lobby;
    - an unknown name;
    - a spectator to move;
    - a puuid split.

- [ ] **Step 1: Add the sections and regenerate.**
- [ ] **Step 2: Write the failing tests:**
  - `BlueCountOptions_match_the_plugin`
  - `Pair_weights_repeat_cost_and_sent_splits_match_the_plugin`
  - `VariedSplit_matches_the_plugin`: blue and red are equal; gap and repeat match within 1e-9.
  - `Rating_matches_the_plugin`: within 1e-9.
  - `GameScore_matches_the_plugin`
  - `Roster_read_matches_the_plugin`
  - `Outdated_matches_the_plugin`
  - `PendingMoves_match_the_plugin`
  - `DisplayName_uses_name_and_tag_else_fallback_else_unknown`
- [ ] **Step 3: Run** `--filter-class "*Teams*"`, `"*Rating*"` and `"*Roster*"`. Expected: build fails.
- [ ] **Step 4: Implement.**
- [ ] **Step 5: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 6: Commit** with the message `feat: balance, variety, rating and roster ported from the plugin`.

### Task 6: LCU access and the client link (WebSocket with polling fallback)

**Choice:**
- Client events come from the LCU WebSocket, with polling as the fallback.
- The existing code does not poll the LCU for lobby, chat, ready-check or champion-select state. It only connects every 5 minutes to read the client's language and augment table. So it cannot serve these tools.
- The socket subscribes to one `OnJsonApiEvent_<path>` event per watched path. That is the path-filtered form of `OnJsonApiEvent`, and it also delivers events for deeper paths, which the chat needs.

**Files:**
- Create in `src/LobbyBuddy.Core/Lcu/`: `LcuApi.cs`, `LcuPaths.cs`, `LcuEvents.cs`, `ClientLink.cs`.
- Create in `src/LobbyBuddy.Windows/League/`: `LcuSocket.cs`, `LcuConnector.cs`.
- Modify: `src/LobbyBuddy.Windows/League/LcuClient.cs`.
- Test:
  - `tests/LobbyBuddy.Core.Tests/Lcu/FakeLcu.cs`, the shared fake used by Tasks 7–11.
  - `tests/LobbyBuddy.Core.Tests/Lcu/ClientLinkTests.cs`, `WampTests.cs`.
  - `tests/LobbyBuddy.Windows.Tests/LcuSocketTests.cs`, and additions to `LeagueTests.cs`.

**Interfaces:**
- Produces in `LobbyBuddy.Core.Lcu`:

```csharp
public interface ILcuApi { Task<LcuResponse> SendAsync(HttpMethod method, string path, string? jsonBody, CancellationToken ct); }
public sealed record LcuResponse(int Status, byte[] Body)
{ public bool Ok { get; } public string Text { get; } public JsonNode? Json(); }        // Json: null when empty or not JSON
public static class LcuApiExtensions
{
    public static Task<JsonNode?> GetJsonAsync(this ILcuApi api, string path, CancellationToken ct);      // null unless 2xx JSON
    public static Task<LcuResponse> PostAsync(this ILcuApi api, string path, CancellationToken ct, string? jsonBody = null);
}
public static class LcuPaths
{
    public const string Phase = "/lol-gameflow/v1/gameflow-phase", Lobby = "/lol-lobby/v2/lobby",
        Conversations = "/lol-chat/v1/conversations", CurrentSummoner = "/lol-summoner/v1/current-summoner",
        ReadyCheck = "/lol-matchmaking/v1/ready-check", ChampSelectSession = "/lol-champ-select/v1/session",
        ChampionSummary = "/lol-game-data/assets/v1/champion-summary.json", EntitlementsToken = "/entitlements/v1/token",
        PlayerPreferences = "/lol-platform-config/v1/namespaces/PlayerPreferences", ChatPoll = "lobbybuddy:chat-poll";
    public static string SummonerByPuuid(string puuid);   // /lol-summoner/v2/summoners/puuid/<puuid>
    public static string Messages(string conversationId); // /lol-chat/v1/conversations/<id>/messages (id as is, like the plugin)
    public static string BenchSwap(int championId);       // /lol-champ-select/v1/session/bench/swap/<id>
    public static string ChampionIcon(int championId);    // /lol-game-data/assets/v1/champion-icons/<id>.png
    public static string MatchList(string puuid);         // /lol-match-history/v1/products/lol/<puuid>/matches?begIndex=0&endIndex=99
    public static string MatchGame(long gameId);          // /lol-match-history/v1/games/<id>
    public static readonly IReadOnlyList<string> Watched; // Phase, Lobby, ReadyCheck, ChampSelectSession, Conversations
    public static readonly IReadOnlyList<string> Polled;  // Phase, Lobby, ReadyCheck, ChampSelectSession
}
public sealed record LcuEvent(string Uri, string EventType, JsonNode? Data);   // "Create" | "Update" | "Delete"
public static class Wamp
{
    public static string EventName(string path);     // "/lol-lobby/v2/lobby" -> "OnJsonApiEvent_lol-lobby_v2_lobby"
    public static string Subscribe(string eventName); // [5,"<eventName>"]
    public static LcuEvent? TryParse(string frame);   // [8,"<name>",{"data":..,"eventType":..,"uri":..}], else null
}
public interface ILcuEventSocket
{   // Subscribes, reports events until the socket closes (returns) or fails (throws).
    Task RunAsync(IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct);
}
public sealed class LcuConnection(ILcuApi api, Func<ILcuEventSocket> openSocket, IDisposable? owner = null) : IDisposable
{ public ILcuApi Api { get; } public ILcuEventSocket OpenSocket(); }
public enum LinkState { Disconnected, Socket, Polling }
public sealed class ClientLink(Func<CancellationToken, Task<LcuConnection?>> connect, TimeProvider time,
    SynchronizationContext? context = null, Action<string>? log = null)
{
    public static readonly TimeSpan ScanInterval = TimeSpan.FromSeconds(3), PollInterval = TimeSpan.FromSeconds(1),
        SocketRetry = TimeSpan.FromSeconds(30);
    public LinkState State { get; }
    public event Action<LcuEvent>? EventReceived;
    public event Action<LinkState, ILcuApi?>? StateChanged;
    public Task RunAsync(CancellationToken ct);
}
```

- Produces in `LobbyBuddy.Windows.League`:
  - `LcuClient : ILcuApi`:
    - `SendAsync` sends a JSON body as UTF-8 `application/json`, with a 15 s linked timeout.
    - It returns non-2xx statuses rather than throwing, and throws only on transport failure.
    - It keeps the port and token in private fields.
  - `ILcuEventSocket LcuClient.CreateEventSocket()`.
  - `LcuSocket(int port, string token) : ILcuEventSocket`:
    - connects to `wss://127.0.0.1:<port>/` with subprotocol `wamp` and `Authorization: Basic base64("riot:" + token)`;
    - accepts certificate errors for this connection only, which only ever goes to 127.0.0.1.
  - `internal static Task LcuSocket.PumpAsync(WebSocket socket, IReadOnlyList<string> eventNames, Func<LcuEvent, Task> onEvent, CancellationToken ct)`: sends one subscribe frame per name, reassembles text frames until `EndOfMessage`, and returns on a close frame.
  - `LcuConnector.ConnectAsync(CancellationToken ct) -> Task<LcuConnection?>`:
    - Returns null at once while no `LeagueClientUx` process runs.
    - Otherwise runs `LcuClient.Connect()` on a worker, bounded by 15 s. A late result is disposed, as in `GameLoop.LoadClientInfoAsync`.

**Link algorithm:**
1. **Disconnected:** call `connect` every `ScanInterval`. Raise `StateChanged(Disconnected, null)` once per change.
2. **Connected:** GET each path in `Polled`.
   - A 2xx answer raises `Update` with its JSON. A 404 raises `Delete` with null.
   - Then open the socket.
3. **Socket open:** raise `Socket`. When `RunAsync` returns or throws, check that the client is alive with a GET of `Phase`. A transport failure or timeout means the client is gone.
4. **Alive, no socket:** raise `Polling`.
   - Every `PollInterval`, GET the `Polled` paths. Raise an event only when the status or body text changed since the last read.
   - While the last phase is `"Lobby"`, also raise `LcuEvent(LcuPaths.ChatPoll, "Update", null)` each tick.
   - After `SocketRetry`, try the socket again (step 3).
5. **Gone:** dispose the connection, raise `Disconnected`, and go back to step 1.
6. **Delivery:** every event and state goes through `context.Post`, in order, or inline when the context is null.
7. **Log lines**, one per state change:
   - `client link: socket`
   - `client link: polling (socket: <ExceptionType>)`
   - `client link: client closed`
   - `client link: waiting for the League client` (once at start)

**`FakeLcu` (test helper):**
- Implements `ILcuApi`.
- `Route(HttpMethod method, string path, Func<string?, Task<LcuResponse>> respond)`, plus shortcuts `Get(path, object? json, int status = 200)` and `Post(path, int status = 204, string body = "")`.
- An unrouted request answers 404.
- `Down = true` makes every call throw `HttpRequestException`.
- `Calls` is a locked list of `(HttpMethod Method, string Path, string? Body)`.
- `Json(object)` serializes with `System.Text.Json`.
- The same file holds `FakeEventSocket : ILcuEventSocket`:
  - `Send(LcuEvent e)` delivers an event while `RunAsync` runs.
  - `Close()` makes `RunAsync` return; `Fail()` makes it throw `WebSocketException`.
  - `Subscribed` records the event names it was given.
  - `Opened` counts the sockets opened.

- [ ] **Step 1: Write the failing tests:**
  - `Wamp_names_and_parses_events`
    - `EventName("/lol-lobby/v2/lobby")` is `OnJsonApiEvent_lol-lobby_v2_lobby`.
    - `Subscribe` gives `[5,"OnJsonApiEvent_lol-lobby_v2_lobby"]`.
    - An opcode-8 frame parses.
    - Opcode 0 frames, malformed JSON and a missing `uri` give null.
  - `Link_reads_a_snapshot_then_follows_the_socket`: snapshot events in `Polled` order, then the fake socket's events, then state `Socket`.
  - `Link_polls_every_second_when_the_socket_fails_and_raises_only_changes`
  - `Link_polls_the_lobby_chat_only_in_the_lobby_phase`
  - `Link_retries_the_socket_after_30_s_and_stops_polling`
  - `Link_reports_disconnected_when_the_client_stops_answering_and_connects_again`
  - `Link_posts_events_to_the_context_in_order`: a recording `SynchronizationContext`.
  - Windows tests:
    - `Lcu_send_returns_status_and_body_with_basic_auth`
    - `Lcu_client_text_never_contains_the_token`
    - `Socket_pump_subscribes_and_reports_events_until_close`: client and server `WebSocket.CreateFromStream` over a duplex `NamedPipeServerStream`/`NamedPipeClientStream` pair. No TCP is used.
- [ ] **Step 2: Run** `--filter-class "*ClientLink*"` and `"*Wamp*"` (Core), then `"*LcuSocket*"` and `"*League*"` (Windows). Expected: build fails.
- [ ] **Step 3: Implement.** In tests, wait on `Task.Delay(..., time, ct)` by advancing `FakeTimeProvider`. A test helper may await a condition with a real 5 s limit.
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: LCU link over the client's WebSocket, with polling fallback`.

### Task 7: Match history and ratings

**Files:**
- Create in `src/LobbyBuddy.Core/Lobby/`: `MatchHistory.cs`, `RatingBook.cs`.
- Modify the generator, adding the section `history` (`sgpBase`, `fromClientGame`), then regenerate.
- Test: `tests/.../Lobby/MatchHistoryTests.cs`, `RatingBookTests.cs`.

**Interfaces:**
- Consumes:
  - `ILcuApi`, `LcuPaths`, `FakeLcu` (Task 6);
  - `Rating`, `PastGame`, `Variety.RecentCustomGames` (Task 5);
  - `AppInfo.UserAgent` (Task 2).
- Produces:

```csharp
public sealed record MayhemGames(IReadOnlyList<JsonObject> Games, string Source);   // "sgp" | "client"
public sealed class MatchHistory(ILcuApi lcu, HttpMessageHandler? sgpHandler = null, TimeProvider? time = null) : IDisposable
{
    public const int PageSize = 50, MaxHistoryGames = 1000, ClientListEnd = 99, DetailConcurrency = 4, MaxCachedGames = 1000;
    public static readonly TimeSpan MaxAge = TimeSpan.FromDays(60), TeamsTtl = TimeSpan.FromMinutes(5), RequestTimeout = TimeSpan.FromSeconds(15);
    public static string? SgpBaseFrom(string? endpoint);
    public static JsonObject FromClientGame(JsonObject game);       // a field absent in the input is absent in the output
    public static string ReasonOf(Exception e, string? secret);     // token -> <token>, URLs -> <url>, "Bearer x" -> "Bearer <token>", max 200 chars
    public Task<MayhemGames> FetchMayhemGamesAsync(string puuid, CancellationToken ct);
    public Task<IReadOnlyList<PastGame>> RecentCustomTeamsAsync(string puuid, CancellationToken ct);   // [] on failure, not cached
}
public enum RatingState { Loading, Ready, Failed }
public sealed record RatingEntry(RatingState State, double? Rating, string? Source);
public sealed class RatingBook(MatchHistory history, TimeProvider time, Action<string>? log = null)
{
    public static readonly TimeSpan Ttl = TimeSpan.FromMinutes(30);
    public const int Concurrency = 4;
    public Task LoadAsync(IEnumerable<string> puuids, Action? onChange, CancellationToken ct);   // onChange after each player
    public RatingEntry? Get(string puuid);
}
```

**Port rules (`history.js`):**
- SGP first:
  - Read the token from `/entitlements/v1/token` (`accessToken`) and the base from `PlayerPreferences.ServiceEndpoint`.
  - Read pages until 50 rated games, a game older than 60 days, a short page, or 1000 games.
- On any failure, use the client's history instead:
  - the list from `MatchList` with `endIndex=99`;
  - rated, recent games only;
  - details from `MatchGame`, at most 4 at once;
  - `FromClientGame` maps `damageDealtToTurrets` to `damageDealtToBuildings`.
- Game details are shared through one cache keyed by game id, holding at most 1000 entries and dropping the oldest. A failed read leaves the cache.
- `RecentCustomTeamsAsync`:
  - the 2 newest `CUSTOM_GAME` entries of the list, newest first;
  - `Teams` holds the puuids of team 100, then team 200;
  - a game whose details fail is skipped, and a game with fewer than 2 players is dropped;
  - results are cached 5 min per puuid.
- `RatingBook`:
  - A `Ready` entry is reused until `Ttl`. A `Failed` entry is loaded again on the next `LoadAsync`.
  - While loading, `Get` returns `Loading`, or keeps the old `Ready` value.
- Token handling:
  - The token stays in a local variable and is set per request.
  - The SGP `HttpClient` has a 15 s timeout, the User-Agent and `Accept: application/json`.
  - Errors pass through `ReasonOf(e, token)` before they reach a log line or an exception.
- Caches are guarded by a lock, because tests call from the thread pool.
- Log lines contain no puuids:
  - `ratings: match server not used (<reason>), reading client history`
  - `ratings: a player failed (<reason>)`

- [ ] **Step 1: Add the `history` section.**
  - `sgpBase`: `https://player-preferences-usw2.pp.sgp.pvp.net`, the same with `/`, upper case, `http://…`, another host, null, empty.
  - `fromClientGame`: two client-API games, one missing some stats.
  - Regenerate.
- [ ] **Step 2: Write the failing tests:**
  - `SgpBase_matches_the_plugin`
  - `FromClientGame_matches_the_plugin`: `JsonNode.DeepEquals`.
  - `Fetch_stops_at_50_mayhem_games_and_sends_the_bearer_header`
  - `Fetch_reads_further_pages_until_50_matchmade_games_at_most_1000_back`
  - `Fetch_stops_at_a_game_older_than_60_days`
  - `Custom_mayhem_games_do_not_count`
  - `Sgp_failure_falls_back_to_client_history_with_at_most_4_detail_requests`
  - `Missing_sgp_base_falls_back_to_client_history`
  - `Token_never_appears_in_errors_or_log_lines`: the fake SGP handler throws an `HttpRequestException` whose message holds the token and the URL.
  - `Ratings_reuse_ready_entries_until_the_ttl_and_retry_failed_ones`
  - `Ratings_load_at_most_4_players_at_once_and_report_each`
  - `A_game_shared_by_two_players_is_read_once`
  - `Recent_custom_teams_keep_the_two_newest_and_cache_for_5_minutes`
  - `Recent_custom_teams_return_empty_on_failure_and_retry_next_time`
- [ ] **Step 3: Run** `--filter-class "*MatchHistory*"` and `"*RatingBook*"`. Expected: build fails.
- [ ] **Step 4: Implement.**
- [ ] **Step 5: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 6: Commit** with the message `feat: Mayhem ratings from Riot match history, client history as fallback`.

### Task 8: Auto switch

**Files:**
- Create: `src/LobbyBuddy.Core/Lobby/AutoSwitch.cs`.
- Modify: `src/LobbyBuddy.Core/LobbyBuddy.Core.csproj`, adding `<InternalsVisibleTo Include="LobbyBuddy.Core.Tests" />`.
- Test: `tests/.../Lobby/AutoSwitchTests.cs`.

**Interfaces:**
- Consumes:
  - `TeamPosts`, `ChatMessage`, `TeamPlan`, `PlanRead`, `Move`, `ShuffleLock.PostStart` (Task 4);
  - `Roster` (Task 5);
  - `ILcuApi`, `LcuPaths` (Task 6).
- Produces:

```csharp
public enum AutoStatus { MovedBlue, MovedRed, Waiting, Failed }
public sealed record PlanState(string? LobbyKey, TeamPlan Plan, string? Sender);
public sealed class AutoSwitch(ILcuApi lcu, TimeProvider time, Action<string>? log = null)
{
    public AutoStatus? Status { get; }
    public event Action<AutoStatus?>? StatusChanged;
    public event Action<PlanState?>? PlanChanged;     // only when the plan's content changes
    public event Action<long>? TeamPostSeen;         // PostStart(ms) of each newly seen verified post
    public event Action<bool, string?>? IgnoredChanged;
    public void SetEnabled(bool on);
    public Task OnLobbyAsync(Roster? roster, JsonNode? lobby);
    public Task ReadPlanAsync();
    public Task OnChatEventAsync(string uri);
    internal Task? RetryTask { get; }                // the pending held-back attempt, for tests
}
```

**Port rules:** port `createAutoSwitch` exactly. That covers:
- the generation counter, the refresh sequence and busy/dirty;
- one retry for a move held back by the 1.5 s gap: `await Task.Delay(rest, time, cts.Token)`, dropped on `SetEnabled` or a lobby change;
- the conversation id, read from `Conversations` (type `customGame`) and cached per lobby, never across a lobby change;
- labels `gameName` and `gameName#tagLine` from `CurrentSummoner`, cached;
- `since = max(enabledAt, enteredAt, armedAt)`;
- move outcomes:
  - a 2xx move sets `Moved*`, or `Waiting` after a move to the spectators;
  - `400` with a body containing `TEAM_SIZE_LIMIT` gives `Waiting`;
  - any other failure gives `Failed`;
- arrival releases the target;
- seen posts and "chat already read" reset per lobby; the first read is history (`live` false).
- Log lines: `auto switch: moved to TEAM1|TEAM2|SPECTATOR`, `auto switch: move failed (<status>)`.

- [ ] **Step 1: Write the failing tests.** Port each scenario, with its inputs and assertions, from the `autoswitch.test.js` or `shuffle-lock.test.js` test of the same meaning:
  - `A_red_line_for_me_posts_one_TEAM2_move_and_reports_it_after_the_lobby_confirms`
  - `A_full_side_answers_TEAM_SIZE_LIMIT_and_sets_waiting`
  - `Other_post_errors_set_failed`
  - `A_full_target_sends_the_player_to_spectators_then_to_the_team_when_a_seat_frees`
  - `Bots_count_toward_a_side`
  - `Two_lobby_updates_within_1_5_s_make_one_POST`
  - `Switch_off_sends_nothing_and_clears_the_status`
  - `Messages_from_before_the_switch_was_turned_on_or_the_lobby_was_entered_are_ignored`
  - `Other_uris_are_ignored_and_a_lobby_change_clears_the_target`
  - `A_lobby_update_during_the_POST_still_confirms_the_move`
  - `Out_of_order_chat_reads_do_not_flip_the_target_back`
  - `A_read_finishing_after_the_switch_was_turned_off_and_on_is_discarded`
  - `A_conversation_lookup_that_crosses_a_lobby_change_is_not_cached`
  - `A_POST_finishing_after_a_lobby_change_leaves_no_note`
  - `A_seat_that_frees_inside_the_gap_is_taken_once_the_gap_has_passed`
  - `A_pending_retry_is_dropped_when_the_switch_is_turned_off_or_the_lobby_changes`
  - `After_arriving_the_players_own_move_back_is_left_alone_until_a_new_line`
  - `A_percent_encoded_chat_uri_still_matches_the_lobby_conversation`
  - `A_lobby_that_allows_no_spectators_waits_for_a_seat`
  - `The_plan_is_read_with_auto_switch_off_kept_per_lobby_and_cleared_on_a_lobby_change`
  - `The_ignored_line_flag_appears_and_goes_with_a_verified_post`
  - `A_newer_post_from_another_player_replaces_the_plan_and_names_its_sender`
  - `History_posts_lock_from_their_own_time_live_posts_from_first_sight`: a 5 s old post gives 15 s, a 30 s old one nothing, an unsigned line nothing.
- [ ] **Step 2: Run** `--filter-class "*AutoSwitch*"`. Expected: build fails.
- [ ] **Step 3: Implement.** Interleaving tests hold a `FakeLcu` response on a `TaskCompletionSource`.
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: auto switch ported from the plugin`.

### Task 9: Ready check, bench and champion names

**Files:**
- Create in `src/LobbyBuddy.Core/Lobby/`: `ReadyCheckTool.cs`, `BenchTool.cs`, `ChampionCatalog.cs`.
- Test: `tests/.../Lobby/ReadyCheckToolTests.cs`, `BenchToolTests.cs`.

**Interfaces:**
- Consumes `ILcuApi`, `LcuPaths` and `FakeLcu` (Task 6). `InternalsVisibleTo` was added in Task 8.
- Produces:

```csharp
public sealed record ReadyState(bool Active, string PlayerResponse, bool AutoAcceptPending);
public sealed class ReadyCheckTool(ILcuApi lcu, TimeProvider time, Func<double> random, Func<bool> autoAccept, Action<string>? log = null)
{
    public static int AcceptDelayMs(Func<double> random);      // 1000 + floor(random() * 2000)
    public ReadyState State { get; }
    public event Action? Changed;
    public void OnPhase(string? phase);
    public void OnReadyCheck(JsonNode? data);                  // playerResponse: "None" | "Accepted" | "Declined"
    public void SettingChanged();                              // auto accept turned on during a ready check arms it
    public Task<bool> DeclineAsync(CancellationToken ct);      // POST .../ready-check/decline; also after accepting; false outside ReadyCheck
    internal Task? AcceptTask { get; }
}
public sealed record BenchState(bool Aram, IReadOnlyList<int> ChampionIds, bool SwapFailed)
{ public static readonly BenchState None; }
public sealed class BenchTool(ILcuApi lcu, Action<string>? log = null)
{
    public static BenchState Read(JsonNode? session);          // Aram = benchEnabled is true; ids from benchChampions[].championId, else benchChampionIds[]
    public BenchState State { get; }
    public event Action? Changed;
    public void OnSession(JsonNode? session);
    public Task<bool> SwapAsync(int championId, CancellationToken ct);   // only for a champion on the bench; POST BenchSwap(id)
}
public sealed class ChampionCatalog(ILcuApi lcu)
{
    public Task LoadAsync(CancellationToken ct);               // champion-summary.json: id -> name, ids > 0
    public IReadOnlyDictionary<int, string> Names { get; }
    public Task<byte[]?> IconAsync(int championId, CancellationToken ct);   // cached bytes of ChampionIcon(id)
}
```

**Port rules (`tools.js`):**
- One accept per ready check. Nothing is armed while one is pending, already done, or paused.
- `Declined` pauses accepting until the phase is `Lobby` or `None`.
- Leaving `ReadyCheck` cancels a pending accept and resets "done" and the response.
- After the delay, the tool accepts only if auto accept is still on, the phase is still `ReadyCheck`, the response is `None`, and it is not paused.
- Log lines: `ready check accepted automatically`, `ready check declined`, `bench swap <championId>` and their failures with the status.
- "ARAM champion select" means a champion-select session with `benchEnabled: true`.

- [ ] **Step 1: Write the failing tests:**
  - `Accept_delay_is_between_1_and_3_s`: random 0 gives 1000; 0.99999 gives 2999.
  - `Auto_accept_posts_once_after_the_delay`
  - `Auto_accept_does_nothing_when_off`
  - `Auto_accept_skips_when_the_player_already_responded`
  - `A_decline_pauses_auto_accept_until_the_lobby`
  - `Leaving_the_ready_check_cancels_the_pending_accept_and_the_next_one_rearms`
  - `Turning_auto_accept_on_during_a_ready_check_arms_it`
  - `Decline_posts_also_after_accepting_and_not_outside_a_ready_check`
  - `Bench_reads_either_field_and_only_when_bench_is_enabled`
  - `Swap_posts_for_a_bench_champion_only_and_flags_a_failure`
  - `Catalog_names_champions_and_reads_each_icon_once`
- [ ] **Step 2: Run** `--filter-class "*ReadyCheck*"` and `"*Bench*"`. Expected: build fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: auto accept, decline after accept and instant bench swap`.

### Task 10: Lobby session (shuffle, preview, confirm, switch prompt)

**Files:**
- Create: `src/LobbyBuddy.Core/Lobby/LobbySession.cs`.
- Test: `tests/.../Lobby/LobbySessionTests.cs`.

**Interfaces:**
- Consumes:
  - Tasks 3–9: `TeamLines`, `PostCode`, `ShuffleLock`, `Variety`, `Seats`, `Roster`, `Placement`, `SplitRef`, `MatchHistory`, `RatingBook`, `AutoSwitch`, `PlanState`, `AutoStatus`, `ILcuApi`, `LcuPaths`;
  - `Settings` (it gains `AutoSwitch` and `SwitchPrompt` in Task 11; until then, pass two `Func<bool>`, see the signature).
- Produces:

```csharp
public sealed record TeamPreview(IReadOnlyList<string> Team1, IReadOnlyList<string> Team2, int History);
public enum SendNote { None, Sent, NoChat, NoSignature, Failed }
public sealed record LobbyState(bool InCustomLobby, TeamPreview? Preview, int LockSeconds, bool Busy, Side? BelongIn,
    bool TeamFull, AutoStatus? Auto, bool IgnoredPost, SendNote Note, string? NoteDetail)
{ public static readonly LobbyState None; }
public sealed class LobbySession(ILcuApi lcu, AutoSwitch autoSwitch, ShuffleLock shuffleLock, RatingBook ratings, MatchHistory history,
    TimeProvider time, Func<double> random, Func<Lang> postLang, Func<bool> autoSwitchOn, Func<bool> promptOn, Action<string>? log = null)
{
    public LobbyState State { get; }                 // LockSeconds read from the lock at each get
    public event Action? Changed;
    public event Action<Side>? Prompt;
    public void OnPhase(string? phase);
    public Task OnLobbyAsync(JsonNode? lobby);
    public Task ShuffleAsync();
    public Task<SendNote> ConfirmAsync();
    public void Cancel();
    public Task<bool> SwitchAsync();
}
```

**Rules** (port of the `index.js` glue: `onLobby`, `shuffleNow`, `doConfirm`, `postSplit`, `postToLobbyChat`, `afterNewPlan`, `reminderSplit`):
- `InCustomLobby`: the roster is not null and the phase is `Lobby` or not known yet.
- `OnLobbyAsync`:
  - Reads the roster and `LocalPuuid`, then calls `autoSwitch.OnLobbyAsync`.
  - On a new `partyId`:
    - clears the lock, the result and the candidate;
    - calls `autoSwitch.ReadPlanAsync()`;
    - loads my custom-team history in the background.
  - On leaving: clears the lock, the result and the candidate.
  - Resolves names once per member through `SummonerByPuuid`, using `Placement.DisplayName` with the fallback name and `TeamLines.UnknownPlayer(postLang())`.
  - Loads ratings when the set of seated humans changes. Each finished rating raises `Changed`.
- `ShuffleAsync`:
  - Refused while locked, shuffling or sending.
  - Waits at most 2.5 s for the history.
  - Computes `Variety.VariedSplit(players, rating or 50, PairWeights(WithSentSplits(history, sent)), random, seats, balance: any seated player has a Ready rating)`.
  - The result is the candidate. `Preview.History` is the number of past games used. Labels come from `Placement.Label`.
- The candidate is dropped when:
  - the seated humans change (`Placement.Outdated`);
  - the user leaves the lobby;
  - `Cancel` is called;
  - a plan arrives whose sender is not me. That also drops the local result, as `afterNewPlan` does. My own post keeps both.
- `ConfirmAsync`:
  - Runs at most once at a time: the `Busy` guard.
  - The candidate becomes the result.
  - Builds the lines with `TeamLines.Format`, where others are the lobby members outside the split.
  - Signs them with my puuid (`CurrentSummoner`) and the `partyId`.
  - Finds the conversation of type `customGame` and posts the lines in order as `{"type":"chat","body":<line>}`, stopping at the first failure.
  - On success:
    - `shuffleLock.PostedAt(now)`;
    - the split is added to the sent splits (newest 10 kept);
    - the candidate is cleared;
    - `Note = Sent`.
  - On failure: `NoChat`, `NoSignature` or `Failed`, with the status code or exception type in `NoteDetail`.
- `BelongIn`:
  - The split is the local result while it is not outdated, else the plan of this lobby (`ByName`).
  - My entry in `Placement.PendingMoves` gives the team, else null.
- `Prompt` is raised once per (lobby, plan content, sender) when all of these hold:
  - a plan arrives, my own post included;
  - `BelongIn` is then non-null;
  - auto switch is off and the prompt setting is on.
- The `BelongIn` line in the window does not depend on the prompt setting. The setting only controls the Windows notification.
- `SwitchAsync`:
  - Posts `MovePath(Team1|Team2)` for `BelongIn`.
  - `400` with `TEAM_SIZE_LIMIT` sets `TeamFull` until the next lobby update.
- AutoSwitch events feed the state:
  - status → `Auto`;
  - ignored → `IgnoredPost`;
  - post seen → `shuffleLock.PostedAt`;
  - plan → the plan, plus the candidate rule above.
- Log lines contain no names:
  - `teams shuffled (<n> players, <k> past games)`
  - `teams posted (<lines> lines)`
  - `team post failed: <note> <detail>`
  - `switch: TEAM1|TEAM2 <status>`

- [ ] **Step 1: Write the failing tests.** Use `FakeLcu` with lobby, chat, summoner and history routes; `FakeTimeProvider`; and a fixed random list.
  - `Shuffle_shows_a_candidate_and_posts_nothing`
  - `Confirm_posts_signed_lines_in_the_app_language_and_locks_for_20_s`: with `ZhHans`, the bodies start with `【一队】1. ` and verify with `PostCode.VerifyLine(body, myPuuid, partyId)`.
  - `Confirm_twice_posts_once`
  - `Shuffle_is_refused_while_locked`
  - `Cancel_drops_the_candidate`
  - `A_member_joining_drops_the_candidate`
  - `A_post_by_someone_else_drops_the_candidate`: the local result goes too, and a Confirm after it posts nothing.
  - `My_own_post_keeps_the_result`
  - `A_valid_post_putting_me_on_the_other_side_sets_belong_in_and_prompts_once`
  - `Belong_in_matches_the_full_name_when_game_names_repeat`: `Me#NA1` and `Me#EUW` are both in the lobby, and the plan names `Me#NA1`.
  - `No_prompt_while_auto_switch_is_on_or_the_prompt_is_off`
  - `Switch_posts_one_move_to_the_team_the_post_gives_me_and_reports_a_full_team`
  - `No_chat_or_no_puuid_posts_nothing_and_says_why`
  - `Leaving_the_lobby_clears_lock_candidate_and_result`
  - `Shuffle_avoids_recent_teammates_and_balances_by_rating`
- [ ] **Step 2: Run** `--filter-class "*LobbySession*"`. Expected: build fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: lobby shuffle with preview and confirm, switch prompt`.

### Task 11: Lobby hub and new settings

**Files:**
- Create: `src/LobbyBuddy.Core/Lobby/LobbyHub.cs`.
- Modify: `src/LobbyBuddy.Core/Engine/Settings.cs`.
- Test: `tests/.../Lobby/LobbyHubTests.cs` (new) and `tests/.../Engine/SettingsTests.cs` (existing; add to it).

**Interfaces:**
- Consumes everything from Tasks 6–10.
- Produces:
  - `Settings` gains, after the existing parameters:

    ```csharp
    bool AutoSwitch = false, bool AutoAccept = false, bool SwitchPrompt = true, bool BringToFront = true,
    int? WindowLeft = null, int? WindowTop = null, bool WindowShownOnce = false
    ```

  - The hub:

```csharp
public sealed record HubSnapshot(LinkState Link, string? Phase, LobbyState Lobby, ReadyState Ready, BenchState Bench,
    IReadOnlyDictionary<int, string> ChampionNames)
{ public static readonly HubSnapshot Disconnected; }
public sealed class LobbyHub(TimeProvider time, Func<double> random, Func<Settings> settings, Func<Lang> postLang,
    Action<string>? log = null, HttpMessageHandler? sgpHandler = null) : IDisposable
{
    public HubSnapshot Snapshot { get; }
    public event Action? Changed;
    public event Action<Side>? Prompt;
    public void OnLinkState(LinkState state, ILcuApi? api);
    public void OnEvent(LcuEvent e);
    public void SettingsChanged();
    public Task ShuffleAsync();
    public Task<SendNote> ConfirmAsync();
    public void Cancel();
    public Task<bool> SwitchAsync();
    public Task<bool> DeclineAsync();
    public Task<bool> SwapAsync(int championId);
    public Task<byte[]?> IconAsync(int championId);
}
```

**Rules:**
- **Tool sets:**
  - One tool set per `ILcuApi` instance: `AutoSwitch`, `ShuffleLock`, `MatchHistory`, `RatingBook`, `LobbySession`, `ReadyCheckTool`, `BenchTool` and `ChampionCatalog`.
  - A switch between `Socket` and `Polling` with the same api keeps the set.
  - `Disconnected` disposes the set and resets the snapshot to `HubSnapshot.Disconnected`.
  - `LobbySession` gets `() => settings().AutoSwitch` and `() => settings().SwitchPrompt`. `ReadyCheckTool` gets `() => settings().AutoAccept`.
- **Routing** by exact uri; deeper paths are ignored except for chat. A `Delete` event carries null data.
  - `Phase` → `LobbySession.OnPhase` and `ReadyCheckTool.OnPhase`. On `ChampSelect`, `ChampionCatalog.LoadAsync` runs once per set.
  - `Lobby` → `LobbySession.OnLobbyAsync`.
  - A uri starting with `/lol-chat/v1/conversations/` and containing `/messages` → `AutoSwitch.OnChatEventAsync(uri)`.
  - `LcuPaths.ChatPoll` → `AutoSwitch.ReadPlanAsync()`.
  - `ReadyCheck` → `ReadyCheckTool.OnReadyCheck`.
  - `ChampSelectSession` → `BenchTool.OnSession`.
- **Settings:** `SettingsChanged` calls `AutoSwitch.SetEnabled(settings().AutoSwitch)` and `ReadyCheckTool.SettingChanged()`. A new set applies the settings at once.
- **Commands** without a set return `false`, `SendNote.None` or null.
- **Events:** any tool's `Changed`, a link state change, or `LobbySession.Prompt` raises `Changed` or `Prompt` on the hub.

- [ ] **Step 1: Write the failing tests:**
  - `Settings_from_before_the_window_load_with_the_new_defaults`: the JSON `{"showLabels":false}` loads with `SwitchPrompt` and `BringToFront` true, the others false or null.
  - `Events_are_routed_by_exact_uri_and_deeper_paths_are_ignored`
  - `Chat_events_and_poll_ticks_reach_the_auto_switch`
  - `A_new_connection_builds_fresh_tools`
  - `A_disconnect_clears_the_snapshot`
  - `Switching_from_socket_to_polling_keeps_the_tools`: the lock and the preview survive.
  - `Settings_changes_enable_auto_switch_and_arm_auto_accept`
  - `Commands_without_a_connection_do_nothing`
- [ ] **Step 2: Run** `--filter-class "*LobbyHub*"` and `"*Settings*"`. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: lobby hub routing client events to the tools`.

### Task 12: Window text and view model

**Files:**
- Modify: `src/LobbyBuddy.Core/Localization/Strings.cs`.
- Create in `src/LobbyBuddy.Core/Ui/`: `WindowView.cs`, `WindowViewBuilder.cs`, `FrontPolicy.cs`, `WindowPlacement.cs`.
- Test in `tests/.../Ui/`: `WindowViewBuilderTests.cs`, `FrontPolicyTests.cs`, `WindowPlacementTests.cs`.

**Interfaces:**
- Consumes:
  - `HubSnapshot`, `LobbyState`, `ReadyState`, `BenchState`, `Settings` (Task 11);
  - `Lang`, `Languages`, `Strings`, `Rect` (existing).
- Produces:

```csharp
public enum ToggleKey { AutoSwitch, AutoAccept, SwitchPrompt, BringToFront, Labels, Synergy }
public sealed record Toggle(ToggleKey Key, string Text, bool On);
public sealed record PreviewView(string Team1Title, IReadOnlyList<string> Team1, string Team2Title, IReadOnlyList<string> Team2,
    string? Note, string Confirm, string Cancel, bool ConfirmEnabled);
public sealed record LobbyView(string Title, string Shuffle, bool ShuffleEnabled, PreviewView? Preview,
    string? BelongLine, string Switch, bool SwitchEnabled, IReadOnlyList<string> Notes);
public sealed record ReadyView(string Title, string? Line, string Decline);
public sealed record BenchItem(int ChampionId, string Name);
public sealed record BenchView(string Title, IReadOnlyList<BenchItem> Items, string? Line);
public sealed record LanguageChoice(string? Code, string Text);
public sealed record WindowView(string Title, string Status, string? DataLine, LobbyView? Lobby, ReadyView? Ready, BenchView? Bench,
    string ToolsTitle, IReadOnlyList<Toggle> Tools, string SettingsTitle, IReadOnlyList<Toggle> Settings,
    string LanguageLabel, IReadOnlyList<LanguageChoice> Languages, int LanguageIndex);
public static class WindowViewBuilder
{   // dataLine: the tray's statistics line, passed in as the tray builds it
    public static WindowView Build(HubSnapshot hub, string? dataLine, Settings settings, Lang lang);
}
public static class FrontPolicy { public static bool Wanted(Settings settings, HubSnapshot hub); }
public enum FrontAction { None, Raise, Release, ReleaseAndHide }
public sealed class FrontTracker { public FrontAction Update(bool wanted, bool windowVisible); }
public static class WindowPlacement
{   // The saved top-left when the point (left + 40, top + 10) lies in a working area; else null (centre on the primary screen).
    public static (int Left, int Top)? Restore(int? left, int? top, IReadOnlyList<Rect> workingAreas);
}
```

**View rules:**
- `Title` is `app.name`.
- `Status`:
  - `Disconnected` → `status.clientOff`
  - phase `Lobby` → `status.customLobby` when `Lobby.InCustomLobby`, else `status.lobby`
  - `Matchmaking` → `status.queue`
  - `ReadyCheck` → `status.readyCheck`
  - `ChampSelect` → `status.champSelect`
  - `GameStart`, `InProgress` or `Reconnect` → `status.inGame`
  - otherwise `status.connected`
- `Lobby` is shown only while connected and `InCustomLobby`:
  - `Title` is `section.lobby`.
  - `Shuffle` is `lobby.shuffleLocked`(n) while locked, else `lobby.shuffle`. It is enabled when not locked and not `Busy`.
  - `Preview`, when there is a candidate:
    - titles `lobby.team1` and `lobby.team2`;
    - `Note` is `lobby.previewNote`(History) when History > 0;
    - `Confirm` is `lobby.confirm` and `Cancel` is `lobby.cancel`;
    - `ConfirmEnabled` is `!Busy`.
  - `BelongLine` is `lobby.belongIn`(team word), using `lobby.team1` or `lobby.team2`. It is null when `BelongIn` is null.
  - `Switch` is `lobby.switch`. `SwitchEnabled` is `BelongIn != null && !Busy && !TeamFull`.
  - `Notes`, in this order:
    - `lobby.lockedNote`(n);
    - the send note (`lobby.sent`, `lobby.noChat`, `lobby.noSignature` or `lobby.sendFailed`(detail));
    - `auto.*`;
    - `lobby.ignoredPost`;
    - `lobby.teamFull`(team word).
- `Ready` is shown only in phase `ReadyCheck`:
  - `Title` is `status.readyCheck`.
  - `Line` is `ready.accepted` when the response is `Accepted`, `ready.autoAccepting` while an accept is pending, else null.
  - `Decline` is `ready.decline`.
- `Bench` is shown only in phase `ChampSelect` with `Bench.Aram`:
  - `Title` is `bench.title`.
  - Item names come from `ChampionNames`, else `#<id>`.
  - `Line` is `bench.swapFailed`, else `bench.empty` when there are no items.
- `ToolsTitle` is `tools.title`, `SettingsTitle` is `settings.title`, and `LanguageLabel` is `tray.language`.
- `Tools`: `tools.autoSwitch`, `tools.autoAccept`, `tools.switchPrompt`, `tools.bringToFront`, each with its setting.
- `Settings`: `tray.showLabels`, `tray.showSynergy`.
- The Tools and Settings sections show in every state, the disconnected one included.
- `Languages`: Auto (`tray.languageAuto`), then `Languages.NativeName` for en, zh-Hans, zh-Hant and ko, with codes null, `en`, `zh-Hans`, `zh-Hant`, `ko`.
- `FrontPolicy.Wanted` is true when all of these hold:
  - `settings.BringToFront` is on;
  - the link is not `Disconnected`;
  - the phase is `ReadyCheck`, or `ChampSelect` with `Bench.Aram`.
- `FrontTracker.Update`:
  - Wanted turns true: `Raise`, and remember whether the window was hidden.
  - Still wanted: `None`, even if the user closed the window meanwhile.
  - Wanted turns false: `ReleaseAndHide` when the window was hidden before the raise, else `Release`.
  - Otherwise `None`.

**New `Strings` keys** (exact copy; reuse the existing `tray.showLabels`, `tray.showSynergy`, `tray.language` and `tray.languageAuto`):

| key | en | zh-Hans | zh-Hant | ko |
|---|---|---|---|---|
| `tray.open` | Open {0} | 打开{0} | 開啟{0} | {0} 열기 |
| `status.clientOff` | League client is not running | 英雄联盟客户端没有运行 | 英雄聯盟客戶端沒有執行 | 리그 오브 레전드 클라이언트가 실행 중이 아닙니다 |
| `status.connected` | Connected to the client | 已连接客户端 | 已連線到客戶端 | 클라이언트에 연결됨 |
| `status.lobby` | In a lobby | 在房间里 | 在房間裡 | 로비에 있음 |
| `status.customLobby` | In a custom lobby | 在自定义房间里 | 在自訂房間裡 | 사용자 설정 로비에 있음 |
| `status.queue` | In queue | 排队中 | 排隊中 | 대기열에 있음 |
| `status.readyCheck` | Match found | 已找到对局 | 已找到對局 | 게임을 찾았습니다 |
| `status.champSelect` | Champion select | 选择英雄 | 選擇英雄 | 챔피언 선택 |
| `status.inGame` | In game | 游戏中 | 遊戲中 | 게임 중 |
| `section.lobby` | Custom lobby | 自定义房间 | 自訂房間 | 사용자 설정 로비 |
| `lobby.shuffle` | Shuffle | 随机分队 | 隨機分隊 | 팀 섞기 |
| `lobby.shuffleLocked` | Shuffle {0}s | 随机分队 {0}s | 隨機分隊 {0}s | 팀 섞기 {0}s |
| `lobby.lockedNote` | Teams were just posted — shuffle again in {0}s | 刚发过分队，{0} 秒后才能再随机 | 剛發過分隊，{0} 秒後才能再隨機 | 방금 팀이 올라왔어요. {0}초 뒤에 다시 섞을 수 있어요 |
| `lobby.team1` | Team 1 | 一队 | 一隊 | 1팀 |
| `lobby.team2` | Team 2 | 二队 | 二隊 | 2팀 |
| `lobby.confirm` | Confirm | 确认 | 確認 | 확인 |
| `lobby.cancel` | Discard | 放弃 | 放棄 | 취소 |
| `lobby.previewNote` | Avoided teammates from the last {0} custom games | 已避开最近 {0} 把自定义的队友 | 已避開最近 {0} 把自訂的隊友 | 최근 사용자 설정 게임 {0}판의 팀원은 피했어요 |
| `lobby.sent` | Sent to lobby chat | 已发到房间聊天 | 已發到房間聊天 | 방 채팅에 보냈어요 |
| `lobby.sendFailed` | Send failed: {0} | 发送失败：{0} | 發送失敗：{0} | 전송 실패: {0} |
| `lobby.noChat` | Lobby chat not found | 找不到房间聊天 | 找不到房間聊天 | 방 채팅을 찾을 수 없어요 |
| `lobby.noSignature` | Cannot sign the teams yet, try again | 暂时没法生成校验码，请再试一次 | 暫時沒法產生校驗碼，請再試一次 | 아직 확인 코드를 만들 수 없어요. 다시 시도해 주세요 |
| `lobby.ignoredPost` | Ignored a team message without a valid code (typed by hand?) | 忽略了一条校验不通过的分队消息（可能是手打的） | 忽略了一條校驗不通過的分隊訊息（可能是手打的） | 확인 코드가 맞지 않는 팀 메시지를 무시했어요 (직접 입력한 것 같아요) |
| `lobby.belongIn` | You should be on {0} | 你应该去{0} | 你應該去{0} | {0}으로 가야 해요 |
| `lobby.switch` | Switch | 换过去 | 換過去 | 이동 |
| `lobby.teamFull` | {0} is full | {0}满了 | {0}滿了 | {0}이(가) 가득 찼어요 |
| `auto.movedBlue` | Auto switch: moved to Team 1 | 自动换边：已换到一队 | 自動換邊：已換到一隊 | 자동 이동: 1팀으로 옮겼어요 |
| `auto.movedRed` | Auto switch: moved to Team 2 | 自动换边：已换到二队 | 自動換邊：已換到二隊 | 자동 이동: 2팀으로 옮겼어요 |
| `auto.waiting` | Auto switch: waiting for a seat | 自动换边：等位置空出来 | 自動換邊：等位置空出來 | 자동 이동: 자리가 나기를 기다리는 중 |
| `auto.failed` | Auto switch: move failed | 自动换边：没换成功 | 自動換邊：沒換成功 | 자동 이동: 옮기지 못했어요 |
| `notify.belongIn` | Teams were posted: you should be on {0} | 分队已发：你应该去{0} | 分隊已發：你應該去{0} | 팀이 올라왔어요: {0}으로 가야 해요 |
| `ready.decline` | Decline | 拒绝 | 拒絕 | 거절 |
| `ready.accepted` | You accepted | 你已接受 | 你已接受 | 수락했어요 |
| `ready.autoAccepting` | Accepting automatically… | 即将自动接受… | 即將自動接受… | 곧 자동으로 수락해요… |
| `bench.title` | Bench: click to swap at once | 备选英雄：点一下立即换 | 備選英雄：點一下立即換 | 벤치: 클릭하면 바로 교체 |
| `bench.empty` | The bench is empty | 备选席是空的 | 備選席是空的 | 벤치가 비어 있어요 |
| `bench.swapFailed` | Swap failed | 换英雄失败 | 換英雄失敗 | 교체 실패 |
| `tools.title` | Tools | 工具 | 工具 | 도구 |
| `tools.autoSwitch` | Auto switch sides | 自动换边 | 自動換邊 | 자동 팀 이동 |
| `tools.autoAccept` | Auto accept | 自动接受对局 | 自動接受對局 | 자동 수락 |
| `tools.switchPrompt` | Tell me when I am on the wrong team | 进错队时提醒我 | 進錯隊時提醒我 | 잘못된 팀에 있으면 알려 주기 |
| `tools.bringToFront` | Bring this window to the front in a ready check and ARAM champion select | 找到对局和大乱斗选英雄时，把窗口放到最前面 | 找到對局和大亂鬥選英雄時，把視窗放到最前面 | 게임을 찾았을 때와 칼바람 챔피언 선택 때 이 창을 맨 앞에 표시 |
| `settings.title` | Settings | 设置 | 設定 | 설정 |

- [ ] **Step 1: Write the failing tests:**
  - `Status_line_follows_link_and_phase`: a theory over every row of the status rule.
  - `Lobby_section_only_in_a_custom_lobby_while_connected`
  - `Shuffle_counts_down_and_is_disabled_while_locked_or_busy`
  - `Preview_lists_both_teams_with_confirm_and_cancel`
  - `Belong_line_names_the_team_in_the_app_language`: zh-Hans gives `你应该去二队`.
  - `Notes_come_in_order`
  - `Ready_section_only_in_a_ready_check_and_bench_only_in_aram_select`
  - `Bench_names_fall_back_to_the_id`
  - `Front_policy_wants_ready_check_and_aram_select_only_when_enabled_and_connected`
  - `Front_tracker_raises_once_releases_and_hides_a_window_that_was_hidden`
  - `Front_tracker_releases_when_the_client_closes_or_the_select_is_not_aram`
  - `Placement_keeps_a_visible_position_else_centres`
  - `Window_copy_is_exact`: `app.name`, `lobby.shuffle` and `lobby.belongIn` in all four languages.
  - The existing completeness and placeholder tests cover the new keys.
- [ ] **Step 2: Run** `--filter-class "*WindowView*"`, `"*Front*"`, `"*Placement*"` and `"*Localization*"`. Expected: build fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them, then all Core tests.** Expected: all pass.
- [ ] **Step 5: Commit** with the message `feat: window texts in four languages and the window view model`.

### Task 13: The window (WinForms view) and its preview images

**Files:**
- Create: `src/LobbyBuddy.Windows/Ui/MainWindow.cs`.
- Test: `tests/LobbyBuddy.Windows.Tests/MainWindowTests.cs` and `tests/LobbyBuddy.Windows.Tests/Sta.cs`. `Sta.Run(Action)` runs the action on a new STA thread, joins it and rethrows.

**Interfaces:**
- Consumes `WindowView`, `ToggleKey` and the other view records (Task 12).
- Produces:

```csharp
public sealed class MainWindow : Form
{
    public MainWindow(Icon icon);
    public void Apply(WindowView view);
    public void SetBenchIcon(int championId, Image icon);
    public void RaiseTopmost();               // Show() when hidden (no activation, see ShowWithoutActivation), then SetWindowPos(HWND_TOPMOST, RaiseFlags)
    public void ReleaseTopmost(bool hide);    // SetWindowPos(HWND_NOTOPMOST, RaiseFlags); then Hide() when hide
    internal const uint RaiseFlags = 0x0002 | 0x0001 | 0x0010;   // SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE; never the TopMost property, whose SetWindowPos may activate
    public bool AllowClose { get; set; }      // false: the close box hides the window
    public event Action? ShuffleClicked, ConfirmClicked, CancelClicked, SwitchClicked, DeclineClicked;
    public event Action<int>? BenchClicked;
    public event Action<ToggleKey, bool>? ToggleChanged;
    public event Action<string?>? LanguageChosen;
    protected override bool ShowWithoutActivation => true;
    internal bool SectionShown(string name);  // "lobby", "preview", "ready", "bench": what Apply set
    internal Control Find(string name);       // controls carry Name: "shuffle", "confirm", "cancel", "switch", "decline", "bench-<id>", "toggle-<key>", "language"
    internal static bool CancelsClose(CloseReason reason, bool allowClose);   // true for UserClosing unless allowClose
}
```

**Layout:**
- `FormBorderStyle.FixedSingle`, no maximize box, `AutoScaleMode.Dpi`, Segoe UI 9 pt, system colours.
- Width 400 logical px. Height follows the content (`AutoSize`, `GrowAndShrink`).
- One top-down `FlowLayoutPanel` holds, in spec order:
  1. Status: the status line and the data line.
  2. Lobby `GroupBox`:
     - the Shuffle button;
     - the preview: two side-by-side name lists under their team titles, the note, then Confirm and Cancel;
     - the belong line with Switch;
     - the note lines.
  3. Ready `GroupBox`: the line and Decline.
  4. Bench `GroupBox`: a wrapping row of 72 × 84 buttons, a 48 px icon above the name.
  5. Tools: four check boxes.
  6. Settings: two check boxes and the language combo box.
- `Apply` reuses controls: bench buttons are kept by champion id, added and removed as the list changes.
- Setting a check box or the combo box from `Apply` does not raise `ToggleChanged` or `LanguageChosen`.
- Checks for `Visible` on a form that is never shown always read false, so tests read `SectionShown` instead.

- [ ] **Step 1: Write the failing tests.** Each test runs inside `Sta.Run`, builds the window, calls `Apply`, and never calls `Show`, `Activate` or `Focus`.
  - `Apply_sets_texts_enabled_states_and_sections`: zh-Hans lobby view with a preview, locked for 12 s. Expected: `Find("shuffle").Text == "随机分队 12s"`, `Enabled == false`, and `SectionShown("preview")`.
  - `Apply_keeps_one_button_per_bench_champion`: apply 3 bench ids, then 2 ids. Expected: 2 buttons; the kept one is the same instance.
  - `Apply_does_not_raise_toggle_events`
  - `Clicks_raise_events`:
    - For buttons, invoke the protected `OnClick` through reflection, because `PerformClick` does nothing on a hidden form.
    - For the toggle, set `Checked = true` on `Find("toggle-AutoAccept")` outside `Apply`.
    - Expected: `ShuffleClicked`, `BenchClicked(id)` and `ToggleChanged(AutoAccept, true)` fire.
  - `Closing_by_the_user_hides_unless_closing_is_allowed`: tests `CancelsClose`.
  - `Raising_never_activates_the_window`:
    - `ShowWithoutActivation`, read through reflection, is true.
    - `RaiseFlags` contains `SWP_NOACTIVATE` (0x0010).
    - The test never calls `RaiseTopmost`, because that shows the window. The smoke run and the user check it on screen.
  - `Renders_window_previews`:
    - `DrawToBitmap` of the never-shown form writes `artifacts/window-lobby.png` (zh-Hans, custom lobby, preview of 5 against 5, belong line) and `artifacts/window-champselect.png` (en, ARAM champion select, 6 bench champions with placeholder icons).
    - Assert both files exist and are non-empty.
    - If `DrawToBitmap` gives a blank image for a never-shown form, draw each section panel with its own `DrawToBitmap` into one bitmap. Still never show the form.
- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Windows.Tests -- --filter-class "*MainWindow*"`. Expected: build fails. These tests never need League closed.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** Expected: they pass. Open both PNGs with the Read tool. Check that the sections are in spec order, the texts fit without clipping, and nothing overlaps. Fix and re-render until they do.
- [ ] **Step 5: Commit** with the message `feat: Lobby Buddy window as a view over the window model`.

> **User gate (controller, not a subagent):**
> - Before Task 14, show the user `artifacts/window-lobby.png` and `artifacts/window-champselect.png`. They are the mockup the spec asks for.
> - Wait for approval. Changes go back into Task 13 before wiring.

### Task 14: Wire the window, tools and tray; README; smoke run

**Files:**
- Create: `src/LobbyBuddy/App/WindowController.cs`.
- Modify: `src/LobbyBuddy/App/TrayApp.cs`, `README.md`, `README.zh-CN.md`.

**Interfaces:**
- Consumes:
  - `ClientLink`, `LcuConnector` (Task 6);
  - `LobbyHub` (Task 11);
  - `WindowViewBuilder`, `FrontPolicy`, `FrontTracker`, `WindowPlacement` (Task 12);
  - `MainWindow` (Task 13);
  - `CryptoRandom` (Task 3).
- Produces `internal sealed class WindowController : IDisposable`:
  - `WindowController(MainWindow window, LobbyHub hub, Func<Settings> settings, Action<Settings> changeSettings, Func<Lang> lang, Func<string?> dataLine)`
  - `void Refresh()`
  - `void ShowFromTray()`
  - `void ShowIfFirstStart()`

**Amendment (2026-12-11, the window is WPF; overrides the rules below where they differ):**
- The window is `LobbyBuddy.Ui.MainWindow`, a WPF `System.Windows.Window` in project `src/LobbyBuddy.Ui`, which the app references. Its constructor takes the tray's `System.Drawing.Icon`.
- Create the window on the tray app's UI thread after `ApplicationConfiguration.Initialize`. `Program.Main` already sets per-monitor v2 before WPF loads.
- `window.IsVisible` replaces `window.Visible`.
- `SetBenchIcon(int championId, byte[] png)` takes the PNG bytes from `hub.IconAsync`.
- `ShowFromTray`:
  - if `WindowState == Minimized`, set it to `Normal` first;
  - then `Show()`, then `Activate()`, because the user asked (`ShowActivated` is false, so `Show` alone would not activate).
- Position saving replaces `ResizeEnd` (fixed-size windows have no resize):
  - On `LocationChanged`, remember `Left`/`Top` only while `WindowState == Normal`, so a minimised window's -32000 position is never saved.
  - Save the last remembered position to `WindowLeft`/`WindowTop` on hide and on exit.
- Player highlight: the window draws `PreviewView.Me` in green.
  - Add `string? Me = null` as the last parameter of `TeamPreview`.
  - `LobbySession` fills it with the player's own display name from its name cache when `_myPuuid` has one. A name that is not yet resolved gives null.
  - `WindowViewBuilder` copies it to `PreviewView.Me`.
  - Tests:
    - a preview after the player's name resolves carries `Me`;
    - a preview before that has `Me == null`.

**Wiring rules:**
- **TrayApp** creates:
  - the `LobbyHub` with `TimeProvider.System`, `CryptoRandom.Next`, `() => _settings`, `CurrentLang` and `Log.Info`;
  - the `ClientLink` with `LcuConnector.ConnectAsync`, `TimeProvider.System`, `_ui` and `Log.Info`, started with `Task.Run(() => link.RunAsync(cts.Token))`;
  - the hooks `link.EventReceived += hub.OnEvent` and `link.StateChanged += hub.OnLinkState`.
- **Lobby work runs on the UI thread:** the link posts to `_ui`.
- **`Refresh` runs on:**
  - `hub.Changed`;
  - the game loop's `StatusChanged` (for the data line, which uses the tray's own data-line logic);
  - every settings change;
  - a 1 s WinForms timer that runs only while `Lobby.LockSeconds > 0`.
- **`Refresh` does:**
  - builds the view and calls `Apply`;
  - runs `FrontTracker.Update(FrontPolicy.Wanted(...), window.Visible)`:
    - `Raise` → `RaiseTopmost()`;
    - `Release` / `ReleaseAndHide` → `ReleaseTopmost(hide)`;
    - none of these ever activates the window;
  - fetches missing bench icons through `hub.IconAsync`, then `SetBenchIcon`.
- **Window events** call the hub's commands.
  - Toggles and the language go through TrayApp's `ChangeSettings`, which also calls `hub.SettingsChanged()`.
  - The settings log line includes the four new switches.
- **Showing the window:**
  - A tray double-click and a new first menu item `tray.open` (`{0}` = `app.name`, bold default item) call `ShowFromTray`: `Show()`, then `Activate()`, because the user asked.
  - On the first start, `!WindowShownOnce` shows the window once, then saves `WindowShownOnce = true`.
  - The position is restored through `WindowPlacement.Restore` with `Screen.AllScreens` working areas, else centred on the primary screen.
  - `ResizeEnd` and hiding save `WindowLeft`/`WindowTop`.
- **Prompt:** `hub.Prompt` calls `_icon.ShowBalloonTip(5000, T("app.name"), T("notify.belongIn", T(team1 or team2)), ToolTipIcon.Info)`.
- **Exit:** cancel the link, dispose the hub, set `window.AllowClose = true`, close the window, then do the existing shutdown.

**README (both languages):**
- A "Window" section: how to open it, what it shows in spec order, that it comes to the front without taking focus during a ready check and ARAM champion select, and the setting that turns this off.
- A "Lobby tools" section: the six functions and their defaults. It also says that team posts carry the same code as the Lobby Buddy Pengu plugin, so app users and plugin users can be in one lobby.
- Privacy, replacing the network paragraph. It lists exactly three network contacts:
  1. the GitHub mirror, which sees the IP address and the `LobbyBuddy/<version>` User-Agent;
  2. the League client on this PC (local only);
  3. Riot's match-history service, which the app asks for lobby members' recent games, as the client itself does, using the client's own sign-in token. The token is never saved or logged, and the ratings are never shown.
- The settings table: `settings.json` also holds the tool switches and the window position.

- [ ] **Step 1: Implement the wiring.** Run `dotnet build LobbyBuddy.slnx`. Expected: 0 warnings.
- [ ] **Step 2: Run the full `dotnet test`.** Expected: all pass, or skipped where a test skips itself.
- [ ] **Step 3: Update both READMEs.**
- [ ] **Step 4: Smoke run.**
  - First check for running `LobbyBuddy.exe` or `AugmentAdvisor.exe` processes. If either runs, skip the smoke run and say so; never stop the user's processes.
  - Otherwise start `src/LobbyBuddy/bin/Debug/net10.0-windows10.0.19041.0/LobbyBuddy.exe`, wait about 10 s, read today's `%LOCALAPPDATA%\LobbyBuddy\logs\lobby-buddy-*.log`, then stop it by its pid.
  - Expected lines:
    - `started Lobby Buddy`;
    - on a first run, `data folder moved from AugmentAdvisor`;
    - `client link: waiting for the League client`, or `client link: socket` when the League client runs.
  - This run moves the real data folder once and shows the window once, as a first start does. Report both, and the link line.
- [ ] **Step 5: Commit** with the message `feat: Lobby Buddy window with lobby tools, wired to the client`.
