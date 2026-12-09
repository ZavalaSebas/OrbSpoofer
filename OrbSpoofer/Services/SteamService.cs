using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;
using OrbSpoofer.Models;
using OrbSpoofer.Exceptions;

namespace OrbSpoofer.Services;

public static class SteamService
{
    public static string? GetSteamPath()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            var value = key?.GetValue("SteamPath")?.ToString();
            if (!string.IsNullOrEmpty(value))
                return value;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to read Steam registry path: {ex.Message}");
        }

        return Directory.Exists(Config.SteamDefaultPath) ? Config.SteamDefaultPath : null;
    }

    public static string GetSteamUserId()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess");
            var value = key?.GetValue("ActiveUser");
            if (value is int intVal)
                return (intVal + Config.SteamIdOffset).ToString();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to read Steam user ID: {ex.Message}");
        }

        return Config.DefaultSteamUserId;
    }

    public static async Task<List<SteamSearchResult>> SearchGamesAsync(string query)
    {
        try
        {
            var json = await NetworkHelper.FetchJsonAsync(
                Config.SteamStoreSearchUrl,
                queryParams: new Dictionary<string, string>
                {
                    ["term"] = query,
                    ["l"] = "english",
                    ["cc"] = "US"
                });

            var results = new List<SteamSearchResult>();
            if (json.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in items.EnumerateArray())
                {
                    results.Add(new SteamSearchResult
                    {
                        Id = item.TryGetProperty("id", out var id) ? id.GetInt32() : 0,
                        Name = item.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                    });
                }
            }

            SaveSearchCache(query, results);
            return results;
        }
        catch (NetworkError)
        {
            return LoadSearchCache(query) ?? [];
        }
    }

    private static string GetSearchCachePath(string query)
    {
        var safeName = string.Concat(query.Where(c => char.IsLetterOrDigit(c) || c == ' ')).Trim();
        safeName = safeName.Replace(' ', '_');
        return Path.Combine(Config.AppDataPath, Config.SteamSearchCacheDir, $"{safeName}.json");
    }

    private static void SaveSearchCache(string query, List<SteamSearchResult> results)
    {
        try { Infrastructure.Cache.CacheStore.Save(GetSearchCachePath(query), results); }
        catch (Exception ex) { Debug.WriteLine($"Failed to save Steam search cache: {ex.Message}"); }
    }

    private static List<SteamSearchResult>? LoadSearchCache(string query)
    {
        try
        {
            if (Infrastructure.Cache.CacheStore.TryLoad<List<SteamSearchResult>>(GetSearchCachePath(query), Config.MaxCacheAgeDays, out var cached) && cached != null)
                return cached;
            // Expired copy as last resort (preservation): stale name→appid still resolves.
            if (Infrastructure.Cache.CacheStore.TryLoadAnyAge<List<SteamSearchResult>>(GetSearchCachePath(query), out var old, out _) && old != null)
                return old;
            return null;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load Steam search cache: {ex.Message}");
            return null;
        }
    }

    // Discord quests sometimes look for the real game binary (Unreal Shipping, etc.),
    // not SteamCMD's launcher entry. Tokon: Binaries/Win64/MTFSSteam-Win64-Shipping.exe
    // Marathon launches MarathonLauncher.exe, but Discord watches Marathon\Marathon.exe.
    private static readonly Dictionary<int, string> DiscordVerifiedExes = new()
    {
        [3787240] = "Binaries/Win64/MTFSSteam-Win64-Shipping.exe",
        [3065800] = "Marathon.exe",
    };

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> IsDlcCache = new();
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, string?> ParentCache = new();

    public static async Task<bool> IsDlcAsync(int appId)
    {
        if (IsDlcCache.TryGetValue(appId, out var cached)) return cached;
        try
        {
            var json = await NetworkHelper.FetchJsonAsync($"{Config.SteamCmdApiUrl}/{appId}");
            if (json.TryGetProperty("data", out var data) && data.TryGetProperty(appId.ToString(), out var appData) && appData.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                var isDlc = false;
                if (appData.TryGetProperty("common", out var common) && common.TryGetProperty("type", out var t) && t.GetString() == "DLC")
                    isDlc = true;
                IsDlcCache[appId] = isDlc;
                if (isDlc && appData.TryGetProperty("common", out var c2) && c2.TryGetProperty("parent", out var p) && p.GetString() is string ps && int.TryParse(ps, out _))
                    ParentCache[appId] = ps;
                return isDlc;
            }
        }
        catch { }
        IsDlcCache[appId] = false;
        return false;
    }

    public static async Task<SteamAppInfo?> FetchAppInfoAsync(int appId)
    {
        try
        {
            var url = $"{Config.SteamCmdApiUrl}/{appId}";
            var json = await NetworkHelper.FetchJsonAsync(url);
            return ParseAppInfo(json, appId);
        }
        catch (NetworkError)
        {
            return null;
        }
    }

    /// <summary>Fetches every Steam SKU a Discord app lists and returns the one a quest
    /// should spoof. Discord links both the base game and demo/beta/server-slam apps
    /// (Marathon: 3065800 Game + 4254230 "Server Slam" Demo); only the base app is
    /// credited. Stops early once the exact base game is found.</summary>
    public static async Task<SteamAppInfo?> FetchQuestAppInfoAsync(IEnumerable<int> candidateIds, string gameName)
    {
        var ids = candidateIds.Where(id => id > 0).Distinct().Take(6).ToList();
        if (ids.Count == 0) return null;

        var target = NormalizeSteamName(gameName);
        var infos = new List<SteamAppInfo>();
        foreach (var id in ids)
        {
            var info = await FetchAppInfoAsync(id);
            if (info == null) continue;
            infos.Add(info);
            if (IsBaseGame(info.Type) && NormalizeSteamName(info.Name) == target) break;
        }

        return PickBestInfo(infos, gameName);
    }

    /// <summary>Pure selection rule for <see cref="FetchQuestAppInfoAsync"/>:
    /// base games beat demos/betas, then the name closest to the quest title wins,
    /// then the lower app id. Exposed for tests.</summary>
    public static SteamAppInfo? PickBestInfo(IEnumerable<SteamAppInfo> infos, string gameName)
    {
        var list = infos.ToList();
        if (list.Count == 0) return null;

        var target = NormalizeSteamName(gameName);
        var baseGames = list.Where(i => IsBaseGame(i.Type)).ToList();
        var pool = baseGames.Count > 0 ? baseGames : list;

        return pool
            .OrderBy(i => NameAffinity(i.Name, target))
            .ThenBy(i => Math.Abs(NormalizeSteamName(i.Name).Length - target.Length))
            .ThenBy(i => i.AppId)
            .First();
    }

    /// <summary>0 = exact name, 1 = one name prefixes the other ("Marathon" vs
    /// "Marathon Server Slam"), 2 = whole-word match, 3 = unrelated.</summary>
    private static int NameAffinity(string? name, string target)
    {
        var normalized = NormalizeSteamName(name);
        if (normalized == target) return 0;
        if (normalized.StartsWith(target + " ", StringComparison.Ordinal) ||
            target.StartsWith(normalized + " ", StringComparison.Ordinal))
            return 1;
        if (normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(target))
            return 2;
        return 3;
    }

    private static bool IsBaseGame(string? type) =>
        string.IsNullOrWhiteSpace(type) || string.Equals(type, "Game", StringComparison.OrdinalIgnoreCase);

    private static string NormalizeSteamName(string? name) =>
        string.Join(' ', (name ?? "").ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries)).Trim();

    /// <summary>Steam often exposes only a launcher (MarathonLauncher.exe), while
    /// Discord credits the real game binary (Marathon.exe). Strips the "Launcher"
    /// suffix in the same folder; a bare Launcher.exe falls back to the game name.
    /// Returns null when the executable is not a launcher.</summary>
    public static string? StripLauncherSuffix(string executable, string? gameName)
    {
        if (string.IsNullOrWhiteSpace(executable)) return null;

        var parts = executable.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0) return null;
        var file = parts[^1];
        if (!file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return null;

        var stem = Path.GetFileNameWithoutExtension(file);
        if (!stem.EndsWith("launcher", StringComparison.OrdinalIgnoreCase)) return null;

        var stripped = stem[..^"launcher".Length].TrimEnd(' ', '-', '_');
        var candidate = stripped.Length > 0
            ? stripped + ".exe"
            : string.IsNullOrWhiteSpace(gameName) ? null : SanitizeFileName(gameName) + ".exe";

        if (candidate == null || candidate.Equals(file, StringComparison.OrdinalIgnoreCase))
            return null;

        parts[^1] = candidate;
        return string.Join("/", parts);
    }

    // Matches orbshacker steam.py: missing config is {} (not a crash), and launch
    // entries without a config block default oslist to "windows".
    public static SteamAppInfo? ParseAppInfo(JsonElement json, int appId)
    {
        if (json.ValueKind != JsonValueKind.Object ||
            !json.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object ||
            !data.TryGetProperty(appId.ToString(), out var appData) || appData.ValueKind != JsonValueKind.Object)
            return null;

        var name = $"App {appId}";
        if (appData.TryGetProperty("common", out var common) && common.ValueKind == JsonValueKind.Object &&
            common.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String)
            name = nameProp.GetString() ?? name;

        var appType = "";
        if (common.ValueKind == JsonValueKind.Object &&
            common.TryGetProperty("type", out var typeProp) && typeProp.ValueKind == JsonValueKind.String)
            appType = typeProp.GetString() ?? "";

        var hasConfig = appData.TryGetProperty("config", out var config) && config.ValueKind == JsonValueKind.Object;
        var installDir = name;
        if (hasConfig && config.TryGetProperty("installdir", out var dirProp) && dirProp.ValueKind == JsonValueKind.String)
            installDir = dirProp.GetString() ?? installDir;
        installDir = SanitizePathSegment(installDir);

        var executable = "";
        if (DiscordVerifiedExes.TryGetValue(appId, out var verifiedExe))
            executable = verifiedExe;
        else if (hasConfig && config.TryGetProperty("launch", out var launch) && launch.ValueKind == JsonValueKind.Object)
            executable = PickWindowsExe(launch);

        var hasLaunchExecutable = !string.IsNullOrEmpty(executable);
        if (!hasLaunchExecutable)
            executable = SanitizeFileName(installDir.Split('/').LastOrDefault() ?? installDir) + ".exe";
        else
            executable = string.Join("/", executable.Split('/').Select(SanitizeFileName));

        string? depotId = null;
        if (appData.TryGetProperty("depots", out var depots) && depots.ValueKind == JsonValueKind.Object)
        {
            foreach (var prop in depots.EnumerateObject())
            {
                if (!int.TryParse(prop.Name, out _) || prop.Value.ValueKind != JsonValueKind.Object)
                    continue;
                // Skip Steamworks redistributables (VC++, DirectX, etc.)
                if (prop.Value.TryGetProperty("depotfromapp", out _) ||
                    prop.Value.TryGetProperty("sharedinstall", out _))
                    continue;
                depotId = prop.Name;
                break;
            }
        }

        return new SteamAppInfo
        {
            AppId = appId,
            Type = appType,
            Name = name,
            InstallDir = installDir,
            Executable = executable,
            DepotId = depotId,
            HasLaunchExecutable = hasLaunchExecutable
        };
    }

    public static string GetInstallExePath(string steamPath, string installDir, string executable)
    {
        var relative = Path.Combine(
            installDir,
            executable.Replace('/', Path.DirectorySeparatorChar));
        return Path.Combine(steamPath, "steamapps", "common", relative);
    }

    private static string PickWindowsExe(JsonElement launch)
    {
        var entries = launch.EnumerateObject()
            .Where(p => p.Value.ValueKind == JsonValueKind.Object)
            .OrderBy(p => p.Name);

        foreach (var entry in entries)
        {
            var oslist = "windows";
            if (entry.Value.TryGetProperty("config", out var cfg) && cfg.ValueKind == JsonValueKind.Object &&
                cfg.TryGetProperty("oslist", out var os) && os.ValueKind == JsonValueKind.String)
                oslist = os.GetString() ?? "windows";

            if (!oslist.Contains("windows") && oslist.Length > 0)
                continue;

            if (!entry.Value.TryGetProperty("executable", out var e) || e.ValueKind != JsonValueKind.String)
                continue;

            var exe = (e.GetString() ?? "").Replace('\\', '/');
            if (!exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                continue;

            // Easy Anti-Cheat's launcher kills non-EAC binaries named start_protected_game.exe
            var file = Path.GetFileName(exe);
            if (file.Equals("start_protected_game.exe", StringComparison.OrdinalIgnoreCase) ||
                file.Contains("easyanticheat", StringComparison.OrdinalIgnoreCase) ||
                file.Contains("battleye", StringComparison.OrdinalIgnoreCase))
                continue;

            return exe;
        }
        return "";
    }

    private static string SanitizeFileName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "game";
        var invalid = new HashSet<char>(Path.GetInvalidFileNameChars());
        foreach (var c in new[] { ':', '*', '?', '"', '<', '>', '|', '/', '\\' }) invalid.Add(c);
        var sanitized = new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
        sanitized = sanitized.Trim().Trim('_', ' ', '.');
        return string.IsNullOrWhiteSpace(sanitized) ? "game" : sanitized;
    }

    private static string SanitizePathSegment(string segment)
    {
        var parts = segment.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        return string.Join("/", parts.Select(SanitizeFileName));
    }

    public static string GenerateAppManifest(
        int appId, string name, string installDir, string steamPath, string? depotId = null, bool fullyInstalled = false)
    {
        // Quest credit needs Steam to report the app as fully installed (StateFlags 4),
        // otherwise Discord treats it as update-pending and never starts the session.
        if (fullyInstalled)
        {
            var minimal = new System.Text.StringBuilder();
            minimal.AppendLine("\"AppState\"");
            minimal.AppendLine("{");
            minimal.AppendLine($"\t\"appid\"\t\t\"{appId}\"");
            minimal.AppendLine($"\t\"name\"\t\t\"{name}\"");
            minimal.AppendLine($"\t\"StateFlags\"\t\t\"{Config.ManifestStateInstalled}\"");
            minimal.AppendLine($"\t\"installdir\"\t\t\"{installDir}\"");
            minimal.AppendLine("}");
            return minimal.ToString();
        }

        var owner = GetSteamUserId();
        var launcher = Path.Combine(steamPath, "steam.exe").Replace("/", "\\");

        var staged = "";
        var installed = "";
        if (!string.IsNullOrEmpty(depotId))
        {
            installed =
                $"\t\t\"{depotId}\"\n" +
                "\t\t{\n" +
                "\t\t\t\"manifest\"\t\t\"0\"\n" +
                $"\t\t\t\"size\"\t\t\"{Config.ManifestOneGiB}\"\n" +
                "\t\t\t\"dlcappid\"\t\t\"0\"\n" +
                "\t\t}";
            staged = installed;
        }

        var sb = new System.Text.StringBuilder();
        sb.AppendLine("\"AppState\"");
        sb.AppendLine("{");
        sb.AppendLine($"\t\"appid\"\t\t\"{appId}\"");
        sb.AppendLine("\t\"universe\"\t\t\"1\"");
        sb.AppendLine($"\t\"LauncherPath\"\t\t\"{launcher}\"");
        sb.AppendLine($"\t\"name\"\t\t\"{name}\"");
        sb.AppendLine($"\t\"StateFlags\"\t\t\"{Config.ManifestStateFlags}\"");
        sb.AppendLine($"\t\"installdir\"\t\t\"{installDir}\"");
        sb.AppendLine("\t\"LastUpdated\"\t\t\"0\"");
        sb.AppendLine("\t\"LastPlayed\"\t\t\"0\"");
        sb.AppendLine("\t\"SizeOnDisk\"\t\t\"0\"");
        sb.AppendLine($"\t\"StagingSize\"\t\t\"{Config.ManifestOneGiB}\"");
        sb.AppendLine("\t\"buildid\"\t\t\"0\"");
        sb.AppendLine($"\t\"LastOwner\"\t\t\"{owner}\"");
        sb.AppendLine("\t\"DownloadType\"\t\t\"1\"");
        sb.AppendLine("\t\"UpdateResult\"\t\t\"4\"");
        sb.AppendLine($"\t\"BytesToDownload\"\t\t\"{Config.ManifestOneGiB}\"");
        sb.AppendLine($"\t\"BytesDownloaded\"\t\t\"{Config.ManifestPartialBytes}\"");
        sb.AppendLine($"\t\"BytesToStage\"\t\t\"{Config.ManifestOneGiB}\"");
        sb.AppendLine($"\t\"BytesStaged\"\t\t\"{Config.ManifestPartialBytes}\"");
        sb.AppendLine("\t\"TargetBuildID\"\t\t\"0\"");
        sb.AppendLine("\t\"AutoUpdateBehavior\"\t\t\"0\"");
        sb.AppendLine("\t\"AllowOtherDownloadsWhileRunning\"\t\t\"0\"");
        sb.AppendLine("\t\"ScheduledAutoUpdate\"\t\t\"0\"");
        sb.AppendLine("\t\"InstalledDepots\"");
        sb.AppendLine("\t{");
        if (!string.IsNullOrEmpty(installed))
            sb.AppendLine(installed);
        sb.AppendLine("\t}");
        sb.AppendLine("\t\"StagedDepots\"");
        sb.AppendLine("\t{");
        if (!string.IsNullOrEmpty(staged))
            sb.AppendLine(staged);
        sb.AppendLine("\t}");
        sb.AppendLine("\t\"UserConfig\"");
        sb.AppendLine("\t{");
        sb.AppendLine("\t}");
        sb.AppendLine("\t\"MountedConfig\"");
        sb.AppendLine("\t{");
        sb.AppendLine("\t}");
        sb.AppendLine("}");

        return sb.ToString();
    }

    public static bool WriteAppManifest(int appId, string name, string installDir, string steamPath, string? depotId = null, bool installed = false)
    {
        try
        {
            var content = GenerateAppManifest(appId, name, installDir, steamPath, depotId, fullyInstalled: installed);
            var acfPath = Path.Combine(steamPath, "steamapps", $"appmanifest_{appId}.acf");
            var dir = Path.GetDirectoryName(acfPath)!;
            Directory.CreateDirectory(dir);
            File.WriteAllText(acfPath, content);
            TrackCreatedManifest(appId);
            return true;
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to write app manifest: {ex.Message}");
            return false;
        }
    }

    // ==================== Created-manifests tracking ====================
    // OrbSpoofer writes fake appmanifest_*.acf files into steamapps. Track the
    // ids we created (AppData json) so app close can delete exactly ours and
    // never touch the user's real manifests.
    private static Infrastructure.Settings.CreatedManifestsStore Store => new();

    private static void TrackCreatedManifest(int appId)
    {
        try
        {
            var ids = Store.Load();
            ids.Add(appId);
            Store.Save(ids);
        }
        catch (Exception ex) { Debug.WriteLine($"TrackCreatedManifest failed: {ex.Message}"); }
    }

    private static HashSet<int> LoadTrackedManifests() => Store.Load();

    /// <summary>Deletes the fake appmanifest_*.acf files OrbSpoofer created.</summary>
    public static void DeleteTrackedManifests()
    {
        var steamPath = GetSteamPath();
        if (string.IsNullOrEmpty(steamPath)) return;

        var ids = LoadTrackedManifests();
        foreach (var id in ids)
        {
            try
            {
                var acfPath = Path.Combine(steamPath, "steamapps", $"appmanifest_{id}.acf");
                if (File.Exists(acfPath))
                    File.Delete(acfPath);
            }
            catch (Exception ex) { Debug.WriteLine($"Failed to delete manifest {id}: {ex.Message}"); }
        }

        try
        {
            // clear store file after deleting manifests (use direct delete for store path)
            var p = System.IO.Path.Combine(Config.AppDataPath, "created-manifests.json");
            if (File.Exists(p)) File.Delete(p);
        }
        catch { }
    }
}
