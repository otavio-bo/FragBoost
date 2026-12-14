using System.Diagnostics;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Power;
using FragBoost.Windows.Processes;

namespace FragBoost.Windows.Tweaks;

/// <summary>Game Booster: troca para o plano de energia de jogo enquanto o CS2 está aberto.</summary>
public sealed class BoosterPowerPlanTweak(IPowerPlanService power) : IOnDemandTweak
{
    public const string SnapshotKey = "power.activeScheme";

    /// <summary>Plano escolhido na tela do Game Booster.</summary>
    public Guid? TargetPlanId { get; set; }

    public string Id => KnownTweakIds.BoosterPowerPlan;

    public string Name => "Game Booster: plano de energia de jogo";

    public string Description => "Usa o plano de energia escolhido enquanto o CS2 está aberto e volta ao anterior quando o jogo fecha.";

    public string WhatChanges => "Troca o plano de energia ativo (Painel de Controle > Opções de Energia).";

    public TweakCategory Category => TweakCategory.GameBooster;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        if (TargetPlanId is not { } target || power.GetPlans().All(p => p.Id != target))
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(power.GetActivePlanId() == target ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        Task.FromResult(new Snapshot(Id, new Dictionary<string, string?> { [SnapshotKey] = power.GetActivePlanId().ToString() }));

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) => CaptureAsync();

    public Task ApplyAsync()
    {
        power.SetActivePlan(TargetPlanId ?? throw new InvalidOperationException("Nenhum plano de energia de jogo escolhido."));
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(TargetPlanId is { } t && power.GetActivePlanId() == t);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (!Guid.TryParse(original.Get(SnapshotKey), out var planId) || power.GetPlans().All(p => p.Id != planId))
        {
            throw new InvalidOperationException("O plano de energia anterior não existe mais neste PC.");
        }

        power.SetActivePlan(planId);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Game Booster: fecha os apps escolhidos pelo usuário quando o CS2 abre e reabre os mesmos
/// apps quando o jogo fecha. Processos protegidos (Windows, segurança, Steam, anti-cheats) nunca são fechados.
/// </summary>
public sealed class BoosterCloseAppsTweak(IProcessControl processes) : IOnDemandTweak
{
    private const string KeyPrefix = "app:";

    /// <summary>Quanto esperar o app fechar sozinho antes de encerrar à força.</summary>
    public TimeSpan Grace { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Quanto esperar um app reaberto aparecer.</summary>
    public TimeSpan ReopenTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>Apps escolhidos na tela do Game Booster (nome do processo).</summary>
    public IReadOnlyList<string> Apps { get; set; } = [];

    public string Id => KnownTweakIds.BoosterCloseApps;

    public string Name => "Game Booster: fechar apps durante o jogo";

    public string Description => "Fecha os apps da sua lista enquanto o CS2 está aberto, liberando processador e memória. Eles são reabertos quando o jogo fecha.";

    public string WhatChanges => "Fecha os apps escolhidos (à força se não fecharem em 5 s) e reabre depois. Trabalho não salvo nesses apps pode ser perdido.";

    public TweakCategory Category => TweakCategory.GameBooster;

    public RiskLevel Risk => RiskLevel.Medio;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => false;

    private IEnumerable<string> Targets => Apps
        .Select(ProtectedProcesses.Normalize)
        .Where(n => n.Length > 0 && !ProtectedProcesses.IsProtected(n))
        .Distinct(StringComparer.OrdinalIgnoreCase);

    public Task<TweakState> DetectAsync()
    {
        var targets = Targets.ToList();
        if (targets.Count == 0)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(targets.Any(IsRunning) ? TweakState.NaoAplicado : TweakState.Aplicado);
    }

    public Task<Snapshot> CaptureAsync() => CaptureAsync(Targets.Select(n => KeyPrefix + n).ToList());

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) =>
        Task.FromResult(new Snapshot(Id, keys.ToDictionary(k => k, k => RunningPath(k[KeyPrefix.Length..]))));

    public Task ApplyAsync()
    {
        foreach (var name in Targets.Where(IsRunning))
        {
            processes.Close(name, Grace);
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(!Targets.Any(IsRunning));

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        var reopened = new List<string>();
        foreach (var (key, path) in original.Values)
        {
            var name = key[KeyPrefix.Length..];
            if (!string.IsNullOrEmpty(path) && !IsRunning(name))
            {
                processes.StartAsUser(path);
                reopened.Add(name);
            }
        }

        var deadline = DateTime.UtcNow + ReopenTimeout;
        while (reopened.Any(n => !IsRunning(n)) && DateTime.UtcNow < deadline)
        {
            Thread.Sleep(250);
        }

        return Task.CompletedTask;
    }

    private bool IsRunning(string name) => processes.GetProcesses(name).Count > 0;

    private string? RunningPath(string name)
    {
        var running = processes.GetProcesses(name);
        return running.Count == 0 ? null : running.Select(p => p.Path).FirstOrDefault(p => p is not null) ?? string.Empty;
    }
}

/// <summary>
/// Game Booster (opcional): prioridade "Acima do normal" para o cs2.exe, como no Gerenciador de Tarefas.
/// Só muda a prioridade; o processo do jogo é aberto apenas com permissão de ajustar prioridade.
/// </summary>
public sealed class Cs2PriorityTweak(IProcessControl processes) : IOnDemandTweak
{
    private const string KeyPrefix = "priority:";
    private readonly Dictionary<string, string?> _ended = new(StringComparer.Ordinal);

    /// <summary>Id do processo do CS2 aberto agora.</summary>
    public int? ProcessId { get; set; }

    public string Id => KnownTweakIds.BoosterCs2Priority;

    public string Name => "Game Booster: prioridade do CS2 acima do normal";

    public string Description => "Dá ao CS2 preferência no processador sobre os outros programas abertos.";

    public string WhatChanges => "Prioridade do processo cs2.exe: Normal → Acima do normal, só enquanto o jogo está aberto.";

    public TweakCategory Category => TweakCategory.GameBooster;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        if (ProcessId is not { } pid || processes.GetPriority(pid) is not { } current)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(current is ProcessPriorityClass.AboveNormal or ProcessPriorityClass.High or ProcessPriorityClass.RealTime
            ? TweakState.Aplicado
            : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        CaptureAsync([KeyPrefix + (ProcessId ?? throw new InvalidOperationException("O CS2 não está aberto."))]);

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) =>
        Task.FromResult(new Snapshot(Id, keys.ToDictionary(k => k, Read)));

    public Task ApplyAsync()
    {
        processes.SetPriority(ProcessId ?? throw new InvalidOperationException("O CS2 não está aberto."), ProcessPriorityClass.AboveNormal);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() =>
        Task.FromResult(ProcessId is { } pid && processes.GetPriority(pid) == ProcessPriorityClass.AboveNormal);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, value) in original.Values)
        {
            var pid = int.Parse(key[KeyPrefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
            if (processes.GetPriority(pid) is null)
            {
                // O jogo já fechou: a prioridade acabou junto com o processo.
                _ended[key] = value;
                continue;
            }

            if (value is not null)
            {
                processes.SetPriority(pid, Enum.Parse<ProcessPriorityClass>(value));
            }
        }

        return Task.CompletedTask;
    }

    private string? Read(string key)
    {
        var pid = int.Parse(key[KeyPrefix.Length..], System.Globalization.CultureInfo.InvariantCulture);
        var current = processes.GetPriority(pid);
        if (current is null)
        {
            return _ended.TryGetValue(key, out var original) ? original : null;
        }

        return current.Value.ToString();
    }
}

/// <summary>
/// Game Booster: pausa a indexação de arquivos do Windows (serviço Windows Search) enquanto o CS2 está aberto
/// e volta a ligar quando o jogo fecha. A busca do Windows continua funcionando, só não indexa arquivos novos.
/// </summary>
public sealed class BoosterPauseIndexingTweak(FragBoost.Windows.Services.IServiceControl services) : IOnDemandTweak
{
    public const string SnapshotKey = "service:" + FragBoost.Windows.Services.AllowedServices.WindowsSearch;
    private const string Service = FragBoost.Windows.Services.AllowedServices.WindowsSearch;

    public string Id => KnownTweakIds.BoosterPauseIndexing;

    public string Name => "Game Booster: pausar a indexação do Windows";

    public string Description =>
        "A indexação lê o disco em segundo plano para a busca do Windows ficar rápida, e pode causar travadas em PCs com HD ou pouca memória.";

    public string WhatChanges => "Para o serviço Windows Search enquanto o CS2 está aberto e liga de novo quando o jogo fecha.";

    public TweakCategory Category => TweakCategory.GameBooster;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync() => Task.FromResult(services.IsRunning(Service) switch
    {
        null => TweakState.NaoSuportado,
        true => TweakState.NaoAplicado,
        false => TweakState.Aplicado,
    });

    public Task<Snapshot> CaptureAsync() => Task.FromResult(new Snapshot(Id, new Dictionary<string, string?>
    {
        [SnapshotKey] = services.IsRunning(Service) switch { null => null, true => "rodando", false => "parado" },
    }));

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys) => CaptureAsync();

    public Task ApplyAsync()
    {
        services.Stop(Service);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(services.IsRunning(Service) == false);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        if (original.Get(SnapshotKey) == "rodando")
        {
            services.Start(Service);
        }

        return Task.CompletedTask;
    }
}
