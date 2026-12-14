using FragBoost.Core.Tweaks;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Startup;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Liga ou desliga um programa da inicialização do Windows, do mesmo jeito que o Gerenciador de Tarefas
/// (StartupApproved): o atalho ou a entrada do programa continua lá, só deixa de abrir sozinho.
/// O alvo é escolhido na hora, na tela Windows.
/// </summary>
public sealed class StartupAppsTweak(IRegistryAccess registry, TimeProvider timeProvider) : IOnDemandTweak
{
    /// <summary>Programa e estado desejado, escolhidos na tela.</summary>
    public (StartupEntry Entry, bool Enable)? Pending { get; set; }

    public string Id => KnownTweakIds.StartupApps;

    public string Name => "Apps na inicialização";

    public string Description =>
        "Cada programa que abre com o Windows usa memória e processador o tempo todo, inclusive durante o jogo. "
        + "Desligar os que você não usa deixa o PC mais leve.";

    public string WhatChanges =>
        Pending is { } p
            ? $"{(p.Enable ? "Liga" : "Desliga")} \"{p.Entry.Name}\" na inicialização do Windows (igual ao Gerenciador de Tarefas > Aplicativos de inicialização). Vale no próximo login."
            : "Liga ou desliga programas na inicialização do Windows, igual ao Gerenciador de Tarefas.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => true;

    public Task<TweakState> DetectAsync()
    {
        if (Pending is not { } p || (p.Entry.IsProtected && !p.Enable))
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(IsEnabled(p.Entry) == p.Enable ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync()
    {
        var entry = Require().Entry;
        return CaptureAsync([KeyFor(entry)]);
    }

    public Task<Snapshot> CaptureAsync(IReadOnlyCollection<string> keys)
    {
        var values = keys.ToDictionary(k => k, k =>
        {
            var (hive, subKey, name) = Parse(k);
            return RegistryValueCodec.Encode(registry.GetValue(hive, subKey, name));
        });
        return Task.FromResult(new Snapshot(Id, values));
    }

    public Task ApplyAsync()
    {
        var (entry, enable) = Require();
        if (entry.IsProtected && !enable)
        {
            throw new InvalidOperationException($"\"{entry.Name}\" é um programa de segurança e não é desligado pelo FragBoost.");
        }

        registry.SetValue(entry.ApprovedHive, entry.ApprovedKey, entry.Name, StartupApprovedValue.Create(enable, timeProvider.GetUtcNow()), RegistryValueKind.Binary);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(Pending is { } p && IsEnabled(p.Entry) == p.Enable);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, encoded) in original.Values)
        {
            var (hive, subKey, name) = Parse(key);
            var value = RegistryValueCodec.Decode(encoded);
            if (value is null)
            {
                registry.DeleteValue(hive, subKey, name);
            }
            else
            {
                registry.SetValue(hive, subKey, name, value.Data, value.Kind);
            }
        }

        return Task.CompletedTask;
    }

    public static string KeyFor(StartupEntry entry) => $@"{RegistryPaths.HiveName(entry.ApprovedHive)}\{entry.ApprovedKey}\{entry.Name}";

    private bool IsEnabled(StartupEntry entry) =>
        !StartupApprovedValue.IsDisabled(registry.GetValue(entry.ApprovedHive, entry.ApprovedKey, entry.Name));

    private (StartupEntry Entry, bool Enable) Require() =>
        Pending ?? throw new InvalidOperationException("Nenhum programa escolhido.");

    private static (RegistryHive Hive, string SubKey, string Name) Parse(string key) =>
        RegistryPaths.Parse(key) ?? throw new InvalidOperationException($"Chave inválida no snapshot: {key}");
}
