using FluentAssertions;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Tweaks;

namespace FragBoost.Tests.Core;

public class DiagnosticsAnalyzerTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 12, 0, 0, TimeSpan.Zero);
    private const long Gb = 1024L * 1024 * 1024;

    /// <summary>Um PC sem nenhum problema: tudo aplicado, 32 GB em dual channel, SSD, driver recente.</summary>
    private static SystemFacts HealthyPc() => new()
    {
        Cpu = new CpuFacts("AMD Ryzen 7 7800X3D", 8, 16, 4200),
        Gpus = [new GpuFacts("NVIDIA GeForce RTX 4070", "32.0.15.6614", Now.UtcDateTime.AddDays(-20))],
        Memory = new MemoryFacts(32 * Gb, 35,
        [
            new MemoryModuleFacts(16 * Gb, 6000, 6000, "DIMM A2"),
            new MemoryModuleFacts(16 * Gb, 6000, 6000, "DIMM B2"),
        ]),
        Displays = [new DisplayFacts(@"\\.\DISPLAY1", "Monitor Gamer", 1920, 1080, 240, 240)],
        Windows = new WindowsFacts("Windows 11 Pro", "25H2", 26200, "Alto desempenho", true, false, 4),
        Cs2Executable = @"C:\cs2.exe",
        Cs2Disk = new DiskFacts("C:", DiskKind.Ssd, true),
        TweakStates = new Dictionary<string, TweakState>
        {
            [KnownTweakIds.PowerHighPerformance] = TweakState.Aplicado,
            [KnownTweakIds.GameMode] = TweakState.Aplicado,
            [KnownTweakIds.MaxRefreshRate] = TweakState.Aplicado,
            [KnownTweakIds.Cs2GpuPreference] = TweakState.NaoSuportado,
            [KnownTweakIds.GameDvrOff] = TweakState.Aplicado,
            [KnownTweakIds.PointerPrecisionOff] = TweakState.Aplicado,
        },
    };

    [Fact]
    public void HealthyPc_Scores100_WithNoIssues()
    {
        var (score, issues) = DiagnosticsAnalyzer.Analyze(HealthyPc(), Now);
        score.Should().Be(100);
        issues.Should().BeEmpty();
    }

    [Fact]
    public void MonitorBelowMaxHz_IsCritical_WithPlainLanguageAndFix()
    {
        var facts = HealthyPc() with { Displays = [new DisplayFacts(@"\\.\DISPLAY1", "Monitor Gamer", 1920, 1080, 60, 165)] };

        var (score, issues) = DiagnosticsAnalyzer.Analyze(facts, Now);

        var issue = issues.Should().ContainSingle().Subject;
        issue.Title.Should().Be("Seu monitor suporta 165 Hz, mas está em 60 Hz");
        issue.Severity.Should().Be(IssueSeverity.Critico);
        issue.FixTweakId.Should().Be(KnownTweakIds.MaxRefreshRate);
        score.Should().Be(80);
    }

    [Fact]
    public void SeveralMonitors_NameTheOneBelowMax()
    {
        var facts = HealthyPc() with
        {
            Displays =
            [
                new DisplayFacts(@"\\.\DISPLAY1", "Monitor Gamer", 1920, 1080, 240, 240),
                new DisplayFacts(@"\\.\DISPLAY2", "Monitor Lateral", 1920, 1080, 60, 75),
            ],
        };

        DiagnosticsAnalyzer.Analyze(facts, Now).Issues.Should().ContainSingle()
            .Which.Title.Should().Be("Seu monitor (Monitor Lateral) suporta 75 Hz, mas está em 60 Hz");
    }

    [Fact]
    public void TweaksNotApplied_BecomeIssuesWithFix_AndScoreAddsPenalties()
    {
        var states = HealthyPc().TweakStates.ToDictionary(kv => kv.Key, _ => TweakState.NaoAplicado);
        var facts = HealthyPc() with { TweakStates = states };

        var (score, issues) = DiagnosticsAnalyzer.Analyze(facts, Now);

        issues.Select(i => i.FixTweakId).Should().BeEquivalentTo(new[]
        {
            KnownTweakIds.PowerHighPerformance, KnownTweakIds.GameDvrOff, KnownTweakIds.Cs2GpuPreference,
            KnownTweakIds.GameMode, KnownTweakIds.PointerPrecisionOff,
        });
        // 3 importantes (10) + 2 avisos (5); "Aplicado" no monitor não gera problema
        score.Should().Be(100 - 30 - 10);
        issues.Should().BeInDescendingOrder(i => i.Severity);
    }

    [Fact]
    public void PowerPlanUnavailable_IsOnlyInformative()
    {
        var states = new Dictionary<string, TweakState>(HealthyPc().TweakStates) { [KnownTweakIds.PowerHighPerformance] = TweakState.NaoSuportado };
        var (score, issues) = DiagnosticsAnalyzer.Analyze(HealthyPc() with { TweakStates = states }, Now);
        issues.Should().ContainSingle().Which.Severity.Should().Be(IssueSeverity.Info);
        score.Should().Be(100);
    }

    [Fact]
    public void LowRamSingleChannelAndSlowSpeed_AreFlagged_WithoutTouchingBios()
    {
        var facts = HealthyPc() with
        {
            Memory = new MemoryFacts(8 * Gb, 80, [new MemoryModuleFacts(8 * Gb, 3200, 2133, "DIMM A1")]),
        };

        var issues = DiagnosticsAnalyzer.Analyze(facts, Now).Issues;

        issues.Select(i => i.Id).Should().Contain(["ram.size", "ram.channel"]);
        issues.Should().Contain(i => i.Title.Contains("2133", StringComparison.Ordinal) && i.FixTweakId == null);
        issues.Should().OnlyContain(i => i.FixTweakId == null, "o app nunca mexe na RAM ou no BIOS");
    }

    [Fact]
    public void Cs2OnHardDrive_IsImportant()
    {
        var facts = HealthyPc() with { Cs2Disk = new DiskFacts("D:", DiskKind.Hd, false) };
        DiagnosticsAnalyzer.Analyze(facts, Now).Issues.Should().ContainSingle()
            .Which.Severity.Should().Be(IssueSeverity.Importante);
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 3060", "https://www.nvidia.com/pt-br/drivers/")]
    [InlineData("AMD Radeon RX 7600", "https://www.amd.com/pt/support/download/drivers.html")]
    public void OldDriver_LinksToOfficialSite_NeverInstalls(string gpu, string url)
    {
        var facts = HealthyPc() with { Gpus = [new GpuFacts(gpu, "1.0", Now.UtcDateTime.AddDays(-400))] };
        var issue = DiagnosticsAnalyzer.Analyze(facts, Now).Issues.Should().ContainSingle().Subject;
        issue.LinkUrl.Should().Be(url);
        issue.FixTweakId.Should().BeNull();
    }

    [Fact]
    public void ScoreNeverGoesBelowZero()
    {
        var facts = HealthyPc() with
        {
            Displays = Enumerable.Range(1, 8).Select(i => new DisplayFacts($@"\\.\DISPLAY{i}", $"M{i}", 1920, 1080, 60, 144)).ToList(),
        };
        DiagnosticsAnalyzer.Analyze(facts, Now).Score.Should().Be(0);
    }

    [Fact]
    public void MissingFacts_DoNotCrash()
    {
        var (score, issues) = DiagnosticsAnalyzer.Analyze(new SystemFacts(), Now);
        score.Should().BeInRange(0, 100);
        issues.Should().OnlyContain(i => i.Severity == IssueSeverity.Info);
    }
}
