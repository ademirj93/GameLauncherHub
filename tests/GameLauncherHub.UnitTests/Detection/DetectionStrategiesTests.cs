using System.IO;
using GameLauncherHub.Domain.Models;
using GameLauncherHub.Infrastructure.Detection;
using Xunit;

namespace GameLauncherHub.UnitTests.Detection;

public class DetectionStrategiesTests
{
    [Fact]
    public async Task ProcessDetectionStrategy_WithNoExecutableNames_ShouldFailGracefully()
    {
        var strategy = new ProcessDetectionStrategy();
        var platform = new LauncherPlatform
        {
            Id = "dummy",
            Name = "Dummy Platform",
            Description = "Test",
            OfficialWebsite = "https://example.com",
            DownloadPageUrl = "https://example.com"
        };

        var result = await strategy.DetectAsync(platform);

        Assert.False(result.Success);
        Assert.Equal("ActiveProcess", result.StrategyUsed);
    }

    [Fact]
    public async Task WindowsStorePackageDetectionStrategy_ForStandardExe_ShouldReturnFailed()
    {
        var strategy = new WindowsStorePackageDetectionStrategy();
        var platform = new LauncherPlatform
        {
            Id = "steam",
            Name = "Steam",
            Description = "Standard Exe Platform",
            OfficialWebsite = "https://store.steampowered.com",
            DownloadPageUrl = "https://store.steampowered.com",
            IsWindowsStorePackage = false
        };

        var result = await strategy.DetectAsync(platform);

        Assert.False(result.Success);
        Assert.Equal("WindowsStorePackage", result.StrategyUsed);
    }

    [Fact]
    public async Task KnownPathsDetectionStrategy_WithNonExistentPath_ShouldReturnFailed()
    {
        var strategy = new KnownPathsDetectionStrategy();
        var platform = new LauncherPlatform
        {
            Id = "fake",
            Name = "Fake Launcher",
            Description = "Testing",
            OfficialWebsite = "https://example.com",
            DownloadPageUrl = "https://example.com"
        };
        platform.Detection.DefaultInstallDirectories.Add(@"C:\NonExistentDirectory_12345");
        platform.Detection.KnownExecutableNames.Add("nonexistent.exe");

        var result = await strategy.DetectAsync(platform);

        Assert.False(result.Success);
        Assert.Equal("KnownInstallPaths", result.StrategyUsed);
    }

    [Theory]
    [InlineData(@"C:\Program Files (x86)\Steam\uninstall.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Steam\unins000.exe", true)]
    [InlineData(@"C:\Temp\SteamSetup.exe", true)]
    [InlineData(@"C:\Temp\steam_installer.exe", true)]
    [InlineData(@"C:\Temp\hytale-launcher-installer-latest.exe", true)]
    [InlineData(@"C:\Program Files (x86)\Steam\steam.exe", false)]
    [InlineData(@"C:\Program Files\Hypixel Studios\Hytale Launcher\hytale-launcher.exe", false)]
    public void ExecutablePathValidator_ShouldRejectUninstallersAndInstallers(string path, bool expectedInvalid)
    {
        var platform = new LauncherPlatform
        {
            Id = "steam",
            Name = "Steam",
            Description = "Steam",
            OfficialWebsite = "https://store.steampowered.com",
            DownloadPageUrl = "https://store.steampowered.com",
            ExpectedExecutableName = "steam.exe",
            Detection = new DetectionRules
            {
                KnownExecutableNames = new() { "steam.exe", "hytale-launcher.exe" }
            }
        };

        Assert.Equal(expectedInvalid, ExecutablePathValidator.IsInvalidLauncherExecutable(path, platform));
    }

    [Fact]
    public void RegistryStrategy_WhenDisplayIconPointsToSteamUninstallExe_ShouldResolveSteamExeInstead()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"glh_steam_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var steamExe = Path.Combine(tempDir, "steam.exe");
            var uninstallExe = Path.Combine(tempDir, "uninstall.exe");
            File.WriteAllText(steamExe, "dummy");
            File.WriteAllText(uninstallExe, "dummy");

            var platform = new LauncherPlatform
            {
                Id = "steam",
                Name = "Steam",
                Description = "Steam",
                OfficialWebsite = "https://store.steampowered.com",
                DownloadPageUrl = "https://store.steampowered.com",
                ExpectedExecutableName = "steam.exe",
                Detection = new DetectionRules
                {
                    KnownExecutableNames = new() { "steam.exe" }
                }
            };

            var strategy = new RegistryUninstallDetectionStrategy();
            var result = strategy.ResolveFromRegistryValues(
                keyName: @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam",
                platform: platform,
                displayVersion: "2.10.91.91",
                directExecutableValues: Array.Empty<string?>(),
                installLocationValues: new string?[] { null },
                displayIcon: uninstallExe,
                uninstallString: uninstallExe);

            Assert.NotNull(result);
            Assert.True(result.Success);
            Assert.Equal(steamExe, result.ExecutablePath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RegistryStrategy_WhenOnlyUninstallExeExistsInFolder_ShouldNeverReturnUninstallExe()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"glh_steam_orphan_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var uninstallExe = Path.Combine(tempDir, "uninstall.exe");
            File.WriteAllText(uninstallExe, "dummy");

            var platform = new LauncherPlatform
            {
                Id = "steam",
                Name = "Steam",
                Description = "Steam",
                OfficialWebsite = "https://store.steampowered.com",
                DownloadPageUrl = "https://store.steampowered.com",
                ExpectedExecutableName = "steam.exe",
                Detection = new DetectionRules
                {
                    KnownExecutableNames = new() { "steam.exe" }
                }
            };

            var strategy = new RegistryUninstallDetectionStrategy();
            var result = strategy.ResolveFromRegistryValues(
                keyName: @"HKLM\SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall\Steam",
                platform: platform,
                displayVersion: "2.10.91.91",
                directExecutableValues: Array.Empty<string?>(),
                installLocationValues: new string?[] { null },
                displayIcon: uninstallExe,
                uninstallString: uninstallExe);

            Assert.Null(result);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RegistryStrategy_WhenSteamUsesForwardSlashSteamExeOrInstallPath_ShouldResolveSteamExe()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"glh_steam_reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var steamExe = Path.Combine(tempDir, "steam.exe");
            File.WriteAllText(steamExe, "dummy");

            var platform = new LauncherPlatform
            {
                Id = "steam",
                Name = "Steam",
                Description = "Steam",
                OfficialWebsite = "https://store.steampowered.com",
                DownloadPageUrl = "https://store.steampowered.com",
                ExpectedExecutableName = "steam.exe",
                Detection = new DetectionRules
                {
                    KnownExecutableNames = new() { "steam.exe" }
                }
            };

            var strategy = new RegistryUninstallDetectionStrategy();
            var forwardSlashExe = steamExe.Replace('\\', '/');

            var fromSteamExe = strategy.ResolveFromRegistryValues(
                keyName: @"HKCU\SOFTWARE\Valve\Steam",
                platform: platform,
                displayVersion: null,
                directExecutableValues: new[] { forwardSlashExe },
                installLocationValues: Array.Empty<string?>(),
                displayIcon: null,
                uninstallString: null);

            Assert.NotNull(fromSteamExe);
            Assert.True(fromSteamExe.Success);
            Assert.Equal(steamExe, fromSteamExe.ExecutablePath);

            var fromInstallPath = strategy.ResolveFromRegistryValues(
                keyName: @"HKLM\SOFTWARE\WOW6432Node\Valve\Steam",
                platform: platform,
                displayVersion: null,
                directExecutableValues: Array.Empty<string?>(),
                installLocationValues: new[] { tempDir },
                displayIcon: null,
                uninstallString: null);

            Assert.NotNull(fromInstallPath);
            Assert.True(fromInstallPath.Success);
            Assert.Equal(steamExe, fromInstallPath.ExecutablePath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void RegistryStrategy_WhenHytaleUsesQuotedUninstallString_ShouldResolveHytaleLauncherExe()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), $"glh_hytale_reg_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tempDir);
        try
        {
            var hytaleExe = Path.Combine(tempDir, "hytale-launcher.exe");
            var uninstallExe = Path.Combine(tempDir, "uninstall.exe");
            File.WriteAllText(hytaleExe, "dummy");
            File.WriteAllText(uninstallExe, "dummy");

            var platform = new LauncherPlatform
            {
                Id = "hytale",
                Name = "Hytale Launcher",
                Description = "Hytale",
                OfficialWebsite = "https://hytale.com",
                DownloadPageUrl = "https://accounts.hytale.com/download",
                ExpectedExecutableName = "hytale-launcher.exe",
                Detection = new DetectionRules
                {
                    KnownExecutableNames = new() { "hytale-launcher.exe", "HytaleLauncher.exe" }
                }
            };

            var strategy = new RegistryUninstallDetectionStrategy();
            var result = strategy.ResolveFromRegistryValues(
                keyName: @"HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Hypixel StudiosHytale Launcher",
                platform: platform,
                displayVersion: "2026.12.03",
                directExecutableValues: Array.Empty<string?>(),
                installLocationValues: Array.Empty<string?>(),
                displayIcon: null,
                uninstallString: $"\"{uninstallExe}\" /S");

            Assert.NotNull(result);
            Assert.True(result.Success);
            Assert.Equal(hytaleExe, result.ExecutablePath);
        }
        finally
        {
            Directory.Delete(tempDir, recursive: true);
        }
    }
}

