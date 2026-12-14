using LibreHardwareMonitor.Hardware;
using Microsoft.Extensions.Logging;

namespace FragBoost.Telemetry;

/// <summary>Leitura dos sensores. Null = indisponível neste PC.</summary>
public sealed record SensorReading(
    double? CpuUsagePercent = null,
    double? CpuTempC = null,
    double? CpuClockMhz = null,
    string? GpuName = null,
    double? GpuUsagePercent = null,
    double? GpuTempC = null,
    double? GpuClockMhz = null,
    double? RamUsedGb = null,
    double? RamTotalGb = null,
    double? VramUsedGb = null,
    double? VramTotalGb = null)
{
    public static SensorReading Empty { get; } = new();
}

public interface ISensorService : IDisposable
{
    SensorReading Read();
}

public enum SensorHardware
{
    Cpu,
    GpuDedicada,
    GpuIntegrada,
    Memoria,
}

/// <summary>Um sensor lido, sem depender da biblioteca (para testar o mapeamento).</summary>
public sealed record SensorSample(SensorHardware Hardware, string HardwareName, string Type, string Name, float? Value);

/// <summary>Escolhe, entre os sensores do LibreHardwareMonitor, os que a tela mostra.</summary>
public static class SensorMapper
{
    private static readonly string[] CpuTemperatureNames = ["CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Core Average", "CPU Core"];

    public static SensorReading Map(IEnumerable<SensorSample> samples)
    {
        var all = samples.Where(s => s.Value is { } v && float.IsFinite(v)).ToList();
        var cpu = all.Where(s => s.Hardware == SensorHardware.Cpu).ToList();
        var gpuHardware = all.FirstOrDefault(s => s.Hardware == SensorHardware.GpuDedicada)?.HardwareName
            ?? all.FirstOrDefault(s => s.Hardware == SensorHardware.GpuIntegrada)?.HardwareName;
        var gpu = all.Where(s => s.HardwareName == gpuHardware && s.Hardware is SensorHardware.GpuDedicada or SensorHardware.GpuIntegrada).ToList();
        var memory = all.Where(s => s.Hardware == SensorHardware.Memoria).ToList();

        // Sem acesso ao hardware (sem o PawnIO), a biblioteca devolve 0 em temperatura e clock: isso é "indisponível".
        var coreClocks = cpu.Where(s => s.Type == "Clock" && s.Name.StartsWith("Core #", StringComparison.Ordinal) && s.Value > 0)
            .Select(s => (double)s.Value!).ToList();
        var cpuTemp = Positive(CpuTemperatureNames.Select(n => Find(cpu, "Temperature", n)).FirstOrDefault(v => v > 0)
            ?? cpu.Where(s => s.Type == "Temperature").Select(s => (double?)s.Value).FirstOrDefault(v => v > 0));

        var ramUsed = Find(memory, "Data", "Memory Used");
        var ramAvailable = Find(memory, "Data", "Memory Available");
        var vramUsedMb = Find(gpu, "SmallData", "GPU Memory Used");
        var vramTotalMb = Find(gpu, "SmallData", "GPU Memory Total");

        return new SensorReading(
            CpuUsagePercent: Find(cpu, "Load", "CPU Total"),
            CpuTempC: cpuTemp,
            CpuClockMhz: coreClocks.Count > 0 ? coreClocks.Average() : null,
            GpuName: gpuHardware,
            GpuUsagePercent: Find(gpu, "Load", "GPU Core"),
            GpuTempC: Positive(Find(gpu, "Temperature", "GPU Core")),
            GpuClockMhz: Positive(Find(gpu, "Clock", "GPU Core")),
            RamUsedGb: ramUsed,
            RamTotalGb: ramUsed + ramAvailable,
            VramUsedGb: vramUsedMb / 1024,
            VramTotalGb: vramTotalMb / 1024);
    }

    private static double? Positive(double? value) => value > 0 ? value : null;

    private static double? Find(List<SensorSample> samples, string type, string name) =>
        samples.FirstOrDefault(s => s.Type == type && s.Name == name)?.Value;
}

/// <summary>
/// Sensores via LibreHardwareMonitorLib 0.9.6 (sem o driver WinRing0; o app não instala driver nenhum).
/// Só CPU, placa de vídeo e memória são lidos. Sem o PawnIO instalado, a temperatura da CPU fica indisponível.
/// </summary>
public sealed class LibreHardwareSensorService(ILogger<LibreHardwareSensorService> logger) : ISensorService
{
    private readonly Lock _lock = new();
    private Computer? _computer;
    private bool _failed;

    public SensorReading Read()
    {
        lock (_lock)
        {
            if (_failed)
            {
                return SensorReading.Empty;
            }

            try
            {
                if (_computer is null)
                {
                    _computer = new Computer { IsCpuEnabled = true, IsGpuEnabled = true, IsMemoryEnabled = true };
                    _computer.Open();
                }

                var samples = new List<SensorSample>();
                foreach (var hardware in _computer.Hardware)
                {
                    if (Kind(hardware.HardwareType) is not { } kind)
                    {
                        continue;
                    }

                    hardware.Update();
                    Collect(hardware, kind, hardware.Name, samples);
                }

                return SensorMapper.Map(samples);
            }
            catch (Exception ex)
            {
                // Sensores são opcionais: sem eles o benchmark continua funcionando.
                logger.LogWarning(ex, "Sensores indisponíveis");
                _failed = true;
                return SensorReading.Empty;
            }
        }
    }

    private static void Collect(IHardware hardware, SensorHardware kind, string name, List<SensorSample> samples)
    {
        foreach (var sensor in hardware.Sensors)
        {
            samples.Add(new SensorSample(kind, name, sensor.SensorType.ToString(), sensor.Name, sensor.Value));
        }

        foreach (var sub in hardware.SubHardware)
        {
            sub.Update();
            Collect(sub, kind, name, samples);
        }
    }

    private static SensorHardware? Kind(HardwareType type) => type switch
    {
        HardwareType.Cpu => SensorHardware.Cpu,
        HardwareType.GpuNvidia or HardwareType.GpuAmd => SensorHardware.GpuDedicada,
        HardwareType.GpuIntel => SensorHardware.GpuIntegrada,
        HardwareType.Memory => SensorHardware.Memoria,
        _ => null,
    };

    public void Dispose()
    {
        lock (_lock)
        {
            _computer?.Close();
            _computer = null;
        }
    }
}
