namespace FragBoost.Core.Tweaks;

/// <summary>
/// Contrato de um ajuste. Todo ajuste do app implementa esta interface e só é
/// executado através do <see cref="Engine.TweakEngine"/>, que grava o snapshot antes de qualquer mudança.
/// </summary>
public interface ITweak
{
    /// <summary>Identificador estável, por exemplo "windows.power.highperf".</summary>
    string Id { get; }

    /// <summary>Nome em PT-BR mostrado na interface.</summary>
    string Name { get; }

    /// <summary>Por que o ajuste ajuda, em linguagem simples.</summary>
    string Description { get; }

    /// <summary>O que exatamente é alterado no PC (mostrado antes de aplicar).</summary>
    string WhatChanges { get; }

    TweakCategory Category { get; }

    RiskLevel Risk { get; }

    Evidence Evidence { get; }

    bool RequiresReboot { get; }

    /// <summary>Lê o estado atual sem alterar nada.</summary>
    Task<TweakState> DetectAsync();

    /// <summary>Lê e devolve os valores originais que o ajuste vai alterar, sem alterar nada.</summary>
    Task<Snapshot> CaptureAsync();

    Task ApplyAsync();

    /// <summary>Confirma que o ajuste ficou aplicado.</summary>
    Task<bool> VerifyAsync();

    /// <summary>Restaura exatamente os valores do snapshot.</summary>
    Task RevertAsync(Snapshot original);
}
