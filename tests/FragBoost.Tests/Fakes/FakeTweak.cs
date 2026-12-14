using FragBoost.Core.Tweaks;

namespace FragBoost.Tests.Fakes;

/// <summary>
/// Ajuste controlável para testar o motor: guarda um único valor em memória
/// e permite simular falhas em cada etapa.
/// </summary>
public sealed class FakeTweak(string id = "test.fake", string? initialValue = "original", string desiredValue = "aplicado") : ITweak
{
    public const string Key = "fake.value";

    public string? Value { get; set; } = initialValue;

    public bool Supported { get; set; } = true;

    public bool ThrowOnApply { get; set; }

    public bool VerifyReturnsFalse { get; set; }

    public bool RevertDoesNothing { get; set; }

    /// <summary>Chamado no início de ApplyAsync, para conferir o que já foi gravado.</summary>
    public Func<Task>? OnApply { get; set; }

    public int ApplyCalls { get; private set; }

    public int RevertCalls { get; private set; }

    public string Id { get; } = id;

    public string Name => $"Ajuste de teste {Id}";

    public string Description => "Usado apenas nos testes.";

    public string WhatChanges => "Um valor em memória.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync() => Task.FromResult(
        !Supported ? TweakState.NaoSuportado
        : Value == desiredValue ? TweakState.Aplicado
        : TweakState.NaoAplicado);

    public Task<Snapshot> CaptureAsync() =>
        Task.FromResult(new Snapshot(Id, new Dictionary<string, string?> { [Key] = Value }));

    public async Task ApplyAsync()
    {
        ApplyCalls++;
        if (OnApply is not null)
        {
            await OnApply();
        }

        Value = desiredValue;
        if (ThrowOnApply)
        {
            throw new InvalidOperationException("falha simulada");
        }
    }

    public Task<bool> VerifyAsync() => Task.FromResult(!VerifyReturnsFalse && Value == desiredValue);

    public Task RevertAsync(Snapshot original)
    {
        RevertCalls++;
        if (!RevertDoesNothing)
        {
            Value = original.Get(Key);
        }

        return Task.CompletedTask;
    }
}
