namespace OrbSpoofer.Models;

public class SteamSearchResult
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
    public bool IsDlc { get; set; }
}

public class SteamAppInfo
{
    public int AppId { get; set; }
    public string Name { get; set; } = "";
    /// <summary>Steam's <c>common.type</c>: Game, Demo, DLC, Beta… Base games are
    /// "Game"; Discord quests are tied to the base app, not a demo/server-slam SKU.</summary>
    public string Type { get; set; } = "";
    public string InstallDir { get; set; } = "";
    public string Executable { get; set; } = "";
    public string? DepotId { get; set; }
    /// <summary>False when Steam publishes no real .exe (games launched through the
    /// EA app ship a steam2ea:// URI instead), i.e. <see cref="Executable"/> is a guess.</summary>
    public bool HasLaunchExecutable { get; set; }
}
