using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;
using Microsoft.Extensions.Logging;

namespace FragBoost.Core.Engine;

/// <summary>
/// Motor de ajustes: a única porta de entrada para alterar o sistema.
/// Ordem garantida ao aplicar: Detectar → ponto de restauração (1x por sessão) → Capturar →
/// gravar snapshot no SQLite → Aplicar → Verificar → registrar no histórico.
/// Se Aplicar ou Verificar falhar, o motor reverte sozinho para os valores do snapshot.
/// </summary>
public sealed class TweakEngine
{
    private readonly Dictionary<string, ITweak> _tweaks;
    private readonly SnapshotService _snapshots;
    private readonly HistoryService _history;
    private readonly IRestorePointService _restorePoints;
    private readonly ILogger<TweakEngine> _logger;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RestorePointResult? _sessionRestorePoint;

    public TweakEngine(
        IEnumerable<ITweak> tweaks,
        SnapshotService snapshots,
        HistoryService history,
        IRestorePointService restorePoints,
        ILogger<TweakEngine> logger)
    {
        _tweaks = new Dictionary<string, ITweak>(StringComparer.Ordinal);
        foreach (var tweak in tweaks)
        {
            if (!_tweaks.TryAdd(tweak.Id, tweak))
            {
                throw new ArgumentException($"Dois ajustes com o mesmo Id: {tweak.Id}", nameof(tweaks));
            }
        }

        _snapshots = snapshots;
        _history = history;
        _restorePoints = restorePoints;
        _logger = logger;
    }

    public IReadOnlyCollection<ITweak> Tweaks => _tweaks.Values;

    /// <summary>Ponto de restauração desta sessão, se já houve tentativa.</summary>
    public RestorePointResult? SessionRestorePoint => _sessionRestorePoint;

    public ITweak GetTweak(string tweakId) =>
        _tweaks.TryGetValue(tweakId, out var tweak)
            ? tweak
            : throw new KeyNotFoundException($"Ajuste desconhecido: {tweakId}");

    /// <summary>Estado atual de um ajuste. Erros de leitura viram <see cref="TweakState.NaoSuportado"/>.</summary>
    public async Task<TweakState> DetectAsync(string tweakId)
    {
        var tweak = GetTweak(tweakId);
        try
        {
            return await tweak.DetectAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Não foi possível detectar {TweakId}", tweakId);
            return TweakState.NaoSuportado;
        }
    }

    /// <summary>Estado de todos os ajustes, só leitura.</summary>
    public async Task<IReadOnlyDictionary<string, TweakState>> DetectAllAsync()
    {
        var result = new Dictionary<string, TweakState>(StringComparer.Ordinal);
        foreach (var id in _tweaks.Keys)
        {
            result[id] = await DetectAsync(id).ConfigureAwait(false);
        }

        return result;
    }

    /// <summary>Modo Simular: diz o que mudaria, sem alterar nada nem gravar snapshot.</summary>
    public async Task<TweakResult> SimulateAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        var tweak = GetTweak(tweakId);
        var state = await tweak.DetectAsync().ConfigureAwait(false);
        var current = state == TweakState.NaoSuportado ? null : (await tweak.CaptureAsync().ConfigureAwait(false)).Values;

        var message = state switch
        {
            TweakState.Aplicado => $"\"{tweak.Name}\" já está aplicado. Nada seria alterado.",
            TweakState.NaoSuportado => $"\"{tweak.Name}\" não se aplica a este PC.",
            _ => $"Simulação: \"{tweak.Name}\" seria aplicado. O que muda: {tweak.WhatChanges}"
                 + (tweak.RequiresReboot ? " Precisa reiniciar." : string.Empty),
        };

        _logger.LogInformation("Simular {TweakId}: estado {State}, valores atuais {Values}", tweakId, state, FormatValues(current));
        return new TweakResult(tweakId, TweakOutcome.Simulado, message, OldValues: current, StateBefore: state);
    }

    /// <summary>Aplica um ajuste. Com <paramref name="simulate"/> = true, equivale a <see cref="SimulateAsync"/>.</summary>
    public Task<TweakResult> ApplyAsync(string tweakId, bool simulate = false, CancellationToken cancellationToken = default) =>
        ApplyAsync(tweakId, simulate, securityRiskAccepted: false, cancellationToken);

    /// <param name="securityRiskAccepted">
    /// Só true depois da confirmação dupla do usuário. Sem ela, ajustes que reduzem a segurança não são aplicados.
    /// </param>
    public async Task<TweakResult> ApplyAsync(string tweakId, bool simulate, bool securityRiskAccepted, CancellationToken cancellationToken = default)
    {
        if (simulate)
        {
            return await SimulateAsync(tweakId, cancellationToken).ConfigureAwait(false);
        }

        var tweak = GetTweak(tweakId);
        if (tweak is ISecurityReducingTweak && !securityRiskAccepted)
        {
            return new TweakResult(tweakId, TweakOutcome.PrecisaConfirmacao, $"\"{tweak.Name}\" reduz a segurança do Windows e precisa da confirmação dupla.");
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var state = await tweak.DetectAsync().ConfigureAwait(false);
            if (state == TweakState.NaoSuportado)
            {
                return new TweakResult(tweakId, TweakOutcome.NaoSuportado, $"\"{tweak.Name}\" não se aplica a este PC.", StateBefore: state);
            }

            if (state == TweakState.Aplicado)
            {
                return new TweakResult(tweakId, TweakOutcome.JaAplicado, $"\"{tweak.Name}\" já estava aplicado.", StateBefore: state);
            }

            var restorePoint = await EnsureSessionRestorePointAsync(cancellationToken).ConfigureAwait(false);

            // Snapshot gravado ANTES de qualquer mudança.
            var captured = await tweak.CaptureAsync().ConfigureAwait(false);
            var snapshot = await _snapshots.SaveAsync(captured with { TweakId = tweakId }, cancellationToken).ConfigureAwait(false);
            var oldJson = snapshot.ToJson();

            Exception? failure = null;
            var verified = false;
            try
            {
                await tweak.ApplyAsync().ConfigureAwait(false);
                verified = await tweak.VerifyAsync().ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                failure = ex;
            }

            if (verified)
            {
                var after = (await tweak.CaptureAsync().ConfigureAwait(false)).Values;
                var newJson = Snapshot.SerializeValues(after);
                await _history.AddAsync(tweakId, HistoryAction.Aplicar, "sucesso", oldJson, newJson, cancellationToken: cancellationToken).ConfigureAwait(false);
                _logger.LogInformation("Aplicado {TweakId}: antes {Old} depois {New}", tweakId, oldJson, newJson);
                return new TweakResult(tweakId, TweakOutcome.Aplicado, $"\"{tweak.Name}\" aplicado.", snapshot.Values, after, restorePoint, state, snapshot.Id);
            }

            var reason = failure?.Message ?? "a verificação não confirmou a mudança";
            _logger.LogWarning(failure, "Falha ao aplicar {TweakId}: {Reason}. Revertendo automaticamente.", tweakId, reason);

            var rollback = await RevertSnapshotAsync(tweak, snapshot, cancellationToken).ConfigureAwait(false);
            if (rollback.ok)
            {
                await _history.AddAsync(tweakId, HistoryAction.Aplicar, "falhou_revertido", oldJson, oldJson, reason, cancellationToken).ConfigureAwait(false);
                return new TweakResult(
                    tweakId,
                    TweakOutcome.FalhouERevertido,
                    $"Não foi possível aplicar \"{tweak.Name}\" ({reason}). Os valores originais foram restaurados.",
                    snapshot.Values,
                    snapshot.Values,
                    restorePoint,
                    state);
            }

            await _history.AddAsync(tweakId, HistoryAction.Aplicar, "falhou_sem_reverter", oldJson, Snapshot.SerializeValues(rollback.current ?? new Dictionary<string, string?>()), $"{reason}; reversão: {rollback.error}", cancellationToken).ConfigureAwait(false);
            return new TweakResult(
                tweakId,
                TweakOutcome.FalhouSemReverter,
                $"Não foi possível aplicar \"{tweak.Name}\" ({reason}) e a restauração automática também falhou ({rollback.error}). Use \"Desfazer tudo\" ou o ponto de restauração do Windows.",
                snapshot.Values,
                rollback.current,
                restorePoint,
                state);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>"Desfazer este": volta o ajuste aos valores de antes da primeira aplicação ainda ativa.</summary>
    public async Task<TweakResult> RevertAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        var tweak = GetTweak(tweakId);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var active = (await _snapshots.GetAllActiveAsync(cancellationToken).ConfigureAwait(false))
                .Where(s => s.TweakId == tweakId)
                .ToList();
            if (active.Count == 0)
            {
                return new TweakResult(tweakId, TweakOutcome.NadaParaReverter, $"\"{tweak.Name}\" não tem mudanças para desfazer.");
            }

            TweakResult? last = null;
            foreach (var snapshot in active) // do mais novo para o mais antigo
            {
                last = await RevertOneAsync(tweak, snapshot, cancellationToken).ConfigureAwait(false);
                if (!last.Succeeded)
                {
                    return last;
                }
            }

            return last!;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Desfaz uma mudança específica (o snapshot de uma aplicação). Usado pelo Game Booster, que
    /// desfaz só o que ele mesmo aplicou, sem mexer em mudanças permanentes do usuário.
    /// </summary>
    public async Task<TweakResult> RevertChangeAsync(long snapshotId, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = (await _snapshots.GetAllActiveAsync(cancellationToken).ConfigureAwait(false))
                .FirstOrDefault(s => s.Id == snapshotId);
            if (snapshot is null)
            {
                return new TweakResult(string.Empty, TweakOutcome.NadaParaReverter, "Essa mudança já foi desfeita.");
            }

            return await RevertOneAsync(GetTweak(snapshot.TweakId), snapshot, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>"Desfazer tudo": reverte todas as mudanças ativas, da mais nova para a mais antiga.</summary>
    public async Task<IReadOnlyList<TweakResult>> RevertAllAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var results = new List<TweakResult>();
            foreach (var snapshot in await _snapshots.GetAllActiveAsync(cancellationToken).ConfigureAwait(false))
            {
                if (!_tweaks.TryGetValue(snapshot.TweakId, out var tweak))
                {
                    _logger.LogWarning("Snapshot {SnapshotId} é de um ajuste que não existe mais: {TweakId}", snapshot.Id, snapshot.TweakId);
                    results.Add(new TweakResult(snapshot.TweakId, TweakOutcome.FalhouAoReverter, $"O ajuste \"{snapshot.TweakId}\" não existe nesta versão do app."));
                    continue;
                }

                results.Add(await RevertOneAsync(tweak, snapshot, cancellationToken).ConfigureAwait(false));
            }

            return results;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<TweakResult> RevertOneAsync(ITweak tweak, Snapshot snapshot, CancellationToken cancellationToken)
    {
        var before = (await CaptureLikeAsync(tweak, snapshot).ConfigureAwait(false)).Values;
        var beforeJson = Snapshot.SerializeValues(before);
        var rollback = await RevertSnapshotAsync(tweak, snapshot, cancellationToken).ConfigureAwait(false);

        if (rollback.ok)
        {
            await _history.AddAsync(tweak.Id, HistoryAction.Reverter, "sucesso", beforeJson, snapshot.ToJson(), cancellationToken: cancellationToken).ConfigureAwait(false);
            _logger.LogInformation("Revertido {TweakId}: antes {Old} depois {New}", tweak.Id, beforeJson, snapshot.ToJson());
            return new TweakResult(tweak.Id, TweakOutcome.Revertido, $"\"{tweak.Name}\" voltou ao valor original.", before, snapshot.Values);
        }

        var currentJson = Snapshot.SerializeValues(rollback.current ?? new Dictionary<string, string?>());
        await _history.AddAsync(tweak.Id, HistoryAction.Reverter, "falhou", beforeJson, currentJson, rollback.error, cancellationToken).ConfigureAwait(false);
        return new TweakResult(tweak.Id, TweakOutcome.FalhouAoReverter, $"Não foi possível desfazer \"{tweak.Name}\": {rollback.error}", before, rollback.current);
    }

    /// <summary>Chama RevertAsync do ajuste e confere se os valores voltaram a ser os do snapshot.</summary>
    private async Task<(bool ok, string? error, IReadOnlyDictionary<string, string?>? current)> RevertSnapshotAsync(
        ITweak tweak, Snapshot snapshot, CancellationToken cancellationToken)
    {
        try
        {
            await tweak.RevertAsync(snapshot).ConfigureAwait(false);
            var current = (await CaptureLikeAsync(tweak, snapshot).ConfigureAwait(false)).Values;
            if (!SameValues(snapshot.Values, current))
            {
                _logger.LogError("Reversão de {TweakId} não restaurou os valores. Esperado {Expected}, atual {Current}", tweak.Id, snapshot.ToJson(), Snapshot.SerializeValues(current));
                return (false, "os valores atuais não batem com os originais", current);
            }

            await _snapshots.MarkRevertedAsync(snapshot.Id, cancellationToken).ConfigureAwait(false);
            return (true, null, current);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Erro ao reverter {TweakId}", tweak.Id);
            return (false, ex.Message, null);
        }
    }

    /// <summary>Captura as mesmas chaves do snapshot (ajustes sob demanda) ou o estado normal do ajuste.</summary>
    private static Task<Snapshot> CaptureLikeAsync(ITweak tweak, Snapshot snapshot) =>
        tweak is IOnDemandTweak onDemand
            ? onDemand.CaptureAsync(snapshot.Values.Keys.ToList())
            : tweak.CaptureAsync();

    private async Task<RestorePointResult> EnsureSessionRestorePointAsync(CancellationToken cancellationToken)
    {
        if (_sessionRestorePoint is not null)
        {
            return _sessionRestorePoint;
        }

        try
        {
            _sessionRestorePoint = await _restorePoints.CreateAsync("FragBoost: antes dos ajustes", cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _sessionRestorePoint = new RestorePointResult(RestorePointStatus.Falhou, ex.Message);
        }

        if (_sessionRestorePoint.Status == RestorePointStatus.Falhou)
        {
            _logger.LogWarning("Ponto de restauração não criado: {Message}. Seguindo apenas com os snapshots do FragBoost.", _sessionRestorePoint.Message);
        }
        else
        {
            _logger.LogInformation("Ponto de restauração: {Status} ({Message})", _sessionRestorePoint.Status, _sessionRestorePoint.Message);
        }

        return _sessionRestorePoint;
    }

    private static bool SameValues(IReadOnlyDictionary<string, string?> expected, IReadOnlyDictionary<string, string?> actual) =>
        expected.Count == actual.Count
        && expected.All(pair => actual.TryGetValue(pair.Key, out var value) && string.Equals(pair.Value, value, StringComparison.Ordinal));

    private static string FormatValues(IReadOnlyDictionary<string, string?>? values) =>
        values is null ? "(nenhum)" : Snapshot.SerializeValues(values);
}
