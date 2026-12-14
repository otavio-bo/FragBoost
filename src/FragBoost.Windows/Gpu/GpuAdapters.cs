using System.Management;

namespace FragBoost.Windows.Gpu;

public sealed record GpuAdapter(string Name, string? DriverVersion, DateTime? DriverDate);

public interface IGpuAdapterInfo
{
    IReadOnlyList<GpuAdapter> GetAdapters();
}

public static class GpuAdapterExtensions
{
    /// <summary>Placas reais: ignora adaptadores virtuais da Microsoft (vídeo básico, área de trabalho remota).</summary>
    public static IReadOnlyList<GpuAdapter> Physical(this IReadOnlyList<GpuAdapter> adapters) =>
        adapters.Where(a => !a.Name.StartsWith("Microsoft ", StringComparison.OrdinalIgnoreCase)).ToList();
}

/// <summary>Placas de vídeo via WMI (Win32_VideoController).</summary>
public sealed class WmiGpuAdapterInfo : IGpuAdapterInfo
{
    public IReadOnlyList<GpuAdapter> GetAdapters()
    {
        using var searcher = new ManagementObjectSearcher("SELECT Name, DriverVersion, DriverDate FROM Win32_VideoController");
        var result = new List<GpuAdapter>();
        foreach (var item in searcher.Get())
        {
            using (item)
            {
                DateTime? date = null;
                if (item["DriverDate"] is string raw && !string.IsNullOrWhiteSpace(raw))
                {
                    try
                    {
                        date = ManagementDateTimeConverter.ToDateTime(raw);
                    }
                    catch (ArgumentOutOfRangeException)
                    {
                    }
                }

                result.Add(new GpuAdapter(item["Name"] as string ?? "Placa de vídeo", item["DriverVersion"] as string, date));
            }
        }

        return result;
    }
}
