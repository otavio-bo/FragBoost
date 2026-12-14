using System.Diagnostics;
using System.Security;
using System.Security.Principal;
using System.Text;

namespace FragBoost.Windows.Startup;

/// <summary>"Iniciar com o Windows": abre o FragBoost minimizado ao entrar na conta, já como administrador.</summary>
public interface IAutoStart
{
    bool IsEnabled();

    void Enable(string executablePath);

    void Disable();
}

/// <summary>
/// Usa uma tarefa do Agendador de Tarefas (a chave Run do registro não abre programas como administrador sem
/// mostrar o UAC a cada login). A tarefa roda só para o usuário atual, também na bateria, sem limite de tempo.
/// </summary>
public sealed class ScheduledTaskAutoStart : IAutoStart
{
    public const string TaskName = "FragBoost";

    public bool IsEnabled() => RunSchtasks(["/Query", "/TN", TaskName]) == 0;

    public void Enable(string executablePath)
    {
        var xml = Path.Combine(Path.GetTempPath(), $"fragboost-task-{Guid.NewGuid():N}.xml");
        try
        {
            File.WriteAllText(xml, BuildXml(WindowsIdentity.GetCurrent().Name, executablePath), Encoding.Unicode);
            if (RunSchtasks(["/Create", "/TN", TaskName, "/XML", xml, "/F"]) != 0)
            {
                throw new InvalidOperationException("O Agendador de Tarefas recusou criar a tarefa de inicialização.");
            }
        }
        finally
        {
            File.Delete(xml);
        }
    }

    public void Disable()
    {
        if (IsEnabled() && RunSchtasks(["/Delete", "/TN", TaskName, "/F"]) != 0)
        {
            throw new InvalidOperationException("O Agendador de Tarefas recusou apagar a tarefa de inicialização.");
        }
    }

    internal static string BuildXml(string user, string executablePath) => $"""
        <?xml version="1.0" encoding="UTF-16"?>
        <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
          <RegistrationInfo>
            <Description>Abre o FragBoost minimizado ao entrar no Windows, para o Game Booster funcionar.</Description>
          </RegistrationInfo>
          <Triggers>
            <LogonTrigger>
              <Enabled>true</Enabled>
              <UserId>{SecurityElement.Escape(user)}</UserId>
              <Delay>PT10S</Delay>
            </LogonTrigger>
          </Triggers>
          <Principals>
            <Principal id="Author">
              <UserId>{SecurityElement.Escape(user)}</UserId>
              <LogonType>InteractiveToken</LogonType>
              <RunLevel>HighestAvailable</RunLevel>
            </Principal>
          </Principals>
          <Settings>
            <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
            <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
            <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
            <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
            <Priority>7</Priority>
          </Settings>
          <Actions Context="Author">
            <Exec>
              <Command>{SecurityElement.Escape(executablePath)}</Command>
              <Arguments>--minimized</Arguments>
            </Exec>
          </Actions>
        </Task>
        """;

    private static int RunSchtasks(IEnumerable<string> args)
    {
        var info = new ProcessStartInfo("schtasks.exe")
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        using var process = Process.Start(info) ?? throw new InvalidOperationException("Não foi possível abrir o Agendador de Tarefas.");
        process.StandardOutput.ReadToEnd();
        process.StandardError.ReadToEnd();
        process.WaitForExit(15000);
        return process.ExitCode;
    }
}

/// <summary>Liga e desliga o "Iniciar com o Windows", com registro no histórico.</summary>
public sealed class AutoStartService(IAutoStart autoStart, FragBoost.Core.Storage.HistoryService history)
{
    public const string HistoryId = "app.iniciar_com_windows";

    public Task<bool> IsEnabledAsync() => Task.Run(autoStart.IsEnabled);

    public async Task SetAsync(bool enabled, string executablePath)
    {
        var before = await IsEnabledAsync().ConfigureAwait(false);
        if (before == enabled)
        {
            return;
        }

        await Task.Run(() =>
        {
            if (enabled)
            {
                autoStart.Enable(executablePath);
            }
            else
            {
                autoStart.Disable();
            }
        }).ConfigureAwait(false);
        await history.AddAsync(
            HistoryId,
            enabled ? FragBoost.Core.Storage.HistoryAction.Aplicar : FragBoost.Core.Storage.HistoryAction.Reverter,
            "sucesso",
            State(before),
            State(enabled),
            enabled ? "Tarefa \"FragBoost\" criada no Agendador de Tarefas (abre minimizado ao entrar no Windows)." : "Tarefa \"FragBoost\" apagada do Agendador de Tarefas.").ConfigureAwait(false);
    }

    private static string State(bool enabled) => $"{{\"iniciar_com_windows\":\"{(enabled ? "ligado" : "desligado")}\"}}";
}
