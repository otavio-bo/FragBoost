using FragBoost.Core.Tweaks;

namespace FragBoost.Core.Diagnostics;

public sealed record CpuFacts(string Name, int Cores, int Threads, int MaxClockMhz);

public sealed record GpuFacts(string Name, string? DriverVersion, DateTime? DriverDate)
{
    public GpuVendor Vendor =>
        Name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || Name.Contains("GeForce", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Nvidia
        : Name.Contains("AMD", StringComparison.OrdinalIgnoreCase) || Name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Amd
        : Name.Contains("Intel", StringComparison.OrdinalIgnoreCase) ? GpuVendor.Intel
        : GpuVendor.Outra;
}

public enum GpuVendor
{
    Nvidia,
    Amd,
    Intel,
    Outra,
}

/// <param name="RatedSpeedMhz">Velocidade informada pelo módulo (Speed no WMI).</param>
/// <param name="ConfiguredSpeedMhz">Velocidade em que está rodando (ConfiguredClockSpeed).</param>
public sealed record MemoryModuleFacts(long CapacityBytes, int RatedSpeedMhz, int ConfiguredSpeedMhz, string Slot);

public sealed record MemoryFacts(long TotalBytes, int InUsePercent, IReadOnlyList<MemoryModuleFacts> Modules);

public sealed record DisplayFacts(string DeviceName, string FriendlyName, int Width, int Height, int CurrentHz, int MaxHz);

public enum DiskKind
{
    Ssd,
    Hd,
    Desconhecido,
}

public sealed record DiskFacts(string Drive, DiskKind Kind, bool IsNvme);

public sealed record WindowsFacts(
    string ProductName,
    string DisplayVersion,
    int Build,
    string ActivePowerPlan,
    bool? HagsEnabled,
    bool? MemoryIntegrityEnabled,
    int StartupAppsCount);

/// <summary>Tudo o que o scanner leu do PC. Campos nulos = não foi possível ler.</summary>
public sealed record SystemFacts
{
    public CpuFacts? Cpu { get; init; }

    public IReadOnlyList<GpuFacts> Gpus { get; init; } = [];

    public MemoryFacts? Memory { get; init; }

    public IReadOnlyList<DisplayFacts> Displays { get; init; } = [];

    public WindowsFacts? Windows { get; init; }

    /// <summary>Caminho do cs2.exe, ou <c>null</c> se o CS2 não foi encontrado.</summary>
    public string? Cs2Executable { get; init; }

    public DiskFacts? Cs2Disk { get; init; }

    /// <summary>Estado de cada ajuste do catálogo, por Id.</summary>
    public IReadOnlyDictionary<string, TweakState> TweakStates { get; init; } = new Dictionary<string, TweakState>();

    /// <summary>Partes que não puderam ser lidas, em linguagem simples.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];
}
