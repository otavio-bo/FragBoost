using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>Liga o agendamento de GPU acelerado por hardware (HAGS). Só faz efeito com placa e driver compatíveis.</summary>
public sealed class HagsTweak(IRegistryAccess registry) : RegistryDwordTweak(registry)
{
    public static readonly RegistryDwordSetting HwSchMode =
        new(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", DesiredValue: 2);

    public override string Id => KnownTweakIds.HagsOn;

    public override string Name => "Ligar o agendamento de GPU acelerado por hardware (HAGS)";

    public override string Description =>
        "A placa de vídeo passa a organizar a própria fila de trabalho. Em alguns PCs isso reduz um pouco a latência; "
        + "em outros não muda nada ou piora o 1% low. Grave um benchmark antes e depois.";

    public override string WhatChanges =>
        "Liga a opção de Configurações > Sistema > Vídeo > Elementos gráficos > Agendamento de GPU acelerado por hardware. "
        + "Só tem efeito se a placa e o driver forem compatíveis.";

    public override TweakCategory Category => TweakCategory.Windows;

    public override RiskLevel Risk => RiskLevel.Baixo;

    public override Evidence Evidence => Evidence.Situacional;

    public override bool RequiresReboot => true;

    public override IReadOnlyList<RegistryDwordSetting> Settings { get; } = [HwSchMode];
}
