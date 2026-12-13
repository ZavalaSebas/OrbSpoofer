# Changelog

All notable changes to this project are documented in this file.

## [2.5.1] - 2026-12-13

### Fixed
- **EXODUS quest credited as Zombieville USA 3D:** both apps list `exodus-win64-shipping.exe`, so Discord matched the spoofed process to the wrong game. Spoofs now prefer an executable that no other detectable app claims (`exodus.exe`) and only fall back to a shared name when there is no alternative

## [2.5.0] - 2026-12-09

### Added
- **Parallel `Run All`:** every spoofable quest now starts at the same time instead of one 15-minute round after another. Each timer cascades on screen, closing one timer only stops that quest, and the Stop button still cancels the whole batch. Steam manifests are kept until the batch finishes.

### Fixed
- **Marathon quest:** Discord links both the base game (`3065800`) and the *Server Slam* demo (`4254230`), while Steam only exposes `MarathonLauncher.exe`. Spoofs now pick the base game among every linked Steam SKU and place `Marathon.exe` in `steamapps/common/Marathon/`, so restarting Steam + Discord actually credits the quest instead of spoofing a demo folder Discord never watches
- **Launcher-only Steam entries:** when Steam's launch entry is `*Launcher.exe`, the spoof now strips the suffix (`MarathonLauncher.exe` → `Marathon.exe`) instead of launching a process Discord doesn't match

## [2.4.0] - 2026-10-30

### Added
- **Automatic Steam/Discord restart:** Steam quest spoofs now offer *Restart now* and reopen both apps for you (Steam `-shutdown` → `-silent`, then Discord via its `Update.exe`), waiting for the library scan and the IPC pipe before the timer starts. Without this, Discord never sees the fake appmanifest and the quest stays at 0 % even while presence shows. Only a direct ▶ click asks — `Run All` never restarts your apps mid-batch
- **Quest-ready Steam manifests:** when Steam Quest Mode runs from an Active Quest, the fake `appmanifest_<appid>.acf` is now written as *fully installed* (`StateFlags 4`, minimal manifest) instead of update-pending — Discord otherwise keeps the app as "not installed" and never credits the quest
- **Series-derived executables:** games that Steam launches through another client (EA app, `steam2ea://` URIs — e.g. EA Sports FC 27, SKU `4080220`) get their executable name from the previous release in the same series (`FC 26` → `fc27.exe`), placed under Steam's real install folder. Fixes quests where presence appeared but progress stayed at 0%
- **Quests for apps missing from the game database:** when a play quest's app id has no win32 executable in `applications/detectable`, the app now reads the public app metadata (`applications/{id}/rpc`, no auth) and spoofs that exe instead of bailing out. This unblocks browser quests like Firefox (`firefox.exe`). Results are cached per app id; Steam mode is still preferred when a Steam SKU exists, and the "no executable" dialog only appears when both lookups come back empty
- **Manual mode accepts folder paths:** `Mozilla Firefox/firefox.exe` is no longer flattened to `firefox.exe` (`Path.GetFileName` removed), matching how Discord stores executables for apps installed inside a folder
- **Quest spoofs now report Discord activity:** when a play quest's executable comes from app metadata (app missing from the detectable list), the timer process receives that `application.id` (`--discord-app-id`) and sets a Rich Presence activity over IPC. Quests resolved from the game database keep the previous behaviour and never touch IPC
- **Data source credits:** new "Data & Acknowledgements" card in Credits, plus README/DEVELOPMENT sections thanking [Discord Quest](https://discordquest.com) (active quests + regions), Discord's detectable API, Cynosphere's mirror, SteamCMD and GamerPower
- **Download counter:** total downloads across all releases — live shields badge in README, `📥 N downloads` stat in Credits (cached 24h, silent on failure), and every release notes footer now carries the running total (computed in the release workflow)
- **Self-updating totals:** new scheduled `download-totals` workflow refreshes the total footer on all release bodies daily (plus manual dispatch); new releases also embed a live shields badge. Note: GitHub's own per-release asset counters can't be changed — the footer is what carries the accumulated total

### Changed
- **History:** every entry now shows the ▶ button (expired ones still report as record-only when clicked)

### Fixed
- **Quest resolved to the wrong game:** the Firefox play quest (`the latest Firefox Browser`) fuzzy-matched a detectable app literally named `Test` — the letters sit inside "la**test**" — so the timer window was titled *Test* and the card showed *⚠ Steam required* even though Firefox is spoofable through app metadata. Quests now resolve by `application.id` first and fall back to **whole-word** name matching (closest length wins), and the Steam chip only appears when the app really has a Steam SKU and no Discord executable
- **Stock-looking dialogs:** the Steam/Discord restart prompt, informed-consent warnings and the "No executable found" message now use themed `ConfirmDialog`/`InfoDialog` windows instead of `MessageBox`/Wpf.Ui `ContentDialog`, so dark/light themes and the accent picker apply
- **History overflow:** the list had no scroll container and pushed the window; it now scrolls inside a capped panel
- **Blurry text on card hover:** the hover animation scaled cards to 1.01, re-rasterizing text; cards now lift 2px without scaling, so text stays crisp in every view

## [2.3.0] - 2026-09-27

### Added
- **Quest cache + history:** Active Quests persist to `quests_cache.json` (raw payloads + history log, capped at 200) — the app survives API outages with the last known copy instead of dropping to Search
- **Freshness pill + API warning:** header dot shows `Live` (green), `Cached · X ago` or `Offline` (amber); a warning bar explains why updates are paused (e.g. API rate-limited 429) with a manual ⟳ reload button
- **History section:** every quest ever seen, expired ones record-only, still-valid ones re-spoofable from there
- **Clear cached data:** new Settings card with live size readout + confirmed wipe (game DB, quest copies + history, Steam lookups). Settings, token, theme and completed quests are kept
- **Preservation fallbacks:** expired cache copies are now last resort instead of an error (game DB, Steam search/IDs, image URLs); `steam_search` files are no longer purged on startup

### Changed
- Search fallback only happens with no local cache at all (new user + dead API); returning users stay on Quests
- Source pills unified (Search, Database, Steam, Manual): rounded-8, sentence case, matching row badges

### Fixed
- Freshness pill stuck on green `Live` on total failure — now shows `Offline` with the failure reason

## [2.2.0] - 2026-09-08

### Changed
- **3.0 visual foundation:** refreshed the shell hierarchy, tighter title/header relationship, wider workspace rail, larger editorial section headings, new layout/typography tokens, softer 16px cards, lighter elevation, and more deliberate hover motion across all views
- **3.0 Active Quests dashboard:** live counts follow region/type filtering and existing commands, surfaced in the radar strip and filter chips
- **3.0 mission radar:** replaced the repetitive metric-card grid with a single compact strip — live count plus type chips that carry their own counts (`All (26)`, `Play (12)`…), with an info tooltip instead of a full-width banner
- **3.0 advanced modes:** Search now identifies its Discord + Steam scope, while Database, Steam and Manual expose their source/mode as quiet contextual pills instead of competing with the title

### Added
- **All quest types in Active Quests:** `QuestService` no longer filters to `PLAY_ON_DESKTOP` — video, stream, activity and console quests are listed too, with a type badge (`🎮 Play`, `📡 Stream`, `📺 Video`, `📱 Mobile video`, `🎮 Xbox/PlayStation`, `🎯 Activity`). Playable quests sort first, `Run All` only runs spoofable ones
- **Region badges:** quest regions loaded from `api.discordquest.com/api/regions` — `🌍 Global` (green), `📍 US only` (amber), `🚫 Not in AU, UK` (red). Best-effort: falls back to Global when the endpoint is unreachable
- **Video quests open Discord:** non-spoofable quests open quest home directly in the **Discord desktop app** via deep link (`discord://-/quest-home`), with browser fallback (`https://discord.com/quest-home`). New `Claim in Discord ↗` link on each card + `OpenQuestHomeCommand`
- **Duration label:** sub-minute quests (e.g. 14s videos) show `14 sec` instead of `0 min` (`TaskSeconds`/`TaskDurationLabel`)

### Fixed
- **Accent color now applies app-wide:** previously only `Run All` followed the picker. Root causes: hardcoded `#5865F2`/`#7B83FF` in XAML, `StaticResource` snapshots of accent brushes, `PrimaryBrush` never updated by `ThemeManager`, and a fake `R+30` secondary. Now gradients/glows/icons/badges/scrollbar all bind `DynamicResource` accent keys; `ThemeManager` computes a real lighten/darken secondary + tertiary and refreshes every derived brush (`PrimaryBrush`, `Orb.SystemAccentBrush`, …) including new alpha variants for glows
- **Crash fix:** `Foreground` bindings pointed at `Color` resources instead of `Brush` resources (`InvalidOperationException: '#FFFEED89' is not a valid value for property 'Foreground'` with the Yellow accent, breaking quest type badges). All foregrounds now use `*Brush` keys
- **Live accent without restart:** `ThemeManager` writes app-level entries unconditionally (`ResourceDictionary.Contains` can't see merged-dictionary keys, so guarded writes silently skipped and some elements only picked the accent up on restart)
- **Shared accent gradient was freezing:** `Orb.Accent.Gradient` froze on first `StaticResource` use, so play/search buttons and header icons never followed live accent changes (only restart) — all 7 usages are now inline gradients with `DynamicResource` stops. Quest card `Claim in Discord ↗` link now reserves space via opacity instead of collapsing, so play buttons align across play/video cards

### Added
- **Light / Dark theme toggle (☀️/🌙):** header button next to the accent picker swaps the full palette (`Themes/LightTheme.xaml`, persisted in `theme.json`, WPF-UI theme synced). New semantic tokens (`Orb.ElevatedBrush`, `Orb.VeilBrush`, `Orb.Scrollbar.ThumbBrush`, theme-aware Warning/Success/Error) and card-hover reworked to theme-aware setters so both modes stay coherent
- **Light-mode polish:** tint tokens (`Orb.Tint.Success/Warning/Danger/InfoBg+Border`) for quest reward/ends/region badges and Search chips (badge text adapts too); Support + Hall of Fame cards follow the theme instead of staying dark; game thumbnails keep fixed dark tiles (art has transparency tuned for dark) with real rounded `RectangleGeometry` clips (`Border.ClipToBounds` ignores `CornerRadius`, square corners bled through)
- **Light-mode polish 2:** heart/trophy tiles and First Supporter badge use tint tokens; Steam Path card and Manual examples/result use theme surfaces; Search badge text fixed (local value shadowed the Discord→White trigger) with vivid per-type colors (`InfoText`, `SuccessBrush`); thumbnail borders theme-aware so no black frame in light
- **Light-mode polish 3:** How-it-works header + step 4 tiles to Success tint; Steam header/folder/empty tiles to Info tint, Search + play buttons unified to the accent gradient (no more navy/black buttons); Manual header tile + lightbulb to Warning tint; Search badge text per-type (Discord white, Steam vivid blue, Both green)

### Fixed
- **Light theme didn't survive restart:** `ApplyTheme()` with no args defaulted to Dark without reading `theme.json`, wiping a saved Light choice on every startup. Now it loads the saved value first (`theme ??= LoadSavedTheme()`), covered by a `ThemePersistenceTests` round-trip regression test
- **Startup crash on theme load:** `ControlStrokeColorDefaultBrush` bound `Color` to the `Orb.SeparatorBrush` brush (`'#FF1E1E22' is not a valid value for 'Color'`). Added `Orb.Separator.Color` key and `XamlResourceAuditTests` that statically fail the build on any Color↔Brush `DynamicResource` mismatch

### Added
- **Settings view:** new sidebar section with My region (filters Active Quests + Run All, `X of Y` status), quest-link target (Discord app vs browser, effective immediately), Discord token storage + official-API toggle (reserved, coming soon), and new-quest alert preferences (reserved for the watcher). Backed by `settings.json` (`AppSettingsStore`) with `RegionMatcher` unit tests
- **Official Discord API mode:** paste your token in Settings, hit Check (validates via `/users/@me`), enable the toggle — Active Quests loads your personalized list from `GET /quests/@me` (enrolled, region-exact) with automatic mirror fallback and `(official API)` status suffix. Token is only ever sent to Discord
- **Danger zone:** the official API section lives last in Settings with red styling, and enabling it requires a 5-second forced read plus 4 confirmations (secondary account, token risk, testing-only). Auto video UI stays hidden until the option is active
- **Video auto-accept + auto-watch:** per-quest Auto chip (with live `12/115s` progress, re-click to stop) and header Auto videos bulk run. Enrolls via `POST enroll`, then reports increasing `video-progress` timestamps paced like a real viewer (7s cadence, enrollment-clock cap, jitter, 60s backoff on 429). Completed quests are marked locally; failures fall back gracefully. Requires token; use at your own risk
- **New-quest watcher:** opt-in polling (Settings, 5–480 min) that learns the current list silently on first tick, then badges fresh arrivals on Active Quests, announces them in the status bar and auto-reloads the list. Orbs-only filter included; known IDs persist in `watcher_known.json`. Works with mirror or official API
- **Open Discord button with counts:** completions accumulate quietly (no popups mid-flow) and the header always shows `Open Discord (N done, M left)` for play quests — one click opens Discord when everything is ready
- **Quest list filters:** type chips (All, 🎮 Play, 📺 Video, 📡 Stream, ▫ Other) filtering the live view; Run All / Auto / Claim counts follow the visible set
- **Quest list grouped by type:** `🎮 Play`, `📺 Video`, … sections with dividers and counts (`ICollectionView` grouping over the manual order, no extra resets)

### Fixed
- **Unknown task types** (e.g. `ACHIEVEMENT_*`) get a neutral label and open in Discord instead of being dropped

### Changed
- `Config` gains `QuestRegionsUrl`, `QuestHomeUrl`, `QuestHomeDeepLink`; `UrlLauncher.OpenDiscordQuestHome()` tries the app first, browser second
- Status bar shows `N active quest(s) loaded (M playable)` when any quest is spoofable

## [2.1.4] — 2026-09-07

### Fixed
- **Empty Active Quests — quest feed format change:** `api.discordquest.com/api/quests` now returns flat entries (`{id, expires_at, messages, …}`) instead of `{id, config: {…}}`, so every quest was silently skipped. The parser accepts both shapes

### Added
- **Update dialog on startup:** when an update is pending, the update window pops up right after launch (Skip/close keeps the sidebar reminder), instead of only showing the sidebar badge

## [2.1.3] — 2026-09-04

### Fixed
- **Bug fixes and stability improvements** — general polish and reliability improvements

### Added
- **Hall of Fame / Special Thanks** — new `Credits & Info` card honoring supporters who buy a coffee. First honored: **Trang** ([view coffee](https://ko-fi.com/home/coffeeshop?ReturnUrl=/&txid=a305e485-d6ed-4d27-9f32-8504df66f072)) — *infinite thanks! :D I will always remember you for being my first ever coffee :)*
- **Status bar — Thanks Trang!** — pill next to heart (`MainWindow.xaml:473`) linking directly to Trang's Ko-fi transaction
- **Welcome — What's New** — now highlights `Special thanks to Trang for buying my first coffee :D` + CTA `If you want to support and have your name appear here, consider buying me a coffee instead of the Nitro subscription :)` via `Resources/WhatsNew.txt`

## [2.1.2] — 2026-08-28

### Fixed
- **Timer grace period extended:** `Config.TimerExtraSeconds` `30 → 60` — countdown stays at `00:00` for an extra 30s before marking the quest as completed, ensuring missions close reliably even with Discord detection lag

### Added
- **Share button:** copies the latest release link (`https://github.com/ZavalaSebas/OrbSpoofer/releases/latest`) to the clipboard — header button (next to accent picker) + `Credits & Info` card button, with confirmation dialog for easy pasting in Discord servers

## [2.1.1] — 2026-08-28

### Fixed
- **Quests — double black flash + stutter when marking done/reloading:** `QuestItem` now fully implements `INotifyPropertyChanged` (avoids `Clear+Add` for opacity), `ToggleCompleted` triggers only `INPC` + `0.32s` fade without `Move`/`Refresh`/`Reset` (no disappearance or jump), `LoadAsync` uses in-place patch with incremental `Move` and staggers only on initial load; reloads via `FileSystemWatcher` diff without `Clear` or `OnQuestsLoaded`, `ListBox` no longer collapses on `IsLoading` (now `Opacity 0.45` + centered `ProgressRing` overlay), `Virtualizing=False + CanContentScroll=False + ScrollUnit Pixel` to avoid black recycling; hover `Orb.CardHover` `Scale 1.012->1.006` + `ZIndex 10` + `ClipToBounds False + bleed 4,2,12,6` on `Quests/Unified/Steam/Database/Credits` so elevated cards no longer clip at the edges
- **TaskCanceledException in `QuestsView.AnimateListAsync` (line 50):** `Task.Delay(15,token).ContinueWith` threw an unhandled `TaskCanceledException` when cancelling the `CTS`; now `try/catch TaskCanceledException/OperationCanceledException` in `Animate()` and `AnimateListAsync`

## [2.1.0] — 2026-08-28

### Added
- **Aurora redesign — vivid yet smooth while keeping a serious tone:** radial glow background (`#5865F2`/`#7B83FF`), `Orb.CardHover` cards with `-1.5px` lift + `Scale 1.012` and dynamic shadow, view transitions `Fade + SlideY` (320ms `EaseOutCubic`), animated sidebar `280ms` instead of snap, popups with `Scale 0.92->1.0` and premium shadow
- **Motion system:** `Orb.Motion.{Fast,Normal,Slow}` tokens + `Orb.Easing.EaseOut/Emphasized` + `Orb.ViewHost` for all views, `Badge` with bounce on notifications and `ProgressRing` pulse
- **Polished views:** headers with gradient icons (Trophy/Search/Database/Games/Wrench/Info), unified search boxes `Corner 12 + Search icon + animated placeholder` + `Gradient + DropShadow` button, all cards with `Border 12 + ClipToBounds + hover accent`
- **Live status bar:** pulsating dot with halo, heart `Hover -> #1A1A1E`, version pill with `#1E1E22` border

### Changed
- `Styles/Theme.xaml` — new palette `Orb.Accent.Gradient`, `Orb.Glow.Radial`, `Orb.Header/Sidebar.Gradient`, `CornerRadius Card 8->12`, `Motion 0.12->0.18/0.28/0.40s` and 4 new animated styles (`Orb.CardHover`, `Orb.CardAnimated`, `Orb.ViewHost`, `Orb.PlayButton`)
- `Themes/DarkTheme.xaml` — animated scrollbar `Hover #5865F2`, `Border #222228->#1E1E22`
- `MainWindow.xaml` — shell with aurora `220L->483L`, content with inner glow `420x320 Opacity 0.04`, header/sidebar with gradient + shadow, original `OS.png 34x34` icon preserved as requested

### Fixed
- Build errors after Aurora: invalid `LetterSpacing` in `ManualView`, duplicate `Border.Style` in `QuestsView`, and `ListBoxItem` template order in `DarkTheme`

## [2.0.2] — 2026-08-28

### Changed

- **UI polish — darker, sharper, more spacious:** window `1000×700 → 1060×740`, header/sidebar darker (`#0A0A0A`/`#0F0F11`/`#18181C`), card `CornerRadius 10→8` + tighter `Margin 0,0,16,4` + `Padding 13`, compact rows (`52×52` image, `44×44` play) across Quests/Search/Database/Steam/Manual
- **Icons filled:** `Play24` + `Heart24` now `Filled="True"` for solid look
- **Readability:** Active Quests `GameName 13→15 / QuestName 11→13 / Reward 10→12` in `SuccessBrush` (`#57F287`), unified Search/DB/Steam to `14/11` — less dense, easier to scan
- **Background:** content area `Transparent → #08080A` overlay `0.85` to remove Mica gray wash on cards

## [2.0.1] — 2026-08-25

### Fixed

- **Manual mode button not working** — `ManualViewModel` now calls `NotifyCanExecuteChanged` when `ExeName` changes so `SpoofCommand` enables correctly

## [2.0.0] — 2026-08-25

### Added

- **Fluent UI 2.0** — full migration to WPF-UI 4.3: `FluentWindow`, `Mica` backdrop, `TitleBar` on 6 windows, `SymbolIcon`, `ProgressRing`, `InfoBar`, `Orb.*` tokens and `ContentDialogHost` for native dialogs
- **MVVM architecture** — `CommunityToolkit.Mvvm` + `Microsoft.Extensions.DependencyInjection`: `MainViewModel` shell + 6 VMs (`Quests`, `Unified`, `Database`, `Steam`, `Manual`, `FreeGames`), 6 `Views` UserControls, `IDialogService` and `ICollectionView` with `SortDescriptions` without recreating collection
- **Free Games** — section that auto-detects free games on Steam and Epic via GamerPower API, badge with counter, anchored popup and seen persistence (`free-games-seen.json`)
- **Centralized search** — `UnifiedSearch` as main view with badges `Discord`/`Steam`/`Both`/`DLC`/`Manual`, 150ms debounce and `Parallel.ForEachAsync` for images
- **Personalization** — accent picker with 8 presets (Blurple, Red, Green...) in header, persisted in `theme.json` and applied live with `DynamicResource` + `RefreshWindow`
- **Infrastructure** — centralized `Directory.Packages.props`/`Directory.Build.props`, `SettingsStoreBase` for `completed_quests`/`created-manifests`/`free-games-seen`, `ApplicationSingleInstance` (mutex), `PathContainment` to sanitize `bin/helldivers2.exe`, typed `HttpClient` with `IHttpClientFactory`
- **Unified cache** — `Infrastructure/Cache/CacheStore` with 30d TTL, atomic writes and expired cleanup; `GameImageService` now persists `image_urls.json` to disk in addition to `steam_ids.json`

### Changed

- `MainWindow` 1227→66L and 992→252L — shell delegates to VMs, code-behind only for animations and popup positioning
- `DarkTheme.xaml` cleaned: removed dead `PrimaryButton`/`GhostButton`/`SearchBox`, now uses `ui:Button`/`ui:TextBox`
- `ThemeManager` now saves accent and refreshes live windows; `App` migrates `%LOCALAPPDATA%/OrbSpoofer` with `AppDataMigrator` and validates single instance
- `SteamService` sanitizes `installDir`/`executable` (`:` → `_`) for `Call of Duty: Modern Warfare 4` and DLCs, detects `type=="DLC"` and uses `parent` (`Call of Duty HQ`) for manifest
- Free Games price now strikethrough (`$29.99`) + `$0` in green to emphasize free

### Fixed

- **HELLDIVERS 2** (`bin/helldivers2.exe`) not detected due to subdirectory strip in `GameFaker` — now preserves `bin/` via `PathContainment`
- **Call of Duty: Modern Warfare 4** (`4435490` DLC) `Failed to launch Steam spoof` due to `:` in `installdir` — sanitized and resolved via parent
- **GamerPower** `No URL for Bolmn` — `JsonOptions` now `SnakeCaseLower` for `gamerpower_url`/`open_giveaway_url`
- **Claim double open** — removed duplicate `Process.Start` fallback in `MainWindow`
- **Pinned popup** — `StaysOpen`→`False` + `LocationChanged`/`Deactivated` now close and `Claim` uses `Tag` instead of broken `RelativeSource` in `Popup`
- **Timer** `ExitCode` 0/1, `bat` with `timeout`/`rmdir /s /q`, `DeleteTrackedManifests` immediate and on app close (kills orphan timers), `Run All` `AllowConcurrentExecutions` for Stop button and cancels without marking as completed if closed manually
- **Quests** `HasNoQuests` inverted and `IsLoading` collapsed list, DLC badge at end

## [1.2.4] — 2026-08-21

### Added

- Unified Search — one search bar merges Discord Database and Steam Store results
- Source badges on each result: Discord, Steam, or Both (one row per game, never duplicated)
- Advanced sidebar — Database, Steam Quest, and Manual modes are still available when you need a specific source
- Automatic Steam spoof for quests that have a Steam SKU but no Discord executable
- Steam AppID parsed from Discord `third_party_skus` for routing and matching

### Changed

- Search is now the primary fallback when Active Quests are empty (was Discord Database)
- Clicking ▶ on a Steam-only quest goes straight to Steam mode instead of showing a dead-end dialog
- Steam metadata parsing: missing `config` blocks no longer fail, nested install paths are joined correctly, anti-cheat launchers and redistributable depots are skipped

### Fixed

- Steam-only games such as MARVEL Tokon now use the real shipping executable and game depot instead of Easy Anti-Cheat or a redistributable

## [1.2.3] — 2026-07-30

### Fixed

- Quest auto-complete on timer expiry — save was deferred via `Dispatcher.BeginInvoke` causing the quest to not be marked as completed
- Fake executable cleanup on timer close — process cannot delete itself while running; now uses a helper batch file that waits for the process to exit before deleting
- Quest list not reflecting completed state after timer closes — main app now watches `completed_quests.json` for changes via `FileSystemWatcher` and refreshes automatically

### Changed

- README: unified Ko-fi URL to match project config
- DEVELOPMENT.md: removed reusable template section, documented code conventions, added status bar sponsor heart, updated push rule to include local verification
- CHANGELOG.md: fixed future-tense boilerplate

## [1.2.2] — 2026-07-22

### Added

- Quest filtering by game name — quests now match via name when Discord app ID isn't in the database
- `NeedsSteamMode` indicator on quest cards — warns when a quest requires Steam Quest mode
- `InfoDialog` — custom themed dialog shown when a game has no executable in Discord's database
- Manual mode placeholder text and button enable/disable via `TextChanged` event

### Changed

- Steam Quest mode status message now warns about inconsistency and suggests DB mode as fallback

### Fixed

- `InstalledDepots` section in appmanifest now correctly populated (was always empty)
- Steam Quest mode null-check for missing executable before proceeding

## [1.2.1] — 2026-07-22

### Added

- Mark quests as completed — circular toggle next to each quest card, persisted to `completed_quests.json`
- Completed quests sort to the bottom of the list automatically
- Auto-complete: when the quest timer finishes, the quest is automatically marked as completed
- Fade animation when toggling completion (fade out → re-sort → staggered fade in)
- Quests re-fetch from API on every tab click (no more stale data)

### Changed

- Quest list now sorts by completion status (active first, completed last) then by expiry
- `GameFaker.LaunchExecutable` now accepts optional `questId` parameter
- Timer process receives `--quest-id` argument for auto-completion on finish
- `ListBoxItem` style for quests list overrides default selection/hover colors (no blue highlight)

### Fixed

- ListBoxItem hover/selection showing blue highlight on quest cards
- Toggle click event not firing — switched to `PreviewMouseLeftButtonDown`

## [1.2.0] — 2026-07-21

### Added

- Active Quests panel — fetches live quests from api.discordquest.com, filters PLAY_ON_DESKTOP, deduplicates by GameName|QuestName, cross-references detectable games DB
- GameImageService — resolves game images from Discord CDN (icon hash) or Steam Store search (header.jpg)
- Publisher-filter: promotional quests (published by Discord) are automatically excluded
- Welcome window now version-aware — re-appears after each app update
- **Local cache system** — app works offline when APIs are unavailable:
  - Database cache: saves Discord API JSON response to `db_cache.json` after each successful load
  - Steam search cache: saves per-query results to `steam_search/{query}.json`
  - Steam AppID cache: persists `steam_ids.json` to avoid re-resolving Steam AppIDs
  - Cache expires after 30 days (`Config.MaxCacheAgeDays`)
  - Status bar shows "Local Cache (X games, Yd old)" in warning color when using cache
- Search debounce (150ms) for both Database and Steam search to reduce per-keystroke allocations
- CancellationToken support for image resolution — stale requests cancelled on new search
- Website auto-updates CTA download button version from GitHub Releases API

### Changed

- Active Quests is now the default startup view; auto-fallback to Discord Database if the API fails
- Database and Steam search results now show 92×48 game images (header art / icons)
- Animation: staggered fade-in (60ms stagger, 0.35s duration), hidden before render to eliminate flash
- TimerWindow displays the spoofed game name via --game-name argument
- TimerWindow now centers on screen instead of top-right corner
- Credits XAML: cleaned up {"\n"} artifacts, proper Run + LineBreak
- Sidebar: Active Quests moved to top of the mode list
- `DiscordDatabase.LoadAsync()` now has 3 fallbacks: Discord API → GitHub Gist → local cache
- `SteamService.SearchGamesAsync()` falls back to cached search results when API fails
- `GameImageService.SteamIdCache` now persists to disk across sessions with debounced writes
- `DiscordGame` pre-computes `NameLower`/`AliasesLower` for faster search
- `ResolveGameImagesAsync` now runs in parallel (max 5 concurrent)
- `PreloadAsync` now limited to 5 concurrent requests
- Website How it works section updated for Active Quests flow
- Website features, structured data, and meta description updated for v1.2.0

### Fixed

- Credits animation: cards now start at Opacity=0 before appearing
- InvalidCastException in animation RenderTransform — now creates fresh transforms per item
- CS4014 warnings — discard Dispatcher.BeginInvoke returns
- Status bar color not resetting after cache warning when clearing search
- Steam search not clearing results when input is emptied
- Quest matching O(n*m) → HashSet O(1) for spoofable game lookup
- SaveSteamIdCache race condition — lock + dirty flag + DispatcherTimer 2s debounce prevents file corruption
- PickWindowsExe missing TryGetProperty checks for malformed JSON safety
- CancellationTokenSource properly disposed before creating new one to prevent leak
- GameImageService flushes SteamIdCache on app exit via Application.Current.Exit
- Duplicated Process.Start code extracted into OpenUrl helper

## [1.1.0] — 2026-07-21

### Added

- Auto-update system with custom UpdateWindow UI and persistent sidebar reminder
- Welcome popup on first launch with app info, what's new, and support link
- Staggered entry animations for search results and credits view
- Timer completion sound and window activation on finish
- Startup cleanup for orphaned fake executables
- Timer includes a 30-second grace period after the visible countdown
- GitHub Sponsors support link
- Debug logging to all silent catch blocks

### Changed

- Moved display models (GameDisplayItem, SteamGameDisplayItem) to Models/
- Progress reporting convention changed from 0-100 to 0.0-1.0 in NetworkHelper
- SteamService class marked as static
- Prevented double Cleanup execution in TimerWindow

### Fixed

- Empty catch blocks now log with Debug.WriteLine instead of swallowing exceptions

## [1.0.0] — 2026-07-21

### Added

- Initial release
- Discord Database mode with smart search
- Manual mode for custom executable names
- Steam Quest mode with appmanifest generation
- 15-minute quest timer window
- Dark native WPF UI
- GitHub-based update checker
- Ko-fi support link
