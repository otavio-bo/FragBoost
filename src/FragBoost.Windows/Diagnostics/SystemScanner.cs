using System.Collections.Concurrent;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using FragBoost.Core.Cs2;
using FragBoost.Core.Diagnostics;
using FragBoost.Core.Engine;
using FragBoost.Windows.Display;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Power;
using FragBoost.Windows.Registry;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace FragBoost.Windows.Diagnostics;

/// <summary>
/// Varredura só de leitura do PC. Cada parte roda em paralelo com tempo limite, para a varredura
/// inteira terminar em menos de 10 segundos mesmo se o WMI demorar. Nada é alterado.
/// </summary>
public sealed partial class SystemScanner(
    TweakEngine engine,
    IDisplayService displays,
    IPowerPlanService power,
    IGpuAdapterInfo gpus,
    ICs2Locator cs2,
    IRegistryAccess registry,
    TimeProvider timeProvider,
    ILogger<SystemScanner> logger) : ISystemScanner
{
    /// <summary>Tempo máximo de cada parte da varredura (as partes rodam em paralelo).</summary>
    public TimeSpan PartTimeout { get; init; } = TimeSpan.FromSeconds(7);

    public async Task<DiagnosticReport> ScanAsync(CancellationToken cancellationToken = default)
    {
        var watch = Stopwatch.StartNew();
        var errors = new ConcurrentQueue<string>();

        var cpu = Collect("processador", ReadCpu, errors, cancellationToken);
        var gpu = Collect("placa de vídeo", () => gpus.GetAdapters().Physical()
            .Select(a => new GpuFacts(a.Name, a.DriverVersion, a.DriverDate)).ToList(), errors, cancellationToken);
        var memory = Collect("memória RAM", ReadMemory, errors, cancellationToken);
        var display = Collect("monitores", () => displays.GetDisplays()
            .Select(d => new DisplayFacts(d.DeviceName, d.FriendlyName, d.Current.Width, d.Current.Height, d.Current.RefreshHz, d.MaxRefreshHz))
            .ToList(), errors, cancellationToken);
        var windows = Collect("configurações do Windows", ReadWindows, errors, cancellationToken);
        var game = Collect("instalação do CS2", ReadCs2, errors, cancellationToken);
        var tweaks = CollectAsync("estado dos ajustes", engine.DetectAllAsync, errors, cancellationToken);

        await Task.WhenAll(cpu, gpu, memory, display, windows, game, tweaks).ConfigureAwait(false);

        var facts = new SystemFacts
        {
            Cpu = cpu.Result,
            Gpus = gpu.Result ?? [],
            Memory = memory.Result,
            Displays = display.Result ?? [],
            Windows = windows.Result,
            Cs2Executable = game.Result.Exe,
            Cs2Disk = game.Result.Disk,
            TweakStates = tweaks.Result ?? new Dictionary<string, Core.Tweaks.TweakState>(),
            Errors = errors.ToList(),
        };

        var (score, issues) = DiagnosticsAnalyzer.Analyze(facts, timeProvider.GetLocalNow());
        watch.Stop();
        logger.LogInformation("Diagnóstico: nota {Score}, {Count} problemas, {Ms} ms", score, issues.Count, watch.ElapsedMilliseconds);
        return new DiagnosticReport(score, issues, facts, watch.Elapsed, timeProvider.GetUtcNow());
    }

    private Task<T?> Collect<T>(string part, Func<T> read, ConcurrentQueue<string> errors, CancellationToken ct) =>
        CollectAsync(part, () => Task.FromResult(read()), errors, ct);

    private async Task<T?> CollectAsync<T>(string part, Func<Task<T>> read, ConcurrentQueue<string> errors, CancellationToken ct)
    {
        var work = Task.Run(read, ct);
        try
        {
            var finished = await Task.WhenAny(work, Task.Delay(PartTimeout, ct)).ConfigureAwait(false);
            if (finished != work)
            {
                errors.Enqueue($"Não deu tempo de ler: {part}.");
                logger.LogWarning("Diagnóstico: tempo esgotado ao ler {Part}", part);
                return default;
            }

            return await work.ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            errors.Enqueue($"Não foi possível ler: {part}.");
            logger.LogWarning(ex, "Diagnóstico: erro ao ler {Part}", part);
            return default;
        }
    }

    private static CpuFacts? ReadCpu()
    {
        using var searcher = new ManagementObjectSearcher("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor");
        foreach (var item in searcher.Get())
        {
            using (item)
            {
                return new CpuFacts(
                    (item["Name"] as string ?? "Processador").Trim(),
                    Convert.ToInt32(item["NumberOfCores"] ?? 0, System.Globalization.CultureInfo.InvariantCulture),
                    Convert.ToInt32(item["NumberOfLogicalProcessors"] ?? 0, System.Globalization.CultureInfo.InvariantCulture),
                    Convert.ToInt32(item["MaxClockSpeed"] ?? 0, System.Globalization.CultureInfo.InvariantCulture));
            }
        }

        return null;
    }

    private static MemoryFacts ReadMemory()
    {
        var modules = new List<MemoryModuleFacts>();
        using (var searcher = new ManagementObjectSearcher("SELECT Capacity, Speed, ConfiguredClockSpeed, DeviceLocator FROM Win32_PhysicalMemory"))
        {
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    modules.Add(new MemoryModuleFacts(
                        Convert.ToInt64(item["Capacity"] ?? 0L, System.Globalization.CultureInfo.InvariantCulture),
                        Convert.ToInt32(item["Speed"] ?? 0, System.Globalization.CultureInfo.InvariantCulture),
                        Convert.ToInt32(item["ConfiguredClockSpeed"] ?? 0, System.Globalization.CultureInfo.InvariantCulture),
                        item["DeviceLocator"] as string ?? string.Empty));
                }
            }
        }

        var status = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        var load = GlobalMemoryStatusEx(ref status) ? (int)status.MemoryLoad : 0;
        var total = GlobalMemoryStatusEx(ref status) ? (long)status.TotalPhys : modules.Sum(m => m.CapacityBytes);
        return new MemoryFacts(total, load, modules);
    }

    private WindowsFacts ReadWindows()
    {
        const string currentVersion = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion";
        var product = registry.GetValue(RegistryHive.LocalMachine, currentVersion, "ProductName")?.Data as string ?? "Windows";
        var displayVersion = registry.GetValue(RegistryHive.LocalMachine, currentVersion, "DisplayVersion")?.Data as string ?? string.Empty;
        _ = int.TryParse(registry.GetValue(RegistryHive.LocalMachine, currentVersion, "CurrentBuildNumber")?.Data as string, out var build);
        if (build >= 22000)
        {
            product = product.Replace("Windows 10", "Windows 11", StringComparison.Ordinal);
        }

        string plan;
        try
        {
            var active = power.GetActivePlanId();
            plan = power.GetPlans().FirstOrDefault(p => p.Id == active)?.Name ?? active.ToString();
        }
        catch (System.ComponentModel.Win32Exception)
        {
            plan = "desconhecido";
        }

        var hags = registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode")?.Data switch
        {
            2 => true,
            1 => false,
            _ => (bool?)null,
        };

        return new WindowsFacts(product, displayVersion, build, plan, hags, ReadMemoryIntegrity(), CountStartupApps());
    }

    private bool? ReadMemoryIntegrity()
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard");
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    if (item["SecurityServicesRunning"] is Array running)
                    {
                        return running.Cast<object>().Any(v => Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) == 2);
                    }
                }
            }
        }
        catch (ManagementException)
        {
            // classe ausente em algumas edições: cai para o registro
        }

        return registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled")?.Data is int enabled
            ? enabled == 1
            : null;
    }

    /// <summary>Conta os apps que abrem com o Windows, descontando os desativados no Gerenciador de Tarefas.</summary>
    private int CountStartupApps() => new Startup.StartupAppsReader(registry).List().Count(e => e.Enabled);

    private (string? Exe, DiskFacts? Disk) ReadCs2()
    {
        var install = cs2.Locate();
        if (install is null)
        {
            return (null, null);
        }

        var root = Path.GetPathRoot(install.ExecutablePath);
        return (install.ExecutablePath, string.IsNullOrEmpty(root) ? null : ReadDisk(root));
    }

    private static DiskFacts ReadDisk(string root)
    {
        var letter = char.ToUpperInvariant(root[0]);
        var drive = $"{letter}:";
        var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");

        uint? diskNumber = null;
        using (var partitions = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DriveLetter, DiskNumber FROM MSFT_Partition")))
        {
            foreach (var item in partitions.Get())
            {
                using (item)
                {
                    if (item["DriveLetter"] is char c && char.ToUpperInvariant(c) == letter)
                    {
                        diskNumber = Convert.ToUInt32(item["DiskNumber"], System.Globalization.CultureInfo.InvariantCulture);
                    }
                }
            }
        }

        if (diskNumber is null)
        {
            return new DiskFacts(drive, DiskKind.Desconhecido, false);
        }

        using var disks = new ManagementObjectSearcher(scope, new ObjectQuery($"SELECT MediaType, BusType FROM MSFT_PhysicalDisk WHERE DeviceId = '{diskNumber}'"));
        foreach (var item in disks.Get())
        {
            using (item)
            {
                var media = Convert.ToInt32(item["MediaType"] ?? 0, System.Globalization.CultureInfo.InvariantCulture);
                var bus = Convert.ToInt32(item["BusType"] ?? 0, System.Globalization.CultureInfo.InvariantCulture);
                var nvme = bus == 17;
                var kind = media switch
                {
                    3 => DiskKind.Hd,
                    4 or 5 => DiskKind.Ssd,
                    _ => nvme ? DiskKind.Ssd : DiskKind.Desconhecido,
                };
                return new DiskFacts(drive, kind, nvme);
            }
        }

        return new DiskFacts(drive, DiskKind.Desconhecido, false);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhys;
        public ulong AvailPhys;
        public ulong TotalPageFile;
        public ulong AvailPageFile;
        public ulong TotalVirtual;
        public ulong AvailVirtual;
        public ulong AvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
