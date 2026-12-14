using FluentAssertions;
using FragBoost.Cs2;
using FragBoost.Tests.Fakes;
using Microsoft.Win32;

namespace FragBoost.Tests.Cs2;

public class VdfParserTests
{
    [Fact]
    public void ParsesNestedKeys_CommentsAndEscapes()
    {
        const string text = """
            // comentário
            "libraryfolders"
            {
                "0"
                {
                    "path"      "C:\\Program Files (x86)\\Steam"
                    "apps" { "730" "123" }
                }
                "1" { "path" "D:\\SteamLibrary" "label" "jogos \"rápidos\"" }
            }
            """;

        var root = VdfParser.Parse(text).GetNode("LibraryFolders")!;

        root.Keys.Should().Equal("0", "1");
        root.GetNode("0")!.GetString("path").Should().Be(@"C:\Program Files (x86)\Steam");
        root.GetNode("0")!.GetNode("apps")!.GetString("730").Should().Be("123");
        root.GetNode("1")!.GetString("label").Should().Be("jogos \"rápidos\"");
    }
}

/// <summary>Biblioteca da Steam falsa numa pasta temporária, com o CS2 fora da pasta principal.</summary>
public sealed class SteamLocatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    [Fact]
    public void FindsCs2InSecondaryLibrary_AndSteamAccounts()
    {
        var steam = Directory.CreateDirectory(Path.Combine(_root, "Steam")).FullName;
        var library = Directory.CreateDirectory(Path.Combine(_root, "Outro disco", "SteamLibrary")).FullName;
        Directory.CreateDirectory(Path.Combine(steam, "steamapps"));
        Directory.CreateDirectory(Path.Combine(library, "steamapps"));
        Directory.CreateDirectory(Path.Combine(steam, "userdata", "123456789"));
        Directory.CreateDirectory(Path.Combine(steam, "userdata", "0"));
        Directory.CreateDirectory(Path.Combine(steam, "userdata", "anonymous"));

        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), $$"""
            "libraryfolders"
            {
                "0" { "path" "{{steam.Replace("\\", "\\\\", StringComparison.Ordinal)}}" }
                "1" { "path" "{{library.Replace("\\", "\\\\", StringComparison.Ordinal)}}" }
            }
            """);
        File.WriteAllText(Path.Combine(library, "steamapps", "appmanifest_730.acf"), """
            "AppState" { "appid" "730" "installdir" "Counter-Strike Global Offensive" }
            """);

        var bin = Directory.CreateDirectory(Path.Combine(library, "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64"));
        File.WriteAllText(Path.Combine(bin.FullName, "cs2.exe"), string.Empty); // arquivo vazio de teste, nunca executado

        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath", steam.Replace('\\', '/'), RegistryValueKind.String);

        var install = new SteamLocator(registry).Locate();

        install.Should().NotBeNull();
        install!.LibraryPath.Should().Be(library);
        install.ExecutablePath.Should().Be(Path.Combine(library, "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64", "cs2.exe"));
        install.SteamAccountIds.Should().Equal("123456789");
    }

    [Fact]
    public void ReturnsNull_WhenSteamIsNotInstalled() =>
        new SteamLocator(new InMemoryRegistry()).Locate().Should().BeNull();

    [Fact]
    public void ReturnsNull_WhenCs2IsNotInAnyLibrary()
    {
        var steam = Directory.CreateDirectory(Path.Combine(_root, "Steam", "steamapps")).Parent!.FullName;
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, @"Software\Valve\Steam", "SteamPath", steam, RegistryValueKind.String);

        new SteamLocator(registry).Locate().Should().BeNull();
    }
}
