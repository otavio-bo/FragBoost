using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Liga o Modo de Jogo do Windows (HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled = 1).
/// No Windows 10 1903+ e 11 ele já vem ligado quando o valor não existe; o ajuste só
/// age quando alguém o desligou (valor 0).
/// </summary>
public sealed class GameModeTweak(IRegistryAccess registry) : RegistryDwordTweak(registry)
{
    public static readonly RegistryDwordSetting Setting =
        new(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", DesiredValue: 1, ValueWhenAbsent: 1);

    public override string Id => "windows.gamemode.on";

    public override string Name => "Ligar o Modo de Jogo";

    public override string Description =>
        "Faz o Windows dar prioridade ao jogo aberto e evita que o Windows Update instale drivers "
        + "ou mostre avisos de reinício durante a partida.";

    public override string WhatChanges => "Liga a opção Configurações > Jogos > Modo de Jogo.";

    public override TweakCategory Category => TweakCategory.Windows;

    public override RiskLevel Risk => RiskLevel.Baixo;

    public override Evidence Evidence => Evidence.Comprovado;

    public override bool RequiresReboot => false;

    public override IReadOnlyList<RegistryDwordSetting> Settings { get; } = [Setting];
}
