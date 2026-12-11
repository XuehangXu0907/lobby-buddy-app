# Augment Advisor: statistics from a GitHub data mirror

Short design, amending `2026-12-10-augment-advisor-design.md` ("Fetching" under Data).

## Intent

Friends' copies of the app should download the statistics from GitHub, once a day, instead
of each copy asking resg.top for a champion's files when a game starts. resg.top is then
asked once a day by one job, however many friends use the app, and a game never waits on
the network. The user chose this ("放到我们的GitHub上 … 每天更新") and chose to mirror resg's
raw files, not computed scores ("原始数据").

## Goals

- One daily job copies resg's raw files for the newest versions and publishes them on GitHub.
- The app downloads them from GitHub with plain download links (no GitHub API, no raw.githubusercontent.com).
  Amended 2026-12-11: the release also carries `winrates.json`, the Lobby Buddy plugin's champion win-rate table,
  copied unchanged each day from the plugin repository's `data` branch, for the bench rates
  (`2026-12-11-one-page-window-champion-rates-design.md`).
- A game in progress never needs the network for statistics.
- resg.top is asked at most once per day by the job; the app never asks it.

## Non-goals

- No change to scoring, tiers, labels or recognition.
- No history of old data on GitHub: only the current files are published.

## Approaches

1. **Release assets in a public data repo (chosen).** A scheduled GitHub Actions job fetches
   from resg, packs one zip per version, and replaces the assets of a fixed release. Downloads
   go through `github.com/<owner>/<repo>/releases/download/<tag>/<file>`. These links do not count
   against the API's 60-per-hour limit, and each file can be up to 2 GB.
2. Files committed to the repo and read from raw.githubusercontent.com: rejected. Since May 2025
   GitHub rate-limits unauthenticated raw downloads with unpublished numbers, and reports show it
   is stricter for zh-CN clients. Daily commits of about 13 MB would also bloat the git history.
3. GitHub Pages: workable (1 GB site, 100 GB a month soft bandwidth), but deploys are heavier and
   offer nothing over release assets here.

## Design

**Data repo.** A new public repository under the user's GitHub account, separate from the
app repo. Working name `augment-advisor-data`; it can be renamed later, since GitHub redirects
renamed repositories. It holds:
- `fetch.py`: a self-contained script using the Python standard library only.
- `.github/workflows/daily.yml`.
- `manifest.json`: committed by each run.
- `README`: says the data is copied unchanged from resg.top, that it belongs to resg, and that this is an unofficial mirror used by the app.

**Daily job.**
- **Schedule.** Runs at 10:00 Beijing time (cron `7 2 * * *`, 02:07 UTC; the user chose 10:00, the 7-minute offset avoids the top-of-hour queue where GitHub delays scheduled runs) every day, and on manual dispatch.
- **Fetching.** It reads resg's `versions.js` and keeps the newest two versions. For each version whose `collectedAt` changed since the last published manifest, it downloads:
  - `champions.js` and `augments.js`;
  - for every champion listed there, `champions/<id>.js` and `champions/<id>.ac.js`.
- **Request rate.** At most one request per second, with retries and backoff. That is about 350 files per changed version, about 6 minutes.
- **Validation.** Every file must start with `export default` and parse as JSON. Any failure aborts the run, and the previous release stays as it was: no half-published data.
- **Packing.** Files are stored byte for byte at resg's own paths (`api/v1/...`), one zip per version, `resg-<version>.zip`. Measured on 16.23 Irelia: 189 KB per champion raw, 39 KB compressed. So a version is about 33 MB raw and about 7 MB zipped.
- **Publishing.** It uploads the changed zips and `manifest.json` to the fixed release `data`, replacing the previous assets. `manifest.json` lists the versions, their `collectedAt`, each zip's size and SHA-256, and the time of the run. `versions.js` goes in the manifest's assets too.
- **Keeping the job alive.** It commits `manifest.json` to the repo. A public repo's scheduled workflows are switched off after 60 days without activity, and the daily commit keeps it active.

**App.**
- **Checking for updates.** At start, then once a day, the app downloads `manifest.json` from the release link.
- **Downloading.** Only zips whose `collectedAt` differs from the local copy are downloaded. Each is checked against its SHA-256 and kept as a zip; its entries are read in place at resg's own paths, never extracted (ruling M1). `ResgStore`, scoring and the version choice are unchanged; they read the files through a new `IResgFetcher` that serves from the zips.
- **Typical download.** About 7 MB per changed version per day, done in the background, never during a game.
- **No resg fallback (user, 2026-12-10: "github找不到数据 不要去resg找 就当作没有").** The app never contacts
  resg.top. A file the mirror does not have counts as no data (no label for that champion); a stale mirror is still
  read as it is. `MirrorSource.AllowResgFallback` is false and the app builds no resg HTTP fetcher. Ruling M2 no
  longer applies. The five-try cap per game stays.
- **Tray.** The "data updated <date>" line uses the mirror's `collectedAt`. When the mirror has no data, the tray says so.
- **README.** The app's README says statistics come from resg.top through the mirror, and that the app itself only contacts GitHub (and the League client).

**Carried in from the final review (same change).** Fix N-1 (client info at game start):
- at `Started`, refresh the client info once with a bounded wait when it is missing;
- find the install folder from the running game.

Fix N-3 to N-6 and the out-of-scope note (the capture `Run` catch hides the labels). N-2 becomes the five-try cap on the fallback above.

## Constraints

- The app repo still commits no resg data. The data repo holds resg's files only as release
  assets, not in git history.
- Labels still show tiers only. The mirror's raw files contain win rates, so the in-game rule
  stays the same.
- Creating the repo, enabling Actions and the first publish are outward-facing. Each waits for
  the user's go-ahead at that moment.
- Tests never contact GitHub or resg: fake handlers and fixture zips only. The fetch script gets
  a dry-run mode against local fixture files.

## Open, the user's call

- Whether to tell resg's author or ask first before mirroring publicly.
- The repo name (working name `augment-advisor-data`).

## Left to the builder

- The zip library and streaming unpack.
- The manifest field names.
- The exact backoff numbers.
- How the local-folder fetcher plugs into `ResgStore`'s constructor.
