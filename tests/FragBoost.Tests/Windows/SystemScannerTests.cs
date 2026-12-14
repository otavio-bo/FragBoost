using FluentAssertions;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Core.Tweaks;
using FragBoost.Cs2;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Diagnostics;
using FragBoost.Windows.Display;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Input;
using FragBoost.Windows.Power;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;

namespace FragBoost.Tests.Windows;

public sealed class SystemScannerTests : IAsyncLifetime
{
    private TestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task DetectsMonitorBelowMaxHz_AndOffersFix()
    {
        var fakes = new Phase2Tweaks.Fakes();
        var scanner = CreateScanner(fakes, fakes.Displays);

        var report = await scanner.ScanAsync();

        report.Issues.Should().Contain(i =>
            i.Title == "Seu monitor suporta 165 Hz, mas está em 60 Hz"
            && i.Severity == IssueSeverity.Critico
            && i.FixTweakId == KnownTweakIds.MaxRefreshRate);
        report.Facts.TweakStates.Should().HaveCount(6);
        report.Score.Should().BeLessThan(100);
        fakes.Registry.WriteCount.Should().Be(0, "a análise nunca altera nada");
    }

    [Fact]
    public async Task SlowPart_TimesOut_AndScanStillFinishes()
    {
        var fakes = new Phase2Tweaks.Fakes();
        var scanner = new SystemScanner(
            Engine(fakes), new HangingDisplayService(), fakes.Power, fakes.Gpus, fakes.Cs2, fakes.Registry,
            TimeProvider.System, NullLogger<SystemScanner>.Instance)
        {
            PartTimeout = TimeSpan.FromMilliseconds(300),
        };

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var report = await scanner.ScanAsync();
        watch.Stop();

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(10));
        report.Facts.Displays.Should().BeEmpty();
        report.Facts.Errors.Should().Contain("Não deu tempo de ler: monitores.");
    }

    /// <summary>
    /// Critério de aceite: a análise no PC real termina em menos de 10 s. Só leitura: usa os
    /// serviços reais do Windows, mas nenhum ajuste é aplicado.
    /// </summary>
    [Fact]
    public async Task RealPc_ScanFinishesUnder10Seconds_ReadOnly()
    {
        var registry = new WindowsRegistryAccess();
        var displays = new WindowsDisplayService();
        var power = new WindowsPowerPlanService();
        var gpus = new WmiGpuAdapterInfo();
        var cs2 = new SteamLocator(registry);
        ITweak[] tweaks =
        [
            new HighPerformancePowerPlanTweak(power),
            new GameModeTweak(registry),
            new MaxRefreshRateTweak(displays),
            new Cs2GpuPreferenceTweak(registry, gpus, cs2),
            new GameDvrTweak(registry),
            new PointerPrecisionTweak(new WindowsMouseSettings()),
        ];
        var engine = new TweakEngine(tweaks, _db.Snapshots, _db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);
        var scanner = new SystemScanner(engine, displays, power, gpus, cs2, registry, TimeProvider.System, NullLogger<SystemScanner>.Instance);

        var report = await scanner.ScanAsync();

        report.Duration.Should().BeLessThan(TimeSpan.FromSeconds(10));
        report.Facts.Displays.Should().NotBeEmpty();
        report.Facts.Cpu.Should().NotBeNull();
        report.Facts.Memory!.TotalBytes.Should().BePositive();
        report.Facts.Windows!.Build.Should().BeGreaterThan(10000);
        report.Score.Should().BeInRange(0, 100);
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty("a análise não aplica nada");
    }

    private TweakEngine Engine(Phase2Tweaks.Fakes fakes) =>
        new(Phase2Tweaks.Create(fakes), _db.Snapshots, _db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);

    private SystemScanner CreateScanner(Phase2Tweaks.Fakes fakes, IDisplayService displays) =>
        new(Engine(fakes), displays, fakes.Power, fakes.Gpus, fakes.Cs2, fakes.Registry, TimeProvider.System, NullLogger<SystemScanner>.Instance);

    private sealed class HangingDisplayService : IDisplayService
    {
        public IReadOnlyList<DisplayOutput> GetDisplays()
        {
            Thread.Sleep(TimeSpan.FromSeconds(3));
            return [];
        }

        public bool SetMode(string deviceName, DisplayMode mode) => false;
    }
}
