using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Desliga a captura do Game DVR / Xbox Game Bar, que pode gravar em segundo plano e custar FPS.
/// Sem os valores, o Windows trata a captura como ligada.
/// </summary>
public sealed class GameDvrTweak(IRegistryAccess registry) : RegistryDwordTweak(registry)
{
    public static readonly RegistryDwordSetting GameDvrEnabled =
        new(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled", DesiredValue: 0, ValueWhenAbsent: 1);

    public static readonly RegistryDwordSetting AppCaptureEnabled =
        new(RegistryHive.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", DesiredValue: 0, ValueWhenAbsent: 1);

    public override string Id => "windows.gamedvr.off";

    public override string Name => "Desligar a gravação em segundo plano (Game DVR)";

    public override string Description =>
        "A gravação de clipes do Windows pode ficar capturando o jogo o tempo todo e roubar desempenho, "
        + "principalmente o 1% low. Desligue se você não usa a Xbox Game Bar para gravar.";

    public override string WhatChanges =>
        "Desliga a captura de jogos da Xbox Game Bar (Configurações > Jogos > Capturas). A Game Bar continua instalada.";

    public override TweakCategory Category => TweakCategory.Windows;

    public override RiskLevel Risk => RiskLevel.Baixo;

    public override Evidence Evidence => Evidence.Comprovado;

    public override bool RequiresReboot => false;

    public override IReadOnlyList<RegistryDwordSetting> Settings { get; } = [GameDvrEnabled, AppCaptureEnabled];
}
