using FluentAssertions;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Tests.Fakes;
using Microsoft.Extensions.Logging.Abstractions;

namespace FragBoost.Tests.Core;

public sealed class TweakEngineTests : IAsyncLifetime
{
    private TestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private TweakEngine CreateEngine(FakeRestorePointService? restore = null, params FakeTweak[] tweaks) =>
        new(tweaks, _db.Snapshots, _db.History, restore ?? new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);

    [Fact]
    public async Task Grava_o_snapshot_antes_de_aplicar()
    {
        var tweak = new FakeTweak();
        var engine = CreateEngine(tweaks: tweak);
        FragBoost.Core.Tweaks.Snapshot? seenDuringApply = null;
        tweak.OnApply = async () => seenDuringApply = await _db.Snapshots.GetLatestActiveAsync(tweak.Id);

        await engine.ApplyAsync(tweak.Id);

        seenDuringApply.Should().NotBeNull("o snapshot precisa estar no SQLite quando ApplyAsync roda");
        seenDuringApply!.Get(FakeTweak.Key).Should().Be("original");
    }

    [Fact]
    public async Task Aplica_verifica_e_registra_valor_antigo_e_novo_no_historico()
    {
        var tweak = new FakeTweak();
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.Aplicado);
        result.Succeeded.Should().BeTrue();
        tweak.Value.Should().Be("aplicado");

        var history = await _db.History.GetAllAsync();
        history.Should().ContainSingle();
        history[0].Action.Should().Be(HistoryAction.Aplicar);
        history[0].Result.Should().Be("sucesso");
        history[0].OldValuesJson.Should().Contain("original");
        history[0].NewValuesJson.Should().Contain("aplicado");
    }

    [Fact]
    public async Task Modo_simular_nao_altera_nada()
    {
        var tweak = new FakeTweak();
        var restore = new FakeRestorePointService();
        var engine = CreateEngine(restore, tweak);

        var result = await engine.ApplyAsync(tweak.Id, simulate: true);

        result.Outcome.Should().Be(TweakOutcome.Simulado);
        result.OldValues.Should().ContainKey(FakeTweak.Key).WhoseValue.Should().Be("original");
        tweak.ApplyCalls.Should().Be(0);
        tweak.Value.Should().Be("original");
        restore.Calls.Should().Be(0);
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
        (await _db.History.GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Verificacao_que_falha_dispara_reversao_automatica()
    {
        var tweak = new FakeTweak { VerifyReturnsFalse = true };
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.FalhouERevertido);
        tweak.Value.Should().Be("original");
        tweak.RevertCalls.Should().Be(1);
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
        (await _db.History.GetAllAsync()).Single().Result.Should().Be("falhou_revertido");
    }

    [Fact]
    public async Task Excecao_ao_aplicar_dispara_reversao_automatica()
    {
        var tweak = new FakeTweak { ThrowOnApply = true };
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.FalhouERevertido);
        result.Message.Should().Contain("falha simulada");
        tweak.Value.Should().Be("original");
    }

    [Fact]
    public async Task Se_a_reversao_automatica_falha_o_snapshot_continua_ativo()
    {
        var tweak = new FakeTweak { VerifyReturnsFalse = true, RevertDoesNothing = true };
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.FalhouSemReverter);
        result.Succeeded.Should().BeFalse();
        (await _db.Snapshots.GetAllActiveAsync()).Should().ContainSingle()
            .Which.Get(FakeTweak.Key).Should().Be("original");
    }

    [Fact]
    public async Task Ajuste_ja_aplicado_nao_e_alterado()
    {
        var tweak = new FakeTweak(initialValue: "aplicado");
        var restore = new FakeRestorePointService();
        var engine = CreateEngine(restore, tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.JaAplicado);
        tweak.ApplyCalls.Should().Be(0);
        restore.Calls.Should().Be(0);
    }

    [Fact]
    public async Task Ajuste_nao_suportado_nao_e_alterado()
    {
        var tweak = new FakeTweak { Supported = false };
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.NaoSuportado);
        tweak.ApplyCalls.Should().Be(0);
    }

    [Fact]
    public async Task Cria_ponto_de_restauracao_uma_vez_por_sessao()
    {
        var restore = new FakeRestorePointService();
        var a = new FakeTweak("test.a");
        var b = new FakeTweak("test.b");
        var engine = CreateEngine(restore, a, b);

        var first = await engine.ApplyAsync(a.Id);
        await engine.ApplyAsync(b.Id);

        restore.Calls.Should().Be(1);
        first.RestorePoint!.Status.Should().Be(RestorePointStatus.Criado);
        engine.SessionRestorePoint!.Status.Should().Be(RestorePointStatus.Criado);
    }

    [Fact]
    public async Task Falha_no_ponto_de_restauracao_nao_impede_o_ajuste_e_e_informada()
    {
        var restore = new FakeRestorePointService(RestorePointStatus.Falhou);
        var tweak = new FakeTweak();
        var engine = CreateEngine(restore, tweak);

        var result = await engine.ApplyAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.Aplicado);
        result.RestorePoint!.Status.Should().Be(RestorePointStatus.Falhou);
        (await _db.Snapshots.GetAllActiveAsync()).Should().ContainSingle();
    }

    [Fact]
    public async Task Desfazer_tudo_restaura_todos_do_mais_novo_para_o_mais_antigo()
    {
        var a = new FakeTweak("test.a", initialValue: "a0");
        var b = new FakeTweak("test.b", initialValue: null);
        var engine = CreateEngine(tweaks: [a, b]);
        await engine.ApplyAsync(a.Id);
        await engine.ApplyAsync(b.Id);

        var results = await engine.RevertAllAsync();

        results.Select(r => r.TweakId).Should().Equal("test.b", "test.a");
        results.Should().OnlyContain(r => r.Outcome == TweakOutcome.Revertido);
        a.Value.Should().Be("a0");
        b.Value.Should().BeNull("o valor não existia antes e deve voltar a não existir");
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Desfazer_este_so_reverte_o_ajuste_escolhido()
    {
        var a = new FakeTweak("test.a");
        var b = new FakeTweak("test.b");
        var engine = CreateEngine(tweaks: [a, b]);
        await engine.ApplyAsync(a.Id);
        await engine.ApplyAsync(b.Id);

        var result = await engine.RevertAsync(a.Id);

        result.Outcome.Should().Be(TweakOutcome.Revertido);
        a.Value.Should().Be("original");
        b.Value.Should().Be("aplicado");
        (await _db.Snapshots.GetAllActiveAsync()).Should().ContainSingle().Which.TweakId.Should().Be("test.b");
    }

    [Fact]
    public async Task Reverter_confere_os_valores_e_acusa_quando_nao_restaurou()
    {
        var tweak = new FakeTweak();
        var engine = CreateEngine(tweaks: tweak);
        await engine.ApplyAsync(tweak.Id);
        tweak.RevertDoesNothing = true;

        var result = await engine.RevertAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.FalhouAoReverter);
        (await _db.Snapshots.GetAllActiveAsync()).Should().ContainSingle("o snapshot fica ativo para tentar de novo");
    }

    [Fact]
    public async Task Reverter_sem_mudancas_ativas_nao_faz_nada()
    {
        var tweak = new FakeTweak();
        var engine = CreateEngine(tweaks: tweak);

        var result = await engine.RevertAsync(tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.NadaParaReverter);
        tweak.RevertCalls.Should().Be(0);
    }

    [Fact]
    public void Ids_duplicados_sao_rejeitados()
    {
        var act = () => CreateEngine(tweaks: [new FakeTweak("x"), new FakeTweak("x")]);
        act.Should().Throw<ArgumentException>();
    }

    [Fact]
    public async Task Ajuste_desconhecido_gera_erro_claro()
    {
        var engine = CreateEngine();
        var act = () => engine.ApplyAsync("nao.existe");
        await act.Should().ThrowAsync<KeyNotFoundException>();
    }
}
