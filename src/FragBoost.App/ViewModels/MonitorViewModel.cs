using System.Globalization;
using System.Windows;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using FragBoost.Telemetry;

namespace FragBoost.App.ViewModels;

/// <summary>Janela compacta "sempre no topo" (para o segundo monitor). Nada é desenhado dentro do jogo.</summary>
public sealed partial class MonitorViewModel : ObservableObject, IDisposable
{
    public const double SparkWidth = 260;
    public const double SparkHeight = 48;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    private readonly LiveMonitorService _monitor;

    public MonitorViewModel(LiveMonitorService monitor)
    {
        _monitor = monitor;
        _monitor.Updated += OnUpdated;
    }

    [ObservableProperty]
    private string _fpsText = "—";

    [ObservableProperty]
    private string _low1Text = "1% low —";

    [ObservableProperty]
    private string _frametimeText = "— ms";

    [ObservableProperty]
    private string _statusText = "Aguardando o CS2…";

    [ObservableProperty]
    private string _cpuText = "CPU —";

    [ObservableProperty]
    private string _gpuText = "GPU —";

    [ObservableProperty]
    private string _memoryText = "RAM —";

    [ObservableProperty]
    private PointCollection _sparkPoints = [];

    private void OnUpdated(object? sender, MonitorSnapshot snapshot)
    {
        var dispatcher = Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Apply(snapshot);
        }
        else
        {
            dispatcher.BeginInvoke(() => Apply(snapshot));
        }
    }

    internal void Apply(MonitorSnapshot s)
    {
        var elapsed = s.Elapsed.ToString(@"hh\:mm\:ss", PtBr);
        StatusText = s.Error is { } error
            ? $"Medição parou: {error}"
            : s.GameDetected ? $"CS2 · medindo há {elapsed}" : "Aguardando o CS2…";
        FpsText = Format(s.CurrentFps, "0");
        Low1Text = $"1% low {Format(s.Low1Fps, "0")} (últimos 30 s)";
        FrametimeText = $"{Format(s.LastFrametimeMs, "0.0")} ms";

        var r = s.Sensors;
        CpuText = $"CPU {Format(r.CpuUsagePercent, "0")}% · {Format(r.CpuTempC, "0")} °C · {Format(r.CpuClockMhz, "#,0")} MHz";
        GpuText = $"GPU {Format(r.GpuUsagePercent, "0")}% · {Format(r.GpuTempC, "0")} °C · {Format(r.GpuClockMhz, "#,0")} MHz";
        MemoryText = $"RAM {Format(r.RamUsedGb, "0.0")}/{Format(r.RamTotalGb, "0")} GB · VRAM {Format(r.VramUsedGb, "0.0")}/{Format(r.VramTotalGb, "0")} GB";
        SparkPoints = BuildSparkline(s.RecentFrametimes);
    }

    internal static PointCollection BuildSparkline(IReadOnlyList<double> frametimes)
    {
        var points = new PointCollection();
        if (frametimes.Count < 2)
        {
            return points;
        }

        var sampled = FrameAnalyzer.Downsample(frametimes, (int)SparkWidth);
        var top = Math.Max(10, sampled.Max(p => p.Ms) * 1.1);
        var last = Math.Max(sampled.Count - 1, 1);
        for (var i = 0; i < sampled.Count; i++)
        {
            points.Add(new Point(i * SparkWidth / last, SparkHeight - (sampled[i].Ms / top * SparkHeight)));
        }

        points.Freeze();
        return points;
    }

    private static string Format(double? value, string format) => value is { } v ? v.ToString(format, PtBr) : "—";

    public void Dispose() => _monitor.Updated -= OnUpdated;
}
