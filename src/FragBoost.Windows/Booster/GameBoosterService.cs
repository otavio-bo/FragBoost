using System.Text.Json;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Windows.Memory;
using FragBoost.Windows.Power;
using FragBoost.Windows.Processes;
using FragBoost.Windows.Tweaks;
using Microsoft.Extensions.Logging;

namespace FragBoost.Windows.Booster;

public enum BoosterStatus
{
    /// <summary>Ativação automática desligada.</summary>
    Desligado,

    /// <summary>Esperando o cs2.exe abrir.</summary>
    AguardandoJogo,

    /// <summary>Ajustes de jogo aplicados.</summary>
    Ativo,
}

/// <summary>Preferências do Game Booster, guardadas como JSON na tabela config.</summary>
public sealed record BoosterSettings
{
    /// <summary>Ativa sozinho quando o cs2.exe abre. Desligado por padrão: nada é aplicado sem o usuário pedir.</summary>
    public bool AutoEnabled { get; init; }

    /// <summary>Plano de energia de jogo; <c>null</c> = não troca.</summary>
    public Guid? PowerPlanId { get; init; }

    /// <summary>Apps para fechar durante o jogo (nome do processo).</summary>
    public IReadOnlyList<string> AppsToClose { get; init; } = [];

    /// <summary>Prioridade "Acima do normal" para o CS2 (opcional).</summary>
    public bool RaiseCs2Priority { get; init; }

    /// <summary>Pausa a indexação do Windows (serviço Windows Search) durante o jogo.</summary>
    public bool PauseIndexing { get; init; }

    /// <summary>Libera a memória em espera quando ela passa do limite e a memória livre fica baixa (como o ISLC).</summary>
    public bool PurgeStandbyList { get; init; }
}

/// <summary>
/// Liga os ajustes de jogo quando o cs2.exe abre e desfaz tudo quando ele fecha.
/// Cada mudança passa pelo <see cref="TweakEngine"/> (snapshot + histórico); o Booster guarda o id
/// das mudanças que ele mesmo fez e desfaz só essas. Se o app fechar no meio de uma partida, as
/// mudanças pendentes são desfeitas na próxima abertura (ou quando o jogo fechar).
/// </summary>
public sealed class GameBoosterService : IDisposable
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly TweakEngine _engine;
    private readonly ConfigService _config;
    private readonly IProcessWatcher _watcher;
    private readonly IPowerPlanService _power;
    private readonly BoosterPowerPlanTweak _powerTweak;
    private readonly BoosterCloseAppsTweak _appsTweak;
    private readonly Cs2PriorityTweak _priorityTweak;
    private readonly BoosterPauseIndexingTweak _indexingTweak;
    private readonly IMemoryLists _memory;
    private readonly TimeProvider _time;
    private readonly ILogger<GameBoosterService> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly List<long> _active = [];
    private BoosterSettings _settings = new();
    private bool _started;
    private ITimer? _memoryTimer;
    private int _purges;

    /// <summary>Limites do ISLC: libera quando a lista em espera passa de 1 GB e a memória livre fica abaixo de 1 GB.</summary>
    public const long StandbyLimitBytes = 1L << 30;

    public const long FreeLimitBytes = 1L << 30;

    public static readonly TimeSpan MemoryCheckInterval = TimeSpan.FromSeconds(5);

    public GameBoosterService(
        TweakEngine engine,
        ConfigService config,
        IProcessWatcher watcher,
        IPowerPlanService power,
        BoosterPowerPlanTweak powerTweak,
        BoosterCloseAppsTweak appsTweak,
        Cs2PriorityTweak priorityTweak,
        BoosterPauseIndexingTweak indexingTweak,
        IMemoryLists memory,
        TimeProvider timeProvider,
        ILogger<GameBoosterService> logger)
    {
        _indexingTweak = indexingTweak;
        _memory = memory;
        _time = timeProvider;
        _engine = engine;
        _config = config;
        _watcher = watcher;
        _power = power;
        _powerTweak = powerTweak;
        _appsTweak = appsTweak;
        _priorityTweak = priorityTweak;
        _logger = logger;
        _watcher.Started += (_, pid) => _ = OnGameStartedAsync(pid);
        _watcher.Stopped += (_, _) => _ = OnGameStoppedAsync();
    }

    public event EventHandler? StatusChanged;

    public BoosterStatus Status { get; private set; } = BoosterStatus.Desligado;

    public string StatusText { get; private set; } = "Game Booster desligado.";

    /// <summary>Mensagens da última ativação ou desativação, para a tela mostrar.</summary>
    public IReadOnlyList<string> LastMessages { get; private set; } = [];

    public BoosterSettings Settings => _settings;

    public bool IsGameRunning => _watcher.RunningIds().Count > 0;

    public async Task<BoosterSettings> LoadSettingsAsync()
    {
        var json = await _config.GetAsync(ConfigKeys.BoosterSettings).ConfigureAwait(false);
        _settings = json is null
            ? new BoosterSettings { PowerPlanId = DefaultPowerPlan() }
            : JsonSerializer.Deserialize<BoosterSettings>(json, Json) ?? new BoosterSettings();
        return _settings;
    }

    public async Task SaveSettingsAsync(BoosterSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _settings = settings;
        await _config.SetAsync(ConfigKeys.BoosterSettings, JsonSerializer.Serialize(settings, Json)).ConfigureAwait(false);
        if (Status != BoosterStatus.Ativo)
        {
            SetStatus(IdleStatus(), IdleText());
        }

        if (settings.AutoEnabled && Status != BoosterStatus.Ativo && IsGameRunning && _started)
        {
            await ActivateAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Começa a observar o cs2.exe e desfaz mudanças que ficaram pendentes de uma execução anterior.</summary>
    public async Task StartAsync()
    {
        await LoadSettingsAsync().ConfigureAwait(false);
        var pending = await LoadActiveAsync().ConfigureAwait(false);
        _watcher.Start();
        _started = true;

        if (pending.Count > 0)
        {
            await _gate.WaitAsync().ConfigureAwait(false);
            try
            {
                _active.AddRange(pending);
            }
            finally
            {
                _gate.Release();
            }

            if (IsGameRunning)
            {
                SetStatus(BoosterStatus.Ativo, "Game Booster ativo (retomado de antes do app fechar).");
            }
            else
            {
                _logger.LogInformation("Game Booster: desfazendo {Count} mudanças pendentes de uma execução anterior", pending.Count);
                await DeactivateAsync().ConfigureAwait(false);
            }

            return;
        }

        SetStatus(IdleStatus(), IdleText());
        if (_settings.AutoEnabled && IsGameRunning)
        {
            await ActivateAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Para de observar e desfaz o que estiver ativo (chamado ao fechar o app).</summary>
    public async Task StopAsync()
    {
        _watcher.Stop();
        _started = false;
        if (Status == BoosterStatus.Ativo)
        {
            await DeactivateAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Aplica os ajustes de jogo escolhidos. Respeita o modo Simular.</summary>
    public async Task ActivateAsync(int? gameProcessId = null)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (Status == BoosterStatus.Ativo)
            {
                return;
            }

            var simulate = await _config.GetBoolAsync(ConfigKeys.SimulateMode).ConfigureAwait(false);
            var messages = new List<string>();

            if (_settings.PowerPlanId is { } plan)
            {
                _powerTweak.TargetPlanId = plan;
                await ApplyAsync(_powerTweak.Id, simulate, messages).ConfigureAwait(false);
            }

            if (_settings.AppsToClose.Count > 0)
            {
                _appsTweak.Apps = _settings.AppsToClose;
                await ApplyAsync(_appsTweak.Id, simulate, messages).ConfigureAwait(false);
            }

            if (_settings.RaiseCs2Priority)
            {
                _priorityTweak.ProcessId = gameProcessId ?? _watcher.RunningIds().Cast<int?>().FirstOrDefault();
                if (_priorityTweak.ProcessId is null)
                {
                    messages.Add("Prioridade do CS2: o jogo não está aberto.");
                }
                else
                {
                    await ApplyAsync(_priorityTweak.Id, simulate, messages).ConfigureAwait(false);
                }
            }

            if (_settings.PauseIndexing)
            {
                await ApplyAsync(_indexingTweak.Id, simulate, messages).ConfigureAwait(false);
            }

            if (_settings.PurgeStandbyList)
            {
                if (simulate)
                {
                    messages.Add("Modo Simular: a memória em espera seria liberada quando passar de 1 GB com menos de 1 GB livre.");
                }
                else
                {
                    _purges = 0;
                    _memoryTimer = _time.CreateTimer(_ => CheckMemory(), null, TimeSpan.Zero, MemoryCheckInterval);
                    messages.Add("Memória em espera: liberada sozinha quando passar de 1 GB com menos de 1 GB livre.");
                }
            }

            if (messages.Count == 0)
            {
                messages.Add("Nada escolhido para o Game Booster fazer. Escolha o plano de energia ou apps para fechar.");
            }

            await SaveActiveAsync().ConfigureAwait(false);
            LastMessages = messages;
            SetStatus(BoosterStatus.Ativo, simulate
                ? "Game Booster ativo em modo Simular: nada foi alterado."
                : "Game Booster ativo: ajustes de jogo aplicados.");
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Desfaz só as mudanças que o Game Booster fez, da mais nova para a mais antiga.</summary>
    public async Task DeactivateAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var messages = new List<string>();
            if (_memoryTimer is not null)
            {
                await _memoryTimer.DisposeAsync().ConfigureAwait(false);
                _memoryTimer = null;
                if (_purges > 0)
                {
                    messages.Add($"Memória em espera liberada {_purges} vez(es) durante o jogo.");
                }
            }

            var failed = 0;
            foreach (var id in Enumerable.Reverse(_active).ToList())
            {
                var result = await _engine.RevertChangeAsync(id).ConfigureAwait(false);
                if (result.Outcome != TweakOutcome.NadaParaReverter)
                {
                    messages.Add(result.Message);
                }

                if (!result.Succeeded)
                {
                    failed++;
                }
            }

            _active.Clear();
            await SaveActiveAsync().ConfigureAwait(false);
            if (failed > 0)
            {
                messages.Add("Algumas mudanças não puderam ser desfeitas. Elas continuam na tela Backups.");
            }

            LastMessages = messages.Count == 0 ? ["Nada para desfazer."] : messages;
            SetStatus(IdleStatus(), "Jogo fechado: ajustes do Game Booster desfeitos. " + IdleText());
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Confere as listas de memória e libera a em espera se passou dos limites. Chamado a cada 5 s com o jogo aberto.</summary>
    internal void CheckMemory()
    {
        try
        {
            var sizes = _memory.Read();
            if (sizes.StandbyBytes >= StandbyLimitBytes && sizes.FreeBytes < FreeLimitBytes)
            {
                _memory.PurgeStandby();
                Interlocked.Increment(ref _purges);
                _logger.LogInformation(
                    "Memória em espera liberada ({Standby} MB em espera, {Free} MB livres)",
                    sizes.StandbyBytes >> 20, sizes.FreeBytes >> 20);
            }
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível liberar a memória em espera");
            _memoryTimer?.Dispose();
            _memoryTimer = null;
        }
    }

    public void Dispose()
    {
        _memoryTimer?.Dispose();
        _watcher.Dispose();
        _gate.Dispose();
    }

    private async Task ApplyAsync(string tweakId, bool simulate, List<string> messages)
    {
        var result = await _engine.ApplyAsync(tweakId, simulate).ConfigureAwait(false);
        messages.Add(result.Message);
        if (result.Outcome == TweakOutcome.Aplicado && result.SnapshotId is { } id)
        {
            _active.Add(id);
        }
    }

    private async Task OnGameStartedAsync(int processId)
    {
        try
        {
            _logger.LogInformation("CS2 abriu (processo {Pid})", processId);
            if (_settings.AutoEnabled)
            {
                await ActivateAsync(processId).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao ativar o Game Booster");
        }
    }

    private async Task OnGameStoppedAsync()
    {
        try
        {
            _logger.LogInformation("CS2 fechou");
            if (Status == BoosterStatus.Ativo && !IsGameRunning)
            {
                await DeactivateAsync().ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao desativar o Game Booster");
        }
    }

    private BoosterStatus IdleStatus() => _settings.AutoEnabled ? BoosterStatus.AguardandoJogo : BoosterStatus.Desligado;

    private string IdleText() => _settings.AutoEnabled
        ? "Esperando o CS2 abrir."
        : "Ativação automática desligada.";

    private void SetStatus(BoosterStatus status, string text)
    {
        Status = status;
        StatusText = text;
        _logger.LogInformation("Game Booster: {Status} ({Text})", status, text);
        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    private Guid? DefaultPowerPlan()
    {
        try
        {
            var plans = _power.GetPlans();
            return (plans.FirstOrDefault(p => p.Id == KnownPowerPlans.UltimatePerformance)
                    ?? plans.FirstOrDefault(p => p.Id == KnownPowerPlans.HighPerformance)
                    ?? plans.FirstOrDefault(p => p.IsHighPerformance))?.Id;
        }
        catch (System.ComponentModel.Win32Exception)
        {
            return null;
        }
    }

    private async Task<List<long>> LoadActiveAsync()
    {
        var json = await _config.GetAsync(ConfigKeys.BoosterActiveChanges).ConfigureAwait(false);
        return json is null ? [] : JsonSerializer.Deserialize<List<long>>(json, Json) ?? [];
    }

    private Task SaveActiveAsync() =>
        _config.SetAsync(ConfigKeys.BoosterActiveChanges, _active.Count == 0 ? null : JsonSerializer.Serialize(_active, Json));
}
