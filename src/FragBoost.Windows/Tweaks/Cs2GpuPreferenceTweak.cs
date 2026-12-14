using FragBoost.Core.Cs2;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Em PCs com duas placas de vídeo (notebooks híbridos), manda o Windows rodar o cs2.exe na placa
/// de alto desempenho. É a mesma opção de Configurações > Vídeo > Elementos gráficos.
/// O valor é gravado no registro do usuário; nenhum arquivo do jogo é tocado.
/// </summary>
public sealed class Cs2GpuPreferenceTweak(IRegistryAccess registry, IGpuAdapterInfo gpus, ICs2Locator cs2) : ITweak
{
    public const string SubKey = @"Software\Microsoft\DirectX\UserGpuPreferences";
    private const string PreferenceName = "GpuPreference";
    private const string HighPerformance = "2";

    public string Id => "windows.gpu.cs2highperf";

    public string Name => "Placa de vídeo dedicada para o CS2";

    public string Description =>
        "Em notebooks com vídeo integrado e dedicado, o Windows às vezes roda o jogo na placa mais fraca. "
        + "Isso garante que o CS2 use a placa de alto desempenho.";

    public string WhatChanges =>
        "Define \"Alto desempenho\" para o cs2.exe em Configurações > Sistema > Vídeo > Elementos gráficos.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        var exe = ExecutablePath();
        if (exe is null || gpus.GetAdapters().Physical().Count < 2)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(HasHighPerformance(Read(exe)) ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync()
    {
        var exe = RequireExecutable();
        var current = registry.GetValue(RegistryHive.CurrentUser, SubKey, exe);
        return Task.FromResult(new Snapshot(Id, new Dictionary<string, string?> { [KeyFor(exe)] = RegistryValueCodec.Encode(current) }));
    }

    public Task ApplyAsync()
    {
        var exe = RequireExecutable();
        registry.SetValue(RegistryHive.CurrentUser, SubKey, exe, Merge(Read(exe)), RegistryValueKind.String);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(HasHighPerformance(Read(RequireExecutable())));

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, encoded) in original.Values)
        {
            var exe = key[(KeyPrefix.Length)..];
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

    private static string KeyFor(string exe) => KeyPrefix + exe;

    private string? ExecutablePath() => cs2.Locate()?.ExecutablePath;

    private string RequireExecutable() =>
        ExecutablePath() ?? throw new InvalidOperationException("O CS2 não foi encontrado neste PC.");

    private string? Read(string exe) =>
        registry.GetValue(RegistryHive.CurrentUser, SubKey, exe)?.Data as string;

    /// <summary>O valor tem o formato "Chave=valor;Chave=valor;". Lê o GpuPreference.</summary>
    private static bool HasHighPerformance(string? value) =>
        Parse(value).TryGetValue(PreferenceName, out var pref) && pref == HighPerformance;

    /// <summary>Mantém outras opções que o Windows já tenha gravado e troca só o GpuPreference.</summary>
    internal static string Merge(string? existing)
    {
        var entries = Parse(existing);
        entries[PreferenceName] = HighPerformance;
        return string.Concat(entries.Select(e => $"{e.Key}={e.Value};"));
    }

    private static Dictionary<string, string> Parse(string? value)
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(value))
        {
            return result;
        }

        foreach (var part in value.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var eq = part.IndexOf('=', StringComparison.Ordinal);
            if (eq > 0)
            {
                result[part[..eq]] = part[(eq + 1)..];
            }
        }

        return result;
    }
}
