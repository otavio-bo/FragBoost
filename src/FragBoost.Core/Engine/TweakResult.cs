using FragBoost.Core.Tweaks;

namespace FragBoost.Core.Engine;

public enum TweakOutcome
{
    /// <summary>Aplicado e verificado.</summary>
    Aplicado,

    /// <summary>Já estava aplicado; nada foi alterado.</summary>
    JaAplicado,

    /// <summary>Não se aplica a este PC; nada foi alterado.</summary>
    NaoSuportado,

    /// <summary>Modo Simular: mostra o que mudaria, sem alterar nada.</summary>
    Simulado,

    /// <summary>A aplicação falhou e os valores originais foram restaurados.</summary>
    FalhouERevertido,

    /// <summary>A aplicação falhou e a restauração automática também falhou. O snapshot continua ativo.</summary>
    FalhouSemReverter,

    /// <summary>Valores originais restaurados e conferidos.</summary>
    Revertido,

    /// <summary>Não havia mudança ativa deste ajuste para desfazer.</summary>
    NadaParaReverter,

    /// <summary>A reversão não conseguiu restaurar os valores originais. O snapshot continua ativo.</summary>
    FalhouAoReverter,

    /// <summary>Ajuste que reduz a segurança chamado sem a confirmação dupla; nada foi alterado.</summary>
    PrecisaConfirmacao,
}

/// <summary>Resultado de uma operação do motor, pronto para a interface mostrar.</summary>
public sealed record TweakResult(
    string TweakId,
    TweakOutcome Outcome,
    string Message,
    IReadOnlyDictionary<string, string?>? OldValues = null,
    IReadOnlyDictionary<string, string?>? NewValues = null,
    RestorePointResult? RestorePoint = null,
    TweakState? StateBefore = null,
    long? SnapshotId = null)
{
    public bool Succeeded => Outcome is TweakOutcome.Aplicado
        or TweakOutcome.JaAplicado
        or TweakOutcome.NaoSuportado
        or TweakOutcome.Simulado
        or TweakOutcome.Revertido
        or TweakOutcome.NadaParaReverter;
}
