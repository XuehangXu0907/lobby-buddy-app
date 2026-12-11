# Augment Advisor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Windows tray app that, while ARAM Mayhem augment cards are on screen, draws a tier label (S/A/B/C, games, synergy words) above each card from resg.top statistics, tracking the player's picks from pixels.

**Architecture:** A pure, OS-independent core library (`AugmentAdvisor.Core`: resg decoding, scoring, localization, catalog matching, card metrics, screen tracking, game session, data store, engine) is driven by a Windows library (`AugmentAdvisor.Windows`: desktop-duplication capture, Windows OCR, layered overlay, League client and live-game clients) and a thin WinForms tray exe (`AugmentAdvisor`). An evaluation tool replays the user's recordings through the same pipeline to prove the spike's accuracy before any live game.

**Tech Stack:** .NET 10 (SDK 10.0.400 installed), C#, WinForms (tray, layered overlay drawn with System.Drawing), Windows.Media.Ocr via `net10.0-windows10.0.19041.0`, Vortice.Direct3D11/Vortice.DXGI (DXGI desktop duplication), System.Management (client command line), xunit.v3, StbImageSharp (PNG decoding in tests), Python + ffmpeg only for one-off fixture generation.

**Spec:** `docs/superpowers/specs/2026-12-10-augment-advisor-design.md` (approved 2026-12-10). Read it before any task; this plan argues from it.

**Not in this plan:** the Leagueforge changes (install/update this app, Pengu optional). The spec gives them their own short spec in the Leagueforge repo; write it after Task 16 (its catalog entry text for this app is localized there). Until then the user runs the published exe directly.

## Global Constraints

- Windows 10/11 x64, no admin rights, runs beside Vanguard. Repo: `E:\VideoForCreate\pengu\augment-advisor` (not inside any other git repo). Local commits only: no remote, no push, no release (repo visibility and licence are still open for the user).
- Working name everywhere: `AugmentAdvisor` (namespaces, exe `AugmentAdvisor.exe`, data folder `%LOCALAPPDATA%\AugmentAdvisor`, mutex `Local\AugmentAdvisor`). The display name lives in one constant, `AppInfo.DisplayName = "Augment Advisor"`, because the user has not named the product.
- Single-file, self-contained, compressed exe: `dotnet publish -c Release -r win-x64 --self-contained -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true`. Spec expects 60-80 MB.
- Never touch the game process: no injection, memory reading, input to the game or automatic picking. Only screen pixels in, our own window out.
- No win rate, and no number derived from one (points above average, synergy points), in any UI: labels, tray, About, settings. Tiers S/A/B/C, words and game counts only. Logs and diagnostics may hold numbers.
- Nothing drawn in game except the labels: no source, version or logo. Labels never cover card names, descriptions, reroll buttons or the scoreboard.
- resg.top: at most one request per second, User-Agent `AugmentAdvisor/<version>`, nothing re-fetched for an unchanged `collectedAt`, and no resg data committed to this repo (tests that need real resg files read the git-ignored `testdata/`).
- Test fixtures from recordings: card regions only (frames masked outside the cards, name strips). No HUD, chat or player names.
- Every user-visible string comes from `Strings.T`; languages `en`, `zh-Hans`, `zh-Hant`, `ko`.
- English code comments. Recordings under `E:\VideoForCreate\recordings` are read-only; nothing in `E:\VideoForCreate\montage` changes.
- Every commit message ends with the line `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>` after a blank line.

## Review Focus

1. **Display scaling and multiple monitors** (the user's monitor runs at 150 %): capture rectangles and overlay placement must be in physical pixels of the monitor that shows the game. Pinned by the desktop capture test in Task 11 (runs on the user's 150 % monitor) and `PerMonitorV2` in Task 14.
2. **The game window changes while cards are up** (moved, resized, alt-tabbed, minimized, switched windowed/borderless): labels follow the client rectangle or hide, never float over another app. Pinned by `OverlayPolicy` tests in Task 14 and the engine's size-change reset test in Task 14.
3. **Non-16:9 sizes** (2560×1080, 3440×1440, 1920×1200, 1280×720): mapping assumes the card UI scales with height and stays centred; pills must stay inside the client area. Pinned by `ScreenMap` tests in Task 5 and `LabelLayout` tests in Task 12; still unverified live (Task 16).
4. **resg unreachable or incomplete** (offline, TLS timeouts, a champion file 404, an augment missing from `ra`): no crash, cached data if any, no labels otherwise, tray says why. Pinned by `ResgStore` and `Advisor` tests in Tasks 8 and 3.
5. **Game lifecycle edges** (app started mid-game, game ends while cards are up, two games back to back, a remake): held list per game, unknown when started late, labels hidden at game end. Pinned by `GameWatcher` tests in Task 7 and the engine end-of-game test in Task 14.

---

### Task 1: Repository, solution and resg decoding

**Files:**
- Create: `.gitignore`, `Directory.Build.props`, `AugmentAdvisor.slnx`
- Create: `src/AugmentAdvisor.Core/AugmentAdvisor.Core.csproj` (`net10.0`)
- Create: `src/AugmentAdvisor.Core/AppInfo.cs`, `src/AugmentAdvisor.Core/Resg/ResgModels.cs`, `src/AugmentAdvisor.Core/Resg/ResgModule.cs`, `src/AugmentAdvisor.Core/Resg/ResgDecoder.cs`
- Create: `tests/AugmentAdvisor.Core.Tests/AugmentAdvisor.Core.Tests.csproj` (`net10.0`, xunit.v3, StbImageSharp), `tests/AugmentAdvisor.Core.Tests/TestPaths.cs`, `tests/AugmentAdvisor.Core.Tests/Resg/ResgDecoderTests.cs`
- Create: `tests/fixtures/resg-synthetic/` (hand-made, invented numbers, real shape)
- Commit also: the existing `docs/` (spec, mockups)

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Core.Resg`):
  - `record VersionInfo(string Version, DateTimeOffset CollectedAt)`
  - `record ChampionTotal(int Id, string Alias, int Games)`
  - `record AugmentRow(int AugmentId, int Games, double WinRate, double Delta)` — percentage points (`5418` → `54.18`, `454` → `4.54`)
  - `record PairRow(int A, int B, int Games, double WinRate)` — `A < B`
  - `record ChampionStats(int ChampionId, string Version, double BaseRate, IReadOnlyDictionary<int, AugmentRow> Augments, IReadOnlyList<PairRow> Pairs)`
  - `static JsonNode ResgModule.Parse(string moduleText)` — strips a leading `export default`, a trailing `;`, whitespace; throws `FormatException` otherwise.
  - `static IReadOnlyList<VersionInfo> ResgDecoder.Versions(JsonNode root)`; `static IReadOnlyList<ChampionTotal> ResgDecoder.Champions(JsonNode root)` (`items[].id/alias/tm`); `static IReadOnlySet<int> ResgDecoder.AugmentIds(JsonNode root)` (`items[].id`); `static ChampionStats ResgDecoder.Champion(int championId, string version, JsonNode detail, JsonNode ac)`.
  - `AppInfo.DisplayName = "Augment Advisor"`, `AppInfo.Version` (from assembly informational version, `0.1.0`).
- Row layouts (spec, Data): `detail.ra` rows `[augmentId, quality, games, wins, wr, pr, awr, delta, ciLow, ciHigh, label]`; `ac["2"]` rows `[rank, [idA, idB], games, wins, wr, delta, ts, builds]`. `BaseRate = wr − delta` of the `ra` row with the most games.

- [ ] **Step 1: Scaffold.** `git init`; `.gitignore` for `bin/`, `obj/`, `artifacts/`, `testdata/`, `eval/`, `*.user`. `Directory.Build.props`: `Nullable` enable, `ImplicitUsings` enable, `TreatWarningsAsErrors` true, `LangVersion` latest, `Version` `0.1.0`. Create the slnx with the two projects. `TestPaths.Repo` finds the repo root by walking up to `AugmentAdvisor.slnx`; `TestPaths.Fixtures` = `<repo>/tests/fixtures`, `TestPaths.TestData` = `<repo>/testdata`.

- [ ] **Step 2: Write the synthetic fixtures and failing tests.** Fixtures in `tests/fixtures/resg-synthetic/`: `versions.js` (`export default [{"version":"16.24","collectedAt":"2026-12-10T10:35:07.148Z"},{"version":"16.23","collectedAt":"2026-12-08T19:06:07.208Z"}];`), `champions.js` (two items: `{"id":39,"alias":"Irelia","tm":1000}`, `{"id":157,"alias":"Yasuo","tm":500}`), `39.js` with `ra` rows `[1,2,600,330,5500,100,5500,500,5300,5700,"中"]` and `[2,2,40,18,4500,10,4500,-500,4300,4700,"观察"]`, `39.ac.js` with `{"1":[],"2":[[1,[2,1],120,70,5833,333,1,[]]]}`.

```csharp
[Fact] public void Parse_strips_export_default()
    => Assert.Equal(2, ResgModule.Parse("export default [1,2];").AsArray().Count);
[Fact] public void Parse_rejects_plain_json()
    => Assert.Throws<FormatException>(() => ResgModule.Parse("[1,2]"));
[Fact] public void Versions_keep_order_and_times()
{   var v = ResgDecoder.Versions(Load("versions.js"));
    Assert.Equal(["16.24", "16.23"], v.Select(x => x.Version));
    Assert.Equal(new DateTimeOffset(2026, 12, 10, 10, 35, 7, 148, TimeSpan.Zero), v[0].CollectedAt); }
[Fact] public void Champion_rows_are_in_points_and_pairs_sorted()
{   var s = ResgDecoder.Champion(39, "16.24", Load("39.js"), Load("39.ac.js"));
    Assert.Equal(new AugmentRow(1, 600, 55.0, 5.0), s.Augments[1]);
    Assert.Equal(50.0, s.BaseRate, 6);
    Assert.Equal(new PairRow(1, 2, 120, 58.33), s.Pairs.Single()); }
```

- [ ] **Step 3: Run** `dotnet test` — expected: compile errors (types missing).
- [ ] **Step 4: Implement** the records, `ResgModule.Parse` and `ResgDecoder` with `System.Text.Json.Nodes`.
- [ ] **Step 5: Run** `dotnet test` — expected: all pass.
- [ ] **Step 6: Commit** `feat: solution scaffold and resg decoding` (include `docs/`).

### Task 2: Localization

**Files:**
- Create: `src/AugmentAdvisor.Core/Localization/Lang.cs`, `Languages.cs`, `Strings.cs`
- Test: `tests/AugmentAdvisor.Core.Tests/Localization/LocalizationTests.cs`

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Core.Localization`):
  - `enum Lang { En, ZhHans, ZhHant, Ko }`
  - `static Lang Languages.Pick(string? clientLocale)` — Lobby Buddy's mapping: `zh_CN`/`zh_SG`/`zh_MY` (and tags containing `hans`) → ZhHans; `zh_TW`/`zh_HK` (and tags containing `hant`) → ZhHant; `ko` or `ko_*` → Ko; anything else, null or empty → En. Accepts `-` or `_`, any case.
  - `static string Languages.OcrTag(string clientLocale)` — `zh_CN`→`zh-Hans-CN`, `zh_TW`→`zh-Hant-TW`, otherwise `_`→`-` (`en_US`→`en-US`, `ko_KR`→`ko-KR`).
  - `static string Languages.NativeName(Lang)` — `English`, `简体中文`, `繁體中文`, `한국어`.
  - `static string Strings.T(Lang lang, string key, params object[] args)` — falls back to English, then to the key.
  - `static IReadOnlyList<string> Strings.Keys`, `static IReadOnlyList<string> Strings.MissingKeys(Lang)`
  - `static string Strings.GamesCount(Lang lang, int games)`
- Label copy (exact; en / zh-Hans / zh-Hant / ko):
  - `label.recommended`: `Best` / `推荐` / `推薦` / `추천`
  - `label.fewGames`: `Few games` / `样本少` / `樣本少` / `표본 적음`
  - `label.new`: `New` / `新` / `新` / `신규`
  - `label.heldUnknown`: `picks unknown` / `未知已选` / `未知已選` / `선택 불명` (joined to the games text with ` · ` when the held list is unknown; spec, Parts 4)
  - `line.strong`: `Strong synergy {0}` / `强联动 {0}` / `強聯動 {0}` / `강한 시너지 {0}`
  - `line.synergy`: `Synergy {0}` / `联动 {0}` / `聯動 {0}` / `시너지 {0}`
  - `line.conflict`: `Clashes with {0}` / `冲突 {0}` / `衝突 {0}` / `상충 {0}`
  - `line.bestPartner`: `Best with {0}` / `最佳搭配 {0}` / `最佳搭配 {0}` / `최고 조합 {0}`
- Tray and message keys (en / zh-Hans given; write zh-Hant and ko translations of the same meaning):
  - `tray.waiting`: `Waiting for a game` / `等待对局`
  - `tray.inGame`: `In game: {0}` / `对局中：{0}`
  - `tray.data`: `Data: resg.top, updated {0}` / `数据：resg.top，更新于 {0}`
  - `tray.dataVersion`: `{0}: version {1}` / `{0}：使用 {1} 版本`
  - `tray.dataMissing`: `No statistics yet: {0}` / `还没有统计数据：{0}`
  - `tray.dataUnreachable`: `resg.top could not be reached` / `无法连接 resg.top`
  - `tray.ocrOk`: `Text recognition: {0}` / `文字识别：{0}`
  - `tray.ocrMissing`: `Windows has no text recognition for {0}. Add the language {0} in Settings > Time & language > Language & region (may need an administrator).` / `Windows 缺少 {0} 的文字识别。请在 设置 > 时间和语言 > 语言和区域 中添加 {0} 语言（可能需要管理员权限）。`
  - `tray.fullscreen`: `The game is in fullscreen. Switch to Borderless in the game's Video settings to see labels.` / `游戏是全屏模式。请在游戏的 视频 设置里改为无边框，才能看到标签。`
  - `tray.heldUnknown`: `Augments picked before the app started are unknown` / `本局在程序启动前选的海克斯无法识别`
  - `tray.showLabels`: `Show labels` / `显示标签`; `tray.showSynergy`: `Show synergy` / `显示联动`; `tray.diagnostics`: `Save diagnostics` / `保存诊断数据`
  - `tray.language`: `Language` / `语言`; `tray.languageAuto`: `Same as the client` / `跟随客户端`
  - `tray.openLog`: `Open log folder` / `打开日志文件夹`; `tray.about`: `About` / `关于`; `tray.exit`: `Exit` / `退出`
  - `about.text`: `{0} {1}\nStatistics: resg.top\nTiers are computed from win-rate data; win rates are not shown.` / `{0} {1}\n统计数据来源：resg.top\n等级由胜率数据计算，不显示胜率。`
  - `error.alreadyRunning`: `{0} is already running.` / `{0} 已在运行。`
- `GamesCount` rules: one decimal, `MidpointRounding.AwayFromZero`, invariant culture, trailing `.0` dropped. zh-Hans: `n < 10000` → `{n}场`, else `{n/10000}万场`; zh-Hant: `場` / `萬場`; ko: `{n}판` / `{n/10000}만 판`; en: `n == 1` → `1 game`, `n < 1000` → `{n} games`, `n < 1000000` → `{n/1000}k games`, else `{n/1000000}M games`.

- [ ] **Step 1: Write failing tests**

```csharp
[Theory]
[InlineData("zh_CN", Lang.ZhHans)] [InlineData("zh_SG", Lang.ZhHans)] [InlineData("zh_MY", Lang.ZhHans)]
[InlineData("zh_TW", Lang.ZhHant)] [InlineData("zh_HK", Lang.ZhHant)] [InlineData("zh-Hant", Lang.ZhHant)]
[InlineData("ko_KR", Lang.Ko)] [InlineData("en_US", Lang.En)] [InlineData("ja_JP", Lang.En)] [InlineData(null, Lang.En)]
public void Pick_maps_client_locales(string? locale, Lang expected) => Assert.Equal(expected, Languages.Pick(locale));

[Theory]
[InlineData("zh_CN", "zh-Hans-CN")] [InlineData("zh_TW", "zh-Hant-TW")] [InlineData("en_US", "en-US")] [InlineData("ko_KR", "ko-KR")]
public void OcrTag_maps_locales(string locale, string tag) => Assert.Equal(tag, Languages.OcrTag(locale));

[Fact] public void Every_language_has_every_key()
{   foreach (var lang in Enum.GetValues<Lang>()) Assert.Empty(Strings.MissingKeys(lang)); }

[Theory]
[InlineData(Lang.ZhHans, 1898, "1898场")] [InlineData(Lang.ZhHans, 74285, "7.4万场")] [InlineData(Lang.ZhHans, 82941, "8.3万场")]
[InlineData(Lang.ZhHans, 20000, "2万场")] [InlineData(Lang.ZhHant, 74285, "7.4萬場")] [InlineData(Lang.Ko, 74285, "7.4만 판")]
[InlineData(Lang.Ko, 1898, "1898판")] [InlineData(Lang.En, 74285, "74.3k games")] [InlineData(Lang.En, 587, "587 games")]
[InlineData(Lang.En, 1, "1 game")] [InlineData(Lang.En, 12505377, "12.5M games")]
public void GamesCount_formats(Lang lang, int games, string expected) => Assert.Equal(expected, Strings.GamesCount(lang, games));

[Fact] public void T_formats_and_falls_back()
{   Assert.Equal("强联动 秘术冲拳", Strings.T(Lang.ZhHans, "line.strong", "秘术冲拳"));
    Assert.Equal("no.such.key", Strings.T(Lang.Ko, "no.such.key")); }
```

- [ ] **Step 2: Run** `dotnet test --filter Localization` — expected: compile errors.
- [ ] **Step 3: Implement** `Lang`, `Languages`, `Strings` (one dictionary per language in `Strings.cs`; English is the key set).
- [ ] **Step 4: Run** the filter — expected: pass.
- [ ] **Step 5: Commit** `feat: localization for en, zh-Hans, zh-Hant, ko`.

### Task 3: Scoring, synergy and version choice

**Files:**
- Create: `src/AugmentAdvisor.Core/Advice/AdviceModels.cs`, `Scoring.cs`, `Advisor.cs`, `VersionChoice.cs`
- Create: `tests/AugmentAdvisor.Core.Tests/LocalDataFactAttribute.cs` (skips via `Assert.SkipUnless` when a `testdata/` file is missing)
- Test: `tests/AugmentAdvisor.Core.Tests/Advice/ScoringTests.cs`, `AdvisorTests.cs`, `WorkedExampleTests.cs`, `VersionChoiceTests.cs`

**Interfaces:**
- Consumes: Task 1 `ChampionStats`, `AugmentRow`, `PairRow`, `VersionInfo`.
- Produces (namespace `AugmentAdvisor.Core.Advice`):
  - `enum Tier { S, A, B, C }`; `enum Badge { S, A, B, C, FewGames, New }`; `enum LineKind { StrongSynergy, Synergy, Conflict, BestPartner }`
  - `record SynergyLine(LineKind Kind, int PartnerId)`
  - `record CardAdvice(int Slot, int AugmentId, Badge Badge, int Games, SynergyLine? Line, bool Recommended)`
  - `Scoring`: `const double K = 200`, `const int MinCardGames = 30`, `const int MinPairGames = 100`; `static double ShrunkDelta(AugmentRow row)` = `Delta × Games / (Games + K)`; `static double? Lift(ChampionStats stats, int a, int b)` = shrunk `s'` (spec: `s = wr(a,b) − (wr(a) + wr(b) − BaseRate)`, `s' = s × n / (n + K)`), null when the pair is missing, under 100 games, or either single row is missing; `static Tier TierOf(double score)` — S ≥ +3, A ≥ +1, B > −2, C ≤ −2.
  - `static IReadOnlyList<CardAdvice?> Advisor.Advise(ChampionStats stats, IReadOnlyList<int?> cards, IReadOnlyList<int>? held, IReadOnlySet<int> newAugments, Func<int, bool> isNamed)` — one entry per slot; null where the card id is null. `held == null` means unknown.
  - `static string? VersionChoice.Choose(IReadOnlyList<VersionInfo> versions, Func<string, int?> championGames)` — `const int MinChampionGames = 20000`.
- Rules (spec, Data > Rules):
  - Card not in `stats.Augments`: `Badge.New` if in `newAugments`, else `Badge.FewGames` with `Games = 0`. Fewer than 30 games: `Badge.FewGames`. Neither kind is ever recommended or scored.
  - Score = `ShrunkDelta` + sum of non-null `Lift(h, card)` over held (none when held is null). Badge = `TierOf(score)`.
  - Line: if held is non-null, the held augment with the largest `|Lift|`; `≥ +4` StrongSynergy, `≥ +2` Synergy, `≤ −2` Conflict. Otherwise (no held lift reaching ±2, held empty or null): best partner = the named partner (`isNamed`) with the largest `Lift(partner, card)`, if `≥ +2`. Otherwise no line.
  - Recommended: highest score among tiered cards; tie → more games. At most one.
  - Version: versions ordered by `CollectedAt` descending; newest if `championGames(newest) ≥ 20000`, else the next one if it exists, else newest; null for an empty list.

- [ ] **Step 1: Write failing synthetic tests** (`ScoringTests`, `AdvisorTests`, `VersionChoiceTests`) using a `Stats(...)` helper that builds `ChampionStats` with base 50:

```csharp
[Theory] [InlineData(3.0, Tier.S)] [InlineData(2.99, Tier.A)] [InlineData(1.0, Tier.A)] [InlineData(0.99, Tier.B)]
[InlineData(-1.99, Tier.B)] [InlineData(-2.0, Tier.C)]
public void TierOf_uses_spec_cutoffs(double score, Tier tier) => Assert.Equal(tier, Scoring.TierOf(score));

[Fact] public void ShrunkDelta_pulls_small_samples_to_zero()
    => Assert.Equal(5.0 * 200 / 400, Scoring.ShrunkDelta(new AugmentRow(1, 200, 55, 5)), 9);

[Fact] public void Lift_is_pair_minus_additive_expectation_shrunk()
{   var s = Stats(singles: [(1, 1000, 55.0), (2, 1000, 52.0)], pairs: [(1, 2, 300, 61.0)]);
    Assert.Equal((61.0 - (55 + 52 - 50)) * 300 / 500, Scoring.Lift(s, 2, 1)!.Value, 9); }

[Fact] public void Lift_ignores_pairs_under_100_games()
    => Assert.Null(Scoring.Lift(Stats(singles: [(1, 1000, 55.0), (2, 1000, 52.0)], pairs: [(1, 2, 99, 70.0)]), 1, 2));

[Fact] public void Small_sample_card_is_never_recommended()
{   var s = Stats(singles: [(1, 31, 65.0), (2, 5000, 58.0)]);
    var a = Advisor.Advise(s, [1, 2], held: [], newAugments: new HashSet<int>(), isNamed: _ => true);
    Assert.False(a[0]!.Recommended); Assert.True(a[1]!.Recommended); }

[Fact] public void Unknown_and_new_and_unread_cards()
{   var s = Stats(singles: [(1, 1000, 55.0)]);
    var a = Advisor.Advise(s, [1, 7, 8, null], held: null, newAugments: new HashSet<int> { 8 }, isNamed: _ => true);
    Assert.Equal(Badge.FewGames, a[1]!.Badge); Assert.Equal(0, a[1]!.Games);
    Assert.Equal(Badge.New, a[2]!.Badge); Assert.Null(a[3]); }

[Fact] public void Unnamed_partner_is_never_best_partner() { /* pair (1,9) lift +6, isNamed(9) false → no line */ }

[Fact] public void Conflict_beats_best_partner_when_a_held_lift_reaches_minus_two() { /* held lift −3 → Conflict */ }

[Theory] [InlineData(25000, "16.24")] [InlineData(19999, "16.23")] [InlineData(null, "16.23")]
public void Choose_waits_for_20000_games(int? games, string expected) { /* versions 16.24 newer than 16.23 */ }
```

- [ ] **Step 2: Write the local-data worked example** (`WorkedExampleTests`, `[LocalDataFact]` on `testdata/resg/16.23/champions/39.js` and `39.ac.js`). Ids: Back To Basics 1004, Nature is Healing 2043, Ravenous Bind 2077, The Boom and the Bass 3078, Mystic Punch 1058, Biggest Snowball Ever 1329, Dual Wield 1225. `isNamed` = true for all of these; `newAugments` empty.

```csharp
var s = ResgDecoder.Champion(39, "16.23", Load("39.js"), Load("39.ac.js"));
Assert.Equal(49.9, s.BaseRate, 1);
var first = Advisor.Advise(s, [2043, 2077, 3078], held: [1004], new HashSet<int>(), _ => true);
Assert.Equal([Badge.C, Badge.C, Badge.S], first.Select(c => c!.Badge));
Assert.True(first[2]!.Recommended);
Assert.Equal(new SynergyLine(LineKind.BestPartner, 1058), first[2]!.Line);
Assert.Null(first[0]!.Line); Assert.Null(first[1]!.Line);
var second = Advisor.Advise(s, [1058, 1329, 1225], held: [1004, 3078], new HashSet<int>(), _ => true);
Assert.Equal([Badge.S, Badge.C, Badge.C], second.Select(c => c!.Badge));
Assert.True(second[0]!.Recommended);
Assert.Equal(new SynergyLine(LineKind.StrongSynergy, 3078), second[0]!.Line);
Assert.Null(second[1]!.Line);
Assert.Equal(new SynergyLine(LineKind.Conflict, 3078), second[2]!.Line);
```

- [ ] **Step 3: Put the real files in place** (git-ignored, never committed): convert `C:\Users\Owner\AppData\Local\Temp\claude\s\634378713267\scratchpad\resg_1623\39.json` and `39.ac.json` to modules by prefixing `export default ` and writing them to `testdata/resg/16.23/champions/39.js` and `39.ac.js`. If the scratchpad is gone, fetch `https://cdn.resg.top/api/v1/versions/16.23/champions/39.js` and `39.ac.js` (one request per second).
- [ ] **Step 4: Run** `dotnet test --filter Advice` — expected: compile errors, then (after Step 5) failures only where logic is missing.
- [ ] **Step 5: Implement** `Scoring`, `Advisor`, `VersionChoice`. Index pairs in a dictionary keyed by `(min, max)`.
- [ ] **Step 6: Run** `dotnet test --filter Advice` — expected: all pass, worked example not skipped.
- [ ] **Step 7: Commit** `feat: tiers, synergy lift and version choice`.

### Task 4: Augment catalog and name matching

**Files:**
- Create: `src/AugmentAdvisor.Core/Catalog/AugmentCatalog.cs`, `TextSimilarity.cs`
- Create: `tools/fixtures/make_catalog_fixture.py`, output `tests/fixtures/catalog/en_US.json`
- Test: `tests/AugmentAdvisor.Core.Tests/Catalog/CatalogTests.cs`

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Core.Catalog`):
  - `record AugmentInfo(int Id, string Name, string Rarity, bool Aram)`
  - `record NameMatch(AugmentInfo Augment, double Ratio)`
  - `AugmentCatalog`: `static AugmentCatalog FromLcu(JsonNode cherryAugments)`; `IReadOnlyCollection<AugmentInfo> All`; `AugmentInfo? Get(int id)`; `bool IsNamed(int id)` (non-blank name); `NameMatch? Match(string ocrText, double minRatio = 0.75)`.
  - `TextSimilarity`: `static string Normalize(string s)` — NFKC, `ToLowerInvariant`, keep `char.IsLetterOrDigit` and `! ' & - :`, drop everything else including spaces; `static double Ratio(string a, string b)` — Ratcliff/Obershelp as Python `difflib.SequenceMatcher(None, a, b, autojunk=False).ratio()`: `2·M / (|a| + |b|)`, M from recursively taking the longest common block (leftmost in `a`, then leftmost in `b`) and recursing on both sides; empty vs empty = 1.
- LCU table rules (as `montage/augments.py`): entries are `{id, nameTRA, rarity, augmentNameId, augmentSmallIconPath, augmentLargeIconPath}`; skip entries without `id` or `nameTRA`… except keep blank-named ids for `Get`/`IsNamed` (blank names exist, e.g. 3176). `Aram` = `augmentNameId` starts with `ARAM_` or an icon path contains `/Kiwi/`. Names are shared between Arena and ARAM entries: `Match` resolves a name to its ARAM entry when one exists. Blank names never match.

- [ ] **Step 1: Generate the catalog fixture.** `make_catalog_fixture.py` reads `E:\VideoForCreate\.montage-cache\augments\catalog.json` (already ARAM-preferred, one entry per name) and writes LCU-shaped entries `{"id", "nameTRA", "rarity", "augmentNameId": "ARAM_<id>"}` plus two synthetic Arena duplicates (`{"id": 90001, "nameTRA": "Mystic Punch", "augmentNameId": "Arena_MysticPunch"}`, same for `"Dual Wield"` as 90002). Run it: `python tools/fixtures/make_catalog_fixture.py`.
- [ ] **Step 2: Write failing tests** (values pinned with Python difflib on 2026-12-10):

```csharp
[Theory]
[InlineData("Takeem Down Down Dovvn", "Take'em Down Down Down", 0.8947)]
[InlineData("tur Healing,", "Nature is Healing", 0.8)]
[InlineData("Jeweled Gauntiet", "Jeweled Gauntlet", 0.9333)]
[InlineData("秘 术 冲 拳", "秘术冲拳", 1.0)]
public void Ratio_matches_difflib(string a, string b, double expected)
    => Assert.Equal(expected, TextSimilarity.Ratio(TextSimilarity.Normalize(a), TextSimilarity.Normalize(b)), 3);

[Fact] public void Match_prefers_aram_entry_for_shared_names() => Assert.Equal(1058, Catalog().Match("Mystic Punch")!.Augment.Id);
[Fact] public void Match_is_case_insensitive() => Assert.Equal("From Beginning to End", Catalog().Match("From Beginning To End")!.Augment.Name);
[Fact] public void Match_rejects_below_threshold() => Assert.Null(Catalog().Match("qqqq zzzz"));
[Fact] public void Blank_names_are_known_but_unnamed() { /* synthetic table with id 3176 and nameTRA "   " → Get(3176) != null, IsNamed(3176) false */ }
```

- [ ] **Step 3: Run** `dotnet test --filter Catalog` — expected: compile errors.
- [ ] **Step 4: Implement** `TextSimilarity` and `AugmentCatalog` (precompute normalized names once).
- [ ] **Step 5: Run** the filter — expected: pass.
- [ ] **Step 6: Commit** `feat: augment catalog with OCR name matching`.

### Task 5: Screen geometry and card metrics

**Files:**
- Create: `src/AugmentAdvisor.Core/Screen/Rect.cs`, `CardGeometry.cs`, `ScreenMap.cs`, `FrameView.cs`, `CardMetrics.cs`
- Create: `tools/fixtures/make_fixtures.py` (this task writes its `frames` part), output `tests/fixtures/frames/*.png`, `tests/fixtures/frames/frames.json`
- Test: `tests/AugmentAdvisor.Core.Tests/Screen/ScreenMapTests.cs`, `CardMetricsTests.cs`, `tests/AugmentAdvisor.Core.Tests/Png.cs` (StbImageSharp → BGRA)

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Core.Screen`):
  - `readonly record struct Rect(int X, int Y, int Width, int Height)` with `Right`, `Bottom`, `bool IntersectsWith(Rect)`, `bool Contains(Rect)`
  - `CardGeometry` (reference 1920×1080): `RefWidth = 1920`, `RefHeight = 1080`; `Centers(int layout)` → `[590, 960, 1330]` or `[405, 775, 1145, 1515]`; `CardTop = 194`, `CardBottom = 718`, `CardHalf = 162`; `NameTop = 425`, `NameBottom = 466`, `NameHalf = 160`; `InnerInsetY = 60`, `InnerInsetX = 30`, `BorderRing = 12`; `Rect Card(int layout, int slot)`, `Rect Inner(int layout, int slot)`, `Rect NameStrip(int layout, int slot)`, `Rect Pill(int layout, int slot)` = `(cx−150, 110, 300, 74)`, `Rect Tag(int layout, int slot)` = `(cx−34, 72, 68, 32)`, `Rect RerollBand` = `(0, 740, 1920, 50)`.
  - `ScreenMap(int width, int height)`: `Scale = height / 1080.0`, `OffsetX = (width − 1920·Scale) / 2`; `(int X, int Y) ToSource(double refX, double refY)` (floor, clamped inside the frame); `Rect ToSource(Rect reference)` (maps the corners `(X, Y)` and `(Right, Bottom)`, floored); `int Width`, `int Height`.
  - `readonly ref struct FrameView(ReadOnlySpan<byte> Bgra, int Width, int Height, int Stride)`
  - `readonly record struct SlotMetrics(double Gold, double Content, double Border)`
  - `static SlotMetrics CardMetrics.Measure(FrameView frame, ScreenMap map, int layout, int slot)`
- Metric definitions (spike `analyze.py`), all sampled on the 1080p reference grid (each reference pixel reads the source pixel at `ToSource(x + 0.5, y + 0.5)`), so thresholds hold at every resolution:
  - `Gold` = fraction of `Card` pixels with `r > 170 && g > 120 && b < 110 && r − b > 80`
  - `Content` = mean `|Δx|` + mean `|Δy|` of gray (`0.299r + 0.587g + 0.114b`, float) between neighbouring reference pixels over `Inner`
  - `Border` = mean gray of the 12-pixel ring inside `Card`

- [ ] **Step 1: Write `make_fixtures.py frames`.** For four spike screens (two 3-card, two 4-card: `5695819464_1`, `5695819464_2` and the first two 4-card entries of `aug_spike/report.json`), load the full frame from `aug_spike/frames/`, black out everything outside that layout's `Card` rects, save `tests/fixtures/frames/<key>_up.png`. For `5695819464_1` (3 cards, The Boom and the Bass in slot 2) and the first 4-card screen also extract the close frame and the frame after (ffmpeg at `pick_source_time + close_t` and `+ 0.1`, from `aug_spike2/result.json` and `features.json`), masked the same way, as `<key>_close.png`, `<key>_next.png`. Write `frames.json`: `[{file, layout, slots: [{gold, content, border}]}]` computed with the spike's own `gold_fraction`, `content`, `border` on the masked frames. Run: `python tools/fixtures/make_fixtures.py frames C:\Users\Owner\AppData\Local\Temp\claude\s\634378713267\scratchpad`.
- [ ] **Step 2: Write failing tests**

```csharp
[Fact] public void Map_1080p_is_identity() => Assert.Equal(new Rect(428, 194, 324, 524), new ScreenMap(1920, 1080).ToSource(CardGeometry.Card(3, 0)));
[Fact] public void Map_1440p_scales_by_height() => Assert.Equal(new Rect(570, 258, 432, 699), new ScreenMap(2560, 1440).ToSource(CardGeometry.Card(3, 0)));
[Theory] [InlineData(2560, 1080)] [InlineData(3440, 1440)] [InlineData(1920, 1200)] [InlineData(1280, 720)]
public void Cards_stay_centred_and_inside(int w, int h)
{   var m = new ScreenMap(w, h);
    foreach (var layout in new[] { 3, 4 })
        for (var slot = 0; slot < layout; slot++)
            Assert.True(new Rect(0, 0, w, h).Contains(m.ToSource(CardGeometry.Card(layout, slot))));
    var mid = m.ToSource(CardGeometry.Card(3, 1)); Assert.InRange(mid.X + mid.Width / 2.0 - w / 2.0, -1, 1); }

[Theory] [MemberData(nameof(FrameFixtures))]
public void Metrics_match_the_spike(string file, int layout, int slot, double gold, double content, double border)
{   var m = CardMetrics.Measure(Png.Load(file).View, new ScreenMap(1920, 1080), layout, slot);
    Assert.Equal(gold, m.Gold, 0.003); Assert.Equal(content, m.Content, 0.15); Assert.Equal(border, m.Border, 0.5); }

[Fact] public void Metrics_are_scale_invariant()
{   // Upscale an _up fixture to 2560x1440 (nearest neighbour) and measure with ScreenMap(2560, 1440):
    // Content within 10 % and Border within 2 of the 1080p values.
}
```

(`Rect(570, 258, 432, 699)` = card 0 at scale 4/3, offset 0: `428·4/3`, `194·4/3`, `324·4/3`, `524·4/3`, floored.)

- [ ] **Step 3: Run** `dotnet test --filter Screen` — expected: compile errors.
- [ ] **Step 4: Implement** geometry, map and `CardMetrics.Measure` (no allocation per call; read spans).
- [ ] **Step 5: Run** the filter — expected: pass. Also time `Measure` for 7 slots on one 2560×1440 frame in a throwaway test run: report the milliseconds in the commit message body (spike: about 9 ms per 1080p frame for both layouts).
- [ ] **Step 6: Commit** `feat: card geometry and per-slot metrics`.

### Task 6: Augment screen tracker (visibility, close, pick)

**Files:**
- Create: `src/AugmentAdvisor.Core/Screen/TrackerModels.cs`, `AugmentScreenTracker.cs`
- Modify: `tools/fixtures/make_fixtures.py` (add the `replay` part), output `tests/fixtures/screens/replay.json`
- Test: `tests/AugmentAdvisor.Core.Tests/Screen/TrackerTests.cs`, `ReplayTests.cs`

**Interfaces:**
- Consumes: Task 5 `SlotMetrics`; Task 4 `NameMatch` ids.
- Produces (namespace `AugmentAdvisor.Core.Screen`):
  - `record NameRead(int AugmentId, double Ratio)`
  - `record FrameInput(TimeSpan Time, IReadOnlyDictionary<int, SlotMetrics[]> Metrics, IReadOnlyDictionary<int, NameRead?[]> Names)` — `Metrics` holds layouts 3 and 4; `Names` holds the layouts read this frame (may be empty).
  - `record VisibleCards(int Layout, IReadOnlyList<int?> AugmentIds)`
  - `record PickEvent(TimeSpan Time, int Layout, int Slot, int AugmentId)`
  - `AugmentScreenTracker`: `IReadOnlyList<PickEvent> Push(FrameInput frame)`; `VisibleCards? Visible { get; }`; `static bool CardsPresent(SlotMetrics[] slots)`; `bool WantsNames(int layout)` (cards present for that layout in the last frame); `void Reset()`.
- Rules (spike `decide.py`, `gate.py`; constants named in code):
  - `CardsPresent`: every slot `Content > 4 || Gold > 0.1`.
  - Close at frame i of a layout: frames i−5..i−1 all `CardsPresent`; `Σ Content(i−1) > 15`; `Σ Content(i) < 0.45 · Σ Content(i−1)`; `max Content(i) < 6.5`.
  - Picked slot: decided on frame i+1, `argmax_slot (Border_i + Border_{i+1}) / 2`; the event's `Time` is frame i's.
  - Name: the newest read of that slot with `Ratio ≥ 0.75`, time in `[close − 2 s, close)`, taken on a frame where that slot's `Gold < 0.02`. No such read → no event.
  - Gate: some frame in `[close − 0.5 s, close − 0.1 s]` read at least `layout − 1` slots with `Ratio ≥ 0.75`. Not gated → no event.
  - Both layouts close on the same frame: keep the one whose gate frame read the larger fraction of its slots; tie → 3.
  - Visible: a layout is visible while it is `CardsPresent` now and a frame within the last 0.5 s read at least `layout − 1` slots; `AugmentIds` = newest good read per slot in this showing (rerolls replace). Both layouts qualify → larger read fraction. Cleared on a pick, or after 2 frames without qualifying (TAB over the cards ends the read streak and hides the labels).

- [ ] **Step 1: Write `make_fixtures.py replay`.** From `aug_spike2/features.json`, `aug_spike2/result.json` and `aug_spike/report.json`, write `replay.json`: per screen `{key, layout, pick, slot, closeT, names: [spike-1 card names, null where unread], frames: [{t, slots: [{gold, content, border}]}]}` (43 screens; metrics only, no images). Run it.
- [ ] **Step 2: Write failing tests**

```csharp
[Fact] public void Reroll_emptying_one_card_is_not_a_close() { /* one slot's Content drops to 1 for 3 frames, others stay 9 → no event */ }
[Fact] public void Close_without_gate_reads_is_ignored() { /* metrics close perfectly, Names empty throughout → no event, Visible null */ }
[Fact] public void Pick_uses_newest_read_before_close() { /* slot 2 read as A at −1.5 s, B at −0.3 s → event AugmentId B */ }
[Fact] public void Gold_frames_do_not_supply_names() { /* read at −0.2 s on a frame with Gold 0.3 is skipped */ }
[Fact] public void Tab_over_cards_hides_until_reads_return() { /* 3 frames with no reads → Visible null; reads again → Visible set */ }
[Fact] public void Same_frame_close_in_both_layouts_keeps_better_read_layout() { /* … */ }

[Fact] public void Replay_finds_every_logged_pick()
{   // For each of the 43 screens: feed frames at their t (Metrics for the fixture's layout; the other
    // layout gets Content 0). Names: at every frame where a slot has Gold < 0.02 and Content > 4, that
    // slot reads its fixture name (the logged pick for the picked slot) with Ratio 1, ids via the
    // en_US catalog fixture. Expect an event within 0.05 s of closeT with the fixture slot and the
    // pick's id; count = 43 of 43.
}
```

- [ ] **Step 3: Run** `dotnet test --filter "FullyQualifiedName~Tracker|FullyQualifiedName~Replay"` — expected: compile errors.
- [ ] **Step 4: Implement** `AugmentScreenTracker` with a 7-frame history per layout and a 2.5 s read history.
- [ ] **Step 5: Run** — expected: pass, replay 43 of 43.
- [ ] **Step 6: Commit** `feat: augment screen tracker for visibility and picks`.

### Task 7: Game session, live data and local config parsing

**Files:**
- Create: `src/AugmentAdvisor.Core/Session/LiveSnapshot.cs`, `LiveClientParser.cs`, `GameSession.cs`, `GameWatcher.cs`
- Create: `src/AugmentAdvisor.Core/Config/GameConfig.cs`, `ClientSettings.cs`, `Lockfile.cs`
- Create: `tests/fixtures/live/allgamedata.json` (synthetic: two players, fake Riot IDs `Player One#NA1`, `Player Two#NA1`)
- Test: `tests/AugmentAdvisor.Core.Tests/Session/SessionTests.cs`, `Config/ConfigTests.cs`

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Core.Session`):
  - `record LivePlayer(string? RiotId, string ChampionAlias)`; `record LiveSnapshot(double GameTime, string? ActiveRiotId, IReadOnlyList<LivePlayer> Players)`
  - `static LiveSnapshot LiveClientParser.Parse(JsonNode allGameData)` — `gameData.gameTime`; active player `riotId` (fallback `riotIdGameName#riotIdTagLine`, then `summonerName`); per player alias from `rawChampionName` with prefix `game_character_displayname_` removed, else `championName`.
  - `static string? LiveClientParser.MyChampion(LiveSnapshot s)`
  - `GameSession(double firstGameTime)`: `bool HeldKnown` (= `firstGameTime ≤ 10`); `void Observe(LiveSnapshot s)`; `string? ChampionAlias` (most-observed alias for the player; Viego changes name while possessing); `IReadOnlyList<int>? Held` (null when not known); `void OnPick(int augmentId)`.
  - `enum GameEventKind { None, Started, Ended }`; `GameWatcher`: `GameEventKind Update(LiveSnapshot? snapshot, DateTimeOffset now)`; `GameSession? Current`. Ends after 10 s without a snapshot, or when `GameTime` drops by more than 30 s (then `Ended` this call and `Started` on the next).
- Produces (namespace `AugmentAdvisor.Core.Config`):
  - `enum WindowMode { Fullscreen = 0, Windowed = 1, Borderless = 2, Unknown = -1 }`; `static WindowMode GameConfig.ReadWindowMode(string gameCfgText)` (`[General]` `WindowMode=`; spec says verify live)
  - `static string? ClientSettings.ReadLocale(string yamlText)` (line `locale: "en_US"`, quotes optional)
  - `record Lockfile(int Port, string Password)`; `static Lockfile? Lockfile.Parse(string text)` (`LeagueClient:pid:port:password:https`)

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Parse_reads_my_champion_from_raw_name()
    => Assert.Equal("Irelia", LiveClientParser.MyChampion(LiveClientParser.Parse(Load("allgamedata.json"))));
[Fact] public void Session_started_late_has_unknown_held()
{   var s = new GameSession(firstGameTime: 95); s.OnPick(1058); Assert.False(s.HeldKnown); Assert.Null(s.Held); }
[Fact] public void Session_from_start_collects_picks()
{   var s = new GameSession(3); s.OnPick(1004); s.OnPick(3078); Assert.Equal([1004, 3078], s.Held); }
[Fact] public void Champion_is_the_most_observed() { /* Viego ×5, Irelia ×2 → Viego */ }
[Fact] public void Watcher_ends_after_ten_silent_seconds() { /* snapshot at t0, null at t0+9 → None, null at t0+10 → Ended */ }
[Fact] public void Watcher_splits_back_to_back_games() { /* gameTime 1500 then 4 → Ended, then Started with HeldKnown true */ }
[Fact] public void WindowMode_parses() => Assert.Equal(WindowMode.Borderless, GameConfig.ReadWindowMode("[General]\nWidth=2560\nWindowMode=2\n"));
[Fact] public void Locale_parses() => Assert.Equal("zh_CN", ClientSettings.ReadLocale("install:\n  globals:\n    locale: \"zh_CN\"\n"));
[Fact] public void Lockfile_parses() => Assert.Equal(new Lockfile(54321, "abc"), Lockfile.Parse("LeagueClient:1234:54321:abc:https"));
```

- [ ] **Step 2: Run** `dotnet test --filter "FullyQualifiedName~Session|FullyQualifiedName~Config"` — expected: compile errors.
- [ ] **Step 3: Implement** the parsers, `GameSession` and `GameWatcher` (time comes in as arguments; no clocks inside).
- [ ] **Step 4: Run** — expected: pass.
- [ ] **Step 5: Commit** `feat: game session, live data and config parsing`.

### Task 8: resg fetching and data store

**Files:**
- Create: `src/AugmentAdvisor.Core/Data/IResgFetcher.cs`, `ResgHttpFetcher.cs`, `ResgStore.cs`, `ChampionData.cs`
- Test: `tests/AugmentAdvisor.Core.Tests/Data/FetcherTests.cs`, `StoreTests.cs`

**Interfaces:**
- Consumes: Task 1 decoder, Task 3 `VersionChoice`.
- Produces (namespace `AugmentAdvisor.Core.Data`):
  - `interface IResgFetcher { Task<string> GetAsync(string path, CancellationToken ct); }` — `path` like `api/v1/versions.js`; throws `ResgNotFoundException` on 404, `ResgUnavailableException` after retries.
  - `ResgHttpFetcher(HttpMessageHandler? handler = null, TimeProvider? time = null)` — base `https://cdn.resg.top/`, no `?v=` tags (checked 2026-12-10: untagged URLs return the same content, `Cache-Control: no-cache, must-revalidate`), User-Agent `AugmentAdvisor/<AppInfo.Version>`, at least 1 s between request starts, 30 s timeout, 3 retries after 2, 5 and 10 s on network errors, timeouts and 5xx.
  - `record ChampionData(ChampionStats Stats, IReadOnlySet<int> NewAugments, string Version)`
  - `record StoreStatus(IReadOnlyList<VersionInfo> Versions, DateTimeOffset? LastRefresh, string? Error)`
  - `ResgStore(IResgFetcher fetcher, string cacheDir, TimeProvider time)`: `Task RefreshIndexAsync(bool force, CancellationToken ct)` (at most once a day unless forced: `versions.js`, then `champions.js` and `augments.js` for the newest two versions whose `collectedAt` is not cached); `Task<ChampionData?> ForChampionAsync(string alias, CancellationToken ct)` (alias → id via cached `champions.js`; `VersionChoice.Choose`; `<id>.js` and `<id>.ac.js` unless cached for that `collectedAt`); `StoreStatus Status`.
- Cache layout: `<cacheDir>/<version>/<collectedAt as yyyyMMddTHHmmssZ>/<path under the version, .js>`; `<cacheDir>/versions.js` plus `<cacheDir>/index.json` (`lastRefresh`). `NewAugments` = augment ids of the newest version absent from the chosen version (empty when they are the same).

- [ ] **Step 1: Write failing tests** (fake `HttpMessageHandler` recording request times; `FakeTimeProvider`; fake fetcher serving the synthetic fixtures from Task 1; temp cache dirs)

```csharp
[Fact] public async Task Fetcher_spaces_requests_one_second_apart() { /* three GETs → start times ≥ 1 s apart */ }
[Fact] public async Task Fetcher_retries_then_gives_up() { /* handler throws HttpRequestException 4× → ResgUnavailableException, 4 attempts */ }
[Fact] public async Task Fetcher_does_not_retry_404() { /* 404 → ResgNotFoundException, 1 attempt */ }
[Fact] public async Task Fetcher_sends_client_user_agent() { /* header starts with "AugmentAdvisor/" */ }
[Fact] public async Task Store_fetches_champion_once_per_collectedAt() { /* two ForChampionAsync calls → one GET each for 39.js and 39.ac.js */ }
[Fact] public async Task Store_refetches_when_collectedAt_changes() { /* serve new versions.js with a later collectedAt, force refresh → new GETs */ }
[Fact] public async Task Store_uses_cache_when_offline() { /* populate, then fetcher throws → same ChampionData, Status.Error set */ }
[Fact] public async Task Store_returns_null_without_data() { /* empty cache, fetcher throws → null, Status.Error set */ }
[Fact] public async Task Store_returns_null_for_unknown_champion() { /* alias "Nobody" or 404 → null, no exception */ }
[Fact] public async Task Store_prefers_previous_version_below_20000_games() { /* champions.js tm 3506 in 16.24 → Version "16.23"; NewAugments = ids only in 16.24 */ }
```

- [ ] **Step 2: Run** `dotnet test --filter Data` — expected: compile errors.
- [ ] **Step 3: Implement** fetcher and store (write cache files atomically: temp file then move).
- [ ] **Step 4: Run** — expected: pass.
- [ ] **Step 5: Commit** `feat: resg fetcher and on-disk store`.

### Task 9: Windows library and OCR

**Files:**
- Create: `src/AugmentAdvisor.Windows/AugmentAdvisor.Windows.csproj` (`net10.0-windows10.0.19041.0`, `UseWindowsForms`, references Core)
- Create: `src/AugmentAdvisor.Core/Screen/StripImage.cs`, `src/AugmentAdvisor.Core/Screen/ITextReader.cs`, `src/AugmentAdvisor.Core/Screen/SlotReader.cs`
- Create: `src/AugmentAdvisor.Windows/Ocr/WindowsTextReader.cs`
- Modify: `tools/fixtures/make_fixtures.py` (add the `strips` part), output `tests/fixtures/strips/*.png`, `strips.json`
- Create: `tests/AugmentAdvisor.Windows.Tests/AugmentAdvisor.Windows.Tests.csproj` (`net10.0-windows10.0.19041.0`)
- Test: `tests/AugmentAdvisor.Core.Tests/Screen/StripImageTests.cs`, `tests/AugmentAdvisor.Windows.Tests/OcrTests.cs`

**Interfaces:**
- Consumes: Task 4 `AugmentCatalog.Match`; Task 5 `FrameView`, `ScreenMap`, `CardGeometry.NameStrip`; Task 6 `NameRead`.
- Produces:
  - `enum StripVariant { Rgb, MinChannel }`; `static byte[] StripImage.Prepare(FrameView frame, ScreenMap map, int layout, int slot, StripVariant variant)` — BGRA, `OutWidth = 640`, `OutHeight = 82` (twice the 320×41 reference strip), bilinear; `MinChannel` writes `min(r, g, b)` to all three channels (the spike's retry on the darkest channel).
  - `interface ITextReader { string Read(byte[] bgra, int width, int height); string LanguageTag { get; } }`
  - `static NameRead? SlotReader.Read(ITextReader ocr, AugmentCatalog catalog, FrameView frame, ScreenMap map, int layout, int slot)` — `Rgb` first; `MinChannel` only when the first is below 0.75; the better match ≥ 0.75 wins.
  - `WindowsTextReader : ITextReader` (namespace `AugmentAdvisor.Windows.Ocr`): `static WindowsTextReader? TryCreate(string languageTag)` (null when `OcrEngine.TryCreateFromLanguage` fails); `Read` copies into a `SoftwareBitmap` (`Bgra8`, premultiplied) and waits on `RecognizeAsync`; returns `OcrResult.Text`. Never call from the UI thread.

- [ ] **Step 1: Write `make_fixtures.py strips`.** For each of the 43 rows of `aug_spike2/result.json`, take the picked slot's strip at frame `read_t` from `cache_<key>.npz` (`strips[frame, slot]`, 41×320 RGB) and save `tests/fixtures/strips/<key>.png`; write `strips.json`: `[{file, layout, slot, pick}]`. Run it.
- [ ] **Step 2: Write failing tests**

```csharp
// Core
[Fact] public void Prepare_returns_640x82_bgra() => Assert.Equal(640 * 82 * 4, StripImage.Prepare(Blank1080().View, new ScreenMap(1920, 1080), 3, 0, StripVariant.Rgb).Length);
[Fact] public void MinChannel_is_gray() { /* pixel (200,150,90) → (90,90,90) */ }
[Fact] public void SlotReader_retries_on_min_channel() { /* fake reader: Rgb text "zzz", Min text "Mystic Punch" → id 1058 */ }

// Windows (paste each strip at NameStrip(layout, slot) of a black 1920x1080 frame)
[Fact] public void Every_picked_strip_reads_to_the_logged_augment()
{   var ocr = WindowsTextReader.TryCreate("en-US")!;
    // 43 of 43: SlotReader.Read(...)!.AugmentId == catalog id of the logged pick (compare ids, not text case)
}
[Fact] public void Unknown_ocr_language_returns_null() => Assert.Null(WindowsTextReader.TryCreate("xx-XX"));
```

- [ ] **Step 3: Run** `dotnet test` — expected: compile errors.
- [ ] **Step 4: Implement** `StripImage`, `SlotReader`, `WindowsTextReader`.
- [ ] **Step 5: Run** `dotnet test` — expected: pass, 43 of 43 (the spike: 43 of 43; the one name that differs only in letter case — "From Beginning To End" — matches by id).
- [ ] **Step 6: Commit** `feat: Windows OCR reader and strip preparation`.

### Task 10: Evaluation on the user's recordings

**Files:**
- Create: `tools/Eval/Eval.csproj` (`net10.0-windows10.0.19041.0`, console, references Core and Windows), `tools/Eval/Program.cs`, `tools/Eval/FfmpegFrames.cs`, `tools/Eval/Pipeline.cs`
- Create (git-ignored): `eval/screens.json`, `eval/fullgames.json`

**Interfaces:**
- Consumes: Tasks 4-6 and 9 (`CardMetrics`, `AugmentScreenTracker`, `SlotReader`, `WindowsTextReader`, `AugmentCatalog`).
- Produces (namespace `AugmentAdvisor.Core.Engine`, file `src/AugmentAdvisor.Core/Engine/FramePipeline.cs`, used again by Task 14's engine): `record PipelineResult(IReadOnlyList<PickEvent> Picks, VisibleCards? Visible, bool CardsLikely)`; `FramePipeline(AugmentCatalog catalog, ITextReader? ocr)`; `PipelineResult Step(FrameView frame, ScreenMap map, TimeSpan time)` — metrics for both layouts, `SlotReader` for every slot of each layout whose `WantsNames` is true (none when `ocr` is null), `AugmentScreenTracker.Push`; `CardsLikely` = any layout `CardsPresent` or `Visible` set; `void Reset()`. `tools/Eval/Pipeline.cs` only wraps it with reporting.
- `FfmpegFrames.Read(string recording, double start, double duration, int fps = 10)` — `ffmpeg -ss … -t … -i … -an -vf fps=10 -f rawvideo -pix_fmt bgra -` streamed frame by frame (1920×1080).

- [ ] **Step 1: Build the manifests** with a short Python snippet run from the repo root: `eval/screens.json` from `aug_spike2/features.json` (`key, recording, pick, layout, pick_source_time, ocr_names_spike1`) and `eval/fullgames.json` from `aug_spike2/fullgame_5695819464.json` and `fullgame_5694857207.json` (`recording`, `picks[].name`, `picks[].source_t`, skipping `shard: true`).
- [ ] **Step 2: Implement** `FramePipeline` (Core), `FfmpegFrames`, and two commands: `screens` (each screen: decode `[pick_source_time − 3, + 1.5]`, report the pick event nearest the logged time, and the visible names 1.2 s before it against `ocr_names_spike1`) and `fullgame` (whole recording; report picks found within 1 s of a logged pick, names right, events without a logged pick).
- [ ] **Step 3: Run** `dotnet run -c Release --project tools/Eval -- screens eval/screens.json` — expected: `picked augment identified 43/43`, `card names agreeing with spike reads ≥ 132/136`.
- [ ] **Step 4: Run** `dotnet run -c Release --project tools/Eval -- fullgame eval/fullgames.json` — expected: `picks found 8/8, names right 8/8, false events 0`, and `ms per frame` printed (budget: under 25 ms on 1080p frames).
- [ ] **Step 5: If a number falls short,** fix the cause in Core with a new unit test that reproduces it (use superpowers:systematic-debugging), then rerun Steps 3-4. Do not loosen the targets.
- [ ] **Step 6: Commit** `feat: frame pipeline and recording evaluation` with the two result lines in the message body.

### Task 11: Screen capture and the game window

**Files:**
- Create: `src/AugmentAdvisor.Windows/Capture/CapturedFrame.cs`, `IFrameSource.cs`, `DesktopDuplicationSource.cs`, `GameWindow.cs`, `CaptureExclusion.cs`, `NativeMethods.cs`
- Test: `tests/AugmentAdvisor.Windows.Tests/CaptureTests.cs` (`[Trait("Category", "Desktop")]`)

**Interfaces:**
- Produces (namespace `AugmentAdvisor.Windows.Capture`):
  - `sealed class CapturedFrame : IDisposable` — pooled BGRA buffer; `int Width`, `int Height`, `int Stride`, `TimeSpan Time`; `FrameView View`.
  - `interface IFrameSource : IDisposable { CapturedFrame? Capture(Rect screenRect); }`
  - `DesktopDuplicationSource : IFrameSource` — one capture path for Windows 10 and 11 (the builder's choice under the spec's no-visible-border rule: desktop duplication shows no border anywhere, and the overlay is excluded from it). Enumerates adapters and outputs, duplicates the output containing the rect (recreates on monitor change or `DXGI_ERROR_ACCESS_LOST`), `AcquireNextFrame` with a 50 ms timeout (on timeout returns a copy of the last frame), copies only `screenRect` through `CopySubresourceRegion` into a staging texture. Vortice.Direct3D11 and Vortice.DXGI.
  - `record GameWindowInfo(IntPtr Handle, Rect ClientOnScreen, bool Minimized, bool Foreground)`; `static GameWindowInfo? GameWindow.Find()` — process `League of Legends`, window class `RiotWindowClass`; client rect via `GetClientRect` + `ClientToScreen` (physical pixels: the process is PerMonitorV2, Task 14).
  - `static bool CaptureExclusion.Exclude(IntPtr hwnd)` — `SetWindowDisplayAffinity(hwnd, 0x11)` (`WDA_EXCLUDEFROMCAPTURE`, Windows 10 2004+).

- [ ] **Step 1: Write failing desktop tests** (the test host sets PerMonitorV2 via `SetProcessDpiAwarenessContext(-4)` before creating forms)

```csharp
[Fact] public void Captures_a_window_at_physical_pixels()
{   // Borderless topmost form at physical (100,100) 200x200 filled (255,0,0); Capture(new Rect(100,100,200,200))
    // → centre pixel within 3 of (255,0,0) in BGRA order.
}
[Fact] public void Excluded_window_is_not_captured()
{   // A second form, blue, same rect, on top, CaptureExclusion.Exclude → captured centre is still red.
}
[Fact] public void GameWindow_is_null_without_the_game() => Assert.Null(GameWindow.Find());
```

- [ ] **Step 2: Run** `dotnet test --filter Category=Desktop` — expected: compile errors.
- [ ] **Step 3: Implement** capture, window lookup and exclusion.
- [ ] **Step 4: Run** — expected: pass on the user's 150 % monitor. Note in the commit message which monitor and scale it ran on.
- [ ] **Step 5: Commit** `feat: desktop duplication capture and game window lookup`.

### Task 12: Labels and the overlay window

**Files:**
- Create: `src/AugmentAdvisor.Core/Engine/LabelTexts.cs`, `LabelBuilder.cs`, `LabelLayout.cs`
- Create: `src/AugmentAdvisor.Windows/Overlay/LabelRenderer.cs`, `OverlayWindow.cs`, `LabelStyle.cs`
- Test: `tests/AugmentAdvisor.Core.Tests/Engine/LabelBuilderTests.cs`, `LabelLayoutTests.cs`, `tests/AugmentAdvisor.Windows.Tests/RenderPreviewTests.cs`

**Interfaces:**
- Consumes: Task 2 `Strings`, Task 3 `CardAdvice`, Task 4 `AugmentCatalog`, Task 5 geometry.
- Produces:
  - `record LabelTexts(Badge Badge, string BadgeText, string Games, string? Line, LineKind? LineKind, bool Recommended, string RecommendedText)` (namespace `AugmentAdvisor.Core.Engine`)
  - `static IReadOnlyList<LabelTexts?> LabelBuilder.Build(Lang lang, IReadOnlyList<CardAdvice?> advice, AugmentCatalog clientCatalog, bool heldUnknown, bool showSynergy)` — `BadgeText` is `S`/`A`/`B`/`C`, or `label.fewGames` / `label.new`; `Games` = `Strings.GamesCount`, plus ` · ` + `label.heldUnknown` when `heldUnknown`; `Line` uses the partner's name from `clientCatalog` (the game client's language) in `line.*`; `Line` null when `showSynergy` is false.
  - `static IReadOnlyList<Rect> LabelLayout.Pills(ScreenMap map, int layout)` and `Tags(...)` — `CardGeometry.Pill`/`Tag` mapped.
  - `static void LabelRenderer.Draw(Graphics g, ScreenMap map, int layout, IReadOnlyList<LabelTexts?> labels, Lang lang)` — draws relative to the client area's top-left.
  - `OverlayWindow : IDisposable` — layered window (`WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST`), excluded from capture, `UpdateLayeredWindow` with a 32-bpp premultiplied bitmap; `void Show(Rect clientOnScreen, int layout, IReadOnlyList<LabelTexts?> labels, Lang lang)`; `void Hide()`. Must be created and driven on one STA UI thread.
- Look (spec, Label; mockup `docs/superpowers/specs/assets/2026-12-10-augment-overlay-tiers.png`), in reference pixels scaled by `map.Scale`: pill `(cx−150, 110, 300, 74)`, radius 16, fill (10,14,22) alpha 228, border gold (200,170,110) 3 px when recommended else (90,90,90) 2 px; tier square `(cx−140, 118, 58, 58)`, radius 10, fill S (245,184,66), A (64,208,160), B (200,200,200), C (232,104,93), grey (150,150,150) for few games / new; letter 40 px bold (ink (10,14,22)), words in the square at the largest size that fits; games text at `(cx−70, 118)` 20 px grey (150,150,150), or `(cx−70, 132)` when there is no line; line at `(cx−70, 146)` 19 px bold — strong/synergy teal (64,208,160), conflict red (232,104,93), best partner white (240,236,226) — ellipsized to the pill; tag `(cx−34, 72, 68, 32)` radius 8 gold with `RecommendedText` 21 px bold ink. Fonts: Microsoft YaHei UI (zh-Hans), Microsoft JhengHei UI (zh-Hant), Malgun Gothic (ko), Segoe UI (en); augment names in another script fall back through GDI+ font linking.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Builder_uses_words_not_numbers()
{   var t = LabelBuilder.Build(Lang.ZhHans, [Advice(Badge.S, 74285, new SynergyLine(LineKind.BestPartner, 1058), recommended: true)], ZhCatalog(), false, true)[0]!;
    Assert.Equal("S", t.BadgeText); Assert.Equal("7.4万场", t.Games); Assert.Equal("最佳搭配 秘术冲拳", t.Line); Assert.Equal("推荐", t.RecommendedText);
    Assert.DoesNotContain('%', t.Games + t.Line); }
[Fact] public void Builder_marks_unknown_held() => /* Games == "7.4万场 · 未知已选" */;
[Fact] public void Builder_hides_lines_when_synergy_is_off() => /* Line null */;
[Theory] [InlineData(1920, 1080)] [InlineData(2560, 1440)] [InlineData(3440, 1440)] [InlineData(1280, 720)]
public void Pills_and_tags_avoid_cards_names_and_rerolls(int w, int h)
{   // For layouts 3 and 4: every pill and tag lies inside the client, intersects no mapped Card, NameStrip
    // or RerollBand, and no two pills intersect.
}
// Windows: render screen 2 of the worked example (S rec + 强联动 鼓声暴起 低音轰鸣, C, C + 冲突 鼓声暴起 低音轰鸣)
// over tests/fixtures/frames/5695819464_2_up.png upscaled to 2560x1440; save artifacts/label-preview-1440.png.
[Fact] public void Renders_preview_without_error() { /* file exists, size 2560x1440 */ }
```

- [ ] **Step 2: Run** `dotnet test` — expected: compile errors.
- [ ] **Step 3: Implement** builder, layout, renderer and overlay window.
- [ ] **Step 4: Run** `dotnet test` — expected: pass.
- [ ] **Step 5: Check the preview by eye**: open `artifacts/label-preview-1440.png` with the Read tool and compare it with the mockup. Expected: pills above the cards, nothing over card names, no clipped text, the conflict line red. Fix and rerun until it matches.
- [ ] **Step 6: Commit** `feat: tier labels and layered overlay`.

### Task 13: League client, live game and client-info cache

**Files:**
- Create: `src/AugmentAdvisor.Windows/League/LeagueInstall.cs`, `LcuClient.cs`, `LiveClientApi.cs`, `ClientInfoCache.cs`
- Test: `tests/AugmentAdvisor.Windows.Tests/LeagueTests.cs`

**Interfaces:**
- Consumes: Task 7 `LiveClientParser`, `Lockfile`, `ClientSettings`, `GameConfig`; Task 4 `AugmentCatalog.FromLcu`.
- Produces (namespace `AugmentAdvisor.Windows.League`):
  - `static string? LeagueInstall.Find()` — directory of the running `LeagueClientUx.exe`, else the first of `C:\`, `D:\`, `E:\` + `Riot Games\League of Legends` that exists.
  - `static (int Port, string Token)? LcuClient.ParseCommandLine(string commandLine)` — `--app-port=` and `--remoting-auth-token=`.
  - `static LcuClient? LcuClient.Connect()` — command line of `LeagueClientUx.exe` via `System.Management` (`Win32_Process`), else `<install>\lockfile`; `Task<JsonNode> GetAsync(string path, CancellationToken ct)` over `https://127.0.0.1:<port>` with basic auth `riot:<token>`; certificate errors accepted only for host `127.0.0.1`.
  - `LiveClientApi(HttpMessageHandler? handler = null)`: `Task<LiveSnapshot?> TryGetAsync(CancellationToken ct)` — `https://127.0.0.1:2999/liveclientdata/allgamedata`, 1.5 s timeout, null on any failure; same certificate rule.
  - `record ClientInfo(string Locale, JsonNode AugmentTable, DateTimeOffset SavedAt)`; `ClientInfoCache(string path)`: `Task<ClientInfo?> RefreshAsync(LcuClient? lcu, string? installDir, CancellationToken ct)` — with the client: `/riotclient/region-locale` (`locale`) and `/lol-game-data/assets/v1/cherry-augments.json`, saved to `client.json`; without it: the saved file, with `ClientSettings.ReadLocale` of `<install>\Config\LeagueClientSettings.yaml` overriding the locale when present; null when neither exists.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void ParseCommandLine_reads_port_and_token()
    => Assert.Equal((61234, "tok-en"), LcuClient.ParseCommandLine("\"C:/x/LeagueClientUx.exe\" --app-port=61234 --remoting-auth-token=tok-en --x"));
[Fact] public async Task LiveClient_returns_snapshot() { /* fake handler serves tests/fixtures/live/allgamedata.json → MyChampion "Irelia" */ }
[Fact] public async Task LiveClient_returns_null_when_closed() { /* handler throws HttpRequestException → null */ }
[Fact] public async Task Cache_falls_back_to_saved_file_and_yaml_locale() { /* no lcu, saved en_US, yaml zh_TW → Locale zh_TW */ }
```

- [ ] **Step 2: Run** — expected: compile errors.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — expected: pass. If the League client is running, also run `dotnet run --project tools/Eval -- client` (add this small command) and confirm it prints the locale and the augment count; skip if it is not running and say so in the commit message.
- [ ] **Step 5: Commit** `feat: League client, live game and client info`.

### Task 14: Engine, tray app, settings and diagnostics

**Files:**
- Create: `src/AugmentAdvisor.Core/Engine/AdvisorEngine.cs`, `ILabelSink.cs`, `OverlayPolicy.cs`, `CaptureSchedule.cs`
- Create: `src/AugmentAdvisor.Core/Engine/Settings.cs`
- Create: `src/AugmentAdvisor/AugmentAdvisor.csproj` (`WinExe`, `net10.0-windows10.0.19041.0`, `UseWindowsForms`, `ApplicationHighDpiMode` `PerMonitorV2`, `ApplicationIcon`), `Program.cs`, `App/TrayApp.cs`, `App/GameLoop.cs`, `App/Log.cs`
- Create: `src/AugmentAdvisor.Windows/Diagnostics/DiagnosticsWriter.cs`
- Test: `tests/AugmentAdvisor.Core.Tests/Engine/EngineTests.cs`, `OverlayPolicyTests.cs`, `SettingsTests.cs`; `tests/AugmentAdvisor.Windows.Tests/DiagnosticsTests.cs`

**Interfaces:**
- Consumes: everything above.
- Produces:
  - `interface ILabelSink { void Show(int layout, IReadOnlyList<LabelTexts?> labels); void Hide(); }`
  - `AdvisorEngine(AugmentCatalog clientCatalog, ITextReader? ocr, ILabelSink sink, Func<Lang> lang, Func<bool> showSynergy)`: `void StartGame(GameSession session, ChampionData? data)`; `void EndGame()` (hides labels, resets the pipeline); `EngineTick OnFrame(FrameView frame, TimeSpan time)` → `record EngineTick(TimeSpan NextDelay, IReadOnlyList<PickEvent> Picks, VisibleCards? Visible)`. Per frame: `FramePipeline.Step` with a `ScreenMap` of the frame's size; a new frame size resets the pipeline; `NextDelay = CaptureSchedule.Next(result.CardsLikely)`; picks go to `session.OnPick`; when `Visible` is set and data exists, `Advisor.Advise` with `session.Held` and `LabelBuilder.Build` → `sink.Show`, else `sink.Hide`. With `ocr == null` or `data == null` it never shows labels.
  - `static TimeSpan CaptureSchedule.Next(bool cardsLikely)` — 100 ms when any layout `CardsPresent` or visible, else 333 ms (spec: 2-4 fps idle, 10 fps while cards are up).
  - `static bool OverlayPolicy.ShouldShow(bool exists, bool minimized, bool foreground, int width, int height, WindowMode mode, bool enabled)` — false when there is no game window, it is minimized or not in the foreground, its client area is empty, the game is fullscreen, or labels are turned off. The game loop fills it from `GameWindowInfo`.
  - `record Settings(bool ShowLabels = true, bool ShowSynergy = true, string? Language = null, bool Diagnostics = false)`; `static Settings Settings.Load(string path)` (defaults on missing or broken file); `void Save(string path)`.
  - `DiagnosticsWriter(string root)`: `void SaveScreen(string gameStamp, int layout, IReadOnlyList<byte[]> strips, object decision)` — writes only the 640×82 strip PNGs and a JSON of reads, metrics around the close and the pick; never a full frame.
  - `TrayApp : ApplicationContext` — `NotifyIcon` menu from Task 2 keys: status lines (disabled items: waiting / in game, data and per-champion version, OCR, fullscreen warning, held unknown), toggles (show labels, show synergy, save diagnostics), language submenu (`tray.languageAuto` + four `NativeName`s), open log folder, About (`about.text`), exit. Rebuilds texts when the language changes.
  - `GameLoop` — background worker: at app start `ResgStore.RefreshIndexAsync(false)` and `ClientInfoCache.RefreshAsync`; then polls `LiveClientApi` every 2 s and feeds `GameWatcher`; on `Started`: client info, OCR reader for `Languages.OcrTag(locale)`, `ResgStore.RefreshIndexAsync(false)` and `ForChampionAsync(alias)`, `engine.StartGame`; capture thread: `GameWindow.Find` once a second, `WindowMode` from `game.cfg`, `OverlayPolicy`, `Capture(client rect)`, `engine.OnFrame`, sleeps `NextDelay`; the label sink marshals to the UI thread's `OverlayWindow`. On `Ended`: `engine.EndGame`.
  - `Program.Main` — single instance (`Local\AugmentAdvisor`; second start shows `error.alreadyRunning` and exits), log to `%LOCALAPPDATA%\AugmentAdvisor\logs\`, then `Application.Run(new TrayApp(...))`.

- [ ] **Step 1: Write failing tests**

```csharp
[Fact] public void Engine_shows_labels_then_records_the_pick()
{   // Fake OCR: a dictionary from the exact bytes StripImage.Prepare produces for each slot of 5695819464_1_up
    // (Rgb variant) to that slot's name (Nature is Healing, Ravenous Bind, The Boom and the Bass); fake sink.
    // GameSession(firstGameTime: 3) with Back To Basics (1004) already picked; ChampionData built in the test with invented rows for 1004, 2043, 2077 and 3078.
    // Feed tests/fixtures/frames/5695819464_1_up.png for 0.6 s at 100 ms → sink.Show with 3 labels.
    // Then feed the same screen's _close and _next frames → Picks has 3078 → session.Held ends with 3078, sink.Hide.
}
[Fact] public void Engine_without_ocr_never_shows() { /* ocr null → no Show */ }
[Fact] public void Engine_end_game_hides_and_resets() { /* EndGame → Hide; next frames need a fresh 0.5 s of reads */ }
[Fact] public void Engine_resets_tracker_on_frame_size_change() { /* 1920x1080 frames then 2560x1440 → no close fires across the switch */ }
[Theory]
[InlineData(false, false, true, 2560, 1440, WindowMode.Borderless, true, false)]
[InlineData(true, true, true, 2560, 1440, WindowMode.Borderless, true, false)]
[InlineData(true, false, false, 2560, 1440, WindowMode.Borderless, true, false)]
[InlineData(true, false, true, 0, 0, WindowMode.Borderless, true, false)]
[InlineData(true, false, true, 2560, 1440, WindowMode.Fullscreen, true, false)]
[InlineData(true, false, true, 2560, 1440, WindowMode.Borderless, false, false)]
[InlineData(true, false, true, 2560, 1440, WindowMode.Borderless, true, true)]
public void OverlayPolicy_cases(bool exists, bool minimized, bool foreground, int w, int h, WindowMode mode, bool enabled, bool show)
    => Assert.Equal(show, OverlayPolicy.ShouldShow(exists, minimized, foreground, w, h, mode, enabled));
[Fact] public void Schedule_is_ten_fps_with_cards() => Assert.Equal(TimeSpan.FromMilliseconds(100), CaptureSchedule.Next(true));
[Fact] public void Settings_roundtrip_and_defaults() { /* save/load equal; garbage file → defaults */ }
[Fact] public void Diagnostics_write_only_strips() { /* every PNG written is 640x82; one JSON */ }
```

- [ ] **Step 2: Run** `dotnet test` — expected: compile errors.
- [ ] **Step 3: Implement** engine, policy, schedule (Core), settings, diagnostics, tray, game loop, program.
- [ ] **Step 4: Run** `dotnet test` — expected: pass.
- [ ] **Step 5: Smoke run.** `dotnet run --project src/AugmentAdvisor` in the background; after 5 s the log contains `started` and `waiting for a game`; a second `dotnet run` prints the already-running message; stop the first by its process id only.
- [ ] **Step 6: Commit** `feat: engine, tray app, settings and diagnostics`.

### Task 15: Publish and README

**Files:**
- Create: `README.md`, `README.zh-CN.md`, `build/publish.ps1`, `src/AugmentAdvisor/app.ico` (simple placeholder: a gold "S" on navy; replace when the product is named)

- [ ] **Step 1: Write `build/publish.ps1`** running the Global Constraints publish command into `artifacts/publish/`, then printing the exe size in MB and its SHA-256.
- [ ] **Step 2: Run** `powershell -File build/publish.ps1` — expected: `artifacts/publish/AugmentAdvisor.exe`, size printed. Over 80 MB: report the size and what is in it; do not trim (WinForms does not support trimming).
- [ ] **Step 3: Smoke the published exe** as in Task 14 Step 5 (start, log lines, stop by its process id).
- [ ] **Step 4: Write the READMEs**: what it does (tier labels above augment cards; synergy words), requirements (Windows 10 2004+ or 11, borderless or windowed game, the client language's Windows OCR), statistics from resg.top, tiers instead of win rates and why (Riot's developer policy), what it never does (game process, input, picks), privacy (nothing sent anywhere; diagnostics stay local), settings and log locations. No licence section until the user decides.
- [ ] **Step 5: Commit** `chore: publish script and READMEs`.

### Task 16: Live verification with the user

This task needs the user to play. Ask before each step; record results in `docs/verification/2026-12-xx-live.md` (date of the run).

- [ ] **Step 1: Ask the user** to start `artifacts/publish/AugmentAdvisor.exe`, turn on Save diagnostics, and play one ARAM Mayhem game in borderless at their 2560×1440. Meanwhile Insights Capture still logs picks (it is the ground truth).
- [ ] **Step 2: After the game,** read the app log and diagnostics: every card screen shown, names read, each pick compared with the Insights log for that game (`python -m montage candidates <recording>` in `E:\VideoForCreate` lists `insights_log` picks), labels placed (diagnostics include the client size), CPU (log the process's average CPU per minute during the game; target well under 5 % between card screens).
- [ ] **Step 3: Confirm `WindowMode`**: `game.cfg` value while the game ran in borderless; fix `WindowMode` mapping in Task 7 code if it differs from 2.
- [ ] **Step 4: Ask for the remaining cases** when they come up in the user's normal play: a 4-card screen (Jhin guest), another window size, the Chinese client with and without the Chinese OCR language, a friend's PC. Turn each diagnostics folder with a miss into a fixture and a failing test before fixing.
- [ ] **Step 5: Commit** the verification notes and any fixes, each fix with its own test.

---

## Self-review notes

- Spec coverage: intent and decisions (Tasks 3, 12), goals 1-2 (3, 12), goal 3 (6, 10), goal 4 (9, 15; Leagueforge install deferred by the spec), goal 5 (2, 12, 14), goal 6 (8); anti-goals (Global Constraints; 12 tests for no numbers and placement; 11 uses capture only); layout and 3/4 cards (5, 6); parts 1-8 (7, 11, 9, 6, 8, 12, 14, 14); data rules and worked example (1, 3, 8); localization (2, 12, 14); game window (7, 14); verification (5, 6, 9, 10, 16).
- Open for the user, not blocking: product name (one constant plus folder names), repo visibility and licence (no remote, no licence file yet).
