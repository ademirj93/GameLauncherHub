using System.IO;
using GameLauncherHub.Domain.Models;

namespace GameLauncherHub.Infrastructure.Detection;

/// <summary>
/// Utilitário centralizado para normalização e validação de caminhos de executáveis de launchers.
/// Impede que binários de instalação ou desinstalação (ex: uninstall.exe, SteamSetup.exe)
/// sejam confundidos com o executável principal da plataforma.
/// </summary>
public static class ExecutablePathValidator
{
    public static string? NormalizePath(string? rawPath)
    {
        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return null;
        }

        var trimmed = rawPath.Trim().Trim('"').Trim();
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return null;
        }

        return trimmed.Replace('/', '\\');
    }

    public static string? ExtractExecutableFromCommandOrIcon(string? rawValue)
    {
        if (string.IsNullOrWhiteSpace(rawValue))
        {
            return null;
        }

        var trimmed = rawValue.Trim();

        // 1. Valor entre aspas: "C:\Program Files (x86)\Steam\uninstall.exe" /S ou "C:\App\app.exe",0
        if (trimmed.StartsWith('"'))
        {
            var closingQuote = trimmed.IndexOf('"', 1);
            if (closingQuote > 1)
            {
                return NormalizePath(trimmed.Substring(1, closingQuote - 1));
            }
        }

        // 2. Valor com índice de ícone separado por vírgula: C:\App\app.exe,0
        var beforeComma = trimmed.Split(',')[0].Trim();

        // 3. Procura primeira ocorrência de .exe para descartar argumentos sem aspas (ex: C:\App\uninstall.exe /S)
        var exeIndex = beforeComma.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        if (exeIndex > 0)
        {
            return NormalizePath(beforeComma.Substring(0, exeIndex + 4));
        }

        return NormalizePath(beforeComma);
    }

    /// <summary>
    /// Retorna true se o caminho aponta para um executável de instalador/desinstalador
    /// que NÃO deve ser tratado como o executável principal do launcher.
    /// </summary>
    public static bool IsInvalidLauncherExecutable(string? executablePath, LauncherPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(executablePath))
        {
            return true;
        }

        var fileName = Path.GetFileName(executablePath);
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return true;
        }

        // Se o nome consta explicitamente na lista de executáveis conhecidos da plataforma, é válido
        if (IsKnownExecutable(fileName, platform))
        {
            return false;
        }

        var nameWithoutExt = Path.GetFileNameWithoutExtension(fileName);
        if (string.IsNullOrWhiteSpace(nameWithoutExt))
        {
            return true;
        }

        // Bloqueia desinstaladores, instaladores, setups e utilitários do Windows Installer
        if (nameWithoutExt.StartsWith("unins", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.Contains("uninstall", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.Contains("desinstal", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.Contains("installer", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.EndsWith("setup", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.Equals("setup", StringComparison.OrdinalIgnoreCase) ||
            nameWithoutExt.Equals("msiexec", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return false;
    }

    public static bool IsKnownExecutable(string? fileName, LauncherPlatform platform)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        if (!string.IsNullOrWhiteSpace(platform.ExpectedExecutableName) &&
            string.Equals(fileName, platform.ExpectedExecutableName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return platform.Detection.KnownExecutableNames.Any(known =>
            string.Equals(fileName, known, StringComparison.OrdinalIgnoreCase));
    }

    public static string? TryFindKnownExecutableInDirectory(string? directoryPath, LauncherPlatform platform)
    {
        var normalizedDir = NormalizePath(directoryPath);
        if (string.IsNullOrWhiteSpace(normalizedDir) || !Directory.Exists(normalizedDir))
        {
            return null;
        }

        var candidates = new List<string>(platform.Detection.KnownExecutableNames);
        if (!string.IsNullOrWhiteSpace(platform.ExpectedExecutableName) &&
            !candidates.Any(c => string.Equals(c, platform.ExpectedExecutableName, StringComparison.OrdinalIgnoreCase)))
        {
            candidates.Add(platform.ExpectedExecutableName);
        }

        foreach (var exeName in candidates)
        {
            var fullPath = Path.Combine(normalizedDir, exeName);
            if (File.Exists(fullPath))
            {
                return fullPath;
            }
        }

        return null;
    }
}
