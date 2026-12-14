using System.Globalization;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>Um valor DWORD que o ajuste grava no registro.</summary>
/// <param name="ValueWhenAbsent">Valor que o Windows assume quando o valor não existe; <c>null</c> se não houver padrão conhecido.</param>
public sealed record RegistryDwordSetting(RegistryHive Hive, string SubKey, string ValueName, int DesiredValue, int? ValueWhenAbsent = null)
{
    /// <summary>Chave usada no snapshot, por exemplo "HKCU\Software\Microsoft\GameBar\AutoGameModeEnabled".</summary>
    public string Path => $"{RegistryPaths.HiveName(Hive)}\\{SubKey}\\{ValueName}";
}

/// <summary>
/// Base para ajustes que gravam um ou mais valores DWORD no registro.
/// O snapshot guarda cada valor original com o tipo; se um valor não existia, a reversão o apaga.
/// </summary>
public abstract class RegistryDwordTweak(IRegistryAccess registry) : ITweak
{
    public abstract string Id { get; }

    public abstract string Name { get; }

    public abstract string Description { get; }

    public virtual string WhatChanges =>
        string.Join(Environment.NewLine, Settings.Select(s => $"Registro: {s.Path} = {s.DesiredValue}"));

    public abstract TweakCategory Category { get; }

    public abstract RiskLevel Risk { get; }

    public abstract Evidence Evidence { get; }

    public abstract bool RequiresReboot { get; }

    /// <summary>Valores gravados ao aplicar. Todos precisam estar no valor desejado para o ajuste contar como aplicado.</summary>
    public abstract IReadOnlyList<RegistryDwordSetting> Settings { get; }

    public virtual Task<TweakState> DetectAsync() =>
        Task.FromResult(Settings.All(s => Effective(s) == s.DesiredValue) ? TweakState.Aplicado : TweakState.NaoAplicado);

    public Task<Snapshot> CaptureAsync()
    {
        var values = Settings.ToDictionary(
            s => s.Path,
            s => RegistryValueCodec.Encode(registry.GetValue(s.Hive, s.SubKey, s.ValueName)));
        return Task.FromResult(new Snapshot(Id, values));
    }

    public Task ApplyAsync()
    {
        foreach (var s in Settings)
        {
            registry.SetValue(s.Hive, s.SubKey, s.ValueName, s.DesiredValue, RegistryValueKind.DWord);
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() =>
        Task.FromResult(Settings.All(s =>
            registry.GetValue(s.Hive, s.SubKey, s.ValueName) is { Kind: RegistryValueKind.DWord } v
            && Convert.ToInt32(v.Data, CultureInfo.InvariantCulture) == s.DesiredValue));

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var s in SettingsToRevert(original))
        {
            if (!original.Values.TryGetValue(s.Path, out var encoded))
            {
                throw new InvalidOperationException($"O snapshot não contém o valor {s.Path}.");
            }

            var value = RegistryValueCodec.Decode(encoded);
            if (value is null)
            {
                registry.DeleteValue(s.Hive, s.SubKey, s.ValueName);
            }
            else
            {
                registry.SetValue(s.Hive, s.SubKey, s.ValueName, value.Data, value.Kind);
            }
        }

        return Task.CompletedTask;
    }

    /// <summary>
    /// Valores a restaurar. Por padrão, a lista atual; ajustes cuja lista muda com o PC (ex.: uma entrada por
    /// placa de rede) devolvem os valores gravados no snapshot.
    /// </summary>
    protected virtual IEnumerable<RegistryDwordSetting> SettingsToRevert(Snapshot original) => Settings;

    protected int? Effective(RegistryDwordSetting s)
    {
        var current = registry.GetValue(s.Hive, s.SubKey, s.ValueName);
        if (current is null)
        {
            return s.ValueWhenAbsent;
        }

        return current.Kind == RegistryValueKind.DWord ? Convert.ToInt32(current.Data, CultureInfo.InvariantCulture) : null;
    }
}
