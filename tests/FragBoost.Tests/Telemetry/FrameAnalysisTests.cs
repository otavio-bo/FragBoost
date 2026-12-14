using FluentAssertions;
using FragBoost.App.Controls;
using FragBoost.Telemetry;

namespace FragBoost.Tests.Telemetry;

public class FrameAnalyzerTests
{
    // 990 quadros de 5 ms (200 FPS) e 10 travadas de 20 ms.
    private static readonly double[] Frames = [.. Enumerable.Repeat(5.0, 990), .. Enumerable.Repeat(20.0, 10)];

    [Fact]
    public void Analyze_ComputesAverageLowsAndPercentile()
    {
        var stats = FrameAnalyzer.Analyze(Frames)!;

        stats.Frames.Should().Be(1000);
        stats.DurationSeconds.Should().BeApproximately(5.15, 1e-9);
        stats.AverageFps.Should().BeApproximately(1000 * 1000 / 5150.0, 1e-9);
        stats.Low1Fps.Should().BeApproximately(50, 1e-9, "o 1% mais lento são as 10 travadas de 20 ms");
        stats.Low01Fps.Should().BeApproximately(50, 1e-9);
        stats.FrametimeP99Ms.Should().BeApproximately(5.15, 1e-9, "interpolação entre o quadro 989 (5 ms) e o 990 (20 ms)");

        var mean = Frames.Average();
        stats.FrametimeStdDevMs.Should().BeApproximately(Math.Sqrt(Frames.Sum(f => (f - mean) * (f - mean)) / Frames.Length), 1e-9);
    }

    [Fact]
    public void Analyze_IgnoresInvalidFrames_AndNeedsAMinimum()
    {
        FrameAnalyzer.Analyze(Enumerable.Repeat(5.0, FrameAnalyzer.MinimumFrames - 1)).Should().BeNull();
        FrameAnalyzer.Analyze([.. Enumerable.Repeat(5.0, 100), 0, -1, double.NaN, double.PositiveInfinity])!.Frames.Should().Be(100);
    }

    [Fact]
    public void SteadyFrames_HaveZeroVariation_AndLowsEqualAverage()
    {
        var stats = FrameAnalyzer.Analyze(Enumerable.Repeat(4.0, 500))!;
        stats.AverageFps.Should().BeApproximately(250, 1e-9);
        stats.Low1Fps.Should().BeApproximately(250, 1e-9);
        stats.FrametimeStdDevMs.Should().BeApproximately(0, 1e-9);
    }

    [Fact]
    public void Downsample_KeepsTheSpikes()
    {
        var frames = Enumerable.Repeat(5.0, 10_000).ToList();
        frames[7_777] = 80;

        var points = FrameAnalyzer.Downsample(frames, 500);

        points.Should().HaveCountLessThanOrEqualTo(500);
        points.Max(p => p.Ms).Should().Be(80, "a travada não pode sumir do gráfico");
        points[^1].Seconds.Should().BeLessThan(50);
        points.Select(p => p.Seconds).Should().BeInAscendingOrder();
    }

    [Fact]
    public void ChartScale_LoadingHitchDoesNotFlattenTheChart()
    {
        double[] frames = [.. Enumerable.Repeat(4.0, 1000), 500];
        ChartScale.Top(frames).Should().Be(8);
        ChartScale.NiceStep(3.2).Should().Be(5);
        ChartScale.NiceStep(0.7).Should().Be(1);
        ChartScale.NiceStep(12).Should().Be(20);
    }
}

public class PresentMonCsvTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    private string Write(string content)
    {
        var path = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".csv");
        File.WriteAllText(path, content);
        return path;
    }

    [Fact]
    public void ReadsVersion2_OnlyTheGame_SkippingNA()
    {
        var path = Write("""
            Application,ProcessID,SwapChainAddress,PresentRuntime,SyncInterval,PresentFlags,AllowsTearing,PresentMode,CPUStartTime,MsBetweenPresents,MsBetweenAppStart,MsCPUBusy
            cs2.exe,8012,0x1,DXGI,0,512,1,Hardware: Independent Flip,0.001,NA,NA,1.0
            cs2.exe,8012,0x1,DXGI,0,512,1,Hardware: Independent Flip,0.004,3.25,3.30,1.0
            dwm.exe,1200,0x2,DXGI,1,0,0,Composed: Flip,0.005,16.6,16.6,1.0
            CS2.EXE,8012,0x1,DXGI,0,512,1,Hardware: Independent Flip,0.008,4.5,4.4,1.0

            """);

        PresentMonCsvParser.ReadFile(path, "cs2.exe").Should().Equal(3.25, 4.5);
        PresentMonCsvParser.ReadFile(path).Should().Equal(3.25, 16.6, 4.5);
    }

    [Fact]
    public void ReadsVersion1() =>
        PresentMonCsvParser.ReadFile(Write("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents\ncs2.exe,1,0x1,DXGI,0,0,0,0.1,0.2,6.5\n"), "cs2.exe")
            .Should().Equal(6.5);

    [Fact]
    public void FallsBackToFrameTimeColumn() =>
        PresentMonCsvParser.ReadFile(Write("Application,FrameTime\ncs2.exe,7.25\n"), "cs2.exe").Should().Equal(7.25);

    [Fact]
    public void RejectsFilesThatAreNotFromPresentMon() =>
        FluentActions.Invoking(() => PresentMonCsvParser.ReadFile(Write("nome,idade\nfulano,30\n")))
            .Should().Throw<InvalidDataException>();

    [Fact]
    public void WriteFile_RoundTrips()
    {
        var path = Path.Combine(_dir, "sub", "live.csv");
        PresentMonCsvParser.WriteFile(path, "cs2.exe", [3.5, 4.25, 16.125]);
        PresentMonCsvParser.ReadFile(path, "cs2.exe").Should().Equal(3.5, 4.25, 16.125);
    }
}

public class BenchmarkComparerTests
{
    private static FrameStats Run(double fps, double low1 = 0, double variation = 1) =>
        new(10_000, 60, fps, low1 == 0 ? fps * 0.6 : low1, fps * 0.4, 1000 / (fps * 0.6), variation);

    [Fact]
    public void ClearImprovement_IsReported()
    {
        var result = BenchmarkComparer.Compare("Antes", [Run(200), Run(202), Run(198)], "Depois", [Run(240), Run(238), Run(242)]);

        var average = result.Metrics[0];
        average.Before.Should().Be(200);
        average.After.Should().Be(240);
        average.DeltaPercent.Should().BeApproximately(20, 1e-9);
        average.Improved.Should().BeTrue();
        result.Summary.Should().StartWith("FPS médio subiu 20%");
        result.Warning.Should().BeNull();
    }

    [Fact]
    public void SmallDifference_IsWithinMargin()
    {
        var result = BenchmarkComparer.Compare("Antes", [Run(200), Run(201), Run(199)], "Depois", [Run(203), Run(204), Run(202)]);

        result.Metrics.Should().OnlyContain(m => m.WithinMargin);
        result.Summary.Should().Contain("dentro da margem de erro");
        result.Metrics[0].DeltaText.Should().Contain("dentro da margem");
    }

    [Fact]
    public void NoisyRuns_WidenTheMargin()
    {
        // Antes varia 20% entre gravações: uma subida de 8% não prova nada.
        var result = BenchmarkComparer.Compare("Antes", [Run(180), Run(200), Run(220)], "Depois", [Run(216), Run(216), Run(216)]);

        result.Metrics[0].MarginPercent.Should().BeApproximately(20, 1e-9);
        result.Metrics[0].WithinMargin.Should().BeTrue();
    }

    [Fact]
    public void LowerVariation_IsAnImprovement()
    {
        var result = BenchmarkComparer.Compare("A", [Run(200, variation: 2)], "B", [Run(200, variation: 1)]);
        var variation = result.Metrics.Single(m => m.Name == "Variação do frametime");
        variation.Improved.Should().BeTrue();
        variation.DeltaPercent.Should().BeApproximately(-50, 1e-9);
    }

    [Fact]
    public void FewRuns_ShowAWarning()
    {
        BenchmarkComparer.Compare("A", [Run(200)], "B", [Run(210), Run(211)]).Warning.Should().Contain("3 gravações");
        FluentActions.Invoking(() => BenchmarkComparer.Compare("A", [], "B", [Run(1)])).Should().Throw<ArgumentException>();
    }

    [Fact]
    public void Median_EvenAndOdd()
    {
        BenchmarkComparer.Median([3, 1, 2]).Should().Be(2);
        BenchmarkComparer.Median([4, 1, 2, 3]).Should().Be(2.5);
    }
}

public class SensorMapperTests
{
    [Fact]
    public void PicksTheDedicatedGpu_AndConvertsUnits()
    {
        SensorSample[] samples =
        [
            new(SensorHardware.Cpu, "AMD Ryzen 7 7800X3D", "Load", "CPU Total", 35.5f),
            new(SensorHardware.Cpu, "AMD Ryzen 7 7800X3D", "Temperature", "Core (Tctl/Tdie)", 68f),
            new(SensorHardware.Cpu, "AMD Ryzen 7 7800X3D", "Clock", "Core #1", 4800f),
            new(SensorHardware.Cpu, "AMD Ryzen 7 7800X3D", "Clock", "Core #2", 4600f),
            new(SensorHardware.Cpu, "AMD Ryzen 7 7800X3D", "Clock", "Bus Speed", 100f),
            new(SensorHardware.GpuIntegrada, "AMD Radeon(TM) Graphics", "Load", "GPU Core", 3f),
            new(SensorHardware.GpuDedicada, "NVIDIA GeForce RTX 4070", "Load", "GPU Core", 97f),
            new(SensorHardware.GpuDedicada, "NVIDIA GeForce RTX 4070", "Temperature", "GPU Core", 71f),
            new(SensorHardware.GpuDedicada, "NVIDIA GeForce RTX 4070", "Clock", "GPU Core", 2610f),
            new(SensorHardware.GpuDedicada, "NVIDIA GeForce RTX 4070", "SmallData", "GPU Memory Used", 3072f),
            new(SensorHardware.GpuDedicada, "NVIDIA GeForce RTX 4070", "SmallData", "GPU Memory Total", 12288f),
            new(SensorHardware.Memoria, "Generic Memory", "Data", "Memory Used", 9.5f),
            new(SensorHardware.Memoria, "Generic Memory", "Data", "Memory Available", 22.5f),
            new(SensorHardware.Memoria, "Generic Memory", "Load", "Memory", float.NaN),
        ];

        var r = SensorMapper.Map(samples);

        r.CpuUsagePercent.Should().BeApproximately(35.5, 1e-6);
        r.CpuTempC.Should().Be(68);
        r.CpuClockMhz.Should().Be(4700, "média dos núcleos, sem o clock do barramento");
        r.GpuName.Should().Be("NVIDIA GeForce RTX 4070");
        r.GpuUsagePercent.Should().Be(97);
        r.GpuTempC.Should().Be(71);
        r.GpuClockMhz.Should().Be(2610);
        r.VramUsedGb.Should().Be(3);
        r.VramTotalGb.Should().Be(12);
        r.RamUsedGb.Should().Be(9.5);
        r.RamTotalGb.Should().Be(32);
    }

    [Fact]
    public void ZeroTemperatureAndClock_MeanUnavailable()
    {
        // Leitura real deste PC sem o PawnIO: a biblioteca devolve 0 °C e 0 MHz para a CPU.
        var r = SensorMapper.Map(
        [
            new SensorSample(SensorHardware.Cpu, "CPU", "Temperature", "Core (Tctl/Tdie)", 0f),
            new SensorSample(SensorHardware.Cpu, "CPU", "Clock", "Core #1", 0f),
            new SensorSample(SensorHardware.GpuDedicada, "AMD Radeon RX 5600 OEM", "Load", "GPU Core", 0f),
        ]);
        r.CpuTempC.Should().BeNull();
        r.CpuClockMhz.Should().BeNull();
        r.GpuUsagePercent.Should().Be(0, "uso 0% é um valor real (placa parada)");
    }

    [Fact]
    public void WithoutPawnIo_CpuTemperatureIsUnavailable()
    {
        var r = SensorMapper.Map([new SensorSample(SensorHardware.Cpu, "Intel Core i5-12400F", "Load", "CPU Total", 20f)]);
        r.CpuTempC.Should().BeNull();
        r.GpuName.Should().BeNull();
        r.RamTotalGb.Should().BeNull();
    }
}
