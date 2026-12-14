using FluentAssertions;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Tweaks;
using Microsoft.Win32;

namespace FragBoost.Tests.Windows;

/// <summary>
/// Confere a implementação real do registro numa chave descartável
/// (HKCU\Software\FragBoost.Tests\{guid}), apagada ao fim. Não toca em nenhuma configuração do Windows.
/// </summary>
public sealed class RealRegistryTests : IDisposable
{
    private const string Root = @"Software\FragBoost.Tests";
    private readonly string _subKey = $@"{Root}\{Guid.NewGuid():N}";
    private readonly WindowsRegistryAccess _registry = new();

    [Fact]
    public async Task Aplicar_verificar_reverter_no_registro_real()
    {
        var tweak = new ScratchDwordTweak(_registry, _subKey);
        _registry.SetValue(RegistryHive.CurrentUser, _subKey, ScratchDwordTweak.Name_, 7, RegistryValueKind.DWord);

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        _registry.GetValue(RegistryHive.CurrentUser, _subKey, ScratchDwordTweak.Name_)
            .Should().BeEquivalentTo(new { Data = 7, Kind = RegistryValueKind.DWord });
    }

    [Fact]
    public async Task Reverter_apaga_o_valor_quando_ele_nao_existia()
    {
        var tweak = new ScratchDwordTweak(_registry, _subKey);

        await TweakContract.ApplyVerifyRevertAsync(tweak);

        _registry.GetValue(RegistryHive.CurrentUser, _subKey, ScratchDwordTweak.Name_).Should().BeNull();
    }

    public void Dispose()
    {
        using var root = RegistryKey.OpenBaseKey(RegistryHive.CurrentUser, RegistryView.Registry64);
        root.DeleteSubKeyTree(_subKey, throwOnMissingSubKey: false);
        using var parent = root.OpenSubKey(Root, writable: false);
        if (parent is { SubKeyCount: 0, ValueCount: 0 })
        {
            root.DeleteSubKey(Root, throwOnMissingSubKey: false);
        }
    }

    private sealed class ScratchDwordTweak(IRegistryAccess registry, string subKey) : RegistryDwordTweak(registry)
    {
        public const string Name_ = "TestValue";

        public override string Id => "test.registry.scratch";

        public override string Name => "Teste";

        public override string Description => "Teste";

        public override TweakCategory Category => TweakCategory.Windows;

        public override RiskLevel Risk => RiskLevel.Baixo;

        public override Evidence Evidence => Evidence.Comprovado;

        public override bool RequiresReboot => false;

        public override IReadOnlyList<RegistryDwordSetting> Settings { get; } =
            [new RegistryDwordSetting(RegistryHive.CurrentUser, subKey, Name_, DesiredValue: 1)];
    }
}
