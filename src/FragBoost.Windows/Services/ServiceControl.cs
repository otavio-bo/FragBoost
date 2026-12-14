using System.ServiceProcess;

namespace FragBoost.Windows.Services;

/// <summary>Para e inicia serviços do Windows. Só os serviços de <see cref="AllowedServices"/>; fake nos testes.</summary>
public interface IServiceControl
{
    /// <summary>Null se o serviço não existir neste PC.</summary>
    bool? IsRunning(string serviceName);

    void Stop(string serviceName);

    void Start(string serviceName);
}

/// <summary>
/// O app só mexe nestes serviços. Defender, firewall e Windows Update nunca entram aqui (regra de segurança).
/// </summary>
public static class AllowedServices
{
    /// <summary>Windows Search (indexação de arquivos).</summary>
    public const string WindowsSearch = "WSearch";

    public static bool IsAllowed(string name) => string.Equals(name, WindowsSearch, StringComparison.OrdinalIgnoreCase);

    public static void Ensure(string name)
    {
        if (!IsAllowed(name))
        {
            throw new InvalidOperationException($"O FragBoost não mexe no serviço \"{name}\".");
        }
    }
}

public sealed class WindowsServiceControl : IServiceControl
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    public bool? IsRunning(string serviceName)
    {
        using var service = new ServiceController(serviceName);
        try
        {
            return service.Status is ServiceControllerStatus.Running or ServiceControllerStatus.StartPending;
        }
        catch (InvalidOperationException)
        {
            return null; // não existe
        }
    }

    public void Stop(string serviceName)
    {
        AllowedServices.Ensure(serviceName);
        using var service = new ServiceController(serviceName);
        if (service.Status != ServiceControllerStatus.Stopped)
        {
            service.Stop();
            service.WaitForStatus(ServiceControllerStatus.Stopped, Timeout);
        }
    }

    public void Start(string serviceName)
    {
        AllowedServices.Ensure(serviceName);
        using var service = new ServiceController(serviceName);
        if (service.Status != ServiceControllerStatus.Running)
        {
            service.Start();
            service.WaitForStatus(ServiceControllerStatus.Running, Timeout);
        }
    }
}
