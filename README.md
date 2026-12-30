# Hex Herald · 海克斯传令官

English · [简体中文](README.zh-CN.md)　|　Windows 10 / 11 x64　|　[What's new in 2.4.0](https://github.com/XuehangXu0907/lobby-buddy-app/releases/tag/v2.4.0)

Look up players and invite them from the League party toolbar. In custom lobbies, preview teams and remind players to switch sides. In ARAM Mayhem, compare augments above the cards and open the shop for item suggestions. After the game, see everybody's score and the MVP right in the League client. Hex Herald runs without Pengu Loader.

**[Download the latest EXE](https://github.com/XuehangXu0907/lobby-buddy-app/releases/latest/download/HexHerald.exe)** · [Windows installer 2.4.0](https://github.com/XuehangXu0907/lobby-buddy-app/releases/download/v2.4.0/HexHerald-2.4.0-Setup-x64.msi) · [All releases](https://github.com/XuehangXu0907/lobby-buddy-app/releases) · [Report a bug](https://github.com/XuehangXu0907/lobby-buddy-app/issues)

## What changed in 2.4.0

**One click joins the customs leaderboard and the match reports.** Choose **Join leaderboard and reports**, agree once and confirm with Discord on the page that opens in your browser. There is no code to copy. [Customs leaderboard and match reports](#customs-leaderboard-and-match-reports) has the steps.

![The leaderboard of 2.4.0. The title says which server it belongs to, and every player has points, MVPs and pentakills](docs/images/hex-herald-2.4.0-board-en.png)

The picture uses simulated data.

**Every Discord server has a leaderboard of its own.** Your custom games count for the server you are in. If you are in more than one, you choose, and you can change it later.

**Points, MVPs and pentakills are on the leaderboard.** A win gives 60 points, an MVP 30 and a pentakill 50. Places still follow the win rate. After a game, an open leaderboard updates by itself.

**Augments and champions show a tier instead of a win rate.** Riot does not allow other software to show win rates for augments, and the champions changed with them. Portraits and cards in champion select, the guide and the home page use tiers from SSS to ZZZ. Your own win rate and the ones on the customs leaderboard stay.

**One press for the recommended settings.** A new line at the top right of the home page, **Recommended settings**, says what it would turn on. **Turn all on** does it at once, and you can undo it until your next game starts. A new installation offers it on the welcome page.

**The public web page only names people who joined.** The leaderboard inside the server and in the app stays complete.

**Members do not have to join again.** If you have not connected Discord yet, one line on the page offers **Connect Discord**.

**An update no longer closes both versions.** If you are dragging the old window or have a menu open when the new version is ready, it waits until you let go.

**Recordings can get the labels back.** Recording software only captures the game itself, so the labels of Hex Herald are missing. A recorder can now ask for them. Hex Herald then saves them as pictures with their place and time, to lay them over the video later. The recorder has to support this, and OBS does not do it by itself.

**Since 2.2.19, the two sides are called Team 1 and Team 2.** League uses the same numbers for the two columns of a custom lobby. Team 1 is the left one. The team list in the lobby chat uses these names as well.

## Review a match

Open **Match review** in the left column to revisit up to 20 recent ARAM Mayhem games, including custom 5v5s. All ten players are at the left. The details of the selected one are at the right, starting with you. Each player is still compared only with their own teammates.

The details show how much **Personal**, **Teamwork** and **Pressure** contributed. Hover over a stat to see its weight and impact on the score.

The starting weights are 50% Personal, 35% Teamwork and 15% Pressure. The review can give more weight to tanking, protecting allies, crowd control or fight participation when those are your strengths. Tanking can count for up to 25%, ally healing and shielding for up to 30% and crowd control for up to 20%. Tanking is the damage a player took plus self-mitigated damage, the part that armor, magic resistance, shields and damage reduction held off. Select a player to see how damage per 1,000 gold and protection affect the score. Missing ally healing and shielding appear as **—**. Self-healing does not count as ally protection.

Each team is evaluated separately using this match alone. Winning gives no bonus. The review total does not feed into the long-term rating or team balancing.

### The review in the League client

**New in 2.3.0** · After every ARAM Mayhem game, matched or custom 5v5, a **Review** card appears beside the League end screen. You do not have to join the leaderboard, and it also comes with the guessing game turned off. The last card in the picture of the [guessing game](#guessing-game) shows what it looks like.

- It lists everybody's review score, share of the team's damage and kills, best score first. 🏆 marks the MVP of each team, 🍲 the worst player, and the main reason stands below the name. Custom games show both teams, matched games only yours.
- After you leave the end screen, the card stays on the client's home page and in lobbies for ten minutes, or until your next champion select. **×** closes it for this game.
- Remakes, games under five minutes, games with bots and other modes have none. **≈** in front of a score means that League did not send all the data.
- Turn it off under **Settings → Guesses and review → Review card after a game**.

## Find games you played together

- Open **My matches**, look up a Riot ID or select a teammate's portrait. Each row shows the result, KDA, augments and items. **Shared matches** lets you find games as allies or opponents.
- Select a match, then an underlined player name to follow a verified public Riot ID. Use the path at the top or press Esc to go back. History loads in batches, up to 1,000 games from the last 60 days when available from League.
- **Customs leaderboard** in the left column opens the [ranking](#customs-leaderboard-and-match-reports). **Tonight** tracks eligible customs with a verified pre-game lineup and result. Team splits show how reliable the available data is. You can also review past SIDO predictions, save frequent contacts, compare bench picks and explore your augment results by champion. The shop can highlight the next item based on your inventory, gold and augments.

## Customs leaderboard and match reports

Select **Customs leaderboard** in the left column to see places, wins, win rate, average damage and fight participation for tonight, 7, 30 or 90 days, plus the best duos and your toughest opponents. Only ARAM Mayhem 5v5 customs with ten real players count. Games you played while Hex Herald was closed are filled in from your own League history. This part stays on your PC.

**Join leaderboard and reports** turns on two things with one consent: the customs leaderboard of your Discord server, and a report that the Hex Herald bot posts in Discord after every game. Everybody who uses Hex Herald can join without an invitation.

1. Read who can see what and choose **Agree and join**. Nothing is uploaded before that.
2. Your browser opens. Confirm there with Discord. If you are in several servers, the page asks which one counts.
3. A few seconds later, the app shows the server it is connected to.

If the browser does not open, go to **Settings → Discord match reports** and choose **Browser does not open? Use a pairing code**. Then use `/join` in Discord and press **Use a pairing code** to get one. Until Discord is connected, your custom games count for no leaderboard. **Connect Discord** on the same page picks up where you left off.

**Hex Herald introduces it once after an update.** The first time you open the app after the update, the window below appears when you are idle and leads you through joining. Choose **Not now** and it does not come back. You can still join from **Customs leaderboard** in the left column. Members and people who left do not see it. After a new installation, the setup guide comes first and the introduction at the next start.

![The window that introduces the leaderboard and the reports. Next shows who can see what](docs/images/hex-herald-2.4.0-join-en.png)

- **Which server counts.** Your custom games count for one server: the one you choose, or else the one you joined first. To change it, use `/standings` in the other Discord server and press **Count them here**. If you joined before 2.4.0, you stay on the same leaderboard.
- **Who can see you.** People in the server see the game names and results of all ten players, also of players without Hex Herald. Every leaderboard also has a public web page. Its address is under the leaderboard in Discord, and it only shows people who joined, until they leave. Tell the people you play with before you join.
- **Points.** A win gives 60, an MVP 30 and a pentakill 50. They do not change the places. MVPs and pentakills only count in games with a report.
- Your current rating and your rating before each custom game go only to the organizer, who uses them to check how accurate the ratings are. The guessing game shows your current rating.
- Pause, leave or delete at any time under **Leaderboard settings**. The organizer can hide a player or remove a member. The reports have their own switch under **Settings → Discord match reports**.
- One member in a game is enough to count it, so the ranking relies on trust. Do not use it for prizes.

### Guessing game

Members of the customs leaderboard get a card in the League client whenever an ARAM Mayhem game begins, custom 5v5s and matched games alike. A right guess earns coins, and getting everything right adds 200. Coins only count for the ranking and for titles in Discord. They cannot be bought or turned into money.

![The three stages of the card: press a circle in champion select, the card opens by itself in the game, and the review afterwards shows the results in the same table](docs/images/hex-herald-2.3.0-guess-en.png)

The picture uses simulated data.

- **Early guesses earn more.** An answer given before the game starts earns 75. After the start it begins at 50, falls by 5 every 30 seconds and ends at 25. The pentakill brings less: 45 before the start, then 30, falling by 3. Friends who watch can only guess after the start. The title bar of the card shows what a right guess earns now, and you get the number of the moment you chose. You can change an answer until the end, and the number of that moment counts.
- **Every wrong guess cancels a right one,** starting with the one worth the least. A question you leave out is not wrong. A game never earns less than 0 and never takes coins you already have, so skip what you are not sure about. Hover over the title bar to read this rule.
- Every game asks for the MVP, the worst player and the most damage. One more is drawn at random: most kills, most assists, most deaths, or whether there will be a pentakill. The MVP has the highest review score of a team, and the worst player the lowest.
- **Players** can guess from the first second of champion select, on the right side of the client. In the game, the card opens by itself at the upper left, even if everything is answered, and you can still change your guesses. **—** folds it to one line, **×** closes it. Closed in champion select, it opens again in the game. Closed in the game, it stays away for this game. It needs borderless or windowed mode and does not show in full screen mode.
- Players only guess about their own five. They can choose themselves as MVP, but not as the worst player or for the most deaths. If somebody in a matched champion select hides their name, the round begins with the game.
- **League friends who are not playing** guess about all ten on the home page or in a lobby. Each team has an MVP and a worst player, and either one counts. The friend in the game needs Hex Herald running and has to be on the leaderboard too.
- Guessing ends three minutes into the game. People without the app can guess in Discord when somebody in the game has linked the Hex Herald bot and sits in a voice channel of that server.
- In matched games, the five opponents go by their champion instead of their name. The number beside each player is the SIDO+ rating. ≈ marks an estimate, and — means there is none.
- The result of your own game is marked on the [review card](#the-review-in-the-league-client): a green ring for a right guess, a red one for a wrong guess, and at the bottom how many were right and wrong and the coins you got. The result of a friend's game appears on the client's home page and in lobbies. For matched games it also stays until your next champion select. Remakes and unfinished games do not count.
- Drag the card to move it, or right-click to put it back. Turn it off under **Settings → Guesses and review → Guessing game**. **Guess in matched games** below it only covers matched games. [Data and privacy](#data-and-privacy) says what it sends.

## Get started

1. Run `HexHerald.exe` directly, or use the MSI for Start menu and desktop shortcuts. Pick one download. `LobbyBuddy.exe` is the same file under the name League Forge looks for.
2. Sign in to League and set the game to **Borderless** or **Windowed**. Hex Herald checks for Windows text recognition, WebView2 and the Visual C++ x64 runtime. If a component is missing, confirm the download. Windows may ask for administrator approval.
3. On a first install or your first upgrade from Lobby Buddy, a three-step guide appears when you are idle. Preview the settings before saving, or choose **Turn all on** on the first page to start with the recommended ones. Reopen **Quick setup** at the top right of the settings page at any time.
4. Look at **Still to set up** at the top right of the home page. Gold entries are needed: text recognition, the League overlay and the window mode of the game. Only what is missing appears, one press turns it on, and the number beside **Settings** counts what is left. **Optional** has the recommended settings, the leaderboard with the reports, and Start with Windows. Choose **Hide** if you do not want them.
5. The line **Recommended settings** says what it would turn on. After a new installation that is auto-accept, a flashing taskbar when a match is found, player scores with team averages, switching sides by the team split in chat, and builds in the game shop. **Turn all on** does it at once. If text recognition is missing, it is installed as well and Windows asks once. Nothing is turned off, and the places and languages you chose stay as they are. You can undo it on the same line until your next game starts.

![The home page on the first visit. The top right lists what is still to set up](docs/images/hex-herald-2.4.0-first-en.png)

The picture uses simulated data.

The window opens at **1240 × 800** and shrinks to fit a smaller screen. Enter `Name#Tag` on the home page and press Enter to look up a player, or press Ctrl+K on any other page. Ctrl+1 to Ctrl+7 switch pages, and Esc goes back. The window remembers its size and place. Below a width of 900 pixels it becomes the small window, with the navigation at the top. The pin at the bottom left keeps the window on top without resizing it.

**Share** at the bottom left copies the link to the latest release page, where friends choose the EXE or the installer. The link carries no account, game history or pairing code. Under **Settings → Help and feedback**, **Report a bug** lets you write a description. Choose **Copy report** to keep it local. Only **Submit publicly** sends your text and app version to the feedback service, which creates a public GitHub issue without requiring you to sign in. Leave out private details and credentials.

## Find a setting

The column at the left lists nine groups below **Settings**: General, Lobby and teams, Champion select, Loading screen, In game, Guesses and review, Discord match reports, Data and diagnostics, and Help and feedback. Select one to go straight to it. The groups in the middle follow the course of a game.

The 13 most common switches are also on the home page under **Quick settings**, and the current stage of your game lights up. The app language, the startup options and automatic updates are under **General**.

![The settings page. Optional steps at the top, and below them every switch in groups](docs/images/hex-herald-2.4.0-settings-en.png)

- **Start with Windows** launches Hex Herald when you sign in to your Windows account.
- **Start in the system tray** hides the window on launch. Double-click the tray icon or open Hex Herald again to bring it back. **Close to tray** controls what happens when you close the window.

Enable both for a quiet launch at sign-in. Both default to off for a new installation. Upgrades consolidate recognized, enabled Lobby Buddy and Hex Herald startup entries for the current user. Entries disabled by Windows stay disabled. To re-enable them, open **Windows Settings → Apps → Startup**. Automatic updates preserve the current window state.

Press **Ctrl+F** in Settings and type a term such as `swap`, `boots` or `OCR`. If a switch needs another option enabled, you can turn it on in the same results. Press **Esc** to clear the search and return to your previous position. Press it again to go back.

## Checking labels in League

Select the connection status at the top left, or open **Settings → Data and diagnostics → Environment and display**. Check your Windows version, League connection, window size, scaling and OCR language. Select **Check again**, return to League for a few seconds, then check the results in Hex Herald. On some PCs the client window gives no picture away, and Hex Herald uses one that Windows passes on. A line says so. Once you have clicked portraits in the client, it also shows how many clicks worked.

Lobby ratings, champion select, loading stats, augment tips and shop suggestions are checked separately. Only labels matched on the foreground screen count as verified. Each row shows the latest check this session and verified vs expected labels. Loading stats and ratings are counted separately. Players without available public stats are excluded. Open the shop or an augment offer to check that screen.

For a partial or unverified result, uncover League and try borderless mode in game. **Copy diagnostics** copies the environment and results locally. It excludes player data, images and tokens. Nothing is sent automatically.

## Reading the cards

![Three aligned grades with a Steel Your Heart pairing above the gold A rating on the right](docs/images/hex-herald-2.0.7-augments-en.png)

In this example the right card ranks **A** for your champion, based on **6,193 games**. The gold star marks the top pick in this offer. The row above it suggests **Steel Your Heart** as a partner. The numbers illustrate the layout.

**Augment details in 2.1.0**　Choose a champion in the guide, then hover an augment icon, name or game count to see its effects, tier, pick share and sample size. The guide also shows available pair or conflict tips. Move away or press Esc to dismiss.

The guide includes 240 local descriptions. For example, Clown College lists its death explosion, Deceive and Backstab separately. Pick share counts all augment selections for the chosen champion.

- A gold pick appears once the whole offer has been read and enough data is available. The rating takes sample size into account. A small lead from a few games gets less weight. An individual augment needs at least 30 games, a pair at least 100.
- **Reroll tips** keep your best offer and mark one weaker slot **Reroll** only when the full set is identified, the button is available and enough same-rarity alternatives look stronger. No reroll is suggested if the best card is A or higher. The choice stays with you.
- Before your first pick, the upper row suggests a partner. Once you have augments, look for teal synergy or coral conflict tips. Ratings and game counts stay aligned when you reroll or turn tips off.
- Viego keeps his augment recommendations and owned augments through possessions. If you start the app during a possession and the client cannot confirm the lineup, the app corrects the champion when Viego returns to his own body.
- Missing a label? Move the pointer away, wait for the reroll to finish and check the text recognition language under **Settings → In game**. The app keeps trying when focus moves away. Minimizing the game, exclusive fullscreen and obscured cards can prevent recognition.

## Item suggestions in the shop

**New in 2.0.19** · Open the ARAM Mayhem shop with an empty inventory in the first 90 seconds to compare three starter bundles. After your first purchase, the same slim strip shows three four-item builds followed by three boot choices on the right. Teal checks track what you own, including sales and undos. Closing the shop hides the strip. You make all purchases.

Hex Herald ranks builds by win rate and sample size for your champion in the site-wide **top 10%** group on [ResG](https://www.resg.top/). The strip shows game counts only. Each set appears once in its highest-ranked purchase order. Starters and four-item builds require at least 30 games. When fewer than three boots meet that threshold, gray counts mark smaller samples. This filter leaves champion tiers, augment recommendations and SIDO ratings unchanged.

**Builds for your augments** gives extra weight to recorded sets that fit your chosen augments, inventory and the visible enemy lineup. Teal outlines mark matching items. With Steel Your Heart, look for Heartsteel. Back to Basics lowers the priority of unpurchased items that rely on your ultimate. Counts still describe the original paths, pooled across augments. You can switch build and reroll tips separately in **Settings → In game**.

- Turn **Item recommendations** on or off under **Settings → In game**. **Shop items** in the quick settings on the home page is the same switch.
- **Settings → Data and diagnostics** shows separate versions and dates for champion and augment stats and for item suggestions. New installations check daily. Upgrades preserve your setting. Select **Update** to check now. Offline, the app uses the newest valid local data.

### Builds in the game shop

**New in 2.2.8, off by default** · Turn on **Settings → In game → Add builds to the game shop**. When you pick an ARAM Mayhem champion, Hex Herald saves one starter, up to three four-item builds and boots as the League item set **Hex Herald**. Open that set in the game shop and click an icon to buy.

- From 2.2.9 on, the title of a build names up to three augments it suits. Up to three more builds follow for augments that none of the usual ones fit.
- The set is written before the game, so it does not change with your purchases. The strip next to the shop still shows the next item.
- Hex Herald only adds, updates or removes its own set. Before it is added for the first time, your list is copied to `item-sets.backup.json` on this PC. Turning the switch off removes the set.
- Can't find the set in the game shop? Let us know under **Settings → Help and feedback → Report a bug**.

## In League

| Stage | What you can do |
| --- | --- |
| Lobby and queue | Enter `Name#Tag` on the party toolbar and press Enter or click **Look up**. Click **Invite** to send an invitation once the player and room are verified, even while stats are loading. The app's home page lists the recent win rate, KDA, number of games and rating of your party at the top. The stats sit just above each player’s crest, with win rate on the left, rating in the center and KDA on the right. |
| Custom lobby | **Split Teams** and **Send reminder** sit side by side. Preview or save a lineup, then choose **Confirm & send** to post it to chat. Once both teams are posted, the app and toolbar share a 20-second cooldown. You can still switch sides. Reminders have a separate 5-second cooldown and name only teammates who still need to move. |
| Player stats in custom lobbies | Scores, KDA and roles line up across both teams. Names that wrap to a second line are read together. A name in two scripts shows once enough of it is recognized. Ambiguous matches stay blank. |
| Champion select | Compare ally stats, champion tiers and bench options. Click a recognized bench portrait to request one swap. League decides if it succeeds, and handles the bench itself until you have your champion. A click that did not work says so below the portrait. |
| Loading screen | Each card is matched to a verified public player on either team. The first results show the match count, win rate and KDA. Scores and tiers appear when the full history arrives. Unverified cards keep their original titles. Labels disappear on entering the map. |
| Player lookup | Press Ctrl+K in the app or use the Riot ID field in a regular League lobby. Enter only looks up the player. Edit the ID to clear the previous result. Open the eight-axis chart in search, lobby hover cards or teammate details. |

**Toolbar position** · The party toolbar sits to the left of League’s copy button. In custom lobbies, the toolbar expands to the left of the Invite button. Updating moves only toolbars that use the default position. Drag the six-dot grip to move a toolbar, or right-click it to reset that lobby type. The toolbar and the ratings beside names hide while League shows its home page, collection, store, a profile or another page, and come back with the lobby page.

**Player stats** · Hex Herald reads public player information from League first. When icons uniquely identify the party banners, it skips text recognition. A returning teammate’s stats can appear while a new player’s history is loading.

**Custom team splits** · Hex Herald starts preparing teams as soon as the lobby has two verified players. With current ratings, switching sides needs no new history reads and a new arrival needs just one player's history. The final roster is checked again before posting to chat. If the ratings or roster changed, generate a fresh preview.

The app reuses verified profiles for three minutes. While refreshing, it can show a verified summary up to 30 minutes old, even after a restart on the same account. Team splits never use that fallback. After each game, Hex Herald checks the match ID and retries for up to 15 minutes if League is slow to post the result. Checks can continue into your next game. A new eligible game replaces the oldest at the 200-game limit. Team splitting uses the two most recent customs for teammate rotation. Custom matches do not count toward long-term skill.

Hover over a player’s name or stats for details. When you have played together, the second row shows your shared wins and losses and leaves the middle clear for the League menu. The example below uses simulated data.

![Party banner statistics with and without a shared match history](docs/images/hex-herald-2.1.7-party-en.png)

**Hex Herald** reads card titles together to catch short names such as VI. If League confirms the full pool, Hex Herald can fill a single missing name by matching the other cards. On very narrow windows, hover for pick rate.

**Loading cards in 2.0.20**　Hex Herald checks skin artwork, profile icons and summoner spells locally before reading names. This helps with Korean, Vietnamese, long names and mixed scripts. Verified cards can load their stats while other cards retry. Players with hidden or duplicate names or conflicting information keep the original title.

**Champion select** uses the champion IDs from League to look up tiers. All champions of the patch are ranked together, from SSS at the top to ZZZ at the bottom. Ally and bench labels appear without hovering and stay in place when another player swaps. Hex Herald checks portrait positions and reads card or teammate names only where needed. With the app set to Simplified Chinese and League set to Chinese (Malaysia), the app uses the local names and titles of all 173 champions.

<a id="sido-plus"></a>

**SIDO+ is the rating everywhere**: lobbies, champion select, player search, loading cards and automatic team balancing. Since 2.2.13 there is no choice of model. If you had chosen original SIDO or V3.2, you get SIDO+ after the update. Your visibility settings stay as they are.

Under **Find player → My rating**, see your score and four weighted contributions. Personal performance counts for 40–50%, teamwork for 10–20%, allied performance for 20% and opponent suppression for 20%. **Settings → Data and diagnostics → How ratings work** has a short explanation.

Fight participation and structure damage account for 8% and 2% of the total. Other players on the same champion in your sample determine how much weight goes to effective tanking and protection (up to 6% combined) and control (up to 4%). Unused weight stays with personal performance. Win rate and KDA earn no extra points. These weights are specific to Hex Herald. Regular teammates can affect the estimates.

**Rating trend** shows up to ten recent SIDO+ changes. Select a dot to compare the scores before and after that match and see each component’s weighted contribution. At 60 complete matches, switch to the long view for intervals starting at game 40. Earlier scores are reconstructed on this PC from the current sample and can differ from what you originally saw. No sharing is required.

SIDO+ uses complete ten-player scoreboards from up to 200 eligible ARAM Mayhem matches over the last 60 days. Custom games, early surrenders, duplicates and games under five minutes are excluded. With fewer than 40 complete games or a partial history, **≈** marks an estimate. Players with no usable data stay unrated and count as 50 for balancing. The local custom-game validation record keeps the original SIDO calculation so past results remain comparable.

The eight outer values on the radar compare your performance with your teammates, with 50 as the team average. The center shows your SIDO+ rating. Tier thresholds stay the same. Turn off **Loading scores and tiers** under **Settings → Loading screen** to keep just win rate and KDA.

For **damage** on a five-player team, dealing 20% of your team’s damage to champions earns 50 points for that game. A 32% share earns 80 points. A share of 40% or more earns 100. The profile averages these individual game scores, halving the weight every 20 games back.

## Updates and window behavior

- **Settings → General → Automatically update and restart the app** is on by default. Hex Herald checks at startup and every six hours. Choose **Check for a new version** to check sooner. Only the helper restarts after verification, even during queue, champion select or a game. Labels may briefly disappear. If the old version is slow to close, for example because you are dragging its window or have a menu open, the new one waits for it. If an update does not work out, the old version goes on and tries again half an hour later.
- The window remembers its size, its place and whether it was maximized. An update from a version before 2.3.0 replaces the small window with the large one. If you make it smaller afterwards, it stays that way.
- Starting with 2.0.7, an open window comes to the front once on its original display and leaves keyboard focus where it was. Minimized and tray windows stay that way. Double-click the tray icon to reopen the window or right-click it to exit.
- Versions 2.0.5, 2.0.6 and 2.0.7 can upgrade directly. Older installations may first apply a cached update or ask you to restart. If there is no updater, use the MSI. League Forge users can update the standalone app from Apps. If you used the old Pengu plugin, install the standalone app separately and disable duplicate labels.
- After an update, only the current and previous versions stay on your PC. Older program files are deleted. Settings, authorizations and cached match history are kept.
- From 2.2.7 on, a new version that fails to start three times in a row is replaced by the last one that worked. Hex Herald tells you and skips the failed version until a newer one is out.
- The updater checks an Ed25519 signature and SHA-256 hashes. The EXE and MSI do not yet have Windows publisher signatures, so Windows may show an unknown publisher warning. Download from this repository's releases.

## Data and privacy

- **Add builds to the game shop** changes the item set list in your League account, and only the one set named Hex Herald. The backup of your list stays on this PC and has no account number in it.
- Windows encrypts the local profile cache, favorites and personal records separately for each account. Exporting anonymous diagnostics creates a local file. You decide whether to share it. It includes the state of your last three reports, without account names, match IDs or tokens.
- Hex Herald uses the local League client and Riot match history services. Text recognition runs locally. Screenshots are not uploaded. The review card is also read and shown only on this PC. When a recorder on this PC asks for them, Hex Herald saves its labels in the game as pictures in the folder that the recorder names. They show the labels and not the game, and they are not uploaded. Nothing is saved unless a recorder asks. Settings live in `%LOCALAPPDATA%\LobbyBuddy-Rust`. A [resg.top](https://resg.top/) statistics snapshot is bundled. Refresh stats separately from app updates in **Data and diagnostics**.
- **The customs leaderboard of your server is off by default.** **My rating** and your own ranks work without it and upload nothing. After you agree, Hex Herald sends your eligible customs of the last 90 days and later ones over HTTPS: start time to the minute, length, and for all ten players the game name, side, champion, result, kills, assists and damage. People in your Discord server see the game names, without the tag, and the totals of all ten. The public web page only shows people who joined.
- The organizer also receives your current rating and your rating before each custom game. Account and match numbers are sent only as codes made with the leaderboard's own key. Tags, chat, screenshots and sign-in data are not sent. Matched games stay out of the ranking. They are only used for the guessing game and the match reports, and you can turn off either one. The data is stored with Cloudflare: games for 90 days, ratings for 60 days, backups for up to 30 more. Deleting removes your ratings, games only you sent and your name from the ranking. Copies others have saved cannot be taken back.
- **The guessing game sends names before the game starts.** It is on by default once you are on the leaderboard. When champion select begins, Hex Herald sends game names, without the tag, and sides: all ten in a custom game, only you and your teammates in a matched one. The champions and SIDO+ ratings of all ten follow when the game starts, and the results when it ends. Once the game has started, Discord and League friends with this app can see them. The names of the five opponents in a matched game are not sent. If others hide their name in League, neither their name nor their rating is sent. Yours is sent even then, so that friends can recognize you.
- If you joined before 2.2.18, no matched game and no rating is sent for the guessing game until you choose **Turn on** on the card.
- While League friends play ARAM Mayhem, the app asks the service for their round with codes that are not kept. The list of players and everybody's guesses are deleted one day after the game. Results already posted in a Discord channel stay there. With **Guessing game** off, none of this is sent.

## Link Discord reports once

**From 2.2.12 on, Hex Herald and Tuoz1 can both be on.** Each bot has its own row and switch in Settings, and each gets every match. If one cannot be reached or its token expires, the other goes on. If both bots are in the same Discord server, each match is announced twice. Turn one off if you want to hear only the other.

**Game start and post-match reports share one Tuoz1 switch.** If your link is active, you do not need to enter the token again. Hex Herald checks your account, current match and team before sending the start notification. Tuoz1 decides whether to open predictions. You can see its reply in Settings. Turning Tuoz1 off stops both notifications.

From 2.2.10 on, data for Tuoz1 goes only to the encrypted address `https://api.tuoz1bot.com`. If it cannot be reached, Hex Herald waits and never falls back to plain HTTP. Existing links keep working without a new verification.

1. Sign in to League and open **Settings → Discord match reports**. **Hex Herald**: choose **Connect Discord**, read what is sent, choose **Agree and connect** and confirm with Discord in your browser. If you connected while joining the leaderboard, there is nothing left to do. If the browser does not open, choose **Browser does not open? Use a pairing code** and use `/join` in Discord to get one. **Tuoz1**: choose **Link bot**, check what will be sent, paste the plugin token and choose **Verify and enable**.
2. Windows encrypts the token on this PC for the current user. Quitting, restarting Windows and updating the app preserve your choice. Reports are tied to the original League account.
3. **The switch** stops submissions and stays off after a restart. The link is kept. Turn it on again on the same account to continue. The other bot is not affected.
4. **Unlink** asks for confirmation before removing the selected local binding. If your token expires, unlink it and enter a valid replacement. Use the bot's own controls to revoke access on the server.

![Both report bots with their own switches, the game start status, and the submission times and retries of the last matches](docs/images/hex-herald-2.4.0-reports-en.png)

The example uses simulated data. For the last three matches, the clock starts when Hex Herald detects the end of the game. The first send and reply times show where the wait happened. **Handed to the bot** means the bot received the report. Only **The bot confirmed the broadcast** means that it reported playback. A match that was not taken shows the reason.

**From 2.2.10 on, unsent matches are kept.** Close League right after the game, switch accounts, restart or update the app, or restart League in the middle of a game: the match still goes out later, up to 12 hours after it ended. Hex Herald's own bot accepts matches for two hours.

You can return to the lobby. Hex Herald waits up to 15 minutes for verified results. If the bot cannot be reached, it tries again after two seconds and then once a minute. If the bot refuses the token or the account is not linked yet, it tries every five minutes. These retries end after two hours. If the bot cannot find you in voice, it tries once a minute for up to 30 minutes. Time while the app is closed does not count. Windows encrypts unsent matches on this PC. Turning a bot off or unlinking it deletes the ones that wait for that bot.

| Service | Data sent when enabled |
| --- | --- |
| Tuoz1 | Your account, match ID and allied lineup at game start. Account IDs and results for all ten players after the match. |
| Hex Herald | Identifiers, game names, results and review scores for your team in matchmaking or all ten players in a custom game. Names come without the tag, players who hide their profile have none, and the bot deletes names after 30 days, yours once you unlink. Connecting also sends your full game name with the tag, which only you get to see. |

Reports are off by default. The ones of Hex Herald can be turned on together with the customs leaderboard or on their own. Both report services and the leaderboard use HTTPS. Tuoz1 receives the plugin token, your Riot ID, match ID, allied lineup and ten players' results. Keep tokens, pairing codes and settings files out of GitHub issues.

**If you run your own Discord bot**, the PC that has run its voice program gets a **Voice announcements** switch. No other PC shows it. While it is on, the voice program starts and stops with Hex Herald. The app only remembers where the program is and does not read the bot's token.

## Legacy source and license

The .NET project in this repository builds the original Lobby Buddy. For current Hex Herald builds, use the [release downloads](https://github.com/XuehangXu0907/lobby-buddy-app/releases/latest). To build the legacy version, install the .NET 10 SDK and run `powershell -File build/publish.ps1`. Run `dotnet test` to test it. See the [original guide](https://github.com/XuehangXu0907/lobby-buddy-app/blob/35b41f31b6411e7bb71390ca8463cb6228d738a9/README.md) and [MIT license](LICENSE).

Tuoz1 reports use the [Tuoz1 Companion](https://github.com/juaijuii/Tuoz1Companion) protocol. Third-party notices are included in the downloads. Hex Herald is an independent community tool and is not endorsed by Riot Games.
