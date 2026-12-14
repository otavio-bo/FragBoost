namespace FragBoost.Core.Engine;

public enum RestorePointStatus
{
    /// <summary>Ponto de restauração criado agora.</summary>
    Criado,

    /// <summary>O Windows não criou outro porque já existe um recente (limite padrão: 1 a cada 24 h).</summary>
    JaExisteRecente,

    /// <summary>Não foi possível criar (Proteção do Sistema desligada, sem admin, erro do WMI...).</summary>
    Falhou,
}

public sealed record RestorePointResult(RestorePointStatus Status, string Message);

/// <summary>Cria pontos de restauração do Windows. A implementação real fica em FragBoost.Windows.</summary>
public interface IRestorePointService
{
    Task<RestorePointResult> CreateAsync(string description, CancellationToken cancellationToken = default);
}
