using FragBoost.Core.Cs2;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Marca "Desabilitar otimizações de tela inteira" para o cs2.exe (Propriedades > Compatibilidade).
/// O valor fica no registro do usuário; nenhum arquivo do jogo é tocado. Outras opções de compatibilidade são mantidas.
/// </summary>
public sealed class Cs2FullscreenOptimizationsTweak(IRegistryAccess registry, ICs2Locator cs2) : ITweak
{
    public const string SubKey = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    public const string Flag = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

    public string Id => KnownTweakIds.Cs2FullscreenOptimizationsOff;

    public string Name => "Desativar as otimizações de tela cheia no CS2";

    public string Description =>
        "Em tela cheia, o Windows 10/11 roda o jogo num modo híbrido com a área de trabalho. Em alguns PCs desligar isso "
        + "reduz travadas ou atraso de entrada; em outros não muda nada. Grave um benchmark antes e depois.";

    public string WhatChanges =>
        "Marca \"Desabilitar otimizações de tela inteira\" nas propriedades de compatibilidade do cs2.exe (no registro do usuário, sem tocar nos arquivos do jogo).";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        var exe = cs2.Locate()?.ExecutablePath;
        if (exe is null)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(HasFlag(Read(exe)) ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync()
    {
        var exe = RequireExecutable();
        return Task.FromResult(new Snapshot(Id, new Dictionary<string, string?>
        {
            [KeyPrefix + exe] = RegistryValueCodec.Encode(registry.GetValue(RegistryHive.CurrentUser, SubKey, exe)),
        }));
    }

    public Task ApplyAsync()
    {
        var exe = RequireExecutable();
        registry.SetValue(RegistryHive.CurrentUser, SubKey, exe, Merge(Read(exe)), RegistryValueKind.String);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(HasFlag(Read(RequireExecutable())));

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, encoded) in original.Values)
        {
            var exe = key[KeyPrefix.Length..];
            var value = RegistryValueCodec.Decode(encoded);
            if (value is null)
            {
                registry.DeleteValue(RegistryHive.CurrentUser, SubKey, exe);
            }
            else
            {
                registry.SetValue(RegistryHive.CurrentUser, SubKey, exe, value.Data, value.Kind);
            }
        }

        return Task.CompletedTask;
    }

    private static string KeyPrefix => $@"HKCU\{SubKey}\";

    private string RequireExecutable() =>
        cs2.Locate()?.ExecutablePath ?? throw new InvalidOperationException("O CS2 não foi encontrado neste PC.");

    private string? Read(string exe) => registry.GetValue(RegistryHive.CurrentUser, SubKey, exe)?.Data as string;

    private static bool HasFlag(string? value) =>
        value?.Split(' ', StringSplitOptions.RemoveEmptyEntries).Contains(Flag, StringComparer.OrdinalIgnoreCase) == true;

    /// <summary>O valor tem o formato "~ FLAG1 FLAG2". Mantém as outras opções e acrescenta a nossa.</summary>
    internal static string Merge(string? existing)
    {
        var flags = (existing ?? string.Empty).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(f => f != "~")
            .ToList();
        if (!flags.Contains(Flag, StringComparer.OrdinalIgnoreCase))
        {
            flags.Add(Flag);
        }

        return "~ " + string.Join(' ', flags);
    }
}
