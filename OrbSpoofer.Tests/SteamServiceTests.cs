using System.Text.Json;
using OrbSpoofer.Models;
using OrbSpoofer.Services;

namespace OrbSpoofer.Tests;

public class SteamServiceTests
{
    [Fact]
    public void GenerateAppManifest_ContainsExpectedFields()
    {
        var result = SteamService.GenerateAppManifest(
            appId: 730,
            name: "Counter-Strike 2",
            installDir: "Counter-Strike Global Offensive",
            steamPath: @"C:\Program Files (x86)\Steam",
            depotId: null);

        Assert.Contains("\"appid\"\t\t\"730\"", result);
        Assert.Contains("\"name\"\t\t\"Counter-Strike 2\"", result);
        Assert.Contains("\"installdir\"\t\t\"Counter-Strike Global Offensive\"", result);
        Assert.Contains("\"LauncherPath\"\t\t\"C:\\Program Files (x86)\\Steam\\steam.exe\"", result);
        Assert.Contains("\"InstalledDepots\"", result);
        Assert.Contains("\"StagedDepots\"", result);
    }

    [Fact]
    public void GenerateAppManifest_WithDepotId_IncludesStagedDepots()
    {
        var result = SteamService.GenerateAppManifest(
            appId: 730,
            name: "CS2",
            installDir: "cs2",
            steamPath: @"C:\Steam",
            depotId: "2347771");

        Assert.Contains("\"2347771\"", result);
        Assert.Contains("\"StagedDepots\"", result);
        Assert.Contains("\"InstalledDepots\"", result);
    }

    [Fact]
    public void GenerateAppManifest_WithoutDepotId_EmptyStagedDepots()
    {
        var result = SteamService.GenerateAppManifest(
            appId: 730,
            name: "CS2",
            installDir: "cs2",
            steamPath: @"C:\Steam");

        Assert.DoesNotContain("\"manifest\"", result);
    }

    [Fact]
    public void GenerateAppManifest_LastOwner_IsNumeric()
    {
        var result = SteamService.GenerateAppManifest(
            appId: 730,
            name: "CS2",
            installDir: "cs2",
            steamPath: @"C:\Steam");

        var match = System.Text.RegularExpressions.Regex.Match(result, "\"LastOwner\"\t\t\"(\\d+)\"");
        Assert.True(match.Success);
        Assert.False(string.IsNullOrEmpty(match.Groups[1].Value));
    }

    [Fact]
    public void GenerateAppManifest_InstalledForQuest_UsesStateFlags4()
    {
        var result = SteamService.GenerateAppManifest(
            appId: 4080220,
            name: "EA SPORTS FCT 27",
            installDir: "EA SPORTS FC 27",
            steamPath: @"C:\Steam",
            depotId: null,
            fullyInstalled: true);

        Assert.Contains("\"StateFlags\"\t\t\"4\"", result);
        Assert.DoesNotContain("1026", result);
        Assert.DoesNotContain("InstalledDepots", result);
    }

    [Fact]
    public void ParseAppInfo_UriLaunch_HasNoLaunchExecutable()
    {
        var json = JsonDocument.Parse("""
            {"data":{"4080220":{
              "common":{"name":"EA SPORTS FCT 27"},
              "config":{
                "installdir":"EA SPORTS FC 27",
                "launch":{"0":{"executable":"steam2ea://launchgame/4080220?platform=steam&theme=fc27"}}
              }
            }}}
            """).RootElement;

        var info = SteamService.ParseAppInfo(json, 4080220);

        Assert.NotNull(info);
        Assert.False(info!.HasLaunchExecutable);
        Assert.Equal("EA SPORTS FC 27", info.InstallDir);
    }

    [Fact]
    public void ParseAppInfo_RealExe_FlagsLaunchExecutable()
    {
        var json = JsonDocument.Parse("""
            {"data":{"730":{"common":{"name":"Counter-Strike 2"},"config":{
              "installdir":"Counter-Strike Global Offensive",
              "launch":{"0":{"executable":"game/bin/win64/cs2.exe"}}}}}}
            """).RootElement;

        var info = SteamService.ParseAppInfo(json, 730);

        Assert.NotNull(info);
        Assert.True(info!.HasLaunchExecutable);
        Assert.Equal("game/bin/win64/cs2.exe", info.Executable);
    }

    [Fact]
    public void ParseAppInfo_MissingConfig_DoesNotThrow()
    {
        var json = JsonDocument.Parse("""
            {"data":{"4732690":{"common":{"name":"Arknights: Endfield"},"public_only":"1"}}}
            """).RootElement;

        var info = SteamService.ParseAppInfo(json, 4732690);

        Assert.NotNull(info);
        Assert.Equal("Arknights: Endfield", info!.Name);
        // InstallDir/Executable are sanitized for Windows file system (':' -> '_')
        Assert.Equal("Arknights_ Endfield.exe", info.Executable);
    }

    [Fact]
    public void ParseAppInfo_Tokon_UsesDiscordVerifiedShippingExe()
    {
        var json = JsonDocument.Parse("""
            {"data":{"3787240":{
              "common":{"name":"MARVEL Tokon: Fighting Souls"},
              "config":{
                "installdir":"MTFS",
                "launch":{
                  "0":{"description":"Launch Game","executable":"start_protected_game.exe"},
                  "1":{"config":{"betakey":"mtfs_debuggame"},"executable":"REDSteam.exe"}
                }
              },
              "depots":{
                "228989":{"config":{"oslist":"windows"},"depotfromapp":"228980","sharedinstall":"1"},
                "3787241":{"manifests":{"public":{"size":"27397244011"}}}
              }
            }}}
            """).RootElement;

        var info = SteamService.ParseAppInfo(json, 3787240);

        Assert.NotNull(info);
        Assert.Equal("Binaries/Win64/MTFSSteam-Win64-Shipping.exe", info!.Executable);
        Assert.Equal("MTFS", info.InstallDir);
        Assert.Equal("3787241", info.DepotId);
    }

    [Fact]
    public void ParseAppInfo_Marathon_UsesVerifiedGameExe()
    {
        var json = JsonDocument.Parse("""
            {"data":{"3065800":{
              "common":{"name":"Marathon","type":"Game"},
              "config":{
                "installdir":"Marathon",
                "launch":{"0":{"config":{"oslist":"windows"},"executable":"MarathonLauncher.exe"}}
              }
            }}}
            """).RootElement;

        var info = SteamService.ParseAppInfo(json, 3065800);

        Assert.NotNull(info);
        Assert.Equal("Marathon", info!.Name);
        Assert.Equal("Marathon", info.InstallDir);
        Assert.Equal("Marathon.exe", info.Executable);
    }

    [Fact]
    public void PickBestInfo_PrefersBaseGameOverDemoSku()
    {
        // Discord lists the Server Slam demo (4254230) before the real game; the
        // quest is credited on 3065800, so the demo must never win.
        var demo = new SteamAppInfo { AppId = 4254230, Type = "Demo", Name = "Marathon Server Slam" };
        var game = new SteamAppInfo { AppId = 3065800, Type = "Game", Name = "Marathon" };

        var picked = SteamService.PickBestInfo([demo, game], "Marathon");

        Assert.NotNull(picked);
        Assert.Equal(3065800, picked!.AppId);
    }

    [Fact]
    public void PickBestInfo_NoBaseGame_FallsBackToClosestName()
    {
        var demo = new SteamAppInfo { AppId = 4254230, Type = "Demo", Name = "Marathon Server Slam" };
        var other = new SteamAppInfo { AppId = 999, Type = "Demo", Name = "Something Else" };

        var picked = SteamService.PickBestInfo([other, demo], "Marathon");

        Assert.Equal(4254230, picked!.AppId);
    }

    [Fact]
    public void PickBestInfo_Empty_ReturnsNull()
    {
        Assert.Null(SteamService.PickBestInfo([], "Marathon"));
    }

    [Fact]
    public void StripLauncherSuffix_ReplacesLauncherWithGameBinary()
    {
        Assert.Equal("Marathon.exe", SteamService.StripLauncherSuffix("MarathonLauncher.exe", "Marathon"));
        Assert.Equal("Bin/Game.exe", SteamService.StripLauncherSuffix("Bin/GameLauncher.exe", "Game"));
    }

    [Fact]
    public void StripLauncherSuffix_BareLauncher_UsesGameName()
    {
        Assert.Equal("Marathon.exe", SteamService.StripLauncherSuffix("Launcher.exe", "Marathon"));
    }

    [Fact]
    public void StripLauncherSuffix_NonLauncher_ReturnsNull()
    {
        Assert.Null(SteamService.StripLauncherSuffix("game.exe", "Game"));
        Assert.Null(SteamService.StripLauncherSuffix("", "Game"));
    }

    [Fact]
    public void GetInstallExePath_TokonShippingBinary()
    {
        var path = SteamService.GetInstallExePath(
            @"C:\Program Files (x86)\Steam",
            "MTFS",
            "Binaries/Win64/MTFSSteam-Win64-Shipping.exe");
        Assert.Equal(
            @"C:\Program Files (x86)\Steam\steamapps\common\MTFS\Binaries\Win64\MTFSSteam-Win64-Shipping.exe",
            path);
    }

    [Fact]
    public void GetInstallExePath_JoinsNestedExecutable()
    {
        var path = SteamService.GetInstallExePath(@"C:\Steam", "GameDir", "Bin/Game.exe");
        Assert.Equal(@"C:\Steam\steamapps\common\GameDir\Bin\Game.exe", path);
    }
}
