using FragBoost.Core.Cs2;
using FragBoost.Windows.Registry;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace FragBoost.Cs2;

/// <summary>
/// Acha a Steam pelo registro e o CS2 pelas bibliotecas listadas em libraryfolders.vdf
/// (inclusive bibliotecas fora do disco C:). Só lê arquivos; nunca altera nada da Steam ou do jogo.
/// </summary>
public sealed class SteamLocator(IRegistryAccess registry, ILogger<SteamLocator>? logger = null) : ICs2Locator
{
    public const string Cs2AppId = "730";
    private const string DefaultInstallDir = "Counter-Strike Global Offensive";

    private readonly ILogger _logger = logger ?? NullLogger<SteamLocator>.Instance;

    /// <summary>Pasta da Steam, ou <c>null</c> se a Steam não estiver instalada.</summary>
    public string? FindSteamPath()
    {
        var candidates = new[]
        {
            registry.GetValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath")?.Data as string,
            registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")?.Data as string,
            registry.GetValue(RegistryHive.LocalMachine, @"SOFTWARE\Valve\Steam", "InstallPath")?.Data as string,
        };

        return candidates
            .Where(p => !string.IsNullOrWhiteSpace(p))
            .Select(p => Path.GetFullPath(p!.Replace('/', Path.DirectorySeparatorChar)))
            .FirstOrDefault(Directory.Exists);
    }

    /// <summary>Todas as bibliotecas da Steam (a pasta da Steam e as extras).</summary>
    public IReadOnlyList<string> FindLibraries(string steamPath)
    {
        var libraries = new List<string> { steamPath };
        var file = Path.Combine(steamPath, "steamapps", "libraryfolders.vdf");
        if (!File.Exists(file))
        {
            return libraries;
        }

        try
        {
            var root = VdfParser.ParseFile(file).GetNode("libraryfolders");
            foreach (var (_, folder) in root?.Children ?? [])
            {
                if (folder.GetString("path") is { Length: > 0 } path)
                {
                    libraries.Add(Path.GetFullPath(path));
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Não foi possível ler {File}", file);
        }

        return libraries.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    public Cs2Installation? Locate()
    {
        var steam = FindSteamPath();
        if (steam is null)
        {
            return null;
        }

        foreach (var library in FindLibraries(steam))
        {
            var installDir = ReadInstallDir(library) ?? DefaultInstallDir;
            var gameDir = Path.Combine(library, "steamapps", "common", installDir);
            var exe = Path.Combine(gameDir, "game", "bin", "win64", "cs2.exe");
            if (File.Exists(exe))
            {
                return new Cs2Installation(steam, library, gameDir, exe, FindAccounts(steam));
            }
        }

        return null;
    }

    private string? ReadInstallDir(string library)
    {
        var manifest = Path.Combine(library, "steamapps", $"appmanifest_{Cs2AppId}.acf");
        if (!File.Exists(manifest))
        {
            return null;
        }

        try
        {
            return VdfParser.ParseFile(manifest).GetNode("AppState")?.GetString("installdir");
        }
        catch (Exception ex) when (ex is FormatException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Não foi possível ler {File}", manifest);
            return null;
        }
    }

    private static IReadOnlyList<string> FindAccounts(string steam)
    {
        var userdata = Path.Combine(steam, "userdata");
        if (!Directory.Exists(userdata))
        {
            return [];
        }

        return Directory.EnumerateDirectories(userdata)
            .Select(Path.GetFileName)
            .Where(name => name is not null && name != "0" && name.All(char.IsAsciiDigit))
            .Select(name => name!)
            .ToList();
    }
}
