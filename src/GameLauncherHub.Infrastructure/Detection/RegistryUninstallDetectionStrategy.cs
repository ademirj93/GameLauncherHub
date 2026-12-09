using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using GameLauncherHub.Domain.Models;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace GameLauncherHub.Infrastructure.Detection;

/// <summary>
/// Estratégia de detecção via chaves de registro do Windows (Uninstall e chaves diretas da aplicação).
/// </summary>
public class RegistryUninstallDetectionStrategy : IDetectionStrategy
{
    private readonly ILogger<RegistryUninstallDetectionStrategy>? _logger;

    public string StrategyName => "WindowsRegistry";

    public RegistryUninstallDetectionStrategy(ILogger<RegistryUninstallDetectionStrategy>? logger = null)
    {
        _logger = logger;
    }

    public Task<StrategyDetectionResult> DetectAsync(LauncherPlatform platform, CancellationToken cancellationToken = default)
    {
        if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
        {
            return Task.FromResult(StrategyDetectionResult.Failed(StrategyName, "Não suportado em ambiente não-Windows."));
        }

        try
        {
            var hives = new[] { Registry.CurrentUser, Registry.LocalMachine };

            // 1. Verificação por chaves diretas configuradas na plataforma
            foreach (var hive in hives)
            {
                foreach (var relKey in platform.Detection.RegistryPaths)
                {
                    using var key = hive.OpenSubKey(relKey);
                    if (key != null)
                    {
                        var result = TryResolveFromRegistryKey(key, platform);
                        if (result != null) return Task.FromResult(result);
                    }
                }
            }

            // 2. Varredura nas chaves de desinstalação (Uninstall 32 e 64 bits)
            var uninstallRoots = new[]
            {
                @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"
            };

            foreach (var hive in hives)
            {
                foreach (var rootPath in uninstallRoots)
                {
                    using var rootKey = hive.OpenSubKey(rootPath);
                    if (rootKey == null) continue;

                    foreach (var subKeyName in rootKey.GetSubKeyNames())
                    {
                        using var subKey = rootKey.OpenSubKey(subKeyName);
                        if (subKey == null) continue;

                        var displayName = subKey.GetValue("DisplayName") as string;
                        if (!string.IsNullOrWhiteSpace(displayName) &&
                            displayName.Contains(platform.Name, StringComparison.OrdinalIgnoreCase))
                        {
                            var result = TryResolveFromRegistryKey(subKey, platform);
                            if (result != null) return Task.FromResult(result);
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            _logger?.LogDebug(ex, "Erro ao varrer o registro do Windows para {Launcher}", platform.Name);
        }

        return Task.FromResult(StrategyDetectionResult.Failed(StrategyName, "Nenhum registro válido encontrado."));
    }

    private StrategyDetectionResult? TryResolveFromRegistryKey(RegistryKey key, LauncherPlatform platform)
    {
        var displayVersion = key.GetValue("DisplayVersion") as string;

        var directExeValues = new[]
        {
            key.GetValue("SteamExe") as string,
            key.GetValue("ExecutablePath") as string,
            key.GetValue("ExePath") as string
        };

        var installLocations = new[]
        {
            key.GetValue("InstallLocation") as string,
            key.GetValue("InstallPath") as string,
            key.GetValue("SteamPath") as string,
            key.GetValue("Path") as string,
            key.GetValue("InstallDir") as string
        };

        var displayIcon = key.GetValue("DisplayIcon") as string;
        var uninstallString = key.GetValue("UninstallString") as string;

        return ResolveFromRegistryValues(
            key.Name,
            platform,
            displayVersion,
            directExeValues,
            installLocations,
            displayIcon,
            uninstallString);
    }

    internal StrategyDetectionResult? ResolveFromRegistryValues(
        string keyName,
        LauncherPlatform platform,
        string? displayVersion,
        IEnumerable<string?> directExecutableValues,
        IEnumerable<string?> installLocationValues,
        string? displayIcon,
        string? uninstallString)
    {
        // 1. Valores de registro que apontam diretamente para o executável (ex: HKCU\SOFTWARE\Valve\Steam\SteamExe)
        foreach (var rawExe in directExecutableValues)
        {
            var normalizedExe = ExecutablePathValidator.NormalizePath(rawExe);
            if (!string.IsNullOrWhiteSpace(normalizedExe) &&
                File.Exists(normalizedExe) &&
                !ExecutablePathValidator.IsInvalidLauncherExecutable(normalizedExe, platform))
            {
                var version = displayVersion ?? GetFileVersion(normalizedExe);
                return new StrategyDetectionResult(
                    Success: true,
                    ExecutablePath: normalizedExe,
                    Version: version,
                    StrategyUsed: StrategyName,
                    Details: $"Detectado via executável direto no registro: {keyName}"
                );
            }
        }

        // 2. Diretórios de instalação (InstallLocation, InstallPath, SteamPath, Path, InstallDir)
        foreach (var rawDir in installLocationValues)
        {
            var resolvedExe = ExecutablePathValidator.TryFindKnownExecutableInDirectory(rawDir, platform);
            if (!string.IsNullOrWhiteSpace(resolvedExe))
            {
                var version = displayVersion ?? GetFileVersion(resolvedExe);
                return new StrategyDetectionResult(
                    Success: true,
                    ExecutablePath: resolvedExe,
                    Version: version,
                    StrategyUsed: StrategyName,
                    Details: $"Detectado via diretório de instalação no registro: {keyName}"
                );
            }
        }

        // 3. DisplayIcon (ex: "C:\Program Files (x86)\Steam\uninstall.exe" ou "C:\App\app.exe,0")
        var cleanIconPath = ExecutablePathValidator.ExtractExecutableFromCommandOrIcon(displayIcon);
        if (!string.IsNullOrWhiteSpace(cleanIconPath))
        {
            // Primeiro tenta localizar o executável real do launcher na mesma pasta do DisplayIcon
            // (essencial para instaladores NSIS como Steam onde DisplayIcon aponta para uninstall.exe)
            var exeInIconDir = ExecutablePathValidator.TryFindKnownExecutableInDirectory(
                Path.GetDirectoryName(cleanIconPath), platform);
            if (!string.IsNullOrWhiteSpace(exeInIconDir))
            {
                var version = displayVersion ?? GetFileVersion(exeInIconDir);
                return new StrategyDetectionResult(
                    Success: true,
                    ExecutablePath: exeInIconDir,
                    Version: version,
                    StrategyUsed: StrategyName,
                    Details: $"Detectado via pasta do DisplayIcon no registro: {keyName}"
                );
            }

            // Só aceita o próprio DisplayIcon se existir, for .exe, não for desinstalador/instalador
            // e (quando houver lista de executáveis conhecidos) corresponder a um executável conhecido
            if (File.Exists(cleanIconPath) &&
                cleanIconPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                !ExecutablePathValidator.IsInvalidLauncherExecutable(cleanIconPath, platform) &&
                (platform.Detection.KnownExecutableNames.Count == 0 ||
                 ExecutablePathValidator.IsKnownExecutable(Path.GetFileName(cleanIconPath), platform)))
            {
                var version = displayVersion ?? GetFileVersion(cleanIconPath);
                return new StrategyDetectionResult(
                    Success: true,
                    ExecutablePath: cleanIconPath,
                    Version: version,
                    StrategyUsed: StrategyName,
                    Details: $"Detectado via DisplayIcon no registro: {keyName}"
                );
            }
        }

        // 4. Fallback seguro via pasta pai do UninstallString (comum em instaladores NSIS como Steam e Hytale)
        var cleanUninstallPath = ExecutablePathValidator.ExtractExecutableFromCommandOrIcon(uninstallString);
        if (!string.IsNullOrWhiteSpace(cleanUninstallPath))
        {
            var exeInUninstallDir = ExecutablePathValidator.TryFindKnownExecutableInDirectory(
                Path.GetDirectoryName(cleanUninstallPath), platform);
            if (!string.IsNullOrWhiteSpace(exeInUninstallDir))
            {
                var version = displayVersion ?? GetFileVersion(exeInUninstallDir);
                return new StrategyDetectionResult(
                    Success: true,
                    ExecutablePath: exeInUninstallDir,
                    Version: version,
                    StrategyUsed: StrategyName,
                    Details: $"Detectado via pasta do UninstallString no registro: {keyName}"
                );
            }
        }

        return null;
    }

    private static string? GetFileVersion(string filePath)
    {
        try
        {
            var fvi = FileVersionInfo.GetVersionInfo(filePath);
            return fvi.FileVersion ?? fvi.ProductVersion;
        }
        catch
        {
            return null;
        }
    }
}

