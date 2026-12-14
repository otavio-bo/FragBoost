using FluentAssertions;
using FragBoost.Core.Engine;
using FragBoost.Core.Tweaks;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace FragBoost.Tests.Windows;

public sealed class GameModeTweakTests
{
    private const string SubKey = @"Software\Microsoft\GameBar";
    private const string ValueName = "AutoGameModeEnabled";

    private readonly InMemoryRegistry _registry = new();
    private readonly GameModeTweak _tweak;

    public GameModeTweakTests()
    {
        _tweak = new GameModeTweak(_registry);
    }

    [Fact]
    public void Metadados_seguem_a_tabela_do_projeto()
    {
        _tweak.Id.Should().Be("windows.gamemode.on");
        _tweak.Category.Should().Be(TweakCategory.Windows);
        _tweak.Evidence.Should().Be(Evidence.Comprovado);
        _tweak.Risk.Should().Be(RiskLevel.Baixo);
        _tweak.RequiresReboot.Should().BeFalse();
        GameModeTweak.Setting.Path.Should().Be(@"HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled");
    }

    [Fact]
    public async Task Detectar_sem_valor_considera_ligado_que_e_o_padrao_do_Windows()
    {
        (await _tweak.DetectAsync()).Should().Be(TweakState.Aplicado);
    }

    [Fact]
    public async Task Detectar_com_valor_0_considera_desligado()
    {
        _registry.SetValue(RegistryHive.CurrentUser, SubKey, ValueName, 0, RegistryValueKind.DWord);
        (await _tweak.DetectAsync()).Should().Be(TweakState.NaoAplicado);
    }

    [Fact]
    public async Task Detectar_com_valor_1_considera_ligado()
    {
        _registry.SetValue(RegistryHive.CurrentUser, SubKey, ValueName, 1, RegistryValueKind.DWord);
        (await _tweak.DetectAsync()).Should().Be(TweakState.Aplicado);
    }

    [Fact]
    public async Task Aplicar_verificar_reverter_quando_o_valor_era_0()
    {
        _registry.SetValue(RegistryHive.CurrentUser, SubKey, ValueName, 0, RegistryValueKind.DWord);

        await TweakContract.ApplyVerifyRevertAsync(_tweak);

        _registry.GetValue(RegistryHive.CurrentUser, SubKey, ValueName)
            .Should().BeEquivalentTo(new { Data = 0, Kind = RegistryValueKind.DWord });
    }

    [Fact]
    public async Task Aplicar_verificar_reverter_quando_o_valor_nao_existia_apaga_o_valor()
    {
        await TweakContract.ApplyVerifyRevertAsync(_tweak);

        _registry.GetValue(RegistryHive.CurrentUser, SubKey, ValueName).Should().BeNull();
    }

    [Fact]
    public async Task Aplicar_verificar_reverter_preserva_tipo_diferente_de_DWORD()
    {
        _registry.SetValue(RegistryHive.CurrentUser, SubKey, ValueName, "0", RegistryValueKind.String);
        (await _tweak.DetectAsync()).Should().Be(TweakState.NaoAplicado);

        await TweakContract.ApplyVerifyRevertAsync(_tweak);

        _registry.GetValue(RegistryHive.CurrentUser, SubKey, ValueName)
            .Should().BeEquivalentTo(new { Data = "0", Kind = RegistryValueKind.String });
    }

    [Fact]
    public async Task Pelo_motor_aplica_grava_historico_e_desfazer_tudo_restaura()
    {
        await using var db = await TestDatabase.CreateAsync();
        _registry.SetValue(RegistryHive.CurrentUser, SubKey, ValueName, 0, RegistryValueKind.DWord);
        var engine = new TweakEngine([_tweak], db.Snapshots, db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);

        var applied = await engine.ApplyAsync(_tweak.Id);

        applied.Outcome.Should().Be(TweakOutcome.Aplicado);
        _registry.GetValue(RegistryHive.CurrentUser, SubKey, ValueName)!.Data.Should().Be(1);
        applied.OldValues.Should().ContainKey(GameModeTweak.Setting.Path).WhoseValue.Should().Be("DWord:0");
        applied.NewValues.Should().ContainKey(GameModeTweak.Setting.Path).WhoseValue.Should().Be("DWord:1");

        var reverted = await engine.RevertAllAsync();

        reverted.Should().ContainSingle().Which.Outcome.Should().Be(TweakOutcome.Revertido);
        _registry.GetValue(RegistryHive.CurrentUser, SubKey, ValueName)!.Data.Should().Be(0);
        (await db.History.GetAllAsync()).Select(h => h.Result).Should().Equal("sucesso", "sucesso");
    }

    [Fact]
    public async Task Pelo_motor_nao_altera_nada_se_ja_esta_ligado()
    {
        await using var db = await TestDatabase.CreateAsync();
        var restore = new FakeRestorePointService();
        var engine = new TweakEngine([_tweak], db.Snapshots, db.History, restore, NullLogger<TweakEngine>.Instance);

        var result = await engine.ApplyAsync(_tweak.Id);

        result.Outcome.Should().Be(TweakOutcome.JaAplicado);
        _registry.WriteCount.Should().Be(0);
        restore.Calls.Should().Be(0);
        (await db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
    }
}
