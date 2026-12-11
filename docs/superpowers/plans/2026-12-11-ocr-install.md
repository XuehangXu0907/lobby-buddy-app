# Install Windows Text Recognition Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** While the client's language has no Windows text recognizer, the window offers a language list and an install
button that installs the chosen recognizer after the person accepts Windows' administrator prompt.

**Architecture:**
- **Core** holds the language table (client locale → capability tag, native names) and builds the card's view.
- **LobbyBuddy.Windows** checks installed recognizers. It starts `LobbyBuddy.exe --install-text-recognition <tag>`
  elevated, and that helper mode runs DISM with no console.
- **The app** keeps the install state and asks the game loop to check recognition again after a success.
- **The window and tray** show the card.

**Tech Stack:** .NET 10, WPF window (LobbyBuddy.Ui), WinForms tray, Windows.Media.Ocr, DISM, xunit v3.

**Spec:** `docs/superpowers/specs/2026-12-11-ocr-install-design.md`

## Global Constraints

- **Capability name:** `Language.OCR~~~<tag>~0.0.1.0`.
- **DISM command:** `%SystemRoot%\System32\dism.exe /Online /Add-Capability /CapabilityName:<name> /NoRestart /Quiet`,
  with `UseShellExecute=false` and `CreateNoWindow=true`.
- **Exit codes:** 0 and 3010 mean installed. Win32 error 1223 from the elevated start means cancelled. Every other
  code means failed, shown as `0x` plus eight uppercase hex digits.
- **The 19 languages, in this order (tag, native name):**

  | Tag | Name | Tag | Name | Tag | Name |
  |---|---|---|---|---|---|
  | en-US | English | zh-CN | 简体中文 | zh-TW | 繁體中文 |
  | ko-KR | 한국어 | ja-JP | 日本語 | de-DE | Deutsch |
  | fr-FR | Français | es-ES | Español (España) | es-MX | Español (México) |
  | it-IT | Italiano | pt-BR | Português (Brasil) | ru-RU | Русский |
  | pl-PL | Polski | tr-TR | Türkçe | cs-CZ | Čeština |
  | el-GR | Ελληνικά | hu-HU | Magyar | ro-RO | Română |
  | ar-SA | العربية | | | | |

- **Client locale → tag:**
  - `zh_CN`, `zh_MY` and `zh_SG` → zh-CN; `zh_TW` and `zh_HK` → zh-TW;
  - any `en_*` → en-US;
  - `es_ES` → es-ES; `es_MX` and `es_AR` → es-MX;
  - `pt_BR` → pt-BR; `ar_AE` → ar-SA;
  - otherwise the locale with `_` → `-`, if that tag is in the list; else null (th_TH, vi_VN, id_ID).
- **Safety:**
  - Never start the install without the person's click, and never answer UAC.
  - Tests never start DISM or raise UAC: every process start goes through an injected seam.
- **Log:** one line per install, with the tag and the result. No paths and no DISM output.
- **Texts:** in all four UI languages (En, ZhHans, ZhHant, Ko), in `Strings.cs`.

## Review Focus

1. **A client language with no Windows recognizer** (th_TH). Expected: no card, no crash. Test:
   `A_client_language_windows_cannot_read_shows_no_card`.
2. **The person installs a language other than the client's.** Expected: the card stays, its note says that language
   is installed, and the list marks it installed. Test: `Installing_another_language_keeps_the_card_with_a_note`.
3. **A second click while installing.** Expected: the button is disabled and the app ignores the click. Tests:
   `While_installing_the_button_is_disabled` and `A_second_install_while_one_runs_is_ignored`.
4. **The helper gets a tag that is not in the table** (`ko-KR /x`). Expected: exit 87, and DISM never starts. Test:
   `Helper_refuses_an_unknown_tag`.
5. **Windows still reports the client's language missing after a successful install.** Expected: a restart note
   instead of the install button looking broken. Test: `Installed_but_still_missing_asks_for_a_restart`.

---

### Task 1: Core — language table and the card's view

**Files:**
- Create: `src/LobbyBuddy.Core/Localization/OcrLanguages.cs`
- Modify: `src/LobbyBuddy.Core/Ui/WindowView.cs`, `src/LobbyBuddy.Core/Ui/WindowViewBuilder.cs`,
  `src/LobbyBuddy.Core/Localization/Strings.cs`
- Test: `tests/LobbyBuddy.Core.Tests/Localization/OcrLanguagesTests.cs`, `tests/LobbyBuddy.Core.Tests/Ui/OcrCardTests.cs`

**Interfaces:**
- Produces, in `LobbyBuddy.Core.Localization`:
  - `public sealed record OcrLanguage(string Tag, string Name)`
  - `public static class OcrLanguages`, with:
    - `IReadOnlyList<OcrLanguage> All`
    - `string? ForClient(string clientLocale)`
    - `bool IsKnown(string tag)` (ordinal, exact)
    - `string CapabilityName(string tag)`, which throws ArgumentException for an unknown tag.
- Produces, in `LobbyBuddy.Core.Ui`:
  - `public enum OcrInstallPhase { None, Installing, Installed, Cancelled, Failed }`
  - `public sealed record OcrInstallState(OcrInstallPhase Phase, string? Tag = null, int Code = 0)`, with
    `static OcrInstallState Idle`
  - `public sealed record TextRecognition(string ClientLocale, bool Available, IReadOnlySet<string> Installed, OcrInstallState Install)`
  - `public sealed record OcrChoice(string Tag, string Text, bool Installed)`
  - `public sealed record OcrView(string Title, string Body, IReadOnlyList<OcrChoice> Choices, int Selected, string Install, string InstalledText, bool Busy, string? Note, string Settings)`
  - `WindowView` gains a last parameter `OcrView? Ocr = null`.
  - `WindowViewBuilder.Build` gains a last parameter `TextRecognition? textRecognition = null`.

- [ ] **Step 1: Write the failing tests.**

  `OcrLanguagesTests`:
  - `All_lists_the_nineteen_languages_in_order`: the tags equal the table's order exactly.
  - `Client_locales_map_to_their_capability`, a theory:

    | Client locale | Tag |
    |---|---|
    | ko_KR | ko-KR |
    | zh_MY | zh-CN |
    | zh_SG | zh-CN |
    | zh_HK | zh-TW |
    | en_AU | en-US |
    | en_GB | en-US |
    | es_AR | es-MX |
    | ar_AE | ar-SA |
    | th_TH | null |
    | vi_VN | null |
    | id_ID | null |

  - `CapabilityName_wraps_the_tag`: `Language.OCR~~~ko-KR~0.0.1.0`.
  - `CapabilityName_refuses_an_unknown_tag`: `ko-KR /x` throws ArgumentException.

  `OcrCardTests` call `WindowViewBuilder.Build` with a disconnected hub snapshot, `new Settings()`, `Lang.ZhHans`, and
  a `TextRecognition`:
  - `A_missing_client_language_shows_the_card_with_it_selected`:
    - Input: ko_KR, not available, nothing installed, Idle.
    - Expected: `Ocr` is set; `Choices[Selected].Tag == "ko-KR"`; the body contains `한국어`; `Busy` is false;
      `Note` is null.
  - `An_available_client_language_shows_no_card`: Available true, so `Ocr` is null.
  - `A_client_language_windows_cannot_read_shows_no_card`: th_TH, not available, so `Ocr` is null.
  - `Installed_languages_are_marked`: Installed {en-US, zh-CN}, so those two choices have `Installed` true and
    ko-KR does not.
  - `While_installing_the_button_is_disabled`:
    - Input: phase Installing, tag ko-KR.
    - Expected: `Busy` true; the note contains `한국어`.
  - `Installing_another_language_keeps_the_card_with_a_note`:
    - Input: client ko_KR still missing; Installed {ja-JP}; phase Installed, tag ja-JP.
    - Expected: the card is shown; the note contains `日本語`; the ja-JP choice is marked installed.
  - `Installed_but_still_missing_asks_for_a_restart`:
    - Input: client ko_KR, not available; phase Installed, tag ko-KR.
    - Expected: the note equals `Strings.T(Lang.ZhHans, "ocr.restart")`.
  - `Cancelled_and_failed_say_so`:
    - Cancelled: the note equals `ocr.cancelled`.
    - Failed with code `unchecked((int)0x800F0954)`: the note contains `0x800F0954`.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests`. Expected: the build fails because the new
  types are missing.

- [ ] **Step 3: Implement the table and the view.**
  - `OcrLanguages` has the table and mapping from Global Constraints.
  - The builder shows the card only when `textRecognition` is set, it is not available, and
    `OcrLanguages.ForClient` gives a tag. `Selected` is that tag's index.
  - Each choice's `Text` is the native name.
  - Strings:

    | Key | English | Simplified Chinese |
    |---|---|---|
    | `ocr.title` | Text recognition | 文字识别 |
    | `ocr.body` | Windows cannot read {0} yet, so the augment cards in your games cannot be read. | Windows 缺少 {0} 的文字识别，游戏里读不出海克斯卡片。 |
    | `ocr.install` | Install | 安装 |
    | `ocr.installed` | Installed | 已安装 |
    | `ocr.settings` | Open Windows language settings | 打开 Windows 语言设置 |
    | `ocr.installing` | Installing {0}… this can take a few minutes. | 正在安装 {0} 的文字识别…（可能需要几分钟） |
    | `ocr.done` | {0} is installed. | 已安装 {0}。 |
    | `ocr.restart` | Installed. If the labels still do not show, restart Lobby Buddy. | 已安装。如果标签仍不显示，请重启开黑助手。 |
    | `ocr.cancelled` | Cancelled. | 已取消。 |
    | `ocr.failed` | The install failed (error {0}). Try again, or add it in Windows language settings. | 安装失败（错误 {0}）。可以重试，或在 Windows 语言设置里手动添加。 |

    ZhHant and Ko get the same texts in their own language.
  - Note rules:
    - Installing → `ocr.installing`
    - Installed with the client's tag → `ocr.restart`; Installed with another tag → `ocr.done`
    - Cancelled → `ocr.cancelled`
    - Failed → `ocr.failed` with `$"0x{(uint)code:X8}"`
    - None → null

- [ ] **Step 4: Run** `dotnet test --project tests/LobbyBuddy.Core.Tests`. Expected: all pass.

- [ ] **Step 5: Commit** "Core: text recognition languages and install card view".

### Task 2: Windows — installed check, elevated start, helper mode

**Files:**
- Create: `src/LobbyBuddy.Windows/Ocr/TextRecognitionInstall.cs`
- Modify: `src/LobbyBuddy/Program.cs`
- Test: `tests/LobbyBuddy.Windows.Tests/TextRecognitionInstallTests.cs`, `tests/LobbyBuddy.Windows.Tests/ProgramTests.cs`

**Interfaces:**
- Consumes: `OcrLanguages`, `OcrInstallState`, `OcrInstallPhase` (Task 1).
- Produces, as `public static class TextRecognitionInstall` in `LobbyBuddy.Windows.Ocr`:
  - `const string HelperArgument = "--install-text-recognition"`
  - `bool IsInstalled(string tag)`: `OcrEngine.IsLanguageSupported`; false on any exception.
  - `IReadOnlySet<string> Installed()`: the tags of `OcrLanguages.All` that are installed.
  - `int RunHelper(string tag, Func<ProcessStartInfo, int>? run = null)`: exits 87 for an unknown tag without
    starting anything; otherwise starts DISM per Global Constraints and returns its exit code.
  - `internal static ProcessStartInfo DismStart(string tag)`
  - `Task<OcrInstallState> InstallAsync(string tag, Func<ProcessStartInfo, Task<int>>? start = null)`:
    - An unknown tag throws ArgumentException.
    - The elevated start is `FileName = Environment.ProcessPath`, `Arguments = "--install-text-recognition <tag>"`,
      `Verb = "runas"`, `UseShellExecute = true`.
    - A Win32Exception with 1223 → Cancelled.
    - Exit 0 or 3010 → Installed.
    - Any other code → Failed with the code.
  - `internal static ProcessStartInfo ElevatedStart(string exePath, string tag)`
- Produces, in `Program`: `internal static int? RunHelperIfAsked(string[] args, Func<string, int> helper)`. It returns
  null unless the args are exactly `[HelperArgument, tag]`. `Main(string[] args)` calls it first and returns its code.

- [ ] **Step 1: Write the failing tests.**
  - `Helper_refuses_an_unknown_tag`: `RunHelper("ko-KR /x", run)` returns 87, and `run` is never called.
  - `Helper_runs_dism_without_a_window`: `RunHelper("ko-KR", psi => { captured = psi; return 0; })` returns 0.
    The captured start is DISM with no window:
    - `Path.GetFileName(FileName) == "dism.exe"`
    - `Arguments == "/Online /Add-Capability /CapabilityName:Language.OCR~~~ko-KR~0.0.1.0 /NoRestart /Quiet"`
    - `UseShellExecute` is false and `CreateNoWindow` is true
  - `Install_starts_this_program_elevated_with_the_tag`: the seam captures the start, which has `Verb == "runas"`,
    `UseShellExecute` true, and `Arguments == "--install-text-recognition ko-KR"`.
  - `Install_results_map_from_exit_codes`, a theory:

    | Exit code | Phase |
    |---|---|
    | 0 | Installed |
    | 3010 | Installed |
    | `unchecked((int)0x800F0954)` | Failed (with that code) |

  - `Declining_the_administrator_prompt_is_cancelled`: the seam throws `new Win32Exception(1223)`, so the result is
    Cancelled.
  - `ProgramTests.Helper_arguments_run_the_helper_and_nothing_else`:
    - `["--install-text-recognition", "ko-KR"]` calls the helper with ko-KR and returns its code.
    - `[]` and `["--other"]` return null without calling it.

- [ ] **Step 2: Run** `dotnet build tests/LobbyBuddy.Windows.Tests`. Expected: the build fails because the types are
  missing.

- [ ] **Step 3: Implement.**
  - In `TextRecognitionInstall`, the default seams start the real process.
  - `Main(string[] args)` calls `RunHelperIfAsked(args, tag => TextRecognitionInstall.RunHelper(tag))` before
    `ApplicationConfiguration.Initialize()` and before the single-instance check.

- [ ] **Step 4: Run** the Windows tests `TextRecognitionInstallTests` and `ProgramTests`, each class separately, with
  no League game running. Expected: all pass.

- [ ] **Step 5: Commit** "Install text recognition through an elevated helper run".

### Task 3: Window card, controller, tray and the re-check

**Files:**
- Modify: `src/LobbyBuddy.Ui/MainWindow.xaml`, `src/LobbyBuddy.Ui/MainWindow.xaml.cs`,
  `src/LobbyBuddy/App/WindowController.cs`, `src/LobbyBuddy/App/TrayApp.cs`, `src/LobbyBuddy/App/GameLoop.cs`, the
  READMEs (one line under the text-recognition note)
- Test: `tests/LobbyBuddy.Windows.Tests/WindowControllerTests.cs`

**Interfaces:**
- Consumes: `OcrView`, `TextRecognition`, `OcrInstallState` (Task 1) and `TextRecognitionInstall` (Task 2).
- Produces:
  - `MainWindow` events: `Action<string>? OcrInstallClicked` and `Action? OcrSettingsClicked`.
  - Named elements: `ocr` (the card), `ocr-language`, `ocr-install`, `ocr-settings`, `ocr-note`.
  - `WindowController` gains optional constructor parameters `Func<TextRecognition?>? textRecognition`,
    `Action<string>? installTextRecognition` and `Action? openLanguageSettings`, in both constructors, after
    `pluginRunning`.
  - `GameLoop.RecheckTextRecognition()`: the next poll without a game re-reads the client info.

- [ ] **Step 1: Write the failing tests.** The harness gains a settable `TextRecognition` and records install calls and
  settings opens.
  - `Missing_text_recognition_shows_the_card_and_installs_the_pick`:
    - Setup: ko_KR missing.
    - After a refresh, `SectionShown("ocr")`.
    - Choose `日本語` in `ocr-language`, then click `ocr-install`: the recorded install is `ja-JP`.
  - `The_pick_survives_a_refresh`: choose ja-JP, then refresh; the selection is still ja-JP.
  - `An_installed_pick_disables_the_button`: Installed {ko-KR} with the client still missing (the restart case), so
    `ocr-install.IsEnabled` is false.
  - `A_second_install_while_one_runs_is_ignored`: phase Installing, so the button is disabled, and a raised click
    records nothing.
  - `The_settings_link_opens_language_settings`: a click on `ocr-settings` records one open.

- [ ] **Step 2: Run** `dotnet test --project tests/LobbyBuddy.Windows.Tests -- --filter-class "*WindowControllerTests*"`,
  with no League game running. Expected: the build fails because the members are missing.

- [ ] **Step 3: Implement.**
  - **Card.** `OcrCard` sits directly under `OfferCard` in the window's existing styles:
    - a `CardTitle`;
    - a `Note` body;
    - a row with the `Select` ComboBox, a `BtnPrimarySmall` install button and a `BtnSmall` settings button;
    - a `Note` text for the state.
  - **Selection.** The window keeps the person's pick by tag across refreshes, and falls back to `Selected`. The
    button is disabled while `Busy` or when the pick is installed, and its text is then `InstalledText`.
  - **Tray state.** TrayApp holds `OcrInstallState`. It caches the installed set: it recomputes it when the client
    locale or availability changes and after every install.
  - **Install.** TrayApp ignores a call while Installing. Otherwise it:
    1. sets Installing and refreshes the window;
    2. awaits `TextRecognitionInstall.InstallAsync`;
    3. logs `text recognition install <tag>: installed|cancelled|failed 0x…`;
    4. stores the result;
    5. on Installed, recomputes the installed set and calls `_loop.RecheckTextRecognition()`;
    6. refreshes again.
  - **Settings link.** It opens `ms-settings:regionlanguage` with `UseShellExecute`.
  - **Tray line.** It is enabled and opens the window (`ShowFromTray`) only while the client's language is missing
    and has a tag.
  - **Re-check.** `GameLoop.RecheckTextRecognition()` sets a flag. The poll loop starts a client refresh when the flag
    is set and no game runs. `Prepare` already re-creates a missing recognizer.
  - **READMEs.** Add one line, in both languages, saying the window offers to install a missing recognizer.

- [ ] **Step 4: Run.**
  - `WindowControllerTests` and `MainWindowTests`, separately: all pass.
  - The Release build: 0 warnings.
  - Core tests: all pass.

- [ ] **Step 5: Commit** "Window: install a missing text recognizer from the window".
