using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Desliga a Integridade da Memória (HVCI, parte da VBS). Reduz a segurança: a interface pede confirmação dupla
/// e o motor recusa aplicar sem ela. Não funciona quando a opção é travada pela empresa (política) ou pelo UEFI.
/// </summary>
public sealed class MemoryIntegrityTweak(IRegistryAccess registry) : RegistryDwordTweak(registry), ISecurityReducingTweak
{
    public const string ScenarioKey = @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity";
    public const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\DeviceGuard";

    public static readonly RegistryDwordSetting Enabled =
        new(RegistryHive.LocalMachine, ScenarioKey, "Enabled", DesiredValue: 0, ValueWhenAbsent: 0);

    private readonly IRegistryAccess _registry = registry;

    public override string Id => KnownTweakIds.MemoryIntegrityOff;

    public override string Name => "Desligar a Integridade da Memória (VBS)";

    public override string Description =>
        "A Integridade da Memória usa a virtualização do processador para proteger o núcleo do Windows, e isso custa "
        + "um pouco de desempenho em alguns PCs (geralmente poucos %). Só considere desligar se o benchmark mostrar ganho.";

    public override string WhatChanges =>
        "Desliga Segurança do Windows > Segurança do dispositivo > Isolamento de núcleo > Integridade da Memória. Vale depois de reiniciar.";

    public string SecurityWarning =>
        "Isso REDUZ A SEGURANÇA do seu PC. A Integridade da Memória impede que drivers maliciosos ou com defeito rodem no "
        + "núcleo do Windows; desligada, fica mais fácil um vírus se instalar como driver.\n\n"
        + "Alguns anti-cheats (por exemplo FACEIT e Vanguard) podem exigir que ela fique ligada.\n\n"
        + "Para ligar de novo: desfaça este ajuste no FragBoost ou ligue em Segurança do Windows > Segurança do dispositivo > "
        + "Isolamento de núcleo, e reinicie.";

    public override TweakCategory Category => TweakCategory.Windows;

    public override RiskLevel Risk => RiskLevel.Alto;

    public override Evidence Evidence => Evidence.Situacional;

    public override bool RequiresReboot => true;

    public override IReadOnlyList<RegistryDwordSetting> Settings { get; } = [Enabled];

    public override Task<TweakState> DetectAsync()
    {
        // Travada pelo UEFI ou configurada por política: o Windows ignora a mudança, então não mexemos.
        var locked = _registry.GetValue(RegistryHive.LocalMachine, ScenarioKey, "Locked")?.Data is int l && l != 0;
        var byPolicy = _registry.GetValue(RegistryHive.LocalMachine, PolicyKey, "HypervisorEnforcedCodeIntegrity") is not null;
        return locked || byPolicy ? Task.FromResult(TweakState.NaoSuportado) : base.DetectAsync();
    }
}
