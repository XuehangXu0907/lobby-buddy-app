# GitHub Data Mirror Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A daily GitHub job copies resg.top's raw files into release assets, and the app reads statistics from those assets instead of asking resg.top during games.

**Architecture:**
- A new local repo, `augment-advisor-data`, holds a stdlib-only Python script, a scheduled workflow and a committed `manifest.json`. The script packs one zip per changed version, and the workflow publishes the zips to the fixed release `data`.
- In the app, a `MirrorSync` downloads the manifest and the changed zips into a mirror folder. A `MirrorFetcher : IResgFetcher` serves resg paths straight from those zips and falls back to the existing `ResgHttpFetcher`. `ResgStore`, scoring and labels are unchanged.

**Tech Stack:**
- App: .NET 10, xunit.v3 on Microsoft.Testing.Platform, `System.IO.Compression`.
- Data repo: Python 3 standard library and `unittest`; GitHub Actions on `ubuntu-latest` with the `gh` CLI.

**Spec:** `docs/superpowers/specs/2026-12-10-augment-advisor-github-data-design.md`, which amends `docs/superpowers/specs/2026-12-10-augment-advisor-design.md`.

## Global Constraints

**Mirror and job**
- Mirror location: `https://github.com/XuehangXu0907/augment-advisor-data/releases/download/data/<asset>`. This is one constant, `MirrorSource.BaseUrl`.
- The resg fallback is controlled by one constant, `MirrorSource.AllowResgFallback = true`.
- Release tag: `data`. Assets:
  - `manifest.json`
  - `versions.js`
  - `resg-<version>.zip`, one per version, for the newest two versions by `collectedAt`.
- Zip entries are resg's own paths, byte for byte: `api/v1/versions/<v>/champions.js`, `.../augments.js`, `.../champions/<id>.js` and `.../champions/<id>.ac.js`.
- Manifest:
  - `{"schema":1,"checkedAt":<ISO-8601 UTC>,"source":"https://cdn.resg.top/","versionsFile":{"asset","size","sha256"},"versions":[{"version","collectedAt","asset","size","sha256","missing":[<champion ids>]}]}`
  - `sha256` is lowercase hex.
- The job runs daily at cron `7 2 * * *` (10:07 Beijing time) and on `workflow_dispatch`.
- The job asks resg at most one request per second. It retries a failed request up to 4 times, with waits of 2, 4 and 8 s.
- The job's User-Agent is `augment-advisor-data-mirror/1`.
- A champion file that returns 404 is skipped and listed in `missing`. Any other failure, or any file that fails validation, aborts the run before anything is uploaded.
- Upload order: zips, then `versions.js`, then `manifest.json`, then deletion of obsolete zips. The committed `manifest.json` is pushed last, which keeps the scheduled workflow alive.
- The mirror counts as fresh while `now - checkedAt <= 3 days`.

**App network rules**
- The app never calls api.github.com or raw.githubusercontent.com.
- It sends no `Accept-Language` header to GitHub; 429s have been reported for zh-CN clients.
- It syncs at start, then every 24 h, and never while a game is in progress (deferred to the game's end).
- It retries a statistics lookup at most 5 times per game. This is N-2 from the final review.

**Safety and repo rules**
- The app never extracts zips to disk. It reads entries in place, so a hostile entry name cannot write files.
- It rejects any zip over 200 MB or any entry over 20 MB uncompressed.
- Tests never contact GitHub or resg.
- Test fixtures are synthetic, resg-shaped modules. Neither repo's git history contains real resg data.
- Code and comments are in English. User-visible strings come from `Strings.T`, in all four languages.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Commits are local only: no remote, push or release until the user approves the GitHub step.

## Review Focus

1. A download cut off midway, or a zip whose SHA-256 does not match, leaves the previous zip and manifest in place. The next sync retries. A pinning test belongs in Task 2.
2. The mirror job stops running, so `checkedAt` becomes older than 3 days. The app reads from resg as it does today, with the mirror as backup, and the tray says nothing alarming while resg answers. Pinned in Task 2.
3. A version drops out of the manifest. Its local zip is deleted only after the new manifest is saved. Pinned in Task 2.
4. A sync falls due during a game. It waits for the game's end, and no lookup in the game waits on it. Pinned in Task 3 through a pure scheduling helper.
5. GitHub answers a release download with a 302 to another host. The download follows it, and the fake handler test covers the redirect. Pinned in Task 2.

---

### Task 1: Data repo (script, workflow, README)

**Files** (new local repo at `E:\VideoForCreate\pengu\augment-advisor-data`; `git init`, branch `main`, no remote):
- Create: `fetch.py`, `tests/test_fetch.py`, `tests/fixtures/resg/...` (synthetic), `.github/workflows/daily.yml`, `README.md`, `.gitignore` (`out/`, `__pycache__/`).
- Create, empty: `manifest.json` = `{"schema":1,"checkedAt":null,"source":"https://cdn.resg.top/","versionsFile":null,"versions":[]}`.

**Interfaces:**
- Produces the release asset layout and manifest from the Global Constraints. Task 2 reads them.
- `parse_module(text: str) -> object`: strips `export default` and an optional trailing `;`, then parses JSON. Raises `ValueError` otherwise. Same rules as the app's `ResgModule.Parse`.
- `HttpSource(base_url, min_interval=1.0, sleep=time.sleep, opener=urllib.request.urlopen)` and `DirSource(root)`, each with `.get(path) -> bytes`. Both raise `NotFound` on 404 or a missing file, and `Unavailable` once retries are spent.
- `build(source, previous: dict, now: datetime) -> Result(manifest: dict, files: dict[str, bytes], obsolete: list[str], changed: list[str])`.
- CLI: `python fetch.py --out out --previous manifest.json [--source-dir DIR]`. It writes `out/<asset>` for each changed asset, plus `out/versions.js`, `out/manifest.json` and `out/obsolete.txt`, then prints one summary line.

- [ ] **Step 1: Write the failing tests** in `tests/test_fetch.py`, using `unittest` and the `DirSource` fixtures. The fixtures cover two versions with two champions each; one champion's `.ac.js` is missing in the newer version.
  - `test_parse_module_accepts_semicolon_and_whitespace`
  - `test_parse_module_rejects_missing_prefix`
  - `test_build_packs_newest_two_versions_with_resg_paths`: the zip names and entry names are exactly as in the Global Constraints, and the bytes are unchanged.
  - `test_build_skips_unchanged_versions`: given a previous manifest with the same `collectedAt`, `changed` is empty, the manifest carries the old entries forward, and `checkedAt == now`.
  - `test_build_lists_404_champions_as_missing`
  - `test_build_aborts_on_invalid_module`: raises, and nothing is returned.
  - `test_build_marks_dropped_versions_obsolete`
  - `test_manifest_hashes_match_files`
  - `test_http_source_waits_between_requests_and_retries`: fake opener and fake sleep; intervals of at least 1 s; waits of 2/4/8 s; `Unavailable` after the 4th failure; `NotFound` on 404 without retrying.
- [ ] **Step 2: Run** `python -m unittest discover -s tests -v`. Expected: the tests fail because `fetch.py` is missing.
- [ ] **Step 3: Implement `fetch.py`** with the Python standard library only (`urllib`, `json`, `zipfile` with `ZIP_DEFLATED` level 9, `hashlib`, `argparse`).
- [ ] **Step 4: Run the tests.** Expected: all pass. Then dry-run the CLI against the fixtures: `python fetch.py --out out --previous manifest.json --source-dir tests/fixtures/resg`. Expected: two zips, `versions.js`, `manifest.json`, and an empty `obsolete.txt`.
- [ ] **Step 5: Write `.github/workflows/daily.yml`.**
  - Triggers: `schedule` with cron `7 2 * * *` and `workflow_dispatch`.
  - `permissions: contents: write`.
  - Steps: checkout; `python fetch.py --out out --previous manifest.json`; create the release `data` if `gh release view data` fails; `gh release upload data <zips> --clobber`; then `versions.js`; then `manifest.json`; delete each asset in `obsolete.txt` with `gh release delete-asset data <name> -y`; copy `out/manifest.json` to `manifest.json`; commit as `github-actions[bot]` with message `data: <checkedAt>`; push.
  - Any failing step stops the job before the uploads.
- [ ] **Step 6: Write `README.md`** in English with a short Chinese paragraph. It covers: an unofficial mirror of resg.top's public statistics, copied unchanged; the data belongs to resg.top; used by the Augment Advisor app; updated daily at 10:00 Beijing time; the release asset layout. It has no licence section and no personal details.
- [ ] **Step 7: Commit** with `git init -b main`, `git add -A` and the message `feat: daily resg mirror job`. Local only.

### Task 2: App mirror core (manifest, folder, sync, fetcher)

**Files:**
- Create in `src/AugmentAdvisor.Core/Mirror/`: `MirrorSource.cs`, `MirrorManifest.cs`, `MirrorFolder.cs`, `MirrorSync.cs`, `MirrorFetcher.cs`.
- Test: `tests/AugmentAdvisor.Core.Tests/Mirror/MirrorTests.cs`. It builds zips in memory and uses a fake `HttpMessageHandler`.

**Interfaces:**
- Consumes `IResgFetcher`, `ResgNotFoundException`, `ResgUnavailableException` (Core.Data), `ResgModule.Parse` (Core.Resg) and `TimeProvider`.
- Produces:
  - `MirrorSource.BaseUrl`, a `Uri`, and `MirrorSource.AllowResgFallback`, a `bool` const.
  - `record MirrorAsset(string Asset, long Size, string Sha256)`.
  - `record MirrorVersion(string Version, DateTimeOffset CollectedAt, string Asset, long Size, string Sha256, IReadOnlyList<int> Missing)`.
  - `record MirrorManifest(int Schema, DateTimeOffset? CheckedAt, MirrorAsset? VersionsFile, IReadOnlyList<MirrorVersion> Versions)`, with `static MirrorManifest Parse(string json)` (throws `FormatException`) and `string ToJson()`.
  - `sealed class MirrorFolder(string dir)`:
    - `MirrorManifest? Manifest`
    - `bool IsFresh(DateTimeOffset now)`
    - `bool TryRead(string resgPath, out string text)`
    - `internal` replace methods used by `MirrorSync`, under the folder's lock.
  - `sealed class MirrorSync(MirrorFolder folder, HttpMessageHandler? handler = null, TimeProvider? time = null)`:
    - `Task<MirrorSyncResult> SyncAsync(CancellationToken ct)`
    - `record MirrorSyncResult(bool Ok, IReadOnlyList<string> Updated, string? Error)`
  - `sealed class MirrorFetcher(MirrorFolder folder, IResgFetcher? fallback, TimeProvider time) : IResgFetcher`.

**Routing rule for `MirrorFetcher.GetAsync(path)`** (this is the decision the tests pin):
- **Fresh mirror:**
  - If the mirror has the path, return it.
  - Otherwise, if a fallback is allowed, use the fallback.
  - Otherwise, throw `ResgNotFoundException` for a champion listed in that version's `Missing`, and `ResgUnavailableException` for anything else.
- **Stale or absent mirror:**
  - Use the fallback first.
  - If the fallback throws `ResgUnavailableException`, return the mirror's copy when present.
  - Otherwise rethrow.

Accepted limitation: in the stale-and-resg-down case, mirror data may be cached under resg's newer `collectedAt`. It is replaced at the next collection. Add a code comment.

- [ ] **Step 1: Write the failing tests:**
  - `Manifest_round_trips_and_rejects_bad_json`
  - `Sync_downloads_manifest_then_changed_zips_only`: a version whose sha matches the local zip is not requested.
  - `Sync_follows_a_redirect_to_another_host`: the fake handler answers 302 with a `Location` on `objects.githubusercontent.com`.
  - `Sync_keeps_previous_files_when_a_zip_hash_mismatches`: the old manifest and zip are still read afterwards, and `Ok` is false with `Error` set.
  - `Sync_keeps_previous_files_when_the_connection_drops_midway`
  - `Sync_deletes_dropped_versions_only_after_saving_the_new_manifest`
  - `Sync_sends_no_accept_language_and_a_user_agent`
  - `Sync_rejects_oversized_zip_and_entry`
  - `Folder_reads_entries_in_place_and_maps_versions_js`
  - `Fetcher_fresh_mirror_serves_files_without_fallback`
  - `Fetcher_fresh_mirror_missing_file_uses_fallback`
  - `Fetcher_stale_mirror_prefers_fallback_and_uses_mirror_when_fallback_is_down`
  - `Fetcher_missing_champion_without_fallback_is_not_found`
  - `Store_reads_through_mirror_fetcher_end_to_end`: a real `ResgStore` over a `MirrorFetcher` with a fresh mirror and a fallback that fails the test if it is called.
- [ ] **Step 2: Run** `dotnet test --project tests/AugmentAdvisor.Core.Tests -- --filter-class "*Mirror*"`. Expected: build fails, because the types are missing.
- [ ] **Step 3: Implement.**
  - Write each download to `<name>.part`, verify its size and SHA-256, then replace with `File.Move(overwrite: true)` under the folder's lock.
  - Save `manifest.json` atomically with the existing `AtomicFile`, after every zip it names is in place.
  - Read entries through `ZipFile.OpenRead`, one open per read, under the lock.
- [ ] **Step 4: Run the Mirror tests, then the full `dotnet test`.** Expected: all pass, no warnings.
- [ ] **Step 5: Commit** with the message `feat: statistics mirror sync and fetcher`.

### Task 3: Wire the mirror into the app (plus the retry cap)

**Files:**
- Modify: `src/AugmentAdvisor/Program.cs`, `src/AugmentAdvisor/App/GameLoop.cs`, `src/AugmentAdvisor/App/TrayApp.cs`, `src/AugmentAdvisor.Core/Data/LookupRetry.cs`, `README.md`, `README.zh-CN.md`.
- Create: `src/AugmentAdvisor.Core/Mirror/SyncSchedule.cs`, with tests in `MirrorTests.cs`.

**Interfaces:**
- Consumes everything Task 2 produces.
- Produces `SyncSchedule.Due(DateTimeOffset? lastSync, bool inGame, DateTimeOffset now) -> bool`. It is true at start (`lastSync == null`) or 24 h after the last sync, and always false while `inGame`.
- `LookupRetry` allows at most 5 tries per game.

- [ ] **Step 1: Write the failing tests:**
  - `Sync_is_due_at_start_and_daily_never_in_game`
  - `Lookup_retry_stops_after_five_tries`
- [ ] **Step 2: Run them.** Expected: they fail.
- [ ] **Step 3: Implement.**
  - The mirror folder is `%LOCALAPPDATA%\AugmentAdvisor\mirror\`.
  - `ResgStore` is built over `new MirrorFetcher(folder, AllowResgFallback ? httpFetcher : null, time)`.
  - The GameLoop's poll runs `SyncAsync` when `SyncSchedule.Due` says so. It is not awaited by game start. A completed sync triggers `RefreshIndexAsync(force: true)`, so `versions.js` and the tray date come from the mirror.
  - Log one line per sync (`mirror: updated 16.24` / `mirror: up to date` / `mirror: failed (<reason>)`). Never log contents.
- [ ] **Step 4: Update both READMEs.**
  - Statistics come from resg.top through a daily mirror on GitHub.
  - The app downloads about 7 MB for each changed version, at start or once a day, never during a game.
  - If GitHub cannot be reached, it asks resg.top directly.
  - Name the folder `mirror\` in the settings table.
- [ ] **Step 5: Run the full `dotnet test`, then smoke-run the app** as before: one instance, about 5 s, read the log, stop it by its pid.
  - The mirror URL does not exist yet, so expect `mirror: failed (...404...)` and the app falling back to resg.
  - Report that line.
- [ ] **Step 6: Commit** with the message `feat: read statistics from the GitHub mirror, cap lookup retries`.

### Task 4: Residual fixes from the final re-review (N-1, N-3 to N-6, Run catch)

**Files:**
- Modify: `src/AugmentAdvisor/App/GameLoop.cs` and `src/AugmentAdvisor/App/CaptureLoop.cs`.
- Modify: `src/AugmentAdvisor.Core/Data/ResgStore.cs`.
- Pure helpers with tests where cheap.

The findings are listed in full in `.superpowers/sdd/2026-12-10-augment-advisor/progress.md` (rulings R14–R16) and in the final re-review: N-1, N-3, N-4, N-5, N-6, and the out-of-scope note on the Run catch.

- [ ] **Step 1: N-1.** At `Started`, when `_client.Info` is null, await one fresh client refresh, bounded by `ClientTimeout`, before building the engine. Recompute the install folder with `FindInstall()` at `Started`. Pin the decision in a pure helper test: `Client_refresh_at_start_only_when_info_missing`.
- [ ] **Step 2: N-3.** For each version and each champion id, pruning keeps the newest older collection that holds that champion's file pair. Test: `Prune_keeps_the_newest_older_copy_of_each_champion`.
- [ ] **Step 3: N-4.** Time while the game is not in front, before the first frame, does not count toward the 10 s held-unknown rule; only the game time when the game first came to the front counts. N-6: reset `_nullSince` when no capture is attempted. Put the rule in a pure helper with tests: `Held_known_counts_from_first_frame_in_front` and `Null_run_resets_when_not_capturing`.
- [ ] **Step 4: N-5.** Keep the pending WMI connect task, and do not start another while it is unfinished.
- [ ] **Step 5: Run catch.** The capture loop's `Run` catch also calls `sink.Hide()`.
- [ ] **Step 6: Run the full `dotnet test`.** Expected: all pass. Commit with the message `fix: client info at game start, prune per champion, held clock, capture hygiene`.
