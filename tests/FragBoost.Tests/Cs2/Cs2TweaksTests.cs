using System.Diagnostics;
using FluentAssertions;
using FragBoost.Core.Tweaks;
using FragBoost.Cs2;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Power;
using FragBoost.Windows.Tweaks;

namespace FragBoost.Tests.Cs2;

/// <summary>Contrato aplicar/verificar/reverter dos ajustes da Fase 3. Arquivos só em pasta temporária.</summary>
public sealed class Cs2TweaksTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    // ---- Autoexec ----

    [Fact]
    public async Task Autoexec_NewFile_IsDeletedOnRevert()
    {
        var path = Path.Combine(_dir, "cfg", "autoexec.cfg");
        var tweak = new AutoexecTweak { Pending = (path, "fps_max 300\n") };

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        File.Exists(path).Should().BeFalse("o arquivo não existia antes");
    }

    [Fact]
    public async Task Autoexec_ExistingFile_IsRestoredExactly()
    {
        var path = Path.Combine(_dir, "autoexec.cfg");
        File.WriteAllText(path, "// original\r\nbind \"mouse4\" \"+voice\"\r\n");
        var tweak = new AutoexecTweak { Pending = (path, "fps_max 300\n") };

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        File.ReadAllText(path).Should().Be("// original\r\nbind \"mouse4\" \"+voice\"\r\n");
    }

    [Fact]
    public async Task Autoexec_WithoutTarget_IsNotSupported() =>
        (await new AutoexecTweak().DetectAsync()).Should().Be(TweakState.NaoSuportado);

    // ---- Preset de vídeo ----

    [Fact]
    public async Task Video_ApplyVerifyRevert()
    {
        var path = Path.Combine(_dir, "cs2_video.txt");
        const string original = "\"video.cfg\"\n{\n\t\"setting.msaa_samples\"\t\t\"4\"\n}\n";
        File.WriteAllText(path, original);
        var preset = VideoPresets.Apply(original, VideoPresets.All[0]).Text;
        var tweak = new VideoConfigTweak(new FakeProcessControl()) { Pending = (path, preset) };

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        File.ReadAllText(path).Should().Be(original);
    }

    [Fact]
    public async Task Video_RefusesWhileCs2IsRunning()
    {
        var path = Path.Combine(_dir, "cs2_video.txt");
        File.WriteAllText(path, "a");
        var processes = new FakeProcessControl();
        processes.Add("cs2");
        var tweak = new VideoConfigTweak(processes) { Pending = (path, "b") };

        await tweak.Invoking(t => t.ApplyAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Feche o CS2*");
        File.ReadAllText(path).Should().Be("a");
    }

    // ---- Opções de inicialização ----

    private string WriteLocalConfig(string? launchOptions)
    {
        var line = launchOptions is null ? string.Empty : $"\t\t\t\t\t\t\"LaunchOptions\"\t\t\"{launchOptions}\"\n";
        var path = Path.Combine(_dir, "localconfig.vdf");
        File.WriteAllText(path, "\"UserLocalConfigStore\"\n{\n\t\"Software\"\n\t{\n\t\t\"Valve\"\n\t\t{\n\t\t\t\"Steam\"\n\t\t\t{\n\t\t\t\t\"apps\"\n\t\t\t\t{\n\t\t\t\t\t\"730\"\n\t\t\t\t\t{\n"
            + line + "\t\t\t\t\t\t\"LastPlayed\"\t\t\"1\"\n\t\t\t\t\t}\n\t\t\t\t}\n\t\t\t}\n\t\t}\n\t}\n}\n");
        return path;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("-console")]
    public async Task LaunchOptions_ApplyVerifyRevert_RestoresFileExactly(string? original)
    {
        var path = WriteLocalConfig(original);
        var before = File.ReadAllText(path);
        var tweak = new LaunchOptionsTweak(new FakeProcessControl()) { Pending = (path, "-console +exec autoexec") };

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        File.ReadAllText(path).Should().Be(before);
        File.Exists(path + ".fragboost-backup").Should().BeTrue("uma cópia do arquivo é guardada antes da primeira mudança");
        File.ReadAllText(path + ".fragboost-backup").Should().Be(before);
    }

    [Fact]
    public async Task LaunchOptions_RefusesWhileSteamIsRunning()
    {
        var path = WriteLocalConfig("-console");
        var before = File.ReadAllText(path);
        var processes = new FakeProcessControl();
        processes.Add("steam");
        var tweak = new LaunchOptionsTweak(processes) { Pending = (path, "-fullscreen") };

        await tweak.Invoking(t => t.ApplyAsync()).Should().ThrowAsync<InvalidOperationException>().WithMessage("*Feche a Steam*");
        File.ReadAllText(path).Should().Be(before);
    }
}

public class BoosterTweaksTests
{
    [Fact]
    public async Task PowerPlan_ApplyVerifyRevert()
    {
        var power = new FakePowerPlanService();
        await TweakContract.ApplyVerifyRevertAsync(new BoosterPowerPlanTweak(power) { TargetPlanId = KnownPowerPlans.HighPerformance });
        power.Active.Should().Be(KnownPowerPlans.Balanced);
    }

    [Fact]
    public async Task PowerPlan_NotSupported_WithoutTarget() =>
        (await new BoosterPowerPlanTweak(new FakePowerPlanService()).DetectAsync()).Should().Be(TweakState.NaoSuportado);

    [Fact]
    public async Task CloseApps_ApplyVerifyRevert_ReopensSameApps()
    {
        var processes = new FakeProcessControl();
        processes.Add("Discord", @"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe");
        processes.Add("OneDrive");
        var tweak = new BoosterCloseAppsTweak(processes) { Apps = ["Discord.exe", "OneDrive", "Spotify"], ReopenTimeout = TimeSpan.Zero };

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        processes.Closed.Should().BeEquivalentTo("Discord", "OneDrive");
        processes.Started.Should().Contain(@"C:\Users\x\AppData\Local\Discord\app-1.0\Discord.exe");
        processes.Started.Should().NotContain(p => p.Contains("Spotify", StringComparison.Ordinal), "o Spotify não estava aberto");
    }

    [Fact]
    public async Task CloseApps_NeverClosesProtectedProcesses()
    {
        var processes = new FakeProcessControl();
        foreach (var name in new[] { "cs2", "steam", "MsMpEng", "explorer", "FACEIT" })
        {
            processes.Add(name);
        }

        var tweak = new BoosterCloseAppsTweak(processes) { Apps = ["cs2", "steam.exe", "MsMpEng", "explorer", "FACEIT"] };

        (await tweak.DetectAsync()).Should().Be(TweakState.NaoSuportado, "sobra nada que possa ser fechado");
        processes.Closed.Should().BeEmpty();
    }

    [Fact]
    public async Task CloseApps_AppThatRefusesToClose_FailsVerification()
    {
        var processes = new FakeProcessControl();
        processes.Add("Teimoso");
        processes.RefuseToClose.Add("Teimoso");
        var tweak = new BoosterCloseAppsTweak(processes) { Apps = ["Teimoso"] };

        await tweak.ApplyAsync();
        (await tweak.VerifyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Priority_ApplyVerifyRevert()
    {
        var processes = new FakeProcessControl();
        var cs2 = processes.Add("cs2");
        await TweakContract.ApplyVerifyRevertAsync(new Cs2PriorityTweak(processes) { ProcessId = cs2.Id });
        processes.Priorities[cs2.Id].Should().Be(ProcessPriorityClass.Normal);
    }

    [Fact]
    public async Task Priority_RevertAfterGameClosed_CountsAsRestored()
    {
        var processes = new FakeProcessControl();
        var cs2 = processes.Add("cs2");
        var tweak = new Cs2PriorityTweak(processes) { ProcessId = cs2.Id };
        var original = await tweak.CaptureAsync();
        await tweak.ApplyAsync();

        processes.Exit(cs2.Id);
        await tweak.RevertAsync(original);

        (await tweak.CaptureAsync(original.Values.Keys.ToList())).Values.Should().BeEquivalentTo(original.Values);
    }

    [Fact]
    public async Task Priority_NotSupported_WhenGameIsClosed() =>
        (await new Cs2PriorityTweak(new FakeProcessControl()) { ProcessId = 999 }.DetectAsync()).Should().Be(TweakState.NaoSuportado);
}
