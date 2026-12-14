using System.Net;
using FragBoost.Windows.Cleanup;
using FragBoost.Windows.Display;
using FragBoost.Windows.Memory;
using FragBoost.Windows.Network;
using FragBoost.Windows.Services;
using FragBoost.Windows.Startup;

namespace FragBoost.Tests.Fakes;

/// <summary>Efeitos visuais em memória: todos ligados, como num Windows novo.</summary>
public sealed class FakeVisualEffects : IVisualEffects
{
    public Dictionary<VisualEffect, bool> Values { get; } = Enum.GetValues<VisualEffect>().ToDictionary(e => e, _ => true);

    public bool IsEnabled(VisualEffect effect) => Values[effect];

    public void SetEnabled(VisualEffect effect, bool enabled) => Values[effect] = enabled;
}

/// <summary>Serviços em memória. Recusa (como o real) qualquer serviço fora da lista permitida.</summary>
public sealed class FakeServiceControl : IServiceControl
{
    public Dictionary<string, bool> Running { get; } = new(StringComparer.OrdinalIgnoreCase) { [AllowedServices.WindowsSearch] = true };

    public bool? IsRunning(string serviceName) => Running.TryGetValue(serviceName, out var r) ? r : null;

    public void Stop(string serviceName)
    {
        AllowedServices.Ensure(serviceName);
        Running[serviceName] = false;
    }

    public void Start(string serviceName)
    {
        AllowedServices.Ensure(serviceName);
        Running[serviceName] = true;
    }
}

public sealed class FakeMemoryLists : IMemoryLists
{
    public MemoryListSizes Sizes { get; set; } = new(0, 8L << 30);

    public int Purges { get; private set; }

    public MemoryListSizes Read() => Sizes;

    public void PurgeStandby()
    {
        Purges++;
        Sizes = Sizes with { FreeBytes = Sizes.FreeBytes + Sizes.StandbyBytes, StandbyBytes = 0 };
    }
}

/// <summary>Lixeira de teste: apaga de verdade, mas só dentro da pasta temporária do teste.</summary>
public sealed class FakeRecycleBin(string allowedRoot) : IRecycleBin
{
    public List<string> Sent { get; } = [];

    public HashSet<string> InUse { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool SendToRecycleBin(string path)
    {
        if (!Path.GetFullPath(path).StartsWith(Path.GetFullPath(allowedRoot), StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException($"O teste tentou apagar fora da pasta temporária: {path}");
        }

        if (InUse.Contains(path))
        {
            return false;
        }

        Sent.Add(path);
        if (Directory.Exists(path))
        {
            Directory.Delete(path, recursive: true);
        }
        else
        {
            File.Delete(path);
        }

        return true;
    }
}

/// <summary>Responde os pings com a lista dada, em ordem; null = pacote perdido.</summary>
public sealed class FakePinger(params long?[] replies) : IPinger
{
    private int _next;

    public List<IPAddress> Targets { get; } = [];

    public Task<long?> PingAsync(IPAddress address, TimeSpan timeout, CancellationToken cancellationToken)
    {
        Targets.Add(address);
        return Task.FromResult(replies.Length == 0 ? null : replies[_next++ % replies.Length]);
    }
}

public sealed class FakeNetworkAdapterInfo(AdapterInfo? adapter) : INetworkAdapterInfo
{
    public AdapterInfo? GetActive() => adapter;
}

public sealed class FakeAutoStart : IAutoStart
{
    public string? EnabledFor { get; private set; }

    public bool IsEnabled() => EnabledFor is not null;

    public void Enable(string executablePath) => EnabledFor = executablePath;

    public void Disable() => EnabledFor = null;
}
