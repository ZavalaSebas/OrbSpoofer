using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbSpoofer.Helpers;
using OrbSpoofer.Infrastructure.Settings;
using OrbSpoofer.Models;
using OrbSpoofer.Services;

namespace OrbSpoofer.ViewModels;

public partial class QuestsViewModel : ObservableObject
{
    private readonly DiscordDatabase _db;
    private readonly GameFaker _faker;
    private readonly SteamSearchViewModel _steamVm;
    private readonly IDialogService _dialogs;

    [ObservableProperty] private ObservableCollection<QuestItem> _quests = [];
    [ObservableProperty] private bool _isLoading;
    [ObservableProperty] private bool _hasNoQuests;
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private bool _canRunAll;
    [ObservableProperty] private string _runAllText = "Run all quests";
    [ObservableProperty] private bool _isRunningAll;
    [ObservableProperty] private bool _canAutoVideos;
    [ObservableProperty] private string _autoVideosText = "Auto videos";
    [ObservableProperty] private bool _isAutoRunning;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string? _activeSpoofQuestName;
    [ObservableProperty] private int _visibleQuestCount;
    [ObservableProperty] private int _playableQuestCount;
    [ObservableProperty] private int _videoQuestCount;
    [ObservableProperty] private int _playCount;
    [ObservableProperty] private int _streamCount;
    [ObservableProperty] private int _otherCount;

    [ObservableProperty] private string _questTypeFilter = "All";

    // Data provenance: live fetch vs local cache (offline resilience).
    [ObservableProperty] private bool _isLiveData = true;
    [ObservableProperty] private string _dataFreshnessText = "Live";
    [ObservableProperty] private bool _hasApiWarning;
    [ObservableProperty] private string _apiWarningText = "";
    [ObservableProperty] private bool _hasQuestCache;
    [ObservableProperty] private ObservableCollection<QuestHistoryEntry> _history = [];
    [ObservableProperty] private bool _hasHistory;
    [ObservableProperty] private int _historyCount;

    private CancellationTokenSource? _runAllCts;
    private CancellationTokenSource? _autoCts;
    private FileSystemWatcher? _watcher;
    private string _regionPref = "";
    public ICollectionView QuestsView { get; }

    public QuestsViewModel(DiscordDatabase db, GameFaker faker, SteamSearchViewModel steamVm, IDialogService dialogs)
    {
        _db = db;
        _faker = faker;
        _steamVm = steamVm;
        _dialogs = dialogs;
        QuestsView = CollectionViewSource.GetDefaultView(Quests);
        // Region + type + text filters — inserts/removes filter live, no reset needed on load.
        // Explicit Refresh() calls happen only on user filter actions (chips, debounced typing).
        QuestsView.Filter = o => o is not QuestItem q || (q.IsRegionMatch && MatchesType(q));
        // Group by quest type (play / video / …) with dividers in the view.
        // No SortDescriptions: source order already puts playable first, completed last.
        QuestsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(QuestItem.TaskLabel)));
        // No SortDescriptions to avoid Refresh/Reset black flash.
        // Order is maintained manually in Quests (smooth Move) and completion
        // opacity is animated via DataTrigger (0.32s) in the view.
    }

    public void StartWatcher()
    {
        try
        {
            Directory.CreateDirectory(Config.AppDataPath);
            _watcher = new FileSystemWatcher
            {
                Path = Config.AppDataPath,
                Filter = Config.CompletedQuestsFile,
                NotifyFilter = NotifyFilters.LastWrite,
                EnableRaisingEvents = true,
            };
            _watcher.Changed += OnCompletedChanged;
        }
        catch (Exception ex) { Debug.WriteLine($"Failed to set up watcher: {ex.Message}"); }
    }

    private void OnCompletedChanged(object sender, FileSystemEventArgs e)
    {
        try
        {
            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
            {
                _ = HandleQuestCompletedAsync();
            });
        }
        catch (Exception ex) { Debug.WriteLine($"OnCompletedChanged failed: {ex.Message}"); }
    }

    private async Task HandleQuestCompletedAsync()
    {
        try
        {
            // A timer finishing during Run All writes the completion file too. Doing
            // the per-quest cleanup here would delete Steam manifests that other
            // quests in the batch still need; RunAllAsync reloads and cleans once.
            if (IsRunningAll) return;

            string? finishedName = ActiveSpoofQuestName;
            if (finishedName is not null)
            {
                StatusMessage = $"Quest completed: {finishedName}";
                ActiveSpoofQuestName = null;
            }
            else StatusMessage = "Quest completed";

            try { Services.SteamService.DeleteTrackedManifests(); } catch { }

            // if currently visible, reload
            await LoadAsync();

            // No popups here by design — completions accumulate quietly and the
            // header Claim button (done/left counts) opens Discord when ready.
        }
        catch (Exception ex) { Debug.WriteLine($"HandleQuestCompleted failed: {ex.Message}"); }
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        bool isInitial = Quests.Count == 0;
        if (isInitial) IsLoading = true;
        // don't touch HasNoQuests until we have data -> avoids black toggle
        try
        {
            var appSettings = new Infrastructure.Settings.AppSettingsStore().Load();
            _officialOn = appSettings.UseOfficialApi;
            var cacheStore = new QuestCacheStore();
            var cached = cacheStore.Load();
            HasQuestCache = cached.HasPayload;
            var historyLog = cached.History;
            List<QuestItem> all;
            var officialFailed = false;
            var now = DateTime.UtcNow;
            try
            {
                string questsRaw, regionsRaw;
                if (appSettings.UseOfficialApi && !string.IsNullOrWhiteSpace(appSettings.DiscordToken))
                {
                    try { (questsRaw, regionsRaw) = await FetchOfficialRawStringsAsync(appSettings.DiscordToken.Trim(), cached.RegionsJson); }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Official API failed, falling back to mirror: {ex.Message}");
                        officialFailed = true;
                        (questsRaw, regionsRaw) = await FetchMirrorRawStringsAsync(cached.RegionsJson);
                    }
                }
                else
                {
                    (questsRaw, regionsRaw) = await FetchMirrorRawStringsAsync(cached.RegionsJson);
                }
                all = QuestService.ParseQuests(JsonDocument.Parse(questsRaw).RootElement, ParseRegionsRaw(regionsRaw), now);
                historyLog = QuestCacheHelpers.MergeHistory(historyLog, all, now);
                cacheStore.Save(new QuestCacheData(now, questsRaw, regionsRaw, historyLog));
                HasQuestCache = true;
                IsLiveData = true;
                HasApiWarning = false;
                DataFreshnessText = "Live";
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Quest fetch failed, trying local cache: {ex.Message}");
                if (!cached.HasPayload) throw; // new user + API down -> outer catch -> Search fallback
                all = QuestService.ParseQuests(JsonDocument.Parse(cached.QuestsJson).RootElement, ParseRegionsRaw(cached.RegionsJson), now);
                var fetchedAt = cached.FetchedAtUtc.Kind == DateTimeKind.Unspecified
                    ? DateTime.SpecifyKind(cached.FetchedAtUtc, DateTimeKind.Utc)
                    : cached.FetchedAtUtc.ToUniversalTime();
                IsLiveData = false;
                HasApiWarning = true;
                DataFreshnessText = $"Cached · {QuestCacheHelpers.FormatAge(fetchedAt, now)}";
                ApiWarningText = $"Couldn't refresh ({ShortApiError(ex)}) — showing last saved copy. Hit ⟳ to retry.";
            }
            var completedIds = Config.LoadCompletedQuestIds();
            var sourceSuffix = officialFailed ? " (official API failed — using mirror)"
                : appSettings.UseOfficialApi && !string.IsNullOrWhiteSpace(appSettings.DiscordToken) ? " (official API)" : "";
            if (!IsLiveData) sourceSuffix += " (copia guardada)";

            // Keep all API quests visible - don't hide those not in DB (DB may be stale)
            // Instead annotate with NeedsSteamMode so user knows to use Steam/Manual mode
            var filtered = all;

            _regionPref = new Infrastructure.Settings.AppSettingsStore().Load().PreferredRegion ?? "";
            var regionPref = _regionPref;

            foreach (var q in filtered)
            {
                q.IsCompleted = completedIds.Contains(q.Id);
                q.IsRegionMatch = RegionMatcher.IsMatch(q.RegionKind, q.RegionInclude, q.RegionExclude, regionPref);
                q.AutoAvailable = _officialOn && q.IsVideoQuest;
                if (!q.IsSpoofable)
                {
                    q.NeedsSteamMode = false; // video/stream/activity open Discord instead
                    continue;
                }
                var matching = _db.FindForQuest(q.ApplicationId, q.GameName);
                // "Steam required" only when the app has a Steam SKU but no Discord
                // executable. Apps missing from the DB (or with executables: []) can
                // still be spoofed through app metadata, so they don't need Steam.
                q.NeedsSteamMode = matching != null && DiscordDatabase.NeedsSteamSpoof(matching, out _);
            }

            // Playable first (actionable in-app), then video/stream (open Discord), completed last
            var sorted = filtered.OrderBy(q => q.IsCompleted).ThenBy(q => !q.IsSpoofable).ThenBy(q => q.ExpiresAt).ToList();
            RefreshHistoryView(historyLog, new HashSet<string>(sorted.Select(q => q.Id), StringComparer.Ordinal));

            if (sorted.Count == 0)
            {
                // clear without animation if already empty
                if (Quests.Count != 0) Quests.Clear();
                EmptyText = IsLiveData
                    ? "No active quests found. Try Search to spoof a game manually."
                    : $"No active quests in the saved copy ({DataFreshnessText}). Try Search or hit ⟳ later.";
                HasNoQuests = true;
                CanRunAll = false;
                CanAutoVideos = false;
            }
            else
            {
                var playable = sorted.Count(q => !q.IsCompleted && q.IsSpoofable && q.IsRegionMatch);
                if (isInitial)
                {
                    Quests.Clear();
                    foreach (var q in sorted) Quests.Add(q);
                    HasNoQuests = false;
                    RefreshActionButtons();
                    StatusMessage = playable > 0
                        ? $"{sorted.Count} active quest(s) loaded ({playable} playable){RegionSuffix(sorted.Count)}{sourceSuffix}"
                        : $"{sorted.Count} active quest(s) loaded{RegionSuffix(sorted.Count)}{sourceSuffix}";
                    OnQuestsLoaded?.Invoke();
                }
                else
                {
                    // In-place PATCH: no Clear/Reset -> no black flash
                    var byId = Quests.ToDictionary(x => x.Id);
                    var sortedIds = new HashSet<string>(sorted.Select(x => x.Id));

                    // remove missing
                    for (int i = Quests.Count - 1; i >= 0; i--)
                        if (!sortedIds.Contains(Quests[i].Id))
                            Quests.RemoveAt(i);

                    // update existing + insert new in order without abrupt Move
                    for (int i = 0; i < sorted.Count; i++)
                    {
                        var src = sorted[i];
                        if (byId.TryGetValue(src.Id, out var existing))
                        {
                            // patch INPC properties (no container recreation)
                            existing.GameName = src.GameName;
                            existing.QuestName = src.QuestName;
                            existing.Reward = src.Reward;
                            existing.TaskMinutes = src.TaskMinutes;
                            existing.ExpiresAt = src.ExpiresAt;
                            existing.ImageUrl = src.ImageUrl;
                            existing.ApplicationId = src.ApplicationId;
                            existing.IsCompleted = src.IsCompleted;
                            existing.NeedsSteamMode = src.NeedsSteamMode;
                            existing.TaskType = src.TaskType;
                            existing.TaskMinutes = src.TaskMinutes;
                            existing.TaskSeconds = src.TaskSeconds;
                            existing.RegionText = src.RegionText;
                            existing.RegionKind = src.RegionKind;
                            existing.RegionInclude = src.RegionInclude;
                            existing.RegionExclude = src.RegionExclude;
                            existing.IsRegionMatch = src.IsRegionMatch;
                            existing.AutoAvailable = src.AutoAvailable;
                            int cur = Quests.IndexOf(existing);
                            if (cur != i) Quests.Move(cur, i);
                        }
                        else
                        {
                            Quests.Insert(i, src);
                        }
                    }
                    HasNoQuests = false;
                    RefreshActionButtons();
                    StatusMessage = playable > 0
                        ? $"{sorted.Count} active quest(s) loaded ({playable} playable){RegionSuffix(sorted.Count)}{sourceSuffix}"
                        : $"{sorted.Count} active quest(s) loaded{RegionSuffix(sorted.Count)}{sourceSuffix}";
                    // no OnQuestsLoaded on patch -> avoids stagger second flash
                }
            }
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Quest load failed with no cache: {ex.Message}");
            IsLiveData = false;
            HasApiWarning = true;
            DataFreshnessText = "Offline";
            ApiWarningText = $"Couldn't load quests ({ShortApiError(ex)}) and there's no saved copy yet.";
            if (Quests.Count == 0)
            {
                EmptyText = "No active quests found. The API may be unavailable — use Search to spoof a game.";
                HasNoQuests = true;
            }
            CanRunAll = false;
            CanAutoVideos = false;
            StatusMessage = EmptyText;
        }
        finally { IsLoading = false; }
    }

    private string RegionSuffix(int total)
    {
        if (string.IsNullOrWhiteSpace(_regionPref)) return "";
        var shown = Quests.Count(q => q.IsRegionMatch);
        return shown == total ? "" : $" — showing {shown} of {total} (region {_regionPref.Trim().ToUpperInvariant()})";
    }

    private static async Task<(string QuestsJson, string RegionsJson)> FetchMirrorRawStringsAsync(string cachedRegionsJson)
    {
        var (quests, regions) = await QuestService.FetchRawAsync();
        return (quests.GetRawText(), regions.ValueKind == JsonValueKind.Object ? regions.GetRawText() : cachedRegionsJson);
    }

    private static async Task<(string QuestsJson, string RegionsJson)> FetchOfficialRawStringsAsync(string token, string cachedRegionsJson)
    {
        var (quests, regions) = await QuestService.FetchOfficialRawAsync(token);
        return (quests.GetRawText(), regions.ValueKind == JsonValueKind.Object ? regions.GetRawText() : cachedRegionsJson);
    }

    private static Dictionary<string, QuestService.QuestRegion> ParseRegionsRaw(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return new Dictionary<string, QuestService.QuestRegion>(StringComparer.Ordinal);
        try { return QuestService.ParseRegions(JsonDocument.Parse(raw).RootElement); }
        catch (Exception ex) { Debug.WriteLine($"ParseRegionsRaw failed: {ex.Message}"); return new Dictionary<string, QuestService.QuestRegion>(StringComparer.Ordinal); }
    }

    private static string ShortApiError(Exception ex)
    {
        var msg = ex.Message ?? "";
        if (msg.Contains("429", StringComparison.OrdinalIgnoreCase)) return "API rate-limited (429)";
        if (msg.Contains("401", StringComparison.OrdinalIgnoreCase) || msg.Contains("403", StringComparison.OrdinalIgnoreCase)) return "API rejected the request";
        return "API unreachable";
    }

    private void RefreshHistoryView(List<QuestHistoryEntry> log, HashSet<string> activeIds)
    {
        try
        {
            var past = log
                .Where(e => !activeIds.Contains(e.Id))
                .OrderByDescending(e => e.FirstSeenAtUtc)
                .Take(50)
                .ToList();
            History.Clear();
            foreach (var e in past) History.Add(e);
            HasHistory = History.Count > 0;
            HistoryCount = History.Count;
        }
        catch (Exception ex) { Debug.WriteLine($"RefreshHistoryView failed: {ex.Message}"); }
    }

    /// <summary>Drops the in-memory history view after the cache files were wiped.</summary>
    public void ClearHistoryView()
    {
        try
        {
            History.Clear();
            HasHistory = false;
            HistoryCount = 0;
            HasQuestCache = false;
        }
        catch (Exception ex) { Debug.WriteLine($"ClearHistoryView failed: {ex.Message}"); }
    }

    /// <summary>Re-applies the region filter after settings change. One explicit refresh (user action).</summary>
    public void ApplyRegionFilter()
    {
        try
        {
            _regionPref = new Infrastructure.Settings.AppSettingsStore().Load().PreferredRegion ?? "";
            foreach (var q in Quests)
                q.IsRegionMatch = RegionMatcher.IsMatch(q.RegionKind, q.RegionInclude, q.RegionExclude, _regionPref);
            QuestsView.Refresh();
            RefreshActionButtons();
            if (Quests.Count > 0 && !HasNoQuests)
            {
                var playable = VisibleQuests().Count(q => !q.IsCompleted && q.IsSpoofable);
                StatusMessage = playable > 0
                    ? $"{VisibleQuests().Count()} active quest(s) loaded ({playable} playable){RegionSuffix(Quests.Count)}"
                    : $"{VisibleQuests().Count()} active quest(s) loaded{RegionSuffix(Quests.Count)}";
            }
        }
        catch (Exception ex) { Debug.WriteLine($"ApplyRegionFilter failed: {ex.Message}"); }
    }

    private IEnumerable<QuestItem> VisibleQuests() => QuestsView.OfType<QuestItem>();

    private bool _officialOn;

    /// <summary>Refreshes Auto availability after the danger-zone toggle changes (explicit user action).</summary>
    public void UpdateAutomationAvailability()
    {
        try
        {
            _officialOn = new Infrastructure.Settings.AppSettingsStore().Load().UseOfficialApi;
            foreach (var q in Quests) q.AutoAvailable = _officialOn && q.IsVideoQuest;
            RefreshActionButtons();
            QuestsView.Refresh();
        }
        catch (Exception ex) { Debug.WriteLine($"UpdateAutomationAvailability failed: {ex.Message}"); }
    }

    private bool MatchesType(QuestItem q) => QuestTypeFilter == "All" || q.QuestKind == QuestTypeFilter;

    [RelayCommand]
    private void SetQuestFilter(string type)
    {
        // Refresh happens in OnQuestTypeFilterChanged.
        QuestTypeFilter = string.IsNullOrWhiteSpace(type) ? "All" : type;
    }

    partial void OnQuestTypeFilterChanged(string value) => QuestsView.Refresh();

    public int CompletedCount { get; private set; }
    public int PendingCount { get; private set; }
    public bool HasCompletedToClaim => CompletedCount > 0;
    public string ClaimText => $"Open Discord ({CompletedCount} done, {PendingCount} left)";
    public string ClaimTooltip => CompletedCount > 0 || PendingCount > 0
        ? $"Open Discord quest home ({CompletedCount} done, {PendingCount} left)"
        : "Open Discord quest home";

    private void RefreshActionButtons()
    {
        var visible = VisibleQuests().ToList();
        // While a batch is running the same button is the Stop control, so it must
        // stay available even if the list reloads mid-run.
        CanRunAll = IsRunningAll || visible.Any(q => !q.IsCompleted && q.IsSpoofable);
        CanAutoVideos = _officialOn && !IsAutoRunning && visible.Any(q => !q.IsCompleted && q.IsVideoQuest);
        VisibleQuestCount = visible.Count;
        PlayableQuestCount = visible.Count(q => q.IsSpoofable);
        VideoQuestCount = visible.Count(q => q.IsVideoQuest);
        PlayCount = visible.Count(q => q.QuestKind == "Play");
        StreamCount = visible.Count(q => q.QuestKind == "Stream");
        OtherCount = visible.Count(q => q.QuestKind != "Play" && q.QuestKind != "Video" && q.QuestKind != "Stream");
        // Claim counts track play quests only (the spoofable ones).
        CompletedCount = Quests.Count(q => q.IsCompleted && q.IsSpoofable);
        PendingCount = Quests.Count(q => !q.IsCompleted && q.IsSpoofable);
        OnPropertyChanged(nameof(CompletedCount));
        OnPropertyChanged(nameof(PendingCount));
        OnPropertyChanged(nameof(HasCompletedToClaim));
        OnPropertyChanged(nameof(ClaimText));
        OnPropertyChanged(nameof(ClaimTooltip));
    }

    [RelayCommand]
    private void Claim()
    {
        UrlLauncher.OpenDiscordQuestHome();
        StatusMessage = CompletedCount > 0
            ? $"Opened Discord — claim your {CompletedCount} completed quest(s)"
            : "Opened Discord quest home";
    }

    /// <summary>Re-spoof from the history log (quick access to recurring games).
    /// Only still-valid quests can run; expired ones are record-only.</summary>
    [RelayCommand]
    private async Task SpoofFromHistoryAsync(QuestHistoryEntry? entry)
    {
        if (entry == null) return;
        if (entry.ExpiresAtUtc <= DateTime.UtcNow)
        {
            StatusMessage = $"\"{entry.GameName}\" already expired — history is record-only.";
            return;
        }
        await SpoofAsync(new QuestItem
        {
            Id = entry.Id,
            GameName = entry.GameName,
            QuestName = entry.QuestName,
            Reward = entry.Reward,
            ApplicationId = entry.ApplicationId,
            TaskType = entry.TaskType,
            ExpiresAt = entry.ExpiresAtUtc,
        });
    }

    public event Action? OnQuestsLoaded;

    [RelayCommand]
    private void OpenQuestHome()
    {
        UrlLauncher.OpenDiscordQuestHome();
        StatusMessage = "Opened Discord quest home — accept the quest there to earn the reward";
    }

    [RelayCommand]
    private async Task SpoofAsync(QuestItem? quest)
    {
        if (quest == null) return;
        // Only desktop play is spoofable. Video / stream / activity quests
        // must be accepted and watched inside Discord (progress is reported
        // by the client to your account) — open quest home for those.
        if (!quest.IsSpoofable)
        {
            UrlLauncher.OpenDiscordQuestHome();
            StatusMessage = $"Opened Discord quests for: {quest.GameName} — accept & watch it there to earn the reward";
            return;
        }
        StatusMessage = $"Looking up game: {quest.GameName}...";
        var matches = _db.Games.Where(g => g.Id == quest.ApplicationId).ToList();
        if (matches.Count == 0)
        {
            var fuzzy = _db.FindBestNameMatch(quest.GameName);
            if (fuzzy != null) matches = [fuzzy];
        }

        var game = matches.FirstOrDefault();
        if (game != null && DiscordDatabase.NeedsSteamSpoof(game, out var steamAppId))
        {
            StatusMessage = $"{quest.GameName} has no Discord executable — using Steam mode...";
            var restart = false;
            if (AppRestarter.IsSteamRunning() || AppRestarter.IsDiscordRunning())
            {
                restart = await _dialogs.ShowConfirmAsync(
                    "Restart Steam and Discord?",
                    $"{quest.GameName} uses Steam Quest mode. Discord only picks up the fake appmanifest when it starts, so both apps need a quick restart before the timer begins.\n\nThis closes Steam and Discord (voice calls and downloads pause) and reopens them automatically.",
                    "Restart now",
                    "Skip");
            }
            await _steamVm.SpoofInternalAsync(new SteamGameDisplayItem { Id = steamAppId, Name = quest.GameName }, quest.Id, restart);
            StatusMessage = _steamVm.StatusMessage;
            if (_steamVm.StatusMessage.Contains("active")) ActiveSpoofQuestName = quest.GameName;
            return;
        }

        var exeName = game != null ? DiscordDatabase.GetWin32Executable(game) : null;
        var usedAppMetadata = false;
        if (exeName == null && !string.IsNullOrEmpty(quest.ApplicationId))
        {
            // App missing from the detectable list (e.g. browser quests) — its
            // public app metadata still publishes the executable name.
            StatusMessage = $"Looking up {quest.GameName} executable in Discord...";
            exeName = (await _db.GetAppExecutablesAsync(quest.ApplicationId)).FirstOrDefault();
            usedAppMetadata = exeName != null;
        }
        if (exeName == null)
        {
            _dialogs.ShowInfo("No executable found", $"{quest.GameName} has no executable registered in Discord (game database and app metadata), so process spoofing won't work.", "Use Steam Quest mode or Manual mode to spoof this game.");
            StatusMessage = $"{quest.GameName} has no executable in Discord";
            return;
        }
        var displayName = game?.Name ?? quest.GameName;
        StatusMessage = $"Creating fake process for quest: {exeName}...";
        var path = _faker.CreateFakeGame(exeName);
        // Apps resolved through app metadata are invisible to the process scan, so
        // they need the IPC presence. DB-detected games keep the old behaviour.
        var ipcAppId = usedAppMetadata ? quest.ApplicationId : null;
        if (path != null && _faker.LaunchExecutable(path, out var proc, displayName, quest.Id, ipcAppId))
        {
            ActiveSpoofQuestName = quest.GameName;
            StatusMessage = $"Quest spoof active: {quest.GameName}";
            if (proc != null)
            {
                try
                {
                    proc.EnableRaisingEvents = true;
                    proc.Exited += (_, _) =>
                    {
                        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                        {
                            try
                            {
                                if (proc.ExitCode != 0 && ActiveSpoofQuestName == quest.GameName)
                                {
                                    ActiveSpoofQuestName = null;
                                    StatusMessage = "Spoof cancelled";
                                    try { Services.SteamService.DeleteTrackedManifests(); } catch { }
                                }
                                else if (ActiveSpoofQuestName == quest.GameName)
                                {
                                    // natural finish will be handled by watcher, but ensure status cleared if watcher missed
                                }
                            }
                            catch { }
                        });
                    };
                }
                catch { }
            }
        }
        else StatusMessage = $"Failed to launch spoof for: {quest.GameName}";
    }

    [RelayCommand]
    private Task ToggleCompletedAsync(QuestItem? quest)
    {
        if (quest == null) return Task.CompletedTask;
        var newValue = !quest.IsCompleted;
        quest.IsCompleted = newValue;
        var ids = Config.LoadCompletedQuestIds();
        if (newValue) ids.Add(quest.Id); else ids.Remove(quest.Id);
        Config.SaveCompletedQuestIds(ids);

        // Smooth fade only (DataTrigger 0.32s). No Move/Refresh/Reset -> no
        // disappearance or black flash. Reorder is deferred to next
        // LoadAsync (patch with Move) if needed, not instant.
        RefreshActionButtons();
        StatusMessage = newValue ? $"Marked \"{quest.GameName}\" as completed" : $"Marked \"{quest.GameName}\" as not completed";
        return Task.CompletedTask;
    }

    private string? RequireToken()
    {
        string token;
        try { token = new Infrastructure.Settings.AppSettingsStore().Load().DiscordToken?.Trim() ?? ""; }
        catch { token = ""; }
        if (string.IsNullOrEmpty(token))
        {
            _dialogs.ShowInfo("Token required",
                "Automation needs your Discord token to report progress to your account.",
                "Paste it in Settings → Official Discord API, then use Check token.");
            StatusMessage = "Set your Discord token in Settings first.";
            return null;
        }
        return token;
    }

    private CancellationTokenSource? _singleAutoCts;
    private QuestItem? _singleAutoQuest;

    [RelayCommand]
    private async Task AutoVideoAsync(QuestItem? quest)
    {
        if (quest == null || !quest.IsVideoQuest) return;
        // Re-click a running quest to stop it.
        if (quest.IsAutomating && ReferenceEquals(_singleAutoQuest, quest))
        {
            try { _singleAutoCts?.Cancel(); } catch { }
            return;
        }
        if (quest.IsAutomating) return;
        if (!_officialOn)
        {
            _dialogs.ShowInfo("Danger zone is off",
                "Video automation lives behind the Official Discord API switch.",
                "Enable it in Settings (danger zone) after reading the warnings.");
            StatusMessage = "Enable the official API mode in Settings first.";
            return;
        }
        var token = RequireToken();
        if (token == null) return;
        if (quest.TaskSeconds <= 0)
        {
            StatusMessage = $"Unknown video length for: {quest.GameName} — watch it in Discord instead";
            return;
        }
        // One automation stream at a time — starting a single stops the bulk run.
        try { _autoCts?.Cancel(); } catch { }
        var cts = new CancellationTokenSource();
        _singleAutoCts = cts;
        _singleAutoQuest = quest;
        quest.IsAutomating = true;
        quest.AutoProgress = 0;
        RefreshActionButtons();
        try
        {
            var progress = new Progress<double>(done =>
                quest.AutoProgress = quest.TaskSeconds > 0 ? Math.Min(1, done / quest.TaskSeconds) : 0);
            var ok = await VideoQuestAutomator.RunAsync(token, quest.Id, quest.TaskType, quest.TaskSeconds, progress, cts.Token);
            if (ok)
            {
                MarkCompleted(quest);
                StatusMessage = $"Completed via automation: {quest.GameName} — claim it from the header Claim button when ready";
            }
            else StatusMessage = $"Stopped: {quest.GameName} — no progress was faked halfway";
        }
        catch (OperationCanceledException) { StatusMessage = $"Stopped: {quest.GameName}"; }
        catch (Exception ex) { StatusMessage = $"Automation failed for {quest.GameName}: {ex.Message}"; }
        finally
        {
            if (ReferenceEquals(_singleAutoCts, cts)) { _singleAutoCts = null; _singleAutoQuest = null; }
            try { cts.Dispose(); } catch { }
            quest.IsAutomating = false;
            quest.AutoProgress = 0;
            RefreshActionButtons();
        }
    }

    // Auto videos — AllowConcurrentExecutions so the same button stops the run
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task AutoAllVideosAsync()
    {
        if (IsAutoRunning)
        {
            _autoCts?.Cancel();
            StatusMessage = "Stopping video automation after the current post…";
            return;
        }
        if (!_officialOn)
        {
            StatusMessage = "Enable the official API mode in Settings first.";
            return;
        }
        var token = RequireToken();
        if (token == null) return;
        var pending = VisibleQuests().Where(q => !q.IsCompleted && q.IsVideoQuest && q.TaskSeconds > 0).ToList();
        if (pending.Count == 0) { StatusMessage = "No video quests to automate."; return; }

        // Starting the bulk run stops any single run.
        try { _singleAutoCts?.Cancel(); } catch { }
        IsAutoRunning = true;
        var cts = new CancellationTokenSource();
        _autoCts = cts;
        CanAutoVideos = true;
        AutoVideosText = $"Running 0/{pending.Count} — click to stop";
        try
        {
            for (int i = 0; i < pending.Count; i++)
            {
                var quest = pending[i];
                if (cts.Token.IsCancellationRequested) break;
                quest.IsAutomating = true;
                quest.AutoProgress = 0;
                StatusMessage = $"[{i + 1}/{pending.Count}] Auto-watching: {quest.GameName}…";
                AutoVideosText = $"Running {i + 1}/{pending.Count} — click to stop";
                var progress = new Progress<double>(done =>
                    quest.AutoProgress = quest.TaskSeconds > 0 ? Math.Min(1, done / quest.TaskSeconds) : 0);
                try
                {
                    if (await VideoQuestAutomator.RunAsync(token, quest.Id, quest.TaskType, quest.TaskSeconds, progress, cts.Token))
                    {
                        MarkCompleted(quest);
                        StatusMessage = $"[{i + 1}/{pending.Count}] Completed: {quest.GameName}";
                    }
                }
                catch (OperationCanceledException)
                {
                    StatusMessage = $"[{i + 1}/{pending.Count}] Stopped: {quest.GameName}";
                    break;
                }
                catch (Exception ex)
                {
                    StatusMessage = $"[{i + 1}/{pending.Count}] Failed: {quest.GameName} — {ex.Message}";
                    continue;
                }
                finally
                {
                    quest.IsAutomating = false;
                    quest.AutoProgress = 0;
                }
            }
        }
        finally
        {
            IsAutoRunning = false;
            if (ReferenceEquals(_autoCts, cts)) _autoCts = null;
            try { cts.Dispose(); } catch { }
            AutoVideosText = "Auto videos";
            RefreshActionButtons();
            StatusMessage = "Video automation finished — claim from the header Claim button when ready.";
            await LoadAsync();
        }
    }

    // Run All — launches every spoofable quest at once and waits for the whole set.
    // AllowConcurrentExecutions so the same button can be used to Stop while running.
    [RelayCommand(AllowConcurrentExecutions = true)]
    private async Task RunAllAsync()
    {
        if (IsRunningAll)
        {
            _runAllCts?.Cancel();
            StatusMessage = "Stopping all quests...";
            return;
        }
        var pending = VisibleQuests().Where(q => !q.IsCompleted && q.IsSpoofable).ToList();
        if (pending.Count == 0) { StatusMessage = "All quests are already completed."; return; }

        IsRunningAll = true;
        _runAllCts = new CancellationTokenSource();
        CanRunAll = true;
        RunAllText = $"Starting 0/{pending.Count} — click to stop";
        var anyCompleted = false;

        // Each timer is its own process, so every quest can count down in parallel
        // instead of waiting a full 15-minute round per quest.
        var running = new List<(QuestItem Quest, System.Diagnostics.Process Process)>();
        var failed = 0;

        try
        {
            var ct = _runAllCts.Token;

            for (int i = 0; i < pending.Count; i++)
            {
                if (ct.IsCancellationRequested) break;
                var quest = pending[i];
                RunAllText = $"Starting {running.Count + failed + 1}/{pending.Count} — click to stop";
                StatusMessage = $"[{i + 1}/{pending.Count}] Starting: {quest.GameName} ({Config.TimerDurationMinutes} min)...";

                var launched = await RunSingleAsync(quest, i);
                if (launched is { ok: true, process: not null })
                    running.Add((quest, launched.Value.process));
                else
                    failed++;
            }

            if (running.Count == 0)
            {
                StatusMessage = ct.IsCancellationRequested
                    ? "Quest run cancelled."
                    : "Could not start any quest — check the log/status for details.";
                return;
            }

            StatusMessage = $"Running {running.Count} quest(s) at the same time...";
            RunAllText = $"Running {running.Count}/{pending.Count} — click to stop";

            var finished = new HashSet<QuestItem>();
            while (!ct.IsCancellationRequested && finished.Count < running.Count)
            {
                foreach (var (quest, process) in running)
                {
                    if (finished.Contains(quest)) continue;

                    bool exited;
                    try { exited = process.HasExited; } catch { exited = true; }
                    if (!exited) continue;

                    int exitCode;
                    try { exitCode = process.ExitCode; } catch { exitCode = -1; }

                    finished.Add(quest);
                    if (exitCode == 0)
                    {
                        MarkCompleted(quest);
                        anyCompleted = true;
                        StatusMessage = $"Completed: {quest.GameName} ({finished.Count}/{running.Count})";
                    }
                    else
                    {
                        // Closing one timer window must not stop the rest of the batch.
                        StatusMessage = $"Stopped: {quest.GameName} ({finished.Count}/{running.Count})";
                    }
                }

                var active = running.Count - finished.Count;
                RunAllText = $"Running {active}/{pending.Count} — click to stop";

                if (finished.Count < running.Count)
                {
                    try { await Task.Delay(500, ct); }
                    catch (OperationCanceledException) { break; }
                }
            }

            if (ct.IsCancellationRequested)
                StatusMessage = "Stopping all quests...";
        }
        finally
        {
            // Stop anything still counting down (Stop button or an aborted launch).
            foreach (var (_, process) in running)
            {
                try { if (!process.HasExited) process.Kill(true); } catch { }
            }

            // Steam manifests stay in place while any Steam quest is still running,
            // so cleanup happens once here instead of after every quest.
            try { Services.SteamService.DeleteTrackedManifests(); } catch { }
            _steamVm.ActiveSpoofQuestName = null;

            IsRunningAll = false;
            _runAllCts?.Dispose();
            _runAllCts = null;
            RunAllText = "Run all quests";
            RefreshActionButtons();
            StatusMessage = anyCompleted
                ? "All quests finished — claim from the header Claim button when ready."
                : "Quest run finished.";
            if (anyCompleted) await LoadAsync();
        }
    }

    private async Task<(bool ok, System.Diagnostics.Process? process)?> RunSingleAsync(QuestItem quest, int stackIndex = 0)
    {
        try
        {
            var matches = _db.Games.Where(g => g.Id == quest.ApplicationId).ToList();
            if (matches.Count == 0)
            {
                var fuzzy = _db.FindBestNameMatch(quest.GameName);
                if (fuzzy != null) matches = [fuzzy];
            }
            var game = matches.FirstOrDefault();
            if (game != null && DiscordDatabase.NeedsSteamSpoof(game, out var steamAppId))
            {
                // Run All tracks this process itself and cleans manifests once at the
                // end, so the per-spoof exit handler must stay out of the way.
                var steamProcess = await _steamVm.SpoofInternalAsync(
                    new SteamGameDisplayItem { Id = steamAppId, Name = quest.GameName },
                    quest.Id, attachExitHandler: false, stackIndex: stackIndex);
                return (steamProcess != null, steamProcess);
            }
            var exeName = game != null ? DiscordDatabase.GetWin32Executable(game) : null;
            var usedAppMetadata = false;
            if (exeName == null && !string.IsNullOrEmpty(quest.ApplicationId))
            {
                exeName = (await _db.GetAppExecutablesAsync(quest.ApplicationId)).FirstOrDefault();
                usedAppMetadata = exeName != null;
            }
            if (exeName == null) return (false, null);
            var path = _faker.CreateFakeGame(exeName);
            if (path == null) return (false, null);
            var ipcAppId = usedAppMetadata ? quest.ApplicationId : null;
            if (_faker.LaunchExecutable(path, out var proc, game?.Name ?? quest.GameName, quest.Id, ipcAppId, stackIndex)) return (true, proc);
            return (false, null);
        }
        catch { return (false, null); }
    }

    private void MarkCompleted(QuestItem quest)
    {
        try { var ids = Config.LoadCompletedQuestIds(); ids.Add(quest.Id); Config.SaveCompletedQuestIds(ids); quest.IsCompleted = true; } catch { }
    }

    public void DisposeWatcher() => _watcher?.Dispose();
}
