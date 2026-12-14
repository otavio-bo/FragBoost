using System.ComponentModel;
using System.Runtime.InteropServices;

namespace FragBoost.Windows.Power;

public sealed record PowerPlan(Guid Id, string Name, bool IsHighPerformance);

/// <summary>Planos de energia do Windows.</summary>
public interface IPowerPlanService
{
    IReadOnlyList<PowerPlan> GetPlans();

    Guid GetActivePlanId();

    void SetActivePlan(Guid planId);
}

public static class KnownPowerPlans
{
    public static readonly Guid Balanced = new("381b4222-f694-41f0-9685-ff5bb260df2e");
    public static readonly Guid HighPerformance = new("8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c");
    public static readonly Guid UltimatePerformance = new("e9a42b02-d5df-448d-aa00-03f14749eb61");
}

/// <summary>Planos de energia via powrprof.dll (a mesma API usada pelo powercfg).</summary>
public sealed partial class WindowsPowerPlanService : IPowerPlanService
{
    private const uint AccessScheme = 16;
    private const uint ErrorNoMoreItems = 259;
    private static readonly Guid NoSubgroup = new("fea3413e-7e05-4911-9a71-700331f1c294");
    private static readonly Guid SchemePersonality = new("245d8541-3943-4422-b025-13a784f679b7");
    private const uint PersonalityHighPerformance = 0;

    public IReadOnlyList<PowerPlan> GetPlans()
    {
        var plans = new List<PowerPlan>();
        var size = (uint)Marshal.SizeOf<Guid>();
        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            for (uint index = 0; ; index++)
            {
                var bufferSize = size;
                var result = PowerEnumerate(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, AccessScheme, index, buffer, ref bufferSize);
                if (result == ErrorNoMoreItems)
                {
                    break;
                }

                ThrowIfFailed(result, "PowerEnumerate");
                var id = Marshal.PtrToStructure<Guid>(buffer);
                plans.Add(new PowerPlan(id, ReadName(id), IsHighPerformance(id)));
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return plans;
    }

    public Guid GetActivePlanId()
    {
        ThrowIfFailed(PowerGetActiveScheme(IntPtr.Zero, out var pointer), "PowerGetActiveScheme");
        try
        {
            return Marshal.PtrToStructure<Guid>(pointer);
        }
        finally
        {
            LocalFree(pointer);
        }
    }

    public void SetActivePlan(Guid planId) =>
        ThrowIfFailed(PowerSetActiveScheme(IntPtr.Zero, ref planId), "PowerSetActiveScheme");

    private static bool IsHighPerformance(Guid id)
    {
        if (id == KnownPowerPlans.HighPerformance || id == KnownPowerPlans.UltimatePerformance)
        {
            return true;
        }

        var subgroup = NoSubgroup;
        var setting = SchemePersonality;
        return PowerReadACValueIndex(IntPtr.Zero, ref id, ref subgroup, ref setting, out var personality) == 0
               && personality == PersonalityHighPerformance;
    }

    private static string ReadName(Guid id)
    {
        uint size = 0;
        if (PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, ref size) != 0 || size == 0)
        {
            return id.ToString();
        }

        var buffer = Marshal.AllocHGlobal((int)size);
        try
        {
            return PowerReadFriendlyName(IntPtr.Zero, ref id, IntPtr.Zero, IntPtr.Zero, buffer, ref size) == 0
                ? Marshal.PtrToStringUni(buffer) ?? id.ToString()
                : id.ToString();
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static void ThrowIfFailed(uint result, string api)
    {
        if (result != 0)
        {
            throw new Win32Exception((int)result, $"{api} falhou (código {result}).");
        }
    }

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerEnumerate(IntPtr rootPowerKey, IntPtr schemeGuid, IntPtr subGroupGuid, uint accessFlags, uint index, IntPtr buffer, ref uint bufferSize);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerGetActiveScheme(IntPtr userRootPowerKey, out IntPtr activePolicyGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerSetActiveScheme(IntPtr userRootPowerKey, ref Guid schemeGuid);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadFriendlyName(IntPtr rootPowerKey, ref Guid schemeGuid, IntPtr subGroupGuid, IntPtr powerSettingGuid, IntPtr buffer, ref uint bufferSize);

    [LibraryImport("powrprof.dll")]
    private static partial uint PowerReadACValueIndex(IntPtr rootPowerKey, ref Guid schemeGuid, ref Guid subGroupGuid, ref Guid powerSettingGuid, out uint acValueIndex);

    [LibraryImport("kernel32.dll")]
    private static partial IntPtr LocalFree(IntPtr handle);
}
