using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using OrbSpoofer.Exceptions;
using OrbSpoofer.Models;

namespace OrbSpoofer.Services;

public class DiscordDatabase
{
    public List<DiscordGame> Games { get; } = [];
    public string? Source { get; private set; }
    public int? CacheAgeDays { get; private set; }

    private static readonly string[] SkipExePatterns =
        ["_be.exe", "_eac.exe", "launcher", "unins", "crash", "report", "update", "setup", "install"];

    private static readonly string CachePath =
        Path.Combine(Config.AppDataPath, Config.DbCacheFile);

    public async Task LoadAsync(Action<string>? statusCallback = null)
    {
        Games.Clear();
        CacheAgeDays = null;

        statusCallback?.Invoke("Connecting to Discord API...");
        var json = await FetchJsonFromUrlAsync(Config.DiscordApiUrl, Config.DiscordHeaders, statusCallback);
        if (json != null)
        {
            ParseGames(json.Value);
            Source = "Discord Official API";
            SaveCache(json.Value);
            statusCallback?.Invoke($"Loaded {Games.Count} games from Discord API");
            return;
        }

        statusCallback?.Invoke("Discord API unavailable, using GitHub backup...");
        json = await FetchJsonFromUrlAsync(Config.GitHubBackupUrl, null, statusCallback);
        if (json != null)
        {
            ParseGames(json.Value);
            Source = "GitHub Backup";
            SaveCache(json.Value);
            statusCallback?.Invoke($"Loaded {Games.Count} games from GitHub");
            return;
        }

        statusCallback?.Invoke(" APIs unavailable, trying local cache...");
        if (LoadFromCache())
            return;

        throw new DatabaseLoadError("Could not load games database from any source.");
    }

    private static async Task<JsonElement?> FetchJsonFromUrlAsync(
        string url, Dictionary<string, string>? headers, Action<string>? statusCallback)
    {
        try
        {
            return await NetworkHelper.FetchJsonAsync(url, headers: headers);
        }
        catch (NetworkError)
        {
            statusCallback?.Invoke($"Failed to fetch from {url}");
            return null;
        }
    }

    private void SaveCache(JsonElement json)
    {
        try { Infrastructure.Cache.CacheStore.Save(CachePath, json.GetRawText()); }
        catch (Exception ex) { Debug.WriteLine($"Failed to save DB cache: {ex.Message}"); }
    }

    private bool LoadFromCache()
    {
        try
        {
            // Fresh copy first; expired copy as last resort (preservation over
            // freshness — an old game→exe mapping still spoofs fine).
            if (TryParseCache(Config.MaxCacheAgeDays)) return true;
            return TryParseCache(int.MaxValue);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"Failed to load DB cache: {ex.Message}");
            return false;
        }
    }

    private bool TryParseCache(int maxAgeDays)
    {
        if (!Infrastructure.Cache.CacheStore.TryLoad<string>(CachePath, maxAgeDays, out var rawJson) || rawJson == null)
            return false;
        var json = JsonSerializer.Deserialize<JsonElement>(rawJson);
        ParseGames(json);
        Source = "Local Cache";
        CacheAgeDays = (int)(DateTime.Now - File.GetLastWriteTime(CachePath)).TotalDays;
        return true;
    }

    private void ParseGames(JsonElement json)
    {
        Games.Clear();
        _executableOwnerCounts = null;
        if (json.ValueKind != JsonValueKind.Array) return;

        foreach (var item in json.EnumerateArray())
        {
            var game = new DiscordGame
            {
                Id = item.TryGetProperty("id", out var id) ? id.GetString() ?? "" : "",
                Name = item.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "",
                IconHash = item.TryGetProperty("icon", out var icon) ? icon.GetString() : null,
            };

            if (item.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Array)
            {
                foreach (var alias in aliases.EnumerateArray())
                    game.Aliases.Add(alias.GetString() ?? "");
            }

            if (item.TryGetProperty("executables", out var execs) && execs.ValueKind == JsonValueKind.Array)
            {
                foreach (var exe in execs.EnumerateArray())
                {
                    game.Executables.Add(new DiscordExecutable
                    {
                        Os = exe.TryGetProperty("os", out var os) ? os.GetString() ?? "" : "",
                        Name = exe.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "",
                    });
                }
            }

            if (item.TryGetProperty("third_party_skus", out var skus) && skus.ValueKind == JsonValueKind.Array)
            {
                foreach (var sku in skus.EnumerateArray())
                {
                    var dist = sku.TryGetProperty("distributor", out var d) ? d.GetString() : null;
                    if (!string.Equals(dist, "steam", StringComparison.OrdinalIgnoreCase))
                        continue;
                    if (sku.TryGetProperty("id", out var steamId) &&
                        int.TryParse(steamId.GetString(), out var parsed) &&
                        !game.SteamAppIds.Contains(parsed))
                        game.SteamAppIds.Add(parsed);
                }
                // Keep the first SKU for the existing single-id call sites; quest
                // spoofs later choose the base "Game" entry among all of them.
                game.SteamAppId = game.SteamAppIds.Count > 0 ? game.SteamAppIds[0] : null;
            }

            Games.Add(game);
        }
    }

    public List<DiscordGame> SearchGames(string query)
    {
        var queryLower = query.ToLowerInvariant();
        var exact = new Dictionary<string, DiscordGame>();
        var partial = new Dictionary<string, DiscordGame>();

        foreach (var game in Games)
        {
            var nameLower = game.NameLower;
            var aliasLower = game.AliasesLower;

            if (queryLower == nameLower || aliasLower.Contains(queryLower))
                exact.TryAdd(game.Id, game);
            else if (nameLower.Contains(queryLower) || aliasLower.Any(a => a.Contains(queryLower)))
                partial.TryAdd(game.Id, game);
        }

        var results = exact.Values.ToList();
        results.AddRange(partial.Values.Where(g => !exact.ContainsKey(g.Id)));
        return results.Take(Config.MaxSearchResults).ToList();
    }

    public static List<string> FilterWin32Exes(DiscordGame game, bool skipPatterns = true)
    {
        var result = new List<string>();
        var seen = new HashSet<string>();

        foreach (var exe in game.Executables)
        {
            if (exe.Os != "win32") continue;
            var name = exe.Name;
            if (name.StartsWith('>'))
                name = name[1..];
            name = name.Replace('\\', '/');

            if (string.IsNullOrEmpty(name) || !seen.Add(name)) continue;
            if (skipPatterns && SkipExePatterns.Any(p => name.Contains(p, StringComparison.OrdinalIgnoreCase)))
                continue;

            result.Add(name);
        }

        return result;
    }

    public static string? GetWin32Executable(DiscordGame game)
    {
        var candidates = FilterWin32Exes(game, skipPatterns: true);
        return candidates.Count > 0 ? candidates[0] : null;
    }

    private Dictionary<string, int>? _executableOwnerCounts;

    /// <summary>Executable to launch for a spoof. Discord maps a running process to a
    /// game by its executable name, and several detectable apps can share one name
    /// (EXODUS ships <c>exodus-win64-shipping.exe</c>, which is also Zombieville USA 3D's
    /// <c>win64/exodus-win64-shipping.exe</c>) — launching the shared name credits the
    /// wrong game. Prefers the candidate with the fewest owners; falls back to the
    /// first when every candidate is shared.</summary>
    public string? GetSpoofExecutable(DiscordGame game)
    {
        var candidates = FilterWin32Exes(game, skipPatterns: true);
        if (candidates.Count <= 1) return candidates.FirstOrDefault();

        var owners = GetExecutableOwnerCounts();
        return candidates
            .OrderBy(c => owners.GetValueOrDefault(Path.GetFileName(c), 0))
            .First();
    }

    private Dictionary<string, int> GetExecutableOwnerCounts()
    {
        if (_executableOwnerCounts != null) return _executableOwnerCounts;

        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var game in Games)
        {
            foreach (var exe in FilterWin32Exes(game, skipPatterns: false))
            {
                var name = Path.GetFileName(exe);
                if (string.IsNullOrEmpty(name)) continue;
                counts[name] = counts.GetValueOrDefault(name) + 1;
            }
        }

        _executableOwnerCounts = counts;
        return counts;
    }

    private readonly Dictionary<string, List<string>> _appExecutableCache = [];

    /// <summary>Public app metadata endpoint (no auth).</summary>
    public static string BuildAppRpcUrl(string appId) =>
        $"{Config.DiscordApiBase}/applications/{appId}/rpc";

    /// <summary>win32 executable names from an app metadata payload. Launchers go last.</summary>
    public static List<string> ParseWin32Executables(JsonElement json)
    {
        var primary = new List<string>();
        var launchers = new List<string>();
        var seen = new HashSet<string>();

        if (json.ValueKind != JsonValueKind.Object ||
            !json.TryGetProperty("executables", out var exes) ||
            exes.ValueKind != JsonValueKind.Array)
            return primary;

        foreach (var exe in exes.EnumerateArray())
        {
            if (exe.ValueKind != JsonValueKind.Object) continue;
            var os = exe.TryGetProperty("os", out var osProp) ? osProp.GetString() : null;
            if (!string.Equals(os, "win32", StringComparison.OrdinalIgnoreCase)) continue;
            var name = exe.TryGetProperty("name", out var nameProp) ? nameProp.GetString() : null;
            if (string.IsNullOrWhiteSpace(name)) continue;

            name = name!.Replace('\\', '/').TrimStart('/');
            if (!seen.Add(name)) continue;

            var isLauncher = exe.TryGetProperty("is_launcher", out var l) && l.ValueKind == JsonValueKind.True;
            (isLauncher ? launchers : primary).Add(name);
        }

        primary.AddRange(launchers);
        return primary;
    }

    /// <summary>Executables for an app missing from the detectable list (e.g. browser
    /// quests). Cached per app id; returns an empty list on failure.</summary>
    public async Task<List<string>> GetAppExecutablesAsync(string appId)
    {
        if (string.IsNullOrWhiteSpace(appId)) return [];
        if (_appExecutableCache.TryGetValue(appId, out var cached)) return cached;

        var result = new List<string>();
        try
        {
            var json = await NetworkHelper.FetchJsonAsync(BuildAppRpcUrl(appId), Config.DiscordHeaders);
            result = ParseWin32Executables(json);
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"App executable lookup failed for {appId}: {ex.Message}");
        }

        _appExecutableCache[appId] = result;
        return result;
    }

    public DiscordGame? FindBySteamAppId(int steamAppId) =>
        Games.FirstOrDefault(g => g.SteamAppId == steamAppId || g.SteamAppIds.Contains(steamAppId));

    /// <summary>Resolves the detectable game behind a quest: exact application id
    /// first, then a whole-word name match (see <see cref="FindBestNameMatch"/>).</summary>
    public DiscordGame? FindForQuest(string? applicationId, string gameName)
    {
        if (!string.IsNullOrEmpty(applicationId))
        {
            var byId = Games.FirstOrDefault(g => g.Id == applicationId);
            if (byId != null) return byId;
        }
        return FindBestNameMatch(gameName);
    }

    /// <summary>Name-only fallback for quests whose application id is not in the
    /// detectable list. Only whole-word phrases match, so generic short entries
    /// ("Test") can no longer hijack a title that merely contains those letters
    /// ("the la<u>test</u> Firefox Browser"). The closest name length wins (and the
    /// earliest match on ties), which keeps the real title ("Firefox") over a
    /// shorter generic one.</summary>
    public DiscordGame? FindBestNameMatch(string gameName)
    {
        var target = NormalizeGameName(gameName);
        if (target.Length < 3) return null;

        DiscordGame? best = null;
        var bestDistance = int.MaxValue;
        var bestPosition = int.MaxValue;

        foreach (var game in Games)
        {
            var name = NormalizeGameName(game.Name);
            if (name.Length < 3) continue;

            var forward = IndexOfWholePhrase(target, name);
            var backward = forward < 0 ? IndexOfWholePhrase(name, target) : -1;
            if (forward < 0 && backward < 0) continue;

            var position = forward >= 0 ? forward : 0;
            var distance = Math.Abs(name.Length - target.Length);
            if (distance > bestDistance) continue;
            if (distance == bestDistance && position >= bestPosition) continue;

            bestDistance = distance;
            bestPosition = position;
            best = game;
        }

        return best;
    }

    /// <summary>Index of <paramref name="phrase"/> in <paramref name="text"/> when it
    /// is delimited by non-alphanumerics (so "test" does not match inside "latest").</summary>
    private static int IndexOfWholePhrase(string text, string phrase)
    {
        var index = 0;
        while (index <= text.Length - phrase.Length)
        {
            index = text.IndexOf(phrase, index, StringComparison.Ordinal);
            if (index < 0) return -1;
            var end = index + phrase.Length;
            var startsClean = index == 0 || !char.IsLetterOrDigit(text[index - 1]);
            var endsClean = end == text.Length || !char.IsLetterOrDigit(text[end]);
            if (startsClean && endsClean) return index;
            index++;
        }
        return -1;
    }

    private static readonly Regex VersionNumber =
        new(@"\d+", RegexOptions.Compiled);

    /// <summary>Derives the executable of a yearly title from the previous release in
    /// the same series, e.g. "EA Sports FC 27" -> "ea sports fc 27/fc27.exe" using
    /// FC 26's entry. Steam Quest mode needs this for games launched through an
    /// external client (EA app), where Steam only exposes a URI and Discord has no
    /// executable metadata of its own. Returns null when no sibling matches.</summary>
    public string? DeriveSeriesExecutable(string gameName)
    {
        if (string.IsNullOrWhiteSpace(gameName)) return null;

        var target = NormalizeGameName(gameName);
        var targetMatch = VersionNumber.Match(target);
        if (!targetMatch.Success) return null;
        if (!long.TryParse(targetMatch.Value, out var targetNumber)) return null;

        var template = VersionNumber.Replace(target, "#");
        string? bestExe = null;
        var bestDistance = long.MaxValue;

        foreach (var game in Games)
        {
            var name = NormalizeGameName(game.Name);
            var sourceMatch = VersionNumber.Match(name);
            if (!sourceMatch.Success) continue;
            if (VersionNumber.Replace(name, "#") != template) continue;
            if (sourceMatch.Value.Length != targetMatch.Value.Length) continue;
            if (!long.TryParse(sourceMatch.Value, out var sourceNumber)) continue;

            var exe = GetWin32Executable(game);
            if (exe == null || !exe.Contains(sourceMatch.Value, StringComparison.Ordinal)) continue;

            var distance = Math.Abs(targetNumber - sourceNumber);
            if (distance == 0 || distance >= bestDistance) continue;

            bestDistance = distance;
            bestExe = exe.Replace(sourceMatch.Value, targetMatch.Value, StringComparison.Ordinal);
        }

        return bestExe;
    }

    private static string NormalizeGameName(string name)
    {
        var cleaned = name.Replace("™", "").Replace("®", "").Replace("©", "");
        var sb = new System.Text.StringBuilder(cleaned.Length);
        var lastWasSpace = false;
        foreach (var ch in cleaned.ToLowerInvariant())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!lastWasSpace && sb.Length > 0) sb.Append(' ');
                lastWasSpace = true;
                continue;
            }
            sb.Append(ch);
            lastWasSpace = false;
        }
        return sb.ToString().Trim();
    }

    public static bool NeedsSteamSpoof(DiscordGame game, out int steamAppId)
    {
        steamAppId = game.SteamAppId ?? 0;
        return GetWin32Executable(game) == null && steamAppId > 0;
    }
}
