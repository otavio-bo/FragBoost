using FragBoost.Core.Cs2;
using FragBoost.Windows.Display;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Input;
using FragBoost.Windows.Power;

namespace FragBoost.Tests.Fakes;

/// <summary>Planos de energia em memória: Equilibrado ativo por padrão.</summary>
public sealed class FakePowerPlanService : IPowerPlanService
{
    public List<PowerPlan> Plans { get; } =
    [
        new(KnownPowerPlans.Balanced, "Equilibrado", false),
        new(KnownPowerPlans.HighPerformance, "Alto desempenho", true),
    ];

    public Guid Active { get; set; } = KnownPowerPlans.Balanced;

    public IReadOnlyList<PowerPlan> GetPlans() => Plans;

    public Guid GetActivePlanId() => Active;

    public void SetActivePlan(Guid planId)
    {
        if (Plans.All(p => p.Id != planId))
        {
            throw new InvalidOperationException("Plano inexistente");
        }

        Active = planId;
    }
}

/// <summary>Monitores em memória. Padrão: um monitor de 165 Hz rodando a 60 Hz.</summary>
public sealed class FakeDisplayService : IDisplayService
{
    public List<DisplayOutput> Displays { get; } =
    [
        new(@"\\.\DISPLAY1", "Monitor Gamer", new DisplayMode(1920, 1080, 32, 60), 165),
    ];

    public bool RefuseChanges { get; set; }

    public IReadOnlyList<DisplayOutput> GetDisplays() => Displays.ToList();

    public bool SetMode(string deviceName, DisplayMode mode)
    {
        var index = Displays.FindIndex(d => d.DeviceName == deviceName);
        if (RefuseChanges || index < 0 || mode.RefreshHz > Displays[index].MaxRefreshHz)
        {
            return false;
        }

        Displays[index] = Displays[index] with { Current = mode };
        return true;
    }
}

/// <summary>Mouse em memória. Padrão do Windows: aceleração ligada (6, 10, 1).</summary>
public sealed class FakeMouseSettings : IMouseSettings
{
    public MouseAcceleration Value { get; set; } = new(6, 10, 1);

    public MouseAcceleration Get() => Value;

    public void Set(MouseAcceleration value) => Value = value;
}

public sealed class FakeGpuAdapterInfo : IGpuAdapterInfo
{
    public List<GpuAdapter> Adapters { get; } =
    [
        new("Intel(R) UHD Graphics", "31.0.101.4502", new DateTime(2026, 6, 1)),
        new("NVIDIA GeForce RTX 4060 Laptop GPU", "32.0.15.6614", new DateTime(2026, 10, 1)),
    ];

    public IReadOnlyList<GpuAdapter> GetAdapters() => Adapters;
}

public sealed class FakeCs2Locator(string? exePath = @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe") : ICs2Locator
{
    public Cs2Installation? Locate() => exePath is null
        ? null
        : new Cs2Installation(@"C:\Program Files (x86)\Steam", @"D:\SteamLibrary", Path.GetDirectoryName(exePath)!, exePath, []);
}
