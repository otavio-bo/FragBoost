using System.Globalization;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Desliga o limite de pacotes de rede que o agendador multimídia do Windows impõe enquanto toca áudio ou vídeo.
/// Experimental: o efeito no CS2 não é comprovado.
/// </summary>
public sealed class NetworkThrottlingTweak(IRegistryAccess registry) : RegistryDwordTweak(registry)
{
    /// <summary>0xFFFFFFFF desliga o limite. Sem o valor, o Windows usa 10.</summary>
    public static readonly RegistryDwordSetting Index = new(
        RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile", "NetworkThrottlingIndex",
        DesiredValue: unchecked((int)0xFFFFFFFF), ValueWhenAbsent: 10);

    public override string Id => KnownTweakIds.NetworkThrottlingOff;

    public override string Name => "Desligar o limite de rede do agendador multimídia";

    public override string Description =>
        "Enquanto toca áudio ou vídeo, o Windows limita quantos pacotes de rede processa por vez. Há relatos de ping mais "
        + "estável sem o limite, mas sem prova de ganho no CS2. Só mantenha se o seu teste mostrar melhora.";

    public override string WhatChanges =>
        @"Registro: HKLM\SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\NetworkThrottlingIndex = 0xFFFFFFFF (o padrão é 10).";

    public override TweakCategory Category => TweakCategory.Rede;

    public override RiskLevel Risk => RiskLevel.Baixo;

    public override Evidence Evidence => Evidence.Experimental;

    public override bool RequiresReboot => true;

    public override IReadOnlyList<RegistryDwordSetting> Settings { get; } = [Index];
}

/// <summary>
/// Desliga o algoritmo de Nagle (TcpAckFrequency e TCPNoDelay) nas placas de rede conectadas.
/// Experimental: o CS2 usa UDP, que não passa pelo Nagle.
/// </summary>
public sealed class NagleTweak(IRegistryAccess registry) : RegistryDwordTweak(registry)
{
    public const string InterfacesKey = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    private readonly IRegistryAccess _registry = registry;

    public override string Id => KnownTweakIds.NagleOff;

    public override string Name => "Desligar o algoritmo de Nagle";

    public override string Description =>
        "O Nagle junta pacotes TCP pequenos antes de enviar. O CS2 usa UDP, que não passa por ele, então o efeito na partida "
        + "é duvidoso; pode ajudar em jogos e apps que usam TCP. Só mantenha se o seu teste mostrar melhora.";

    public override string WhatChanges =>
        "Registro: TcpAckFrequency = 1 e TCPNoDelay = 1 em cada placa de rede conectada (HKLM\\" + InterfacesKey + "\\{placa}).";

    public override TweakCategory Category => TweakCategory.Rede;

    public override RiskLevel Risk => RiskLevel.Baixo;

    public override Evidence Evidence => Evidence.Experimental;

    public override bool RequiresReboot => true;

    /// <summary>Uma entrada por placa com endereço IP (as desconectadas ficam de fora).</summary>
    public override IReadOnlyList<RegistryDwordSetting> Settings =>
        _registry.GetSubKeyNames(RegistryHive.LocalMachine, InterfacesKey)
            .Where(HasAddress)
            .Order(StringComparer.OrdinalIgnoreCase)
            .SelectMany(id => new[]
            {
                new RegistryDwordSetting(RegistryHive.LocalMachine, $@"{InterfacesKey}\{id}", "TcpAckFrequency", DesiredValue: 1, ValueWhenAbsent: 2),
                new RegistryDwordSetting(RegistryHive.LocalMachine, $@"{InterfacesKey}\{id}", "TCPNoDelay", DesiredValue: 1, ValueWhenAbsent: 0),
            })
            .ToList();

    public override Task<TweakState> DetectAsync() =>
        Settings.Count == 0 ? Task.FromResult(TweakState.NaoSuportado) : base.DetectAsync();

    /// <summary>Restaura as placas que estavam no snapshot, mesmo que hoje estejam desconectadas.</summary>
    protected override IEnumerable<RegistryDwordSetting> SettingsToRevert(Snapshot original) =>
        original.Values.Keys
            .Select(RegistryPaths.Parse)
            .Where(p => p is not null)
            .Select(p => new RegistryDwordSetting(p!.Value.Hive, p.Value.SubKey, p.Value.Name, DesiredValue: 1));

    private bool HasAddress(string interfaceId)
    {
        var key = $@"{InterfacesKey}\{interfaceId}";
        if (_registry.GetValue(RegistryHive.LocalMachine, key, "DhcpIPAddress")?.Data is string dhcp && IsReal(dhcp))
        {
            return true;
        }

        return _registry.GetValue(RegistryHive.LocalMachine, key, "IPAddress")?.Data is string[] addresses && addresses.Any(IsReal);
    }

    private static bool IsReal(string address) =>
        !string.IsNullOrWhiteSpace(address) && address != "0.0.0.0"
        && System.Net.IPAddress.TryParse(address, out _);
}
