# Hand the duplicate tools over to the Pengu plugin

## Intent

Some friends run both the standalone Lobby Buddy app and Pengu Loader with the Lobby Buddy Pengu plugin. Both
offer the same lobby tools. With both running, a friend sees two of everything:

- Two Shuffle buttons.
- Two auto accepts and two side switches, when both are turned on.
- Two wrong-team prompts.
- The app's window jumping in front of the client when a match is found and in champion select, although the
  plugin already shows the same bench, with the same win rates, inside the client.

The user asked to make the two coexist: "提升用户同时装pengu loader和plugin时的体验 让他们更兼容 功能不重复". When
the app detects Pengu Loader and the plugin, it should offer a button that turns off its duplicate features. Of two
ways shown, the user chose A ("全部交给插件"): hide the duplicate tools and pause the automatic ones. B, which only
paused the automatic ones and kept the tools in the window, was not chosen.

## Which features overlap

| App feature | Plugin equivalent | Under the hand-over |
|---|---|---|
| Shuffle with the team preview, Confirm, Discard | Shuffle with a preview in the client | hidden |
| "You should be on …" line and its Switch button | wrong-team tags on the client's lists, Remind | hidden |
| Decline when a match is found | Decline after accept (plugin switch, off by default) | hidden |
| ARAM bench with win rates and instant swap | win rates on the bench and portraits; ARAM free bench swap (plugin switch, off by default) | hidden |
| Auto accept (switch) | Auto accept (plugin switch, off by default) | paused |
| Auto switch sides (switch) | Auto switch sides (plugin switch, off by default) | paused |
| Tell me when I am on the wrong team (switch: Windows notification) | wrong-team tags in the client | paused |
| Bring the window to the front (switch) | none needed: the plugin is inside the client | paused |
| Augment tier labels in game, show synergy | none | unchanged |
| Client status line, statistics date, language, version | none | unchanged |

"Hidden" means the window does not show that part. "Paused" means the app acts as if the switch were off. The
saved value of a paused switch does not change.

## Goals

### Detection

- The plugin counts as **running** when both of these are true:
  - The League client process `LeagueClientUx.exe` has Pengu Loader loaded. This is the case when one of its loaded
    modules is `core.dll`, or a `version.dll` outside the Windows folder that is a link to `core.dll` (Pengu's
    symlink mode). Leagueforge decides "the client loaded Pengu Loader" the same way (`ClientCheck.Classify` in
    lol-plugin-manager).
  - The folder of that `core.dll` (the link target in symlink mode) has `plugins\lobby-buddy\index.js`.
    `plugins\room-shuffle\index.js`, the plugin's old name, counts too (my call). A turned-off plugin has
    `index.js_`, so it does not count.
- **Which process:** every running `LeagueClientUx.exe` is checked, and a match in any of them counts (my call).
  The client is 64-bit (checked on 2026-12-11), so the 64-bit app can read its modules with `Process.Modules`. The
  rule is copied into the app, since Leagueforge is a different repo.
- **When it is checked:** when the app connects to the client, and every 30 seconds while it stays connected (my
  call). The plugin only loads when the client starts or reloads, so this is enough. While the client stays
  connected, a result may be up to 30 seconds old, for example after a client reload with Pengu turned off (my
  call). When the client disconnects, the result is cleared at once.
- **Modes:** no filter by game mode. Once handed over, the hand-over applies in every mode (my call).
- **Not running:** with no client, a client without Pengu, the plugin turned off or missing, or the module list not
  readable (for example the client runs elevated), the plugin counts as not running. The app then behaves exactly as
  today.
- **Read-only:** the checks only read. They never open Pengu Loader's `datastore` or `config`, and never write to
  the Pengu folder or the client.

### The offer

- While the plugin runs and the user has not decided yet, the window shows an offer card near the top. A text sketch:

  ```
  ┌──────────────────────────────────────────────┐
  │ 开黑助手 Pengu 插件正在客户端里运行          │
  │ 分队、拒绝、替补席和自动功能它都有。          │
  │ [交给插件]   不用了                          │
  └──────────────────────────────────────────────┘
  ```

- **[交给插件]** saves the hand-over (`pluginHandOver: true`).
- **不用了** saves the refusal (`pluginHandOver: false`). The card then no longer appears.
- The offer never brings the window up or to the front by itself. The user sees it the next time they open the
  window.

### Handed over, while the plugin runs

- **Window:** the Lobby, Ready and Bench sections and the idle hint are replaced by one note card. The sections go
  entirely, with their status lines: accepted, auto-accepting, the auto-switch notes and the shuffle-lock countdown.
  The note card:
  - "分队、拒绝和替补席由客户端里的开黑助手 Pengu 插件提供。"
  - Plus a second line listing the plugin switches that are off by default: "插件里这些默认是关的，需要的话在客户端
    右上角的齿轮里打开：…". It names:
    - **Auto accept** and **Auto switch sides**, only if the user had that switch on in the app.
    - **Decline after accept** and **ARAM free bench swap**, always: the app offered both as buttons.

    The names are the plugin's own labels, in the window's language:

    | | en | zh-Hans | zh-Hant | ko |
    |---|---|---|---|---|
    | Auto accept | Auto accept | 自动接受对局 | 自動接受對局 | 자동 수락 |
    | Auto switch sides | Auto switch sides | 自动换边 | 自動換邊 | 자동 팀 이동 |
    | Decline after accept | Decline after accept | 接受后还能拒绝 | 接受後還能拒絕 | 수락 후에도 거절 가능 |
    | ARAM free bench swap | ARAM free bench swap | 大乱斗秒换英雄 | 大亂鬥秒換英雄 | 칼바람 벤치 즉시 교체 |

- **Paused:** auto accept, auto switch sides, the wrong-team Windows notification and bring-to-front.
  - An auto accept that is already waiting (its 1–3 s delay) is cancelled when the hand-over starts. So is an auto
    switch that is waiting for a seat or retrying (my call). The shuffle-lock countdown is left alone: it only blocks
    the app's own Shuffle, which is hidden anyway.
  - If the window is in front because of match found or champion select, it steps back as it does when that phase
    ends. It hides again if it was hidden. A window the user opened or brought up themselves stays where it is (my
    call).
- **Switches card:**
  - The four paused switches are hidden while handed over (my call: they would do nothing).
  - A new switch, **交给 Pengu 插件**, is on, with the description "插件在客户端里运行时，分队、拒绝、替补席和自动功能
    交给它。"
- **Unchanged:** augment labels, show synergy, the client status line, the statistics date, the language and the
  version.

### Undo and other states

- The **交给 Pengu 插件** switch is in the Switches card whenever the plugin runs, whatever the decision (also after
  不用了).
  - Turning it on hands over.
  - Turning it off sets `pluginHandOver: false`. Everything comes back at once: the sections reappear and the four
    switches apply again with their saved values.
- **When the plugin stops running** (the client closes, Pengu Loader or the plugin is turned off): the app behaves as
  without the plugin, with the user's own switches. The decision stays saved and applies again the next time the
  plugin runs. The offer card does not come back once a decision is saved.
- **Settings:** `settings.json` gets `pluginHandOver`: `null` (not decided), `true` or `false`. An old settings file
  loads as `null`.
- **Languages:** every new text is in the app's four languages (en, zh-Hans, zh-Hant, ko). Draft wording is above;
  the builder writes the other languages in the app's existing style.
- **README** (both languages): a short section on using the app together with the Pengu plugin. Privacy and "What it
  never does" add what the app now reads: the League client process's list of loaded modules and the Pengu Loader
  plugins folder. Nothing new is contacted over the network.

## Non-goals

- No change to the Pengu plugin or to Leagueforge.
- The app does not read or change the plugin's settings. Pengu Loader's `datastore` is not plain text.
- The plugin does not detect the app.
- Pengu Loader without the plugin changes nothing.
- No hand-over in the other direction (the plugin giving up its features to the app).

## Anti-goals

- Never takes over without the user's click, and never brings the window up for the offer.
- Never changes the user's saved switches. Pausing is not switching off.
- Never hides something the user cannot get back: the switch stays visible while the plugin runs.
- Never hands over when the plugin is not actually loaded in the running client (installed but Pengu off, plugin
  turned off, client not started).
- Never writes to the Pengu folder, the client or the plugin's data.

## Approaches considered

1. **The app detects the plugin itself**, from the running client's loaded modules and the Pengu plugins folder.
   Chosen: it is live, and it works however Pengu and the plugin were installed.
2. **The plugin tells the app.** Not possible: Pengu plugins cannot write files, and there is no other reliable
   channel between them.
3. **Leagueforge records it at install time.** Rejected: it misses manual installs, and it cannot know when Pengu
   Loader or the plugin is turned off.

On behaviour, the user chose A (hand over everything duplicate) over B (only pause the automatic switches).

## Constraints

- **Platform:** the app is .NET 10, Windows x64, and runs without administrator rights.
  - Reading another process's module list works for the same user's non-elevated process. Access denied means "not
    running" (see Detection).
- **Tests** follow the app's patterns:
  - Logic in `LobbyBuddy.Core` with fakes: the decision, the effective switches, the window view.
  - The Windows probe sits behind an interface.
  - No test touches a real client or the real Pengu folder.
- **Logs** say only whether the plugin runs and what the user decided, never folder paths (they can contain the
  Windows user name).

## Left to the builder

- Where exactly the offer card and the note card sit on the page, and their exact styling, within the window's
  existing look.
- How the 30-second check is scheduled, and the names of the probe interface and its types.
- How the paused switches feed `LobbyHub`, `ReadyCheckTool` and `FrontPolicy`, for example one "effective settings"
  function used wherever those switches are read today.
- The wording in zh-Hant and ko, and English polish, from the drafts above.
- README wording and placement.
