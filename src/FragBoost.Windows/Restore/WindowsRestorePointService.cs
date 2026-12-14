using System.Management;
using FragBoost.Core.Engine;
using Microsoft.Extensions.Logging;

namespace FragBoost.Windows.Restore;

/// <summary>
/// Cria pontos de restauração pela classe WMI SystemRestore (root\default), como o Checkpoint-Computer.
/// Não altera nenhuma configuração do Windows: se a Proteção do Sistema estiver desligada ou se o
/// Windows recusar por já existir um ponto recente (limite padrão de 24 h), apenas informa.
/// </summary>
public sealed class WindowsRestorePointService(ILogger<WindowsRestorePointService> logger) : IRestorePointService
{
    private const int ModifySettings = 12;      // RestorePointType: MODIFY_SETTINGS
    private const int BeginSystemChange = 100;  // EventType: BEGIN_SYSTEM_CHANGE
    private const uint ErrorServiceDisabled = 1058;

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken cancellationToken = default) =>
        Task.Run(() => Create(description), cancellationToken);

    private RestorePointResult Create(string description)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\default");
            scope.Connect();

            var before = LatestSequenceNumber(scope);

            using var systemRestore = new ManagementClass(scope, new ManagementPath("SystemRestore"), null);
            using var input = systemRestore.GetMethodParameters("CreateRestorePoint");
            input["Description"] = description;
            input["RestorePointType"] = ModifySettings;
            input["EventType"] = BeginSystemChange;

            using var output = systemRestore.InvokeMethod("CreateRestorePoint", input, null);
            var code = Convert.ToUInt32(output["ReturnValue"], System.Globalization.CultureInfo.InvariantCulture);

            if (code == ErrorServiceDisabled)
            {
                return new RestorePointResult(RestorePointStatus.Falhou,
                    "A Proteção do Sistema está desligada. Para ter pontos de restauração, ative-a em Configurações > Sistema > Sobre > Proteção do sistema.");
            }

            if (code != 0)
            {
                return new RestorePointResult(RestorePointStatus.Falhou, $"O Windows recusou criar o ponto de restauração (código {code}).");
            }

            var after = LatestSequenceNumber(scope);
            if (after is not null && after == before)
            {
                return new RestorePointResult(RestorePointStatus.JaExisteRecente,
                    "O Windows já tem um ponto de restauração recente e só permite criar um a cada 24 horas. Os snapshots do FragBoost continuam protegendo cada ajuste.");
            }

            return new RestorePointResult(RestorePointStatus.Criado, "Ponto de restauração do Windows criado.");
        }
        catch (UnauthorizedAccessException)
        {
            return new RestorePointResult(RestorePointStatus.Falhou, "É preciso abrir o FragBoost como administrador para criar pontos de restauração.");
        }
        catch (ManagementException ex)
        {
            logger.LogWarning(ex, "Erro do WMI ao criar ponto de restauração");
            return new RestorePointResult(RestorePointStatus.Falhou, $"Erro do Windows ao criar o ponto de restauração: {ex.Message}");
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            logger.LogWarning(ex, "Erro COM ao criar ponto de restauração");
            return new RestorePointResult(RestorePointStatus.Falhou, $"Erro do Windows ao criar o ponto de restauração: {ex.Message}");
        }
    }

    private static uint? LatestSequenceNumber(ManagementScope scope)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT SequenceNumber FROM SystemRestore"));
            uint? max = null;
            foreach (var item in searcher.Get())
            {
                using (item)
                {
                    var number = Convert.ToUInt32(item["SequenceNumber"], System.Globalization.CultureInfo.InvariantCulture);
                    if (max is null || number > max)
                    {
                        max = number;
                    }
                }
            }

            return max;
        }
        catch (ManagementException)
        {
            return null;
        }
    }
}
