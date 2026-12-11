# Plugin hand-over Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** When the Lobby Buddy Pengu plugin runs in the League client, the app offers to hand its duplicate tools over
to it; once handed over, the window hides Shuffle, Decline and the bench and the four automatic switches are paused.

**Architecture:** The pure rules live in `LobbyBuddy.Core/Plugin`:
- `HandOver` computes the switches the tools act on.
- `PenguPlugin` reads a module list and a folder.
- `PluginWatch` checks on connect and every 30 s.

`LobbyBuddy.Windows` supplies the probe that reads the client's modules. The tray app gives the hub the effective
settings, and gives the window the real settings plus whether the plugin runs.

**Tech Stack:** .NET 10, WPF, xunit v3, `Microsoft.Extensions.TimeProvider.Testing`.

**Spec:** `docs/superpowers/specs/2026-12-11-plugin-handover-design.md`

## Global Constraints

- **Plugin counts as running** when both hold:
  - A running `LeagueClientUx.exe` has a module `core.dll`, or a `version.dll` outside the Windows folder whose link
    target is a `core.dll`.
  - That `core.dll`'s folder has `plugins\lobby-buddy\index.js` or `plugins\room-shuffle\index.js`. `index.js_` does
    not count.
  - Any client process may match.
- **Checks:** on connect, then every 30 s while connected. On disconnect, the result is false at once.
- **Unreadable is not running:** unreadable modules, a link that cannot be resolved, or any exception all mean not
  running. The probe never throws.
- **Read-only:** never open `datastore` or `config`, and never write to the Pengu folder or the client.
- **Setting:** `settings.json` gets `pluginHandOver`, with `null` (not decided), `true` or `false`. An old file loads
  as `null`.
- **Handed over** = plugin running AND `PluginHandOver == true`:
  - Paused: `AutoAccept`, `AutoSwitch`, `SwitchPrompt` and `BringToFront` act as false.
  - Saved values never change.
- **Every user-visible text** is in En, ZhHans, ZhHant and Ko, with the exact copy in Task 4.
- **Logs** say only whether the plugin runs and the decision, never a path.
- **Tests:** never touch the network, a real client or `D:\Pengu Loader`.
  - Run the Windows tests only when `League of Legends.exe` is not running; otherwise run Core only.
  - `TreatWarningsAsErrors` stays on.
- **Commits** end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Plugin turned off in Leagueforge** (`index.js_`) while the client still has Pengu loaded: not running, and the
   app's tools stay. Task 2: `Installed_is_false_for_a_turned_off_plugin`.
2. **Client modules unreadable** (elevated client, access denied, the process exits mid-read): not running, no crash,
   nothing logged with a path. Task 2: `Probe_is_false_when_reading_modules_throws`.
3. **A switch flipped while handed over** (for example labels) must save the real switches, not the paused ones.
   Task 5: `A_switch_flipped_while_handed_over_keeps_the_paused_switches_saved`.
4. **Hand-over while an auto accept waits** (its 1–3 s delay): no accept is sent. Task 1:
   `Handing_over_cancels_a_waiting_auto_accept`.
5. **A check that finishes after the disconnect** must not set "running" again. Task 3:
   `A_check_after_the_disconnect_does_not_count`.

---

### Task 1: The setting and the hand-over rule

**Files:**
- Modify: `src/LobbyBuddy.Core/Engine/Settings.cs:9-11` (add the last parameter `bool? PluginHandOver = null`)
- Create: `src/LobbyBuddy.Core/Plugin/HandOver.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Plugin/HandOverTests.cs`, `tests/LobbyBuddy.Core.Tests/Engine/SettingsTests.cs`,
  `tests/LobbyBuddy.Core.Tests/Lobby/LobbyHubTests.cs`

**Interfaces:**
- Produces:
  - `Settings.PluginHandOver` (`bool?`)
  - `HandOver.Active(Settings settings, bool pluginRunning) -> bool`
  - `HandOver.Effective(Settings settings, bool pluginRunning) -> Settings`

- [ ] **Step 1: Write the failing tests**

```csharp
// SettingsTests
[Fact]
public void Plugin_hand_over_is_undecided_in_an_old_file_and_roundtrips()
{
    // A settings file written before this version has no pluginHandOver.
    File.WriteAllText(path, """{ "autoAccept": true }""");
    Assert.Null(Settings.Load(path).PluginHandOver);
    new Settings(PluginHandOver: true).Save(path);
    Assert.Contains("\"pluginHandOver\": true", File.ReadAllText(path));
    Assert.True(Settings.Load(path).PluginHandOver);
    new Settings(PluginHandOver: false).Save(path);
    Assert.False(Settings.Load(path).PluginHandOver);
}

// HandOverTests
[Theory]
[InlineData(true, true, true)]
[InlineData(true, false, false)]   // plugin not running
[InlineData(false, true, false)]   // refused
[InlineData(null, true, false)]    // not decided
public void Active_needs_the_running_plugin_and_a_yes(bool? handOver, bool running, bool expected) =>
    Assert.Equal(expected, HandOver.Active(new Settings(PluginHandOver: handOver), running));

[Fact]
public void Effective_pauses_the_four_duplicate_switches_and_keeps_the_rest()
{
    var s = new Settings(ShowLabels: true, ShowSynergy: false, Language: "ko", AutoSwitch: true, AutoAccept: true,
        SwitchPrompt: true, BringToFront: true, PluginHandOver: true);
    Assert.Equal(s with { AutoSwitch = false, AutoAccept = false, SwitchPrompt = false, BringToFront = false },
        HandOver.Effective(s, pluginRunning: true));
    Assert.Same(s, HandOver.Effective(s, pluginRunning: false));
}

// LobbyHubTests: the Harness gains `public bool PluginRunning { get; set; }` and builds the hub with
// `() => HandOver.Effective(Settings, PluginRunning)`.
[Fact]
public void Handing_over_cancels_a_waiting_auto_accept()
{
    using var h = new Harness(new Settings(AutoAccept: true, PluginHandOver: true));
    var lcu = h.Connect();
    h.Phase("ReadyCheck");
    Assert.True(h.Hub.Snapshot.Ready.AutoAcceptPending);
    h.PluginRunning = true;
    h.Hub.SettingsChanged();
    Assert.False(h.Hub.Snapshot.Ready.AutoAcceptPending);
    h.Clock.Advance(TimeSpan.FromSeconds(4));
    Assert.DoesNotContain(AcceptPath, Posts(lcu));
}

[Fact]
public void Handing_over_drops_a_waiting_auto_switch()
// Modeled on A_disconnect_drops_a_pending_auto_switch_retry: AutoSwitch on and PluginHandOver true; a post moves me
// but the seat is taken, so the switch waits. Then PluginRunning = true and SettingsChanged(): the seat frees up and
// a later poll sends no move.
```

- [ ] **Step 2: Run to see them fail**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Expected: build errors (`PluginHandOver` and `HandOver` do not exist).

- [ ] **Step 3: Implement**
  - Add the parameter to `Settings`. Its doc says: null = not decided; true = handed over while the plugin runs;
    false = refused.
  - Write `HandOver` as a static class in namespace `LobbyBuddy.Core.Plugin`. When not active, `Effective` returns
    the same instance.

- [ ] **Step 4: Run the Core tests**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Expected: all pass.

- [ ] **Step 5: Commit** `git commit -m "Settings: hand the duplicate tools over to the Pengu plugin"`

### Task 2: Detecting the plugin

**Files:**
- Create: `src/LobbyBuddy.Core/Plugin/PenguPlugin.cs`, `src/LobbyBuddy.Core/Plugin/IPluginProbe.cs`,
  `src/LobbyBuddy.Windows/League/PenguPluginProbe.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Plugin/PenguPluginTests.cs`, `tests/LobbyBuddy.Windows.Tests/PenguPluginProbeTests.cs`

**Interfaces:**
- Produces:
  - `PenguPlugin.LoadedFolder(IEnumerable<string> modulePaths, string windowsDir, Func<string, string?> linkTarget) -> string?`
  - `PenguPlugin.Installed(string penguFolder, Func<string, bool> fileExists) -> bool`
  - `IPluginProbe { bool IsRunning(); }` (namespace `LobbyBuddy.Core.Plugin`)
  - `PenguPluginProbe(Func<IReadOnlyList<IReadOnlyList<string>>>? clientModules = null) : IPluginProbe`. Its
    `clientModules` returns one path list per `LeagueClientUx` process. The default reads
    `Process.GetProcessesByName("LeagueClientUx")` and each one's `Modules`, and skips a process whose modules throw.

- [ ] **Step 1: Write the failing tests**

```csharp
// PenguPluginTests (Windows dir C:\WINDOWS, compared case-insensitively)
[Fact]
public void LoadedFolder_is_the_folder_of_core_dll() =>
    Assert.Equal(@"D:\Pengu Loader", PenguPlugin.LoadedFolder(
        [@"C:\WINDOWS\SYSTEM32\VERSION.dll", @"D:\Pengu Loader\core.dll"], @"C:\Windows", _ => null));

[Fact]
public void LoadedFolder_follows_a_version_dll_link_outside_windows() =>
    Assert.Equal(@"E:\Pengu", PenguPlugin.LoadedFolder([@"C:\Riot Games\League of Legends\version.dll"], @"C:\Windows",
        p => p.EndsWith("version.dll", StringComparison.OrdinalIgnoreCase) ? @"E:\Pengu\core.dll" : null));

[Fact]
public void LoadedFolder_is_null_without_pengu()
{
    Assert.Null(PenguPlugin.LoadedFolder([@"C:\WINDOWS\SYSTEM32\VERSION.dll"], @"C:\Windows", _ => @"x\core.dll"));
    Assert.Null(PenguPlugin.LoadedFolder([@"C:\Riot Games\League of Legends\version.dll"], @"C:\Windows", _ => null));
}

[Theory]
[InlineData(@"D:\P\plugins\lobby-buddy\index.js", true)]
[InlineData(@"D:\P\plugins\room-shuffle\index.js", true)]   // the plugin's old name
[InlineData(@"D:\P\plugins\other\index.js", false)]
public void Installed_needs_the_plugins_index_js(string existing, bool expected) =>
    Assert.Equal(expected, PenguPlugin.Installed(@"D:\P", p => string.Equals(p, existing, StringComparison.OrdinalIgnoreCase)));

[Fact]
public void Installed_is_false_for_a_turned_off_plugin() =>
    Assert.False(PenguPlugin.Installed(@"D:\P", p => p.EndsWith("index.js_", StringComparison.Ordinal)));

// PenguPluginProbeTests: a temp folder stands in for Pengu Loader; no real process is read.
[Fact] public void Probe_is_true_when_a_client_loaded_core_dll_and_the_plugin_is_there()
// temp\core.dll listed as a module; temp\plugins\lobby-buddy\index.js written → true
[Fact] public void Probe_is_false_for_a_turned_off_plugin()   // only index.js_ written → false
[Fact] public void Probe_is_false_without_a_client()          // clientModules returns [] → false
[Fact] public void Probe_is_false_when_reading_modules_throws() // clientModules throws Win32Exception → false
```

- [ ] **Step 2: Run to see them fail**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Expected: build errors.

- [ ] **Step 3: Implement**
  - **`PenguPlugin`**, a static class in Core:
    - For each path: when the file name is `core.dll`, return its folder.
    - For a `version.dll` that is not under `windowsDir + "\"`, use `linkTarget(path)`. When that target's file name is
      `core.dll`, return the target's folder.
  - **`Installed`** checks `Path.Combine(folder, "plugins", name, "index.js")` for `lobby-buddy` and `room-shuffle`.
  - **The probe:**
    - Its link target is `new FileInfo(p).ResolveLinkTarget(true)?.FullName`, with errors giving null.
    - Its Windows folder is `Environment.GetFolderPath(Environment.SpecialFolder.Windows)`.
    - `File.Exists` checks the files.
    - Everything is wrapped so any exception returns false.

- [ ] **Step 4: Run the tests**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Then, only when `League of Legends.exe` is not running: `dotnet test --project tests/LobbyBuddy.Windows.Tests -- --filter-class "*PenguPluginProbeTests*"`
  - Expected: all pass.

- [ ] **Step 5: Commit** `git commit -m "Detect the Lobby Buddy Pengu plugin in the running client"`

### Task 3: Checking on connect and every 30 seconds

**Files:**
- Create: `src/LobbyBuddy.Core/Plugin/PluginWatch.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Plugin/PluginWatchTests.cs`

**Interfaces:**
- Consumes: `IPluginProbe` (Task 2).
- Produces:
  - `PluginWatch(IPluginProbe probe, TimeProvider time, Action<string>? log = null) : IDisposable`
  - `public static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);`
  - `bool Running { get; }`
  - `event Action? Changed`, raised on whichever thread checked, only when `Running` changes
  - `void OnLinkState(LinkState state, ILcuApi? api)`, the same shape as `ClientLink.StateChanged`

- [ ] **Step 1: Write the failing tests** (a fake probe counts its calls and returns a settable value; a
  `FakeTimeProvider` drives the timer)

```csharp
[Fact]
public void Connecting_checks_at_once_and_every_30_seconds()
{
    probe.Value = true;
    watch.OnLinkState(LinkState.Socket, null);
    Assert.Equal(1, probe.Calls);
    Assert.True(watch.Running);
    Assert.Equal(1, changes);
    clock.Advance(TimeSpan.FromSeconds(30));
    Assert.Equal(2, probe.Calls);
    Assert.Equal(1, changes);           // unchanged: no event
    probe.Value = false;
    clock.Advance(TimeSpan.FromSeconds(30));
    Assert.False(watch.Running);
    Assert.Equal(2, changes);
}

[Fact]
public void A_disconnect_clears_at_once_and_stops_checking()
{
    probe.Value = true;
    watch.OnLinkState(LinkState.Socket, null);
    watch.OnLinkState(LinkState.Disconnected, null);
    Assert.False(watch.Running);
    Assert.Equal(2, changes);
    clock.Advance(TimeSpan.FromMinutes(2));
    Assert.Equal(1, probe.Calls);
}

[Fact]
public void A_second_connected_state_does_not_start_a_second_timer()
// Socket then Polling: 2 calls at once, and 3 calls after 30 s, not 4.

[Fact]
public void A_check_after_the_disconnect_does_not_count()
// The probe's IsRunning calls watch.OnLinkState(Disconnected) before returning true: Running stays false.

[Fact]
public void A_throwing_probe_counts_as_not_running()
// IsRunning throws: Running false, nothing escapes, and one log line without the exception message.

[Fact]
public void Changes_are_logged_without_paths()
// Logs "Pengu plugin running: yes", then "Pengu plugin running: no".
```

- [ ] **Step 2: Run to see them fail**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*PluginWatchTests*"`
  - Expected: build errors.

- [ ] **Step 3: Implement**
  - A lock guards the state; `Changed` and the log are raised outside the lock.
  - A generation number goes up on every link change. A check whose generation is stale is dropped.
  - The timer is `time.CreateTimer(_ => Check(), null, Interval, Interval)`, created once per connection and
    disposed on disconnect and in `Dispose`.

- [ ] **Step 4: Run the Core tests**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Expected: all pass.

- [ ] **Step 5: Commit** `git commit -m "Check for the Pengu plugin on connect and every 30 seconds"`

### Task 4: What the window shows

**Files:**
- Modify:
  - `src/LobbyBuddy.Core/Ui/WindowView.cs`: `ToggleKey.HandOver`, the new records, and two new last parameters of
    `WindowView`
  - `src/LobbyBuddy.Core/Ui/WindowViewBuilder.cs`
  - `src/LobbyBuddy.Core/Localization/Strings.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Ui/WindowViewBuilderTests.cs`

**Interfaces:**
- Consumes: `HandOver.Active` (Task 1).
- Produces:
  - `enum ToggleKey { …, HandOver }`
  - `record OfferView(string Title, string Body, string Accept, string Decline)`
  - `record HandedOverView(string Line, string Hint)`
  - `WindowView(…, Lang Lang, OfferView? Offer = null, HandedOverView? HandedOver = null)`. Update its doc:
    `IdleText` is set exactly when none of Lobby, Ready, Bench and HandedOver is.
  - `WindowViewBuilder.Build(HubSnapshot hub, string? dataLine, Settings settings, Lang lang, ChampionRates? rates = null, bool pluginRunning = false)`

**Rules:**
- **Offer:** shown while `pluginRunning && settings.PluginHandOver is null`.
- **While `HandOver.Active`:**
  - Lobby, Ready, Bench and IdleText are null, and HandedOver is set.
  - The switches leave out AutoAccept, AutoSwitch, SwitchPrompt and BringToFront.
- **While `pluginRunning`:** the switches start with `HandOver`. It is on when `PluginHandOver == true`, with
  `tools.handOver` and `desc.handOver`.
- **Hint list:**
  - `plugin.autoAccept` if `settings.AutoAccept`.
  - `plugin.autoSwitch` if `settings.AutoSwitch`.
  - Then always `plugin.declineAfterAccept` and `plugin.benchSwap`.
  - Joined with `list.separator`, and put into `handover.hint`.

**Copy** (exact):

| key | En | ZhHans | ZhHant | Ko |
|---|---|---|---|---|
| offer.title | The Lobby Buddy Pengu plugin is running in the client | 开黑助手 Pengu 插件正在客户端里运行 | 開黑助手 Pengu 插件正在客戶端裡執行 | Lobby Buddy Pengu 플러그인이 클라이언트에서 실행 중입니다 |
| offer.body | It has Shuffle, Decline, the bench and the automatic tools too. | 分队、拒绝、替补席和自动功能它都有。 | 分隊、拒絕、替補席和自動功能它都有。 | 팀 섞기, 거절, 벤치와 자동 기능이 플러그인에도 있습니다. |
| offer.accept | Hand over to the plugin | 交给插件 | 交給插件 | 플러그인에 맡기기 |
| offer.decline | No thanks | 不用了 | 不用了 | 괜찮아요 |
| handover.note | Shuffle, Decline and the bench come from the Lobby Buddy Pengu plugin in the client. | 分队、拒绝和替补席由客户端里的开黑助手 Pengu 插件提供。 | 分隊、拒絕和替補席由客戶端裡的開黑助手 Pengu 插件提供。 | 팀 섞기, 거절, 벤치는 클라이언트의 Lobby Buddy Pengu 플러그인이 제공합니다. |
| handover.hint | These are off in the plugin by default; turn them on in the gear at the client's top right if you want them: {0} | 插件里这些默认是关的，需要的话在客户端右上角的齿轮里打开：{0} | 插件裡這些預設是關的，需要的話在客戶端右上角的齒輪裡打開：{0} | 플러그인에서는 기본적으로 꺼져 있습니다. 필요하면 클라이언트 오른쪽 위 톱니바퀴에서 켜세요: {0} |
| tools.handOver | Hand over to the Pengu plugin | 交给 Pengu 插件 | 交給 Pengu 插件 | Pengu 플러그인에 맡기기 |
| desc.handOver | While the plugin runs in the client, Shuffle, Decline, the bench and the automatic tools are left to it | 插件在客户端里运行时，分队、拒绝、替补席和自动功能交给它 | 插件在客戶端裡執行時，分隊、拒絕、替補席和自動功能交給它 | 플러그인이 클라이언트에서 실행 중일 때 팀 섞기, 거절, 벤치와 자동 기능을 맡깁니다 |
| plugin.autoAccept | Auto accept | 自动接受对局 | 自動接受對局 | 자동 수락 |
| plugin.autoSwitch | Auto switch sides | 自动换边 | 自動換邊 | 자동 팀 이동 |
| plugin.declineAfterAccept | Decline after accept | 接受后还能拒绝 | 接受後還能拒絕 | 수락 후에도 거절 가능 |
| plugin.benchSwap | ARAM free bench swap | 大乱斗秒换英雄 | 大亂鬥秒換英雄 | 칼바람 벤치 즉시 교체 |
| list.separator | `, ` | `、` | `、` | `, ` |

- [ ] **Step 1: Write the failing tests**

```csharp
[Fact]
public void No_offer_and_no_hand_over_switch_without_the_plugin()
{
    var view = Build(new Settings(), pluginRunning: false);
    Assert.Null(view.Offer);
    Assert.DoesNotContain(view.Switches, t => t.Key == ToggleKey.HandOver);
}

[Fact]
public void Offer_shows_only_while_the_plugin_runs_and_nothing_is_decided()
{
    var offer = Build(new Settings(), pluginRunning: true, lang: Lang.ZhHans).Offer;
    Assert.Equal(new OfferView("开黑助手 Pengu 插件正在客户端里运行", "分队、拒绝、替补席和自动功能它都有。", "交给插件", "不用了"), offer);
    Assert.Null(Build(new Settings(PluginHandOver: false), pluginRunning: true).Offer);
    Assert.Null(Build(new Settings(PluginHandOver: true), pluginRunning: true).Offer);
}

[Fact]
public void Handed_over_hides_the_tools_and_the_four_switches()
// Hub in a custom lobby (and, in a second case, ReadyCheck and an ARAM ChampSelect): with PluginHandOver true and
// pluginRunning true, Lobby, Ready, Bench and IdleText are null and HandedOver is not null. The switch keys are
// exactly [HandOver, Labels, Synergy], and HandOver is on.

[Fact]
public void Refused_keeps_the_tools_and_shows_the_switch_off()
// PluginHandOver false, plugin running, custom lobby: Lobby is not null; the keys are [HandOver, AutoAccept,
// AutoSwitch, SwitchPrompt, BringToFront, Labels, Synergy]; HandOver is off.

[Fact]
public void Plugin_gone_brings_everything_back()
// PluginHandOver true, pluginRunning false, custom lobby: Lobby is not null, HandedOver is null, there is no HandOver
// switch, and the four switches are back.

[Fact]
public void Hint_names_the_switches_the_user_had_on()
{
    Assert.Equal("插件里这些默认是关的，需要的话在客户端右上角的齿轮里打开：自动接受对局、接受后还能拒绝、大乱斗秒换英雄",
        Build(new Settings(AutoAccept: true, PluginHandOver: true), pluginRunning: true, lang: Lang.ZhHans).HandedOver!.Hint);
    Assert.EndsWith("Auto accept, Auto switch sides, Decline after accept, ARAM free bench swap",
        Build(new Settings(AutoAccept: true, AutoSwitch: true, PluginHandOver: true), pluginRunning: true).HandedOver!.Hint);
}
```

- [ ] **Step 2: Run to see them fail**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests -- --filter-class "*WindowViewBuilderTests*"`
  - Expected: build errors.

- [ ] **Step 3: Implement** the records, the builder rules and the strings above. The existing
  `Every_language_has_every_key` test covers the four languages.

- [ ] **Step 4: Run the Core tests**
  - Run: `dotnet test --project tests/LobbyBuddy.Core.Tests`
  - Expected: all pass.

- [ ] **Step 5: Commit** `git commit -m "Window view: the hand-over offer, note and switch"`

### Task 5: The window and its controller

**Files:**
- Modify:
  - `src/LobbyBuddy.Ui/MainWindow.xaml`: an `OfferCard` right after the status line; a `HandedOverCard` where the
    phase cards are
  - `src/LobbyBuddy.Ui/MainWindow.xaml.cs`
  - `src/LobbyBuddy/App/WindowController.cs`
- Test: `tests/LobbyBuddy.Windows.Tests/MainWindowTests.cs`, `tests/LobbyBuddy.Windows.Tests/WindowControllerTests.cs`

**Interfaces:**
- Consumes: `WindowView.Offer` and `HandedOver`, `ToggleKey.HandOver` (Task 4), and `HandOver.Effective` (Task 1).
- Produces:
  - **`MainWindow`:**
    - Events `HandOverClicked` and `HandOverDeclined`.
    - Sections `"offer"` and `"handed-over"`.
    - Named elements `"handover-accept"` (`BtnPrimarySmall`) and `"handover-decline"` (`BtnSmall`).
  - **`WindowController` constructors:** both gain a last optional parameter `Func<bool>? pluginRunning = null`, where
    null means `() => false`.

**Controller rules:**
- **`Refresh`:**
  - Builds with `pluginRunning: running`.
  - Passes `HandOver.Effective(settings, running)` to `FrontPolicy.Wanted`.
- **Saving:** accept saves `PluginHandOver = true`, and decline saves `false`.
- **`ToggleKey.HandOver`** sets `PluginHandOver = on`.
- **Every save** starts from `_settings()` (the real settings), never the effective ones.

- [ ] **Step 1: Write the failing tests**

```csharp
// MainWindowTests
[Fact] public void Offer_and_hand_over_cards_follow_the_view() => Sta.Run(() => { … });
// Apply a view with Offer: SectionShown("offer") is true; the accept button's Content is "Hand over to the plugin".
// Apply one with HandedOver: SectionShown("handed-over") is true and both lines' texts are shown. Apply one with
// neither: both sections are hidden.

// WindowControllerTests: the Harness gains `public bool PluginRunning { get; set; }`, passed as `() => PluginRunning`.
[Fact]
public void Hand_over_from_the_offer_saves_yes_and_shows_the_note() => Sta.Run(() =>
{
    using var h = new Harness();
    h.PluginRunning = true;
    h.Controller.Refresh();
    Assert.True(h.Window.SectionShown("offer"));
    Click(h.Window.Find("handover-accept"));
    Assert.True(h.Settings.PluginHandOver);
    Assert.False(h.Window.SectionShown("offer"));
    Assert.True(h.Window.SectionShown("handed-over"));
});

[Fact] public void No_thanks_saves_no_and_the_offer_does_not_come_back()
[Fact] public void Turning_the_hand_over_switch_off_brings_the_tools_back()   // h.Flip("toggle-" + ToggleKey.HandOver)

[Fact]
public void Handing_over_in_a_ready_check_releases_the_raised_window()
// BringToFront on, connected, phase ReadyCheck: the recorded front actions are [Raise]. Then PluginRunning = true and
// a Settings change to PluginHandOver = true, followed by Refresh: the last front action is Release, or
// ReleaseAndHide when the window was hidden before the raise.

[Fact]
public void A_switch_flipped_while_handed_over_keeps_the_paused_switches_saved()
// Settings(AutoAccept: true, BringToFront: true, PluginHandOver: true), plugin running: flip Labels; the saved
// settings still have AutoAccept and BringToFront true.
```

- [ ] **Step 2: Run to see them fail.** Only when `League of Legends.exe` is not running:
  - Run: `dotnet test --project tests/LobbyBuddy.Windows.Tests -- --filter-class "*MainWindowTests*" --filter-class "*WindowControllerTests*"`
  - Expected: build errors.

- [ ] **Step 3: Implement**
  - The cards use the existing `Card`, `CardTitle` and `Note` styles. The offer's two buttons sit in one row:
    accept first, decline after it.
  - `SetShown` gives both cards their starting state, as for the other sections.

- [ ] **Step 4: Run all tests**
  - Run: `dotnet test` (Windows tests only when `League of Legends.exe` is not running; otherwise Core only, and say so)
  - Expected: all pass.

- [ ] **Step 5: Commit** `git commit -m "Window: offer the hand-over and show what the plugin provides"`

### Task 6: Wiring in the tray app and the README

**Files:**
- Modify: `src/LobbyBuddy/App/TrayApp.cs`, `README.md`, `README.zh-CN.md`

**Interfaces:**
- Consumes: `PluginWatch` (Task 3), `PenguPluginProbe` (Task 2), `HandOver.Effective` (Task 1), and the new
  `WindowController` parameter (Task 5).

**TrayApp:**
- **Creating the watch:**
  - Create `_plugin = new PluginWatch(new PenguPluginProbe(), TimeProvider.System, Log.Info)` before the hub, and
    dispose it with the hub.
  - Subscribe `_link.StateChanged += _plugin.OnLinkState`.
- **What the hub and the window get:**
  - The hub gets `() => HandOver.Effective(_settings, _plugin.Running)`.
  - The `WindowController` gets `() => _plugin.Running`.
- **When `_plugin.Changed` fires:** call `_hub.SettingsChanged()`, then refresh the window on its dispatcher, as
  `hub.Changed` does.
- **Log:** `SettingsLine` adds `, hand over {s.PluginHandOver?.ToString() ?? "undecided"}`.

**README:**
- A section "With the Lobby Buddy Pengu plugin" after "Lobby tools", 4 to 6 lines saying:
  - what is detected;
  - the offer;
  - what is hidden or paused, and what stays;
  - the plugin switches being off by default;
  - the undo switch.
- "What it never does" gets one bullet: it reads which files the League client process has loaded and the Pengu
  Loader plugins folder, only to see whether the plugin runs, and never writes to them.
- "Privacy" gets the same fact in one sentence: nothing new is contacted.
- The same in `README.zh-CN.md`, in its own wording.

- [ ] **Step 1: Wire it up and update both READMEs** (the tests of Tasks 1–5 cover the behaviour; this task is
  composition)

- [ ] **Step 2: Build and run all tests**
  - Run: `dotnet build -c Release`, then `dotnet test`. The Windows tests run only when `League of Legends.exe` is
    not running.
  - Expected: 0 warnings, all pass.

- [ ] **Step 3: Read-only check against the real client**, only if the client is running (no click, no write)
  - Run once a throwaway `dotnet run` snippet or test-free console call of `new PenguPluginProbe().IsRunning()` from
    the scratchpad. Print only true or false.
  - Expected: `True` while Pengu Loader and the plugin are loaded.
  - Do not start a second app (single instance) and do not stop the user's app.

- [ ] **Step 4: Commit** `git commit -m "Hand over to the Pengu plugin: wire it up; README"`
