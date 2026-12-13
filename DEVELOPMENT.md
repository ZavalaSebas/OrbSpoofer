# OrbSpoofer — Project Guide

## Project Structure

```
OrbSpoofer/
├── OrbSpoofer/                    # Main WPF app (MVVM + DI, WPF-UI Fluent)
│   ├── OrbSpoofer.csproj          # Version lives here (WPF-UI 4.3, CommunityToolkit.Mvvm 8.4, DI 9.0)
│   ├── App.xaml / App.xaml.cs     # DI container (ConfigureServices), Mica + Dark theme init, --timer-mode
│   ├── Config.cs                  # App constants (repo URLs, timeouts, etc.)
│   ├── MainWindow.xaml            # Shell (205L): TitleBar/Mica, header, sidebar, content host, status bar — binds to MainViewModel
│   ├── MainWindow.xaml.cs         # Thin code-behind (66L): popup positioning, sidebar width sync, Welcome/Update dialogs
│   ├── ViewModels/                # MVVM (CommunityToolkit.Mvvm ObservableObject + RelayCommand)
│   │   ├── MainViewModel.cs       # Shell: NavigationView enum, SidebarCollapsed, CurrentView, status, delegates to sub-VMs
│   │   ├── QuestsViewModel.cs     # Quests: LoadQuests, Spoof, ToggleCompleted, parallel RunAll, FileSystemWatcher
│   │   ├── UnifiedSearchViewModel.cs # Unified: parallel Discord+Steam → Merge, image resolve, Spoof routing
│   │   ├── DatabaseSearchViewModel.cs # DB search: debounce 150ms, SearchGames, ResolveGameImages (Parallel 5)
│   │   ├── SteamSearchViewModel.cs # Steam: SearchGamesAsync, Spoof (FetchAppInfo → WriteAppManifest → CreateSteamFakeGame)
│   │   ├── ManualViewModel.cs     # Manual: ExeName, CanSpoof, SpoofCommand
│   │   └── FreeGamesViewModel.cs  # Bell: GetFreeGamesAsync, HasUnseen/UnseenCount, MarkSeen, Claim
│   ├── Views/                     # UserControls bound to VMs (code-behind only for animations/popup)
│   │   ├── QuestsView.xaml/.cs    # Quest cards + RunAll + toggle animation
│   │   ├── UnifiedSearchView.xaml/.cs
│   │   ├── DatabaseView.xaml/.cs
│   │   ├── SteamView.xaml/.cs
│   │   ├── ManualView.xaml/.cs
│   │   └── CreditsView.xaml/.cs   # Static info + Ko-fi/Sponsor links
│   ├── Services/
│   │   ├── Updater.cs             # GitHub release check, download, swap, cleanup old .exe
│   │   ├── NetworkHelper.cs       # HTTP client (User-Agent set here), FetchJson, DownloadFile
│   │   ├── DiscordDatabase.cs     # Discord game database + GitHub backup
│   │   ├── SteamService.cs        # Steam manifest generation
│   │   ├── UnifiedSearch.cs       # Merge Discord + Steam search (one row per game)
│   │   ├── DiscordIpc.cs          # Timer-process Discord activity (spoofs)
│   │   ├── GameFaker.cs           # Fake game process spawning (--timer-mode, --quest-id)
│   │   ├── QuestService.cs        # Active quests from api.discordquest.com
│   │   ├── GameImageService.cs    # Resolves game images (Discord CDN / Steam store)
│   │   ├── FreeGamesService.cs    # GamerPower giveaways (Epic+Steam)
│   │   └── FreeGamesSeenStore.cs  # Persists seen ids
│   ├── Models/
│   │   ├── GameDisplayItem.cs     # Display model for DB search results (INotifyPropertyChanged)
│   │   ├── SteamGameDisplayItem.cs# Display model for Steam search + CDN image URL
│   │   ├── QuestItem.cs           # Display model for active quests
│   │   ├── UnifiedSearchItem.cs   # Merged Discord + Steam search row
│   │   └── DiscordGame.cs         # Discord detectable game entry (+ SteamAppIds, IconHash)
│   ├── Helpers/
│   │   ├── DialogService.cs       # IDialogService → InfoDialog, UrlLauncher
│   │   └── TaskExtensions.cs      # FireAndForget
│   ├── Converters/
│   │   ├── BoolToVisibilityConverter.cs
│   │   └── EnumToVisibilityConverter.cs
│   ├── Styles/Theme.xaml          # Fluent tokens (Orb.Accent #5865F2, Mica, Orb.Card, ContextMenu)
│   ├── Themes/DarkTheme.xaml      # Legacy brushes + ScrollBar + ListBoxItem (PrimaryButton/SearchBox removed)
│   └── UI/Windows/
│       ├── TimerWindow.xaml.cs    # Countdown timer, auto-saves quest completion on finish
│       ├── UpdateWindow.xaml.cs   # Download progress UI
│       ├── WelcomeWindow.xaml.cs  # First-launch welcome + version-checked sentinel
│       ├── InfoDialog.xaml.cs     # Themed dialog for warnings (no executable, etc.)
│       └── ConfirmDialog.xaml.cs  # Themed yes/no + informed-consent dialog (restart prompt, etc.)
├── OrbSpoofer.Tests/              # xUnit test project (143 tests)
│   ├── DiscordDatabaseTests.cs    # Search, filtering, exe matching, Steam SKU helpers
│   ├── SteamServiceTests.cs       # Manifest generation, depots, ParseAppInfo, install paths
│   ├── UnifiedSearchTests.cs      # Merge, badges, de-duplication, manual fallback
│   └── ConfigTests.cs             # AssemblyVersion format & consistency
├── .github/workflows/release.yml  # CI/CD pipeline
├── OrbSpoofer.slnx                # Solution file linking app + tests
└── docs/index.html                # GitHub Pages landing page
```

## Version Management

**Single source of truth**: `<Version>` in `OrbSpoofer/OrbSpoofer.csproj:11`

```xml
<Version>1.2.4</Version>
<AssemblyVersion>$(Version).0</AssemblyVersion>
```

- `AssemblyVersion` is derived from `$(Version)` so `Assembly.GetName().Version` returns the correct value (e.g., `1.1.0.0`).
- `Config.AssemblyVersion` reads from `typeof(Config).Assembly.GetName().Version?.ToString(3)`.
- The Updater parses both local and remote versions via `Version.TryParse` for comparison.

**To bump the version**: edit the `<Version>` tag in the csproj, commit with a descriptive message (the commit body becomes the release notes), and push to `main`.

## Release Process (CI/CD)

On push to `main`, `.github/workflows/release.yml` runs:

1. **Check version change** — compares `<Version>` in HEAD vs HEAD~1
2. **Build** — `dotnet build OrbSpoofer.slnx -c Release`
3. **Test** — `dotnet test OrbSpoofer.slnx -c Release --no-build`
4. **Release** (only if version changed):
   - `dotnet publish` the app as self-contained single-file
   - Generate body from `git show -s --format=%B HEAD` (the commit body becomes release notes)
   - `softprops/action-gh-release@v2` creates tag + release with the .exe

### Critical workflow details
- `fetch-depth: 0` — required so `git show HEAD~1:path` can access the parent commit's tree
- `permissions: contents: write` — required for `softprops/action-gh-release` to create releases
- Csproj path in git/commands: `OrbSpoofer/OrbSpoofer.csproj` (NOT `OrbSpoofer/OrbSpoofer/OrbSpoofer.csproj`)
- Release body comes from the **commit body**, not auto-generated notes. Write a proper commit body when bumping.

## Solution File (.slnx)

This project uses the new `.slnx` format (VS2022+ / .NET 8+). It's a clean XML format:

```xml
<Solution>
  <Project Path="src/ProjectName/ProjectName.csproj" />
  <Project Path="tests/ProjectName.Tests/ProjectName.Tests.csproj" />
</Solution>
```

Benefits: human-readable, merge-friendly, no VS-generated garbage.

## Auto-Update System

1. On launch, `MainWindow_Loaded` calls `Updater.CheckForUpdateAsync()`
2. `CheckForUpdateAsync` hits `https://api.github.com/repos/ZavalaSebas/OrbSpoofer/releases/latest`
3. Compares remote tag version vs `Config.AssemblyVersion`
4. If newer, finds the first `.exe` asset and returns download URL
5. `UpdateWindow` shows progress, calls `Updater.DownloadAndApplyUpdateAsync`
6. Download swaps: current.exe → current.exe.old, new → current.exe, starts new process, exits
7. On next launch, `Updater.CleanupOldExe()` deletes the `.old` file

### Important
- `NetworkHelper` **must** set `User-Agent` header — GitHub API returns 403 without it
- The HTTP client timeout is `Config.RequestTimeout` (10 seconds)
- Assembly version must match csproj `<Version>` or the update check will compare wrong values

## Tests (143 xUnit tests)

Run with: `dotnet test OrbSpoofer.slnx`

### DiscordDatabaseTests
- Search by name/alias, filtering, exe matching
- `FindBySteamAppId` / `NeedsSteamSpoof` for Steam SKU routing
- App-metadata fallback (`BuildAppRpcUrl`, `ParseWin32Executables`, `GetAppExecutablesAsync` payloads)
- `DeriveSeriesExecutable` (previous release, closest sibling, trademark handling)
- `FindForQuest` / `FindBestNameMatch` (id first, whole-word only, closest length)

### SteamServiceTests
- Manifest generation (required fields, depots, last owner) and the quest variant (`StateFlags 4`, minimal `AppState`)
- `ParseAppInfo` with missing `config`, Tokon shipping exe and `steam2ea://` URI launches (`HasLaunchExecutable`)
- Nested `GetInstallExePath`

### The rest
- `QuestServiceTests` / `QuestCacheTests` / `QuestWatcherTests` — parsing both feed shapes, dedupe, expiry, cache + history preservation
- `UnifiedSearchTests` — Discord-only, Steam-only, Both badges; one row per game; manual fallback
- `ViewModelTests` — manifest contents, quest filtering/commands
- `ConfigTests`, `SettingsTests`, `ThemePersistenceTests`, `ThemeTests`, `XamlResourceAuditTests` — version, settings, theme tokens, missing-resource audit
- `CacheStoreTests`, `AppCacheJanitorTests`, `GitHubStatsTests`, `DiscordApiClientTests`, `VideoAutomationTests` — storage, cleanup, download totals, API client, video pacing

## Steam Quest Mode

Steam Quest mode creates an appmanifest + fake executable to make Discord detect a game via Steam's integration.

### Flow
1. User searches by game name → `SteamService.SearchGamesAsync()` queries the Steam Store API
2. User selects a game → `SteamService.FetchAppInfoAsync()` → `ParseAppInfo()` gets executable, installdir, depot ID from SteamCMD API. Quests with several linked Steam SKUs (Marathon: base `3065800` + *Server Slam* demo `4254230`) go through `FetchQuestAppInfoAsync()`, which fetches each candidate and lets `PickBestInfo()` choose the base `Game` app — demos/betas are never credited
3. `SteamService.WriteAppManifest()` generates the `.acf` file in `steamapps/`. Quest spoofs pass `fullyInstalled: true` and get a minimal manifest with `StateFlags 4` (FullyInstalled) — with the default `1026` (UpdateRequired|UpdateStarted) Discord keeps the app as update-pending and never credits the quest
4. `GameFaker.CreateSteamFakeGame()` copies the OrbSpoofer exe to `GetInstallExePath(steamPath, installDir, executable)` (supports nested paths like `Binaries/Win64/...`)
5. The fake process is launched (`LaunchExecutable` passes `--discord-app-id` so the timer process can set Discord activity over IPC; quest spoofing passes the quest's `application.id`, Steam mode the matching Discord app)

### URI launchers (EA app) and series-derived executables
Some games ship a `steam2ea://launchgame/...` URI instead of an `.exe` (EA Sports FC 27, SKU `4080220`). `ParseAppInfo` can't pick a Windows executable, so it sets `HasLaunchExecutable = false` and the old fallback would invent `<installdir>.exe` — a name Discord doesn't know, which is why the quest showed presence but never progressed.

`DiscordDatabase.DeriveSeriesExecutable(name)` fixes that: it finds the previous release in the same series in the detectable database and swaps the version number in its executable path (`EA Sports FC 26` → `ea sports fc 26/fc26.exe` → `ea sports fc 27/fc27.exe`). Steam mode uses only the file name and keeps Steam's `installdir`, so the fake lands exactly where the real game lives (`steamapps/common/EA SPORTS FC 27/fc27.exe`). Rules: same name template with only a numeric token differing, same digit count, executable must contain the source number, nearest release wins, trademarks (`™`/`®`/`©`) ignored.

The working recipe for these quests (verified against the community method) is: `appmanifest_<appid>.acf` with `StateFlags 4`, a fake `<appid folder>/<game>.exe` under `steamapps/common/`, and Steam + Discord running. Discord may not display "Playing …" — progress can still fill.

### Restarting Steam and Discord (`Services/AppRestarter.cs`)
A fake manifest written while Discord is already running is invisible: the client scans Steam's library at startup. That is why the community method insists on restarting both apps after creating the ACF. Quest spoofs therefore ask once (*Restart now* / *Skip*) and, if accepted, run `AppRestarter.RestartAsync()` between writing the manifest/executable and launching the timer:

1. `steam.exe -shutdown` → wait up to 30 s → `steam.exe -silent` → wait for the process + 4 s for the library scan
2. close `Discord`/`DiscordPTB`/`DiscordCanary` → wait → reopen the **same branch** through its own `%LOCALAPPDATA%\<branch>\Update.exe --processStart <branch>.exe` → wait for the process and for a `discord-ipc-N` pipe (checked with `File.Exists` on `\\.\pipe\discord-ipc-0…9`, so the timer can still set presence)

Any failure is non-fatal: the spoof continues with the old behaviour and the status message says the quest may stay at 0 %. `Run All` never restarts anything (it would interrupt the batch); only a direct ▶ click on a Steam quest asks, using the themed `ConfirmDialog` (*Restart now* / *Skip*).

### ParseAppInfo / PickWindowsExe
- Missing `config` does not throw; launch entries without `oslist` default to Windows
- Skips Easy Anti-Cheat / BattlEye launcher names (`start_protected_game.exe`, etc.)
- Redistributable depots (`depotfromapp`, `sharedinstall`) are skipped so the real game depot is used
- `DiscordVerifiedExes` maps known Steam AppIDs to the Discord-verified shipping binary (e.g. Tokon `3787240`, Marathon `3065800` → `Marathon.exe`)
- Steam often publishes only a launcher (`MarathonLauncher.exe`). `StripLauncherSuffix()` swaps it for the game binary in the same folder (`Marathon.exe`; a bare `Launcher.exe` falls back to `<game>.exe`), because that is the process Discord matches

### InstalledDepots
The full appmanifest's `InstalledDepots` section must be populated with the depot ID (same data as `StagedDepots`) so Steam recognizes the game as partially installed. Quest manifests are minimal (appid, name, StateFlags, installdir) and skip depots entirely.

### Known limitation
Steam mode is inconsistent — Discord detects the spoofed process for some games but not others. Unified Search prefers Discord Database when a win32 exe exists. The Advanced Steam status message still warns that DB mode is more reliable when both are available.

## Quest System

Quests come from two sources (both parsed by `QuestService.ParseQuests`, which accepts the legacy `{id, config}` wrapper and the flat shape):
- **Mirror (default):** `api.discordquest.com/api/quests` plus regions from `api.discordquest.com/api/regions` (public, no auth required)
- **Official API (opt-in):** `GET discord.com/api/v9/quests/@me` with the user's token (`DiscordApiClient`, read-only). Returns the personalized list; region labels still come from the mirror endpoint. Any failure falls back to the mirror with an `(official API failed — using mirror)` status note

Images are served from `cdn.discordapp.com`. Tokens live in `settings.json` and are only ever sent to Discord — never logged.

### Video automation (`Services/VideoQuestAutomator.cs`, `DiscordApiClient.EnrollAsync/SendVideoProgressAsync`)
Opt-in automation for `WATCH_VIDEO` quests (per-quest Auto chip + bulk `AutoAllVideosCommand`, one stream at a time, re-click to stop). Flow per quest: `POST enroll` (tolerates already-enrolled) → loop `POST video-progress` with `NextTimestamp` pacing (7s cadence, never ahead of `enrolledAt + 10s`, small jitter, final exact-target post) → 60s backoff ×3 on 429 → mark completed locally. Progress surfaces on `QuestItem.AutoProgress/AutoProgressText`. **ToS note:** this completes quests artificially — higher ban risk than spoofing or read-only token use. Off by default, token required, failures never fake partial progress as done.

### Matching quests to games (`DiscordDatabase.FindForQuest` / `FindBestNameMatch`)
A quest carries `application.id` (the game's Discord app) and `messages.game_title`. Resolution is id-first; when the id is absent from `applications/detectable`, the fallback is a **whole-word** name match, closest length wins:

- Plain `Contains` was a bug: the detectable list has an app literally named `Test` (`1435707463935594496`), and `"the la`**`test`**` Firefox Browser"` matched it before `Firefox`. The quest card then showed **"Test"**, the timer window was titled "Test", and the empty-executable `Test` entry made the card display **"⚠ Steam required"**
- `IndexOfWholePhrase` only accepts a hit when the characters before/after are not letters/digits, so `test` inside `latest` is rejected while `Firefox` in `the latest Firefox Browser` matches
- The closest name length wins (earliest match breaks ties), which prefers the real game (`Firefox`) over a shorter generic entry
- `NeedsSteamMode` (the "⚠ Steam required" chip) now uses `NeedsSteamSpoof` — Steam SKU **and** no win32 exe. Apps that can be spoofed through app metadata (Firefox) no longer show it
- `GetSpoofExecutable` avoids executable collisions: Discord maps a process to a game by exe name, and two apps can share one (`EXODUS` and `Zombieville USA 3D` both ship `exodus-win64-shipping.exe`). Spoofs pick the candidate claimed by the fewest apps (`exodus.exe` for EXODUS), so Discord credits the quest instead of the other game

### Missing executables (`DiscordDatabase.GetAppExecutablesAsync`)
Some quests point at apps that Discord ships with but never lists in `applications/detectable` — browser quests are the usual case (Firefox: app `1491208267928703226` is absent from the 25k-entry list, and the "Firefox" entry that does exist has `executables: []`). `SpoofAsync` / `RunSingleAsync` therefore fall back to the public app metadata endpoint (`GET discord.com/api/v9/applications/{id}/rpc`, no auth) when the DB lookup yields no win32 exe:
- `BuildAppRpcUrl(appId)` — URL builder
- `ParseWin32Executables(json)` — win32 entries only, `\` normalized to `/`, deduped, `is_launcher` entries moved to the end
- `GetAppExecutablesAsync(appId)` — cached per app id, empty list on any failure (the caller shows the usual "no executable found" dialog)

If the DB *and* the app metadata are both empty, play quests still route to Steam mode when a Steam SKU exists; otherwise the quest is reported as unspoofable. Manual mode keeps subfolders (`Mozilla Firefox/firefox.exe`) because Discord matches path suffixes for apps installed inside a folder.

### Why IPC presence matters (`Services/DiscordIpc.cs`)
Discord learns that a game is running through two independent paths, and a working spoof needs at least one of them:

1. **Process scan** — the client matches running process names/paths against `applications/detectable`. This is what a plain fake `game.exe` relies on.
2. **Rich Presence over IPC** — the game's own process connects to Discord's local named pipe and declares its `client_id`. No process-name guessing involved.

Quests for apps missing from the detectable list (Firefox is the reference case: app `1491208267928703226` is not in the 25k-entry database, and the `Firefox` entry that exists has `executables: []`) **cannot** be detected by path 1 — renaming a random exe to `firefox.exe` gives Discord nothing to map it to, with or without the `Mozilla Firefox/` folder. Path 2 is what makes them work:

- `QuestsViewModel.SpoofAsync` / `RunSingleAsync` pass `quest.ApplicationId` into `GameFaker.LaunchExecutable` **only when the executable came from app metadata** (the fallback path). Quests whose game was found in the detectable list are detected by the process scan and launch exactly as before, without touching IPC
- `GameFaker.LaunchExecutable` appends `--discord-app-id "<id>"` to the timer command line
- `App.OnStartup` parses that argument and calls `DiscordIpc.TryConnect(appId, gameName)` *before* showing `TimerWindow`
- `DiscordIpc` connects to the first available `discord-ipc-0…9` pipe, sends the handshake frame (opcode `0`, `{v: 1, client_id: appId}`), then `SET_ACTIVITY` (opcode `1`) with `args.pid` = its own PID and an activity with `type: 0`, `timestamps.start` and `details` = game name. It answers `PING` with `PONG` (opcodes `3`/`4`) to keep the pipe alive and disposes it when the timer exits.

The timer process therefore has to stay alive for the whole duration — it is both the PID Discord associates with the activity and the IPC client holding the session. If `DiscordIpc.TryConnect` fails (Discord closed, all pipes busy, connection rejected), the spoof silently falls back to process-name detection, which is exactly the old behaviour. Steam mode has always used this same path; quest spoofing only adds it for the app-metadata fallback, so DB-detected quests are untouched.

### Flow
1. `QuestsViewModel.LoadAsync()` invokes `QuestService.GetActiveQuestsAsync()` (`GetActivePlayQuestsAsync()` is kept as a wrapper)
2. Expired quests are excluded; **all task types are kept** — `task_config_v2` + `task_config` keys are merged and the preferred task wins (`PLAY_ON_DESKTOP` > `STREAM_ON_DESKTOP` > `PLAY_ACTIVITY` > `WATCH_VIDEO` > `WATCH_VIDEO_ON_MOBILE` > `PLAY_ON_XBOX` > `PLAY_ON_PLAYSTATION`), stored as `QuestItem.TaskType` with `TaskLabel` badge and `IsSpoofable` (`PLAY_ON_DESKTOP` only)
3. Duplicates are removed by Id first, then by `GameName|QuestName|ExpiresAt|TaskMinutes` content key (keeps distinct quests like 2x Marvel Tokon)
4. Regions are loaded best-effort from `/api/regions` into `RegionText`/`RegionKind`: `🌍 Global`, `📍 US only`, `🚫 Not in AU, UK`. On failure everything falls back to Global — the quest load never fails for regions
5. Promotional quests (`game_publisher = "Discord"`) are filtered out
6. Completed quest IDs are loaded from `completed_quests.json` and matched against loaded quests
7. Quests are sorted: active first, playable before video/stream, then by expiry; completed last
8. Spoofable quests are resolved against `DiscordDatabase.Games` (`FindForQuest`: id first, then whole-word name) — only apps with a Steam SKU and no win32 executable are flagged `NeedsSteamMode = true` (the ⚠ Steam required chip). Non-spoofable quests (video/stream/activity) skip this and open Discord instead
9. `SpoofAsync` spoofs `PLAY_ON_DESKTOP` via `GameFaker` (auto-routing to Steam mode when there is a Steam SKU but no win32 exe, falling back to app metadata when the app is missing from the DB — only then does it pass the quest's app id so the timer can publish Discord activity over IPC, see above); anything else opens quest home in the **Discord desktop app** via deep link (`discord://-/quest-home`) with browser fallback (`https://discord.com/quest-home`) through `UrlLauncher.OpenDiscordQuestHome()`. Watching a video outside Discord grants no progress — the client reports `video-progress` to your account, so enrollment + watching must happen inside Discord
10. `Run All` launches **every** spoofable, non-completed quest at once (video/stream quests are never auto-run): all fake timers run in parallel and are cascaded 30 px apart via `--stack-index`, so each window stays visible. A manual close (exit code 1) stops only that quest; the header button becomes Stop and cancels the whole batch, killing the remaining timers and deleting tracked Steam manifests once. Steam manifests are kept until the batch finishes, because deleting them early would break other Steam quests still counting down
11. Display filtering (region preference, type chips) runs through `ICollectionView.Filter` — inserts filter live, explicit `Refresh()` only on user filter actions, so background reloads never flash. Counts (`Run All` / Auto / Claim) follow the visible set
12. The list groups by `TaskLabel` with divider headers; source order already puts playable first and completed last inside each group

### Completed Quests
- Toggle via circular button (30×30, accent ring) at the end of each quest card, after the ▶ play button
- State persisted to `%LOCALAPPDATA%\OrbSpoofer/completed_quests.json` as a `HashSet<string>` of quest IDs
- Auto-completed when the quest timer finishes — `--quest-id` is passed through command-line args to the timer process, which saves the ID before shutdown
- Each tab click re-fetches from the API (quests are time-sensitive), re-applies completed state, and re-sorts

### UI
- QuestsView is the **default startup view** since v1.2.0
- If the quest API fails on first launch, the app silently falls back to **Unified Search** (since v1.2.4)
- If the user manually clicks Active Quests later and it fails, a "no quests found" message is shown
- Sidebar: **Active Quests** + **Search** at the top; Database / Steam / Manual live under a collapsed **▸ Advanced** panel
- Header row: `Open Discord (N done, M left)` for play quests (always opens quest home), `Auto videos` bulk run (danger-zone only), `Run All` for spoofable quests, plus a mission-radar count and type chips with live counts
- Each quest card shows: game image (54×54, rounded clip), game name, quest name, reward, duration (`15 min` or `14 sec` via `TaskDurationLabel`), expiry date, **task type badge** (`TaskLabel`), **region badge** (green Global / amber `US only` / red `Not in …`), **"Claim in Discord ↗"** link in the badges row (non-spoofable only, `OpenQuestHomeCommand`), action button (▶ spoof for play, ↗ open-in-Discord otherwise, `Auto ▶` chip on video cards when danger-zone is on), completion toggle at the end, and **"⚠ Steam required"** label (when `NeedsSteamMode` is true)
- Completed quests: card opacity 0.45, strikethrough on game/quest names, green filled circle with ✓
- Toggle animation: fade out → re-sort → staggered fade in
- `ListBoxItem` style for quests list overrides default selection/hover colors (no blue highlight)

### Download stats (`Services/GitHubStats.cs`)
Total downloads across all releases via `GET api.github.com/repos/{owner}/{repo}/releases` (summed `download_count`), cached 24h in `github_stats.json`, silent on failure. Surfaced as `MainViewModel.DownloadsText` in Credits; the release workflow appends the running total to every release body.

### Config keys
- `QuestApiUrl` — `https://api.discordquest.com/api/quests`
- `QuestRegionsUrl` — `https://api.discordquest.com/api/regions`
- `QuestHomeUrl` — `https://discord.com/quest-home` (browser fallback)
- `QuestHomeDeepLink` — `discord://-/quest-home` (desktop app, via `UrlLauncher.OpenDiscordQuestHome()`)
- `DiscordCdnBase` — `https://cdn.discordapp.com/`
- `CompletedQuestsFile` — `"completed_quests.json"` (in `AppDataPath`)

### Data sources & credits
These public services power the app — keep requests light and don't hammer them:
- [Discord Quest](https://discordquest.com) by [nvckai](https://github.com/nvckai) — active quests + regions (`api.discordquest.com`)
- [Discord](https://discord.com/developers) — detectable games list (`applications/detectable`)
- [Cynosphere](https://gist.github.com/Cynosphere/c1e77f77f0e565ddaac2822977961e76) — games list mirror (fallback)
- [SteamCMD](https://steamcmd.net) — Steam app metadata for Steam Quest mode
- [GamerPower](https://www.gamerpower.com) — free game giveaways

## Unified Search

Primary search path since v1.2.4. `PerformUnifiedSearch()` queries Discord DB and Steam Store in parallel, then `UnifiedSearch.Merge()` produces one `UnifiedSearchItem` per game.

### Merge rules
- Discord hit with a win32 exe, no Steam match → badge **Discord**
- Discord hit and Steam match (id or name) → one row, badge **Both** (never two rows)
- Discord hit with no win32 exe but a Steam SKU/AppID → badge **Steam** or **Both**
- Steam hits not already covered → badge **Steam**
- `.exe` query or zero hits → append a **Manual** row

`SpoofUnified()` still prefers Discord exe when present; Steam is the fallback. Database / Steam / Manual remain under Advanced for forcing a source.

## UI Components

### 3.0 Visual System
The 3.0 direction is a Quest Command Center: the shell owns navigation and global actions, views own task-specific controls, and cards provide the repeated content grammar. The visual system is intentionally token-first:
- `Orb.Layout.*` controls page/card spacing; `Orb.CornerRadius.Card/Control` controls the shared silhouette
- `Orb.DisplayFont` is used for view headings; `Orb.BodyFont` for captions and supporting copy
- `Orb.Card`/`Orb.CardHover` provide the shared elevated surface and hover motion; do not create one-off card shadows in individual views
- The workspace rail is wider in expanded mode (`236px`) and collapses to `52px`; only the grid column animates so rapid toggles cannot desynchronise the shell
- View headers should use `Orb.SectionHeading` + `Orb.Caption` instead of manually repeating font sizes
- Active Quests owns the first 3.0 dashboard strip (`VisibleQuestCount`, `PlayableQuestCount`, `VideoQuestCount`); these metrics are derived from the same filtered `ICollectionView`, never from a second quest collection

The overhaul is intentionally incremental: shell/tokens/cards first, then Active Quests, then secondary views. New controls should preserve existing commands and bindings while adopting the shared tokens.

### Theming (`Services/ThemeManager.cs`, `Styles/Theme.xaml`, `Themes/DarkTheme.xaml`, `Themes/LightTheme.xaml`)
Palette lives in the theme dictionaries (identical keys, `Dark` default); `Styles/Theme.xaml` holds structure/styles/semantic colors only. `ApplyTheme()` swaps the merged-dictionary slot, syncs the WPF-UI theme, then re-applies the accent; choice persists in `theme.json` (`ThemeSettings.Theme`). Toggled from the header ☀️/🌙 button (`MainViewModel.ToggleThemeCommand`, `AppTheme` + `EnumToVisibilityConverter`).
The accent picker (8 presets, same file) applies app-wide via `ApplyAccent()`, which replaces the `SystemAccentColorPrimary/Secondary/Tertiary` colors plus every derived brush (`Orb.SystemAccentBrush`, `PrimaryBrush`, `SecondaryBrush`, `AccentFillColor*`, glow alpha variants). Rules for XAML authors:
- Never hardcode surface/text hexes — use tokens (`BackgroundBrush`, `SurfaceBrush`, `Orb.ElevatedBrush`, `BorderBrush`, `Text*Brush`, `Orb.VeilBrush`, `Orb.Scrollbar.ThumbBrush`); tinted chips use `Orb.Tint.{Success,Warning,Danger,Info}Bg/Border` (+ `InfoText`) so both themes stay readable
- Never hardcode `#5865F2`/`#7B83FF` except preset swatches and default resource values — use `{DynamicResource SystemAccentColorPrimary/Secondary}` (works on `GradientStop.Color` and `DropShadowEffect.Color` too)
- Never `StaticResource` a theme brush — snapshots don't follow theme/accent swaps; always `DynamicResource` (note: `GradientStop.Color` needs `*Color` keys, `Foreground`/`Background` need `*Brush` keys — mixing them crashes at render; note 2: a local value beats a Style trigger setter, so trigger-driven defaults belong in the Style)
- Do NOT share accent `Freezables`: a shared brush freezes on first `StaticResource` use and its `DynamicResource` stops go deaf — inline the gradient per element instead. Same for any shared glow brush
- No `ColorAnimation.To` with theme colors (can't bind `DynamicResource`) — use instant `Setter`s + transform animations (see `Orb.CardHover`), or opacity overlays (scrollbar thumb)
- Game thumbnails keep fixed dark tiles (art transparency is tuned for dark) with theme-aware borders, and every tile image needs a rounded `RectangleGeometry` clip — `Border.ClipToBounds` ignores `CornerRadius` and square corners bleed through

### Dialogs (`Helpers/DialogService.cs`, `UI/Windows/InfoDialog.xaml`, `UI/Windows/ConfirmDialog.xaml`)
Every modal uses the app theme. `DialogService` opens `InfoDialog` for messages and `ConfirmDialog` for yes/no (two `ui:Button`s, primary + cancel) against the visible shell window. **Do not** add `MessageBox` calls or Wpf.Ui `ContentDialog`s: both ignore the custom theme dictionaries (the restart prompt and the "no executable" warning used to look like stock Windows/Wpf.Ui popups).

- `ShowInfo(title, message, hint?)` — "No executable found", token/danger-zone warnings
- `ShowConfirmAsync(title, message, confirmText, cancelText)` — restart Steam/Discord prompt, clear caches
- `ShowInformedConsentAsync(..., readSeconds, ...)` — same window with a countdown on the primary button before it unlocks

Both windows reuse the FluentWindow chrome (`BackgroundBrush`, `SurfaceBrush`, `TextPrimaryBrush`, accent buttons, Mica backdrop), so dark/light themes and accent presets apply automatically. `MessageBox` remains only as a last-resort fallback when no window is visible.

### Status bar sponsor heart
The status bar displays a ❤ icon (bottom-right) linked to the Ko-fi donation page (`Config.KofiUrl`). Defined in `MainWindow.xaml:691-694`, click handled by `Kofi_HeartClick`.

### ManualInputBox style (`Themes/DarkTheme.xaml`)
Custom `TextBox` style for the Manual mode input. Features:
- Placeholder text ("e.g. TslGame.exe") visible when empty via `Visibility` trigger
- Border highlight on focus (`PrimaryBrush`)
- `CornerRadius="8"` for rounded corners
- `BtnManualSpoof` is disabled until text is entered (`ManualExeBox_TextChanged` handler)

## Game Image Resolution

`GameImageService` resolves game images for the Discord Database search results. It uses two sources in order:

1. **Discord CDN** — if the detectable games API returns an `icon` hash, constructs `cdn.discordapp.com/app-icons/{id}/{hash}.png`
2. **Steam Store fallback** — searches the Steam store API by game name, finds a matching app ID, and uses `steamcdn-a.akamaihd.net/steam/apps/{appid}/header.jpg`

Results are cached in a `ConcurrentDictionary` (memory-only, per session). Steam search results use their own `SteamGameDisplayItem.ImageUrl` pointing directly to Steam's CDN (`header.jpg` in a 92×48 container).

### Search debounce

Both Database, Steam, and Unified Search use a 150ms `DispatcherTimer` debounce. `SearchBox_TextChanged`, `SteamSearchBox_TextChanged`, and `UnifiedSearchBox_TextChanged` restart the timer on each keystroke. The actual search fires only after 150ms of inactivity, reducing per-keystroke allocations (list creation, LINQ queries, image resolution).

### CancellationToken for image resolution

Each call to `PerformDatabaseSearch` creates a new `CancellationTokenSource`. The previous one is cancelled and disposed before the new search starts. `ResolveGameImagesAsync` passes the token to `ParallelForEachAsync` via `ParallelOptions.CancellationToken`, so stale image resolution tasks stop immediately when a new search begins.

## Local Cache System

When both APIs (Discord and GitHub) are unavailable, OrbSpoofer falls back to locally cached data. This ensures the Database and Steam modes work offline.

### Cache files

All cache files are stored in `%LOCALAPPDATA%\OrbSpoofer/`:

| File | Source | Max size | TTL |
|------|--------|----------|-----|
| `db_cache.json` | Discord API / GitHub Gist | ~1-2MB | 30 days |
| `steam_ids.json` | GameImageService Steam lookups | ~5KB | 30 days |
| `steam_search/{query}.json` | Steam Store search results | ~2-5KB each | 30 days |
| `completed_quests.json` | User quest completion toggle | ~1KB | Never expires |

### Database cache flow (preservation: expired copies are last resort, never an error)

```
LoadAsync():
  1. Try Discord API → if OK, save JSON to db_cache.json
  2. Try GitHub Gist → if OK, save JSON to db_cache.json
  3. Read db_cache.json → if exists and < 30 days old, use it
  4. Read db_cache.json ignoring age → if exists, use it with "may be outdated" status
  5. No cache at all → throw DatabaseLoadError
```

Same fresh-first/expired-fallback pattern (`CacheStore.TryLoad` → `TryLoadAnyAge`)
applies to `steam_search/{query}.json`, `steam_ids.json` and `image_urls.json`.
`steam_search` files are never purged (each is a few KB). Status bar escalates past
the TTL: `Local Cache (N games, 90d old — may be outdated)`.

The cached JSON is the raw API response, re-parsed by `ParseGames()` on load. Cache age is checked via `FileInfo.LastWriteTime`.

### Steam search cache flow

```
SearchGamesAsync(query):
  1. Try Steam Store API → if OK, save results to steam_search/{query}.json
  2. On NetworkError → try reading steam_search/{query}.json
  3. No cache or expired → return empty list
```

Query names are sanitized (only letters, digits, spaces → underscores) for safe filenames.

### Steam AppID cache

`GameImageService` resolves Steam AppIDs for games without Discord icon hashes. This requires a Steam Store API call per game. The `SteamIdCache` (`ConcurrentDictionary<string, int?>`) persists to `steam_ids.json`:

- Loaded once via static constructor
- Protected by `lock (_steamIdLock)` for thread safety during parallel resolution
- Dirty flag (`_steamIdCacheDirty`) tracks unsaved changes
- Debounced save via `DispatcherTimer` (2s) — batches multiple rapid resolutions into a single disk write
- Flushes on app exit via `Application.Current.Exit` event to prevent data loss
- Avoids repeated API calls for the same game across sessions

### Config keys

```csharp
Config.DbCacheFile          // "db_cache.json"
Config.SteamIdCacheFile     // "steam_ids.json"
Config.SteamSearchCacheDir  // "steam_search"
Config.CompletedQuestsFile  // "completed_quests.json"
Config.MaxCacheAgeDays      // 30
```

### UI behavior

When using cache, the status bar shows a warning-colored message:
```
Database: Local Cache (30,412 games, 5d old)
```
When loaded from API, normal status:
```
Ready — 30,412 games loaded from Discord Official API
```

### What is NOT cached

- **Game images themselves** — only the URL strings are cached (in SteamIdCache), not the actual image files
- **Completed quests** — persisted permanently (never expires), not subject to cache TTL

### Quest cache (`quests_cache.json`, no TTL — preservation, not freshness)

Unlike the game DB, quests are time-sensitive, so the cache never pretends to be
fresh: `QuestsViewModel.LoadAsync()` fetches on app startup (plus event-driven
reloads: completion watcher, run-all/auto finish, new-quest watcher, manual ⟳ —
never on plain navigation), and only falls back to the cache when the fetch throws.

- Stored raw payloads (`QuestsJson`/`RegionsJson`) + `FetchedAtUtc` + append-only
  `History` log (capped at 200, pruned oldest-first-seen) — re-parsed on every
  load so expiry filtering always applies to `now`
- `IsLiveData` / `DataFreshnessText` pill under the title (`Live` vs
  `Cached · X ago`, `Offline` when there is nothing to show) + `HasApiWarning` /
  `ApiWarningText` bar with the short reason (429 vs unreachable) when serving
  cache or failing outright
- Search fallback only happens with no cache at all (new user + dead API);
  returning users stay on Quests with cache + history
- History (`QuestHistoryEntry`: id, names, reward, appId, task type, expiry,
  first-seen) feeds the History expander; spoof-from-history only runs for
  still-valid quests, expired ones are record-only

## Welcome Sentinel

The welcome window respects a per-version flag. The sentinel file (`welcome.flag` in `%LOCALAPPDATA%\OrbSpoofer`) stores the app version that last dismissed it. `ShouldShow()` reads the file and compares against `Config.AssemblyVersion` — if the version differs, the welcome re-appears.

## GitHub Pages

The project website lives at `docs/index.html` and is deployed automatically by GitHub Pages on push to `main`. Configured in repo Settings > Pages > Source: "GitHub Actions". The site shows version, download link, and release info.

The CTA download button auto-updates its version text from the GitHub Releases API on page load. A hardcoded fallback (`v1.2.4`) is used if the API is unavailable. No manual version updates needed in the HTML after a release exists; keep the fallback in sync when bumping.

## Known Issues & Resolutions

| Issue | Resolution |
|-------|------------|
| `Resource not accessible by integration` in release step | Add `permissions: contents: write` to workflow |
| `path does not exist in HEAD~1` | Use `fetch-depth: 0` (not 2) |
| Wrong csproj path (`OrbSpoofer/OrbSpoofer/...`) | Use `OrbSpoofer/OrbSpoofer.csproj` (one level) |
| GitHub API returns 403 on update check | Set `User-Agent` header on `HttpClient` |
| AssemblyVersion returns 1.0.0.0 | Add `<AssemblyVersion>$(Version).0</AssemblyVersion>` to csproj |
| Release body has no newlines or weird chars | Use `Out-String` or pipe directly to `Out-File` without byte conversion; avoid em dashes in commit message (use hyphen `-`) |
| Steam mode doesn't detect for some games | Discord validates process name/location differently per game; DB mode is more reliable |

## Workflow Rules

These are strict rules that must always be followed:

1. **Never commit without asking first** — always confirm with the user before staging or committing any change.
2. **Verify locally before pushing** — run `dotnet build` and `dotnet test`, confirm both pass, then ask for permission. Pushing to remote requires explicit approval.
3. **Multiple commits are fine for progress**, but group them meaningfully when pushing. Don't push 100 tiny commits. Squash related work into logical commits with clear descriptions.
4. **Commit messages matter** — subject line ≤72 chars, body should describe exactly what was done and why. For version bumps, the body becomes the release notes, so write it with `### Added / Fixed / Changed` sections.
5. **Force push only for cleanup** — when squashing test commits or fixing history. Never force push over someone else's work. Always ask first.

## Code Conventions

These conventions are followed throughout the codebase and should be maintained:

| Scope | Convention | Example |
|-------|-----------|---------|
| Private instance fields | `_camelCase` with underscore prefix | `_db`, `_faker`, `_searchDebounceTimer` |
| Private static fields | `_camelCase` with underscore prefix | `_steamIdLock`, `_steamIdCacheDirty` |
| Constants (`const`) | PascalCase | `GitHubRepoOwner`, `DiscordApiUrl` |
| `static readonly` fields | PascalCase (no underscore) | `SkipExePatterns`, `CachePath` |
| Properties | PascalCase | `SourceExePath`, `IsSelfContained` |
| Methods (public/private) | PascalCase | `CreateFakeGame`, `LoadQuestsAsync` |
| Local variables | camelCase | `exeName`, `path`, `results` |
| Method parameters | camelCase | `exePath`, `questId`, `gameName` |
| Async methods | `Async` suffix | `CheckForUpdateAsync`, `PerformSteamSearch` |
| Event handlers | Verb_Event suffix | `BtnQuests_Click`, `SearchBox_TextChanged` |

Additional conventions:
- **File-scoped namespaces** (`namespace OrbSpoofer.Services;`)
- **`using` order**: System.* first, then third-party, then project namespaces
- **No silent catch blocks** — every `catch` must at minimum log via `Debug.WriteLine()`
- **`async void` only for WPF event handlers** — all other async methods return `Task` or `Task<T>`
- **MVVM with CommunityToolkit.Mvvm** — `ObservableObject` + `[ObservableProperty]` + `[RelayCommand]`; ViewModels in `ViewModels/`, Views in `Views/` (UserControl, DataContext = VM). Code-behind only for animations, popup positioning, Mica.
- **Dependency injection** — `Microsoft.Extensions.DependencyInjection` in `App.xaml.cs:ConfigureServices`; `DiscordDatabase`, `GameFaker`, `FreeGamesService` as singletons, VMs as singletons, `MainWindow` transient. `IDialogService` for the themed `InfoDialog`/`ConfirmDialog`. No `new` in views.

Good commit structure:
```
bump v1.2.0

### Added
- New feature here

### Fixed
- Bug fix here

### Changed
- Breaking change here
```

## Key Files Quick Reference

| File | Purpose |
|------|---------|
| `OrbSpoofer/OrbSpoofer.csproj` | Version, target framework, assembly info |
| `OrbSpoofer/Config.cs` | All constants: URLs, paths, timeouts, cache settings |
| `OrbSpoofer/Services/Updater.cs` | Update check, download, swap, cleanup |
| `OrbSpoofer/Services/AppRestarter.cs` | Steam/Discord restart so a new appmanifest is picked up |
| `OrbSpoofer/Helpers/DialogService.cs` | Themed dialogs (`InfoDialog`, `ConfirmDialog`) |
| `OrbSpoofer/Services/NetworkHelper.cs` | HTTP client with User-Agent, JSON fetching, file download |
| `.github/workflows/release.yml` | CI/CD: build → test → release on version bump |
| `OrbSpoofer.Tests/` | 143 xUnit tests |
