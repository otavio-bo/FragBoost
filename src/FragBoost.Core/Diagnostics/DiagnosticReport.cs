namespace FragBoost.Core.Diagnostics;

public enum IssueSeverity
{
    /// <summary>Só informação; não tira pontos.</summary>
    Info,
    Aviso,
    Importante,
    Critico,
}

/// <summary>Um problema encontrado, explicado em linguagem simples.</summary>
/// <param name="FixTweakId">Ajuste que resolve o problema (botão "Corrigir"), se houver.</param>
/// <param name="LinkUrl">Página oficial com a solução (por exemplo, driver), se houver.</param>
public sealed record DiagnosticIssue(
    string Id,
    string Title,
    string Explanation,
    IssueSeverity Severity,
    string? FixTweakId = null,
    string? LinkUrl = null,
    string? LinkText = null)
{
    public int Penalty => Severity switch
    {
        IssueSeverity.Critico => 20,
        IssueSeverity.Importante => 10,
        IssueSeverity.Aviso => 5,
        _ => 0,
    };
}

/// <summary>Resultado de uma varredura: nota de 0 a 100, problemas e os dados lidos.</summary>
public sealed record DiagnosticReport(
    int Score,
    IReadOnlyList<DiagnosticIssue> Issues,
    SystemFacts Facts,
    TimeSpan Duration,
    DateTimeOffset CreatedAt);

public interface ISystemScanner
{
    Task<DiagnosticReport> ScanAsync(CancellationToken cancellationToken = default);
}
