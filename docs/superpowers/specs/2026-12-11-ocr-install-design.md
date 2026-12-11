# Install Windows text recognition from the app

Short design, approved in conversation on 2026-12-11 ("安装韩文文字识别的按钮 加一下这个", then "也加进去 用户可以选文字").

## Why

A friend's Korean client showed no labels: Windows had no Korean text recognizer (`text recognition ko-KR: missing` in
every game). Today the app only says so in one tray line, and the fix (Windows Settings > Time & language > Language &
region > the language > Language options > Optical character recognition) is hard to find. The user wants a button that
installs it, and wants the person to be able to choose which language to install ("用户可以选文字", read as: choose the
recognition language; correct this if it meant something else).

## Goals

- While the client's language has no recognizer, the window shows a card at the top:

  ```
  文字识别
  Windows 缺少韩语的文字识别，游戏里读不出海克斯卡片。
  [한국어 ▾]  [安装]    打开 Windows 语言设置
  ```

  - The list holds every League client language that Windows can read, each in its own script (한국어, 日本語, 简体中文,
    English, ...), the client's language selected first. Installed languages are marked as installed, and for them the
    button stays disabled.
  - A click raises Windows' own administrator prompt (UAC). Then the install runs with no window, and the card says
    "正在安装…（可能需要几分钟）".
  - **Success:** the app checks text recognition again at once. If the client's language is now readable, the card
    disappears; no restart is needed. If Windows still reports it missing, the card says to restart Lobby Buddy.
  - **Failure:** the card says why: "已取消" when the prompt was declined, else "安装失败（错误 0x800F0954）" with the
    code. It keeps the button for another try and the settings link.
  - The settings link opens `ms-settings:regionlanguage`, the manual route.
- The tray's text-recognition line opens the window while recognition is missing.
- All texts in the app's four languages.

## Non-goals and anti-goals

- Never installs without the person's click, and never answers the administrator prompt for them.
- No language packs, keyboards or display languages: only the OCR capability (`Language.OCR~~~<tag>~0.0.1.0`, a few MB).
- Thai, Vietnamese and Indonesian clients have no Windows recognizer: no card, no install. The tray line still says
  missing.
- The app does not stay elevated, and does not start the install on any other trigger.

## Approaches

1. **Run `dism.exe` elevated with a hidden window.** This is the least code. But when Windows Terminal is the default
   console, a console program started this way can still open a terminal window.
2. **Start Lobby Buddy itself elevated as a helper (chosen).**
   - The command is `LobbyBuddy.exe --install-text-recognition ko-KR`. It runs before the single-instance check, with
     no tray and no window.
   - It checks the tag against the fixed list, then runs `dism.exe /Online /Add-Capability
     /CapabilityName:Language.OCR~~~ko-KR~0.0.1.0 /NoRestart /Quiet` with no console window (`CreateNoWindow`).
   - It exits with DISM's exit code: 0 or 3010 mean installed.
   - This is one more entry path, but it shows no console in any setup.
3. **Only open Windows Settings.** No elevation at all, but the person still has to find the page. This remains as
   the fallback link.

## Decisions

- **Languages.** The capability tag for each client locale lives in a fixed table in Core:
  - `zh_CN`, `zh_MY` and `zh_SG` → `zh-CN`; `zh_TW` and `zh_HK` → `zh-TW`;
  - every English client → `en-US`;
  - `es_ES` → `es-ES`; `es_MX` and `es_AR` → `es-MX`;
  - `pt_BR` → `pt-BR`; `ar_AE` → `ar-SA`;
  - the rest → their own tag (ko-KR, ja-JP, de-DE, fr-FR, it-IT, ru-RU, pl-PL, tr-TR, cs-CZ, el-GR, hu-HU, ro-RO).
- **Installed check.** `OcrEngine.IsLanguageSupported`, which needs no elevation.
- **Errors.** UAC declined is Win32 error 1223 ("已取消"). Any other non-zero exit is shown as hexadecimal.
- **Log.** One line per install: the tag and the result (installed, cancelled, failed with the code). No paths and no
  output.
- **During an install.** The button is disabled. The install keeps running if the window is closed, and the result
  shows the next time the window opens.

## Left to the builder

The exact card layout within the window's existing styles, string wording in the other languages, and where the
installer's process-starting seam sits for tests.

## Verification

- Unit tests cover the table, the view and the helper's argument checks. Tests never start DISM or raise UAC.
- One real install of Korean on the user's PC, with the user clicking the administrator prompt themselves. It checks
  three things:
  - no window flashes;
  - recognition works afterwards without a restart, or the restart note shows;
  - the log line.
