namespace OrbSpoofer.Models;

public class DiscordGame
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Aliases { get; set; } = [];
    public List<DiscordExecutable> Executables { get; set; } = [];
    public string? IconHash { get; set; }
    public int? SteamAppId { get; set; }
    /// <summary>Every Steam SKU Discord linked to this app, in payload order. A game
    /// can list its base app, a demo/beta/server-slam app and store editions; quest
    /// spoofs must pick the base one (<c>common.type = Game</c>).</summary>
    public List<int> SteamAppIds { get; set; } = [];

    public string NameLower => _nameLower ??= Name.ToLowerInvariant();
    public List<string> AliasesLower => _aliasesLower ??= Aliases.Select(a => a.ToLowerInvariant()).ToList();

    private string? _nameLower;
    private List<string>? _aliasesLower;
}

public class DiscordExecutable
{
    public string Os { get; set; } = "";
    public string Name { get; set; } = "";
}
