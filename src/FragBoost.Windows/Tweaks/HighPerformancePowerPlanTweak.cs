using FragBoost.Core.Tweaks;
using FragBoost.Windows.Power;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Ativa um plano de energia de alto desempenho já existente no PC (Desempenho máximo, se houver;
/// senão Alto desempenho). Não cria nem apaga planos.
/// </summary>
public sealed class HighPerformancePowerPlanTweak(IPowerPlanService power) : ITweak
{
    public const string SnapshotKey = "power.activeScheme";

    public string Id => "windows.power.highperf";

    public string Name => "Plano de energia de alto desempenho";

    public string Description =>
        "Impede que o processador reduza a velocidade para economizar energia no meio da partida, "
        + "o que causa quedas de FPS e travadas.";

    public string WhatChanges =>
        "Troca o plano de energia ativo para \"Desempenho máximo\" ou \"Alto desempenho\". "
        + "O PC gasta um pouco mais de energia; em notebook, a bateria dura menos.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        var plans = power.GetPlans();
        if (FindTarget(plans) is null)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        var active = power.GetActivePlanId();
        var isHigh = plans.Any(p => p.Id == active && p.IsHighPerformance);
        return Task.FromResult(isHigh ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        Task.FromResult(new Snapshot(Id, new Dictionary<string, string?> { [SnapshotKey] = power.GetActivePlanId().ToString() }));

    public Task ApplyAsync()
    {
        var target = FindTarget(power.GetPlans())
                     ?? throw new InvalidOperationException("Este PC não tem um plano de energia de alto desempenho.");
        power.SetActivePlan(target.Id);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync()
    {
        var active = power.GetActivePlanId();
        return Task.FromResult(power.GetPlans().Any(p => p.Id == active && p.IsHighPerformance));
    }

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (!Guid.TryParse(original.Get(SnapshotKey), out var planId))
        {
            throw new InvalidOperationException("O snapshot não tem o plano de energia original.");
        }

        if (power.GetPlans().All(p => p.Id != planId))
        {
            throw new InvalidOperationException("O plano de energia original não existe mais neste PC.");
        }

        power.SetActivePlan(planId);
        return Task.CompletedTask;
    }

    /// <summary>Nome do plano ativo, para o diagnóstico.</summary>
    public PowerPlan? GetActivePlan()
    {
        var active = power.GetActivePlanId();
        return power.GetPlans().FirstOrDefault(p => p.Id == active);
    }

    private static PowerPlan? FindTarget(IReadOnlyList<PowerPlan> plans) =>
        plans.FirstOrDefault(p => p.Id == KnownPowerPlans.UltimatePerformance)
        ?? plans.FirstOrDefault(p => p.Id == KnownPowerPlans.HighPerformance)
        ?? plans.FirstOrDefault(p => p.IsHighPerformance);
}
