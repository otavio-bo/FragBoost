using FluentAssertions;
using FragBoost.Cs2;

namespace FragBoost.Tests.Cs2;

public class VdfTextEditorTests
{
    // Formato real do localconfig.vdf (abreviado), com outro app antes do CS2.
    private const string LocalConfig = """
        "UserLocalConfigStore"
        {
        	"Software"
        	{
        		"Valve"
        		{
        			"Steam"
        			{
        				"apps"
        				{
        					"440"
        					{
        						"LaunchOptions"		"-novid"
        						"Playtime"		"12"
        					}
        					"730"
        					{
        						"LastPlayed"		"1765700000"
        						"LaunchOptions"		"-console"
        						"cloud"
        						{
        							"last_sync_state"		"synchronized"
        						}
        					}
        				}
        			}
        		}
        	}
        	"friends"
        	{
        		"PersonaName"		"Jogador \"Teste\""
        	}
        }
        """;

    private static readonly IReadOnlyList<string> Block = Cs2Paths.LaunchOptionsBlock;

    [Fact]
    public void GetValue_ReadsTheCs2Entry_NotOtherApps() =>
        VdfTextEditor.GetValue(LocalConfig, Block, "LaunchOptions").Should().Be("-console");

    [Fact]
    public void SetValue_ChangesOnlyThatValue()
    {
        var updated = VdfTextEditor.SetValue(LocalConfig, Block, "LaunchOptions", "-console +exec autoexec");

        updated.Should().Be(LocalConfig.Replace("\"-console\"", "\"-console +exec autoexec\"", StringComparison.Ordinal));
        VdfTextEditor.GetValue(updated, ["UserLocalConfigStore", "Software", "Valve", "Steam", "apps", "440"], "LaunchOptions").Should().Be("-novid");
    }

    [Fact]
    public void SetValue_ThenRestore_GivesBackTheSameBytes()
    {
        var changed = VdfTextEditor.SetValue(LocalConfig, Block, "LaunchOptions", "-fullscreen");
        VdfTextEditor.SetValue(changed, Block, "LaunchOptions", "-console").Should().Be(LocalConfig);
    }

    [Fact]
    public void SetValue_InsertsMissingKey_AndRemoveTakesItOutAgain()
    {
        var without = VdfTextEditor.SetValue(LocalConfig, Block, "LaunchOptions", null);
        VdfTextEditor.GetValue(without, Block, "LaunchOptions").Should().BeNull();
        without.Should().Contain("\"LastPlayed\"");

        var with = VdfTextEditor.SetValue(without, Block, "LaunchOptions", "+exec autoexec");
        VdfTextEditor.GetValue(with, Block, "LaunchOptions").Should().Be("+exec autoexec");
        VdfParser.Parse(with).Should().NotBeNull("o arquivo continua válido");

        VdfTextEditor.SetValue(with, Block, "LaunchOptions", null).Should().Be(without);
    }

    [Fact]
    public void SetValue_CreatesTheCs2Block_WhenTheAccountNeverOpenedProperties()
    {
        var noCs2 = LocalConfig.Replace("\"730\"", "\"999\"", StringComparison.Ordinal);

        var updated = VdfTextEditor.SetValue(noCs2, Block, "LaunchOptions", "-console");

        VdfTextEditor.GetValue(updated, Block, "LaunchOptions").Should().Be("-console");
        VdfParser.Parse(updated).GetNode("UserLocalConfigStore")!.GetNode("Software")!.GetNode("Valve")!
            .GetNode("Steam")!.GetNode("apps")!.GetNode("999").Should().NotBeNull("os outros apps continuam lá");
    }

    [Fact]
    public void Values_WithQuotesAndBackslashes_RoundTrip()
    {
        const string value = "-w 1920 +echo \"oi\" C:\\pasta";
        var updated = VdfTextEditor.SetValue(LocalConfig, Block, "LaunchOptions", value);
        VdfTextEditor.GetValue(updated, Block, "LaunchOptions").Should().Be(value);
        VdfParser.Parse(updated).GetNode("UserLocalConfigStore")!.GetNode("friends")!.GetString("PersonaName").Should().Be("Jogador \"Teste\"");
    }

    [Fact]
    public void MissingRootBlock_Throws() =>
        FluentActions.Invoking(() => VdfTextEditor.SetValue("\"outro\" { }", Block, "LaunchOptions", "-console"))
            .Should().Throw<FormatException>();

    [Fact]
    public void DetectsConditionals() =>
        VdfTextEditor.HasConditionals("\"a\" \"b\" [$WIN32]").Should().BeTrue();
}

public class AutoexecDocumentTests
{
    [Fact]
    public void SetAndGet_KeepBindsAndComments_AndLineEndings()
    {
        var doc = new AutoexecDocument("// meu autoexec\r\nbind \"mouse4\" \"+voice\"\r\nfps_max 300\r\nrate \"786432\" // padrão\r\n");

        doc.Get("fps_max").Should().Be("300");
        doc.Get("rate").Should().Be("786432");
        doc.Get("bind").Should().Be("mouse4\" \"+voice", "binds não são editados pelo editor visual, só preservados");

        doc.Set("fps_max", "400");
        doc.Set("snd_mute_losefocus", "1");
        doc.Remove("rate");

        doc.Text.Should().Be("// meu autoexec\r\nbind \"mouse4\" \"+voice\"\r\nfps_max 400\r\nsnd_mute_losefocus 1\r\n");
    }

    [Fact]
    public void LastOccurrenceWins_LikeTheGame()
    {
        var doc = new AutoexecDocument("fps_max 200\nfps_max 0\n");
        doc.Get("fps_max").Should().Be("0");
        doc.Set("fps_max", "300");
        doc.Text.Should().Be("fps_max 200\nfps_max 300\n");
    }

    [Fact]
    public void EmptyFile_GetsNewLines() =>
        new AutoexecDocument(null).Also(d => d.Set("volume", "0.3")).Text.Should().Be("volume 0.3\n");
}

public class LaunchOptionsLineTests
{
    [Fact]
    public void Parses_OptionsWithArguments()
    {
        var line = new LaunchOptionsLine("-console  +exec autoexec.cfg -w 1920 -h 1080");
        line.Options.Should().HaveCount(4);
        line.Has("+exec", "autoexec").Should().BeTrue("autoexec e autoexec.cfg são o mesmo arquivo");
        line.Has("-w").Should().BeTrue();
        line.Text.Should().Be("-console +exec autoexec.cfg -w 1920 -h 1080");
    }

    [Fact]
    public void AddAndRemove()
    {
        var line = new LaunchOptionsLine("-console");
        line.Add("+exec", "autoexec");
        line.Add("+exec", "autoexec");
        line.Text.Should().Be("-console +exec autoexec");
        line.Remove("-console");
        line.Text.Should().Be("+exec autoexec");
    }

    [Theory]
    [InlineData("-insecure")]
    [InlineData("-console -allow_third_party_software")]
    [InlineData("-INSECURE")]
    public void BlocksOptionsForbiddenBySecurityRules(string text) =>
        new LaunchOptionsLine(text).Problems().Should().NotBeEmpty();

    [Fact]
    public void KnownOptions_NeverIncludeForbiddenOnes() =>
        LaunchOptionsLine.Known.Should().NotContain(o => LaunchOptionsLine.Blocked.ContainsKey(o.Name));
}

public class VideoPresetsTests
{
    private const string VideoFile = """
        "video.cfg"
        {
        	"Version"		"16"
        	"setting.defaultres"		"1920"
        	"setting.defaultresheight"		"1080"
        	"setting.msaa_samples"		"4"
        	"setting.videocfg_shadow_quality"		"2"
        	"setting.r_low_latency"		"1"
        }
        """;

    [Fact]
    public void Apply_ChangesOnlyExistingKeys_AndKeepsResolution()
    {
        var preset = VideoPresets.All.Single(p => p.Id == "fps");

        var (text, changes) = VideoPresets.Apply(VideoFile, preset);

        changes.Select(c => (c.Key, c.From, c.To)).Should().BeEquivalentTo(new[]
        {
            ("setting.msaa_samples", "4", "0"),
            ("setting.videocfg_shadow_quality", "2", "0"),
        });
        text.Should().Contain("\"setting.defaultres\"\t\t\"1920\"");
        text.Should().NotContain("videocfg_texture_detail", "chaves que o arquivo não tem não são inventadas");
        changes.Should().OnlyContain(c => c.Label != c.Key);
    }

    [Fact]
    public void Apply_SamePresetTwice_ChangesNothing()
    {
        var preset = VideoPresets.All.Single(p => p.Id == "competitivo");
        var once = VideoPresets.Apply(VideoFile, preset).Text;
        VideoPresets.Apply(once, preset).Changes.Should().BeEmpty();
    }

    [Fact]
    public void AllPresets_UseOnlyKnownKeys() =>
        VideoPresets.All.SelectMany(p => p.Settings.Keys).Should().OnlyContain(k => VideoPresets.Labels.ContainsKey(k));
}

public sealed class SteamAccountsTests : IDisposable
{
    private readonly string _steam = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_steam, recursive: true);

    [Fact]
    public void ReadsNames_AndPutsMostRecentFirst()
    {
        Directory.CreateDirectory(Path.Combine(_steam, "config"));
        File.WriteAllText(Path.Combine(_steam, "config", "loginusers.vdf"), """
            "users"
            {
            	"76561198083722517" { "AccountName" "conta1" "PersonaName" "Fulano" "MostRecent" "1" }
            }
            """);

        var accounts = SteamAccounts.Read(_steam, ["123", "123456789"]);

        accounts[0].Should().Be(new SteamAccount("123456789", "Fulano", true));
        accounts[0].DisplayName.Should().Be("Fulano (123456789)");
        accounts[1].DisplayName.Should().Be("Conta 123");
    }
}

internal static class TestExtensions
{
    public static T Also<T>(this T value, Action<T> action)
    {
        action(value);
        return value;
    }
}
