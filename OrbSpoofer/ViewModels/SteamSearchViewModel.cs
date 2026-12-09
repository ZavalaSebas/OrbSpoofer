using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using OrbSpoofer.Models;
using OrbSpoofer.Services;

namespace OrbSpoofer.ViewModels;

public partial class SteamSearchViewModel : ObservableObject
{
    private readonly DiscordDatabase _db;
    private readonly GameFaker _faker;
    private readonly DispatcherTimer _debounce;

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private ObservableCollection<SteamGameDisplayItem> _results = [];
    [ObservableProperty] private bool _hasNoResults = true;
    [ObservableProperty] private string _statusMessage = "";
    [ObservableProperty] private string _steamPathText = "Detecting...";

    public SteamSearchViewModel(DiscordDatabase db, GameFaker faker)
    {
        _db = db;
        _faker = faker;
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        _debounce.Tick += (_, _) => { _debounce.Stop(); _ = PerformSearchAsync(); };
    }

    public void InitializeStatus()
    {
        var p = SteamService.GetSteamPath();
        SteamPathText = p ?? "Steam not found";
    }

    partial void OnQueryChanged(string value)
    {
        _debounce.Stop();
        _debounce.Start();
    }

    [RelayCommand]
    private async Task SearchAsync() => await PerformSearchAsync();

    public async Task PerformSearchAsync()
    {
        var q = Query.Trim();
        if (string.IsNullOrEmpty(q))
        {
            Results = [];
            HasNoResults = true;
            return;
        }
        StatusMessage = $"Searching Steam for '{q}'...";
        try
        {
            var hits = await SteamService.SearchGamesAsync(q);
            var items = hits.Select(g => new SteamGameDisplayItem { Id = g.Id, Name = g.Name }).ToList();
            Results = new ObservableCollection<SteamGameDisplayItem>(items);
            HasNoResults = items.Count == 0;
            StatusMessage = items.Count > 0 ? $"Found {items.Count} results" : $"No results for '{q}'";
            if (items.Count > 0) OnSearchPerformed?.Invoke();
        }
        catch (Exception ex)
        {
            StatusMessage = $"Steam search failed: {ex.Message}";
        }
    }

    public event Action? OnSearchPerformed;

    [RelayCommand]
    private async Task SpoofAsync(SteamGameDisplayItem? item)
    {
        if (item == null) return;
        await SpoofInternalAsync(item, questId: null);
    }

    public async Task<System.Diagnostics.Process?> SpoofInternalAsync(SteamGameDisplayItem item, string? questId, bool restartApps = false, bool attachExitHandler = true, int stackIndex = 0)
    {
        try
        {
            var steamPath = SteamService.GetSteamPath();
            if (steamPath == null) { StatusMessage = "Steam installation not found"; return null; }
            StatusMessage = $"Fetching app info for {item.Name}...";
            var discordGame = _db.FindBySteamAppId(item.Id);
            // Discord links every SKU the game owns. Fetching them lets us skip demo /
            // beta / server-slam apps and spoof the base game the quest is tied to
            // (Marathon lists 3065800 Game plus 4254230 "Server Slam" Demo).
            var candidateIds = discordGame is { SteamAppIds.Count: > 0 }
                ? discordGame.SteamAppIds
                : [item.Id];
            var info = await SteamService.FetchQuestAppInfoAsync(candidateIds, item.Name);
            if (info == null) { StatusMessage = "Could not fetch app info from SteamCMD API"; return null; }
            if (info.AppId != item.Id)
                System.Diagnostics.Debug.WriteLine($"Steam quest {item.Name}: using base app {info.AppId} ({info.Type}) instead of {item.Id}");

            // Discord's own executable list is authoritative when present.
            var discordExe = discordGame != null ? DiscordDatabase.GetWin32Executable(discordGame) : null;
            if (!string.IsNullOrEmpty(discordExe))
            {
                info.Executable = discordExe;
                info.HasLaunchExecutable = true;
            }
            else if (!info.HasLaunchExecutable)
            {
                // Games launched through another client (EA app) expose a steam2ea:// URI
                // instead of an exe, so Steam's metadata only gives us a folder name guess.
                // Borrow the executable from the previous title in the series (FC 26 -> fc27.exe),
                // which is what Discord matches when the process starts.
                var derived = _db.DeriveSeriesExecutable(discordGame?.Name ?? info.Name);
                if (derived != null)
                {
                    info.Executable = Path.GetFileName(derived);
                    StatusMessage = $"Steam only exposes a launcher for {info.Name}; using {info.Executable} from the previous release...";
                }
            }
            else
            {
                // Steam's launch entry can be a launcher (MarathonLauncher.exe) while
                // Discord watches the real game binary (Marathon.exe).
                var gameExe = SteamService.StripLauncherSuffix(info.Executable, discordGame?.Name ?? info.Name);
                if (gameExe != null)
                {
                    System.Diagnostics.Debug.WriteLine($"Steam quest {item.Name}: replacing launcher {info.Executable} with {gameExe}");
                    info.Executable = gameExe;
                }
            }
            if (string.IsNullOrEmpty(info.Executable)) { StatusMessage = "No executable found for this game"; return null; }

            StatusMessage = "Generating appmanifest...";
            // Quests need Steam to report the app as installed (StateFlags 4); plain
            // Steam spoofs keep the update-pending manifest.
            var ok = SteamService.WriteAppManifest(info.AppId, info.Name, info.InstallDir, steamPath, info.DepotId, installed: questId != null);
            if (!ok) { StatusMessage = "Failed to create appmanifest"; return null; }

            var exePath = SteamService.GetInstallExePath(steamPath, info.InstallDir, info.Executable);
            StatusMessage = "Creating fake executable...";
            var path = _faker.CreateSteamFakeGame(exePath);
            var discordAppId = discordGame?.Id;

            // Discord scans Steam's library on startup: a manifest written while it is
            // already running is invisible, so the quest shows presence but never counts.
            string? restartWarning = null;
            if (questId != null && restartApps && path != null)
            {
                StatusMessage = "Restarting Steam and Discord so they pick up the appmanifest...";
                var progress = new Progress<string>(message => StatusMessage = message);
                var (steamOk, discordOk) = await AppRestarter.RestartAsync(progress);
                if (!steamOk || !discordOk)
                    restartWarning = "restart failed, the quest may stay at 0%";
            }

            System.Diagnostics.Process? launched = null;
            if (path != null && _faker.LaunchExecutable(path, out var proc, info.Name, questId, discordAppId, stackIndex))
            {
                launched = proc;
                if (questId != null) ActiveSpoofQuestName = info.Name;
                var active = questId != null ? $"Quest spoof active (Steam): {info.Name}" : $"Steam spoof active: {info.Name} — Steam mode may not work for all games, use DB mode if it doesn't detect";
                StatusMessage = restartWarning == null ? active : $"{active} ({restartWarning})";
                if (proc != null && attachExitHandler)
                {
                    try
                    {
                        proc.EnableRaisingEvents = true;
                        var capturedName = info.Name;
                        var capturedQuestId = questId;
                        proc.Exited += (_, _) =>
                        {
                            System.Windows.Application.Current?.Dispatcher.Invoke(() =>
                            {
                                try
                                {
                                    if (proc.ExitCode != 0)
                                    {
                                        if (capturedQuestId != null && ActiveSpoofQuestName == capturedName) ActiveSpoofQuestName = null;
                                        StatusMessage = capturedQuestId != null ? "Spoof cancelled" : "Steam spoof ended";
                                        try { SteamService.DeleteTrackedManifests(); } catch { }
                                    }
                                }
                                catch { }
                            });
                        };
                    }
                    catch { }
                }
            }
            else StatusMessage = $"Failed to launch Steam spoof for: {info.Name}";
            return launched;
        }
        catch (Exception ex) { StatusMessage = $"Steam spoof failed: {ex.Message}"; return null; }
    }

    public string? ActiveSpoofQuestName { get; set; }
}
