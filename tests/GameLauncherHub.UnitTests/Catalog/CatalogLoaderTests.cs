using GameLauncherHub.Domain.Enums;
using GameLauncherHub.Infrastructure.Catalog;
using Xunit;

namespace GameLauncherHub.UnitTests.Catalog;

public class CatalogLoaderTests
{
    private readonly CatalogService _catalogService = new();

    [Fact]
    public async Task Catalog_ShouldContainOfficialPlatformsAndEmulators()
    {
        var catalog = await _catalogService.GetCatalogAsync();

        Assert.NotNull(catalog);
        Assert.True(catalog.Count >= 33);

        var expectedIds = new[]
        {
            "steam", "epic", "amazon", "battlenet", "ubisoft",
            "ea", "heroic", "gog", "playnite", "xbox", "recomplauncher", "hytale",
            "cemu", "dolphin", "snes9x", "ppsspp", "vbam", "project64",
            "vita3k", "ymir", "flycast", "redream", "kegafusion",
            "citron", "eden", "retroarch", "retrobat",
            "duckstation", "rpcs3", "pcsx2", "xenia", "xemu", "shadps4"
        };

        foreach (var id in expectedIds)
        {
            Assert.Contains(catalog, p => p.Id == id);
        }

        // Citra e Sudachi removidos do catálogo padrão
        Assert.DoesNotContain(catalog, p => p.Id == "citra");
        Assert.DoesNotContain(catalog, p => p.Id == "sudachi");

        // Lutris não deve estar presente no catálogo do Windows
        Assert.DoesNotContain(catalog, p => p.Id == "lutris");
    }

    [Fact]
    public void Catalog_ShouldHaveRichDetectionRulesLoaded()
    {
        var steam = _catalogService.GetById("steam");
        Assert.NotNull(steam);
        Assert.Contains("steam.exe", steam.Detection.KnownExecutableNames);
        Assert.Contains("steam", steam.Detection.ProtocolSchemes);
        Assert.NotEmpty(steam.Detection.RegistryPaths);

        var epic = _catalogService.GetById("epic");
        Assert.NotNull(epic);
        Assert.Contains("EpicGamesLauncher.exe", epic.Detection.KnownExecutableNames);
        Assert.Contains("com.epicgames.launcher", epic.Detection.ProtocolSchemes);

        var xbox = _catalogService.GetById("xbox");
        Assert.NotNull(xbox);
        Assert.True(xbox.IsWindowsStorePackage);
        Assert.Equal("Microsoft.GamingApp_8wekyb3d8bbwe", xbox.PackageFamilyName);

        var hytale = _catalogService.GetById("hytale");
        Assert.NotNull(hytale);
        Assert.Equal("Hytale Launcher", hytale.Name);
        Assert.Contains("hytale-launcher.exe", hytale.Detection.KnownExecutableNames);
        Assert.Equal("https://launcher.hytale.com/builds/release/windows/amd64/hytale-launcher-installer-latest.exe", hytale.InstallerDirectUrl);
        Assert.NotEmpty(hytale.Detection.RegistryPaths);
        Assert.NotEmpty(hytale.Detection.DefaultInstallDirectories);

        var lutris = _catalogService.GetById("lutris");
        Assert.Null(lutris);
    }
}
