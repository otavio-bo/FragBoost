using System.Globalization;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Display;
using FragBoost.Windows.Registry;
using Microsoft.Win32;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Desliga animações, sombras e transparência do Windows (parecido com "Ajustar para obter melhor desempenho",
/// mas mantendo a suavização das fontes e as miniaturas, para o texto continuar legível).
/// </summary>
public sealed class VisualEffectsTweak(IVisualEffects effects, IRegistryAccess registry) : ITweak
{
    public const string VisualFxKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects";
    public const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    private const string EffectPrefix = "efeito:";
    private static readonly string VisualFxPath = $@"HKCU\{VisualFxKey}\VisualFXSetting";
    private static readonly string TransparencyPath = $@"HKCU\{PersonalizeKey}\EnableTransparency";

    public string Id => KnownTweakIds.VisualEffectsMinimal;

    public string Name => "Efeitos visuais do Windows no mínimo";

    public string Description =>
        "Animações, sombras e transparência gastam um pouco de placa de vídeo e processador. Em PCs mais fracos, desligar "
        + "deixa o Windows mais leve com o jogo aberto; em PCs bons a diferença no CS2 é pequena.";

    public string WhatChanges =>
        "Desliga as animações de janelas, menus e listas, as sombras do cursor e das janelas, o conteúdo ao arrastar e a "
        + "transparência (Configurações > Personalização > Cores). A suavização das fontes continua ligada.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Situacional;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync() =>
        Task.FromResult(IsApplied() ? TweakState.Aplicado : TweakState.NaoAplicado);

    public Task<Snapshot> CaptureAsync()
    {
        var values = Enum.GetValues<VisualEffect>().ToDictionary(
            e => EffectPrefix + e,
            e => (string?)(effects.IsEnabled(e) ? "1" : "0"));
        values[VisualFxPath] = RegistryValueCodec.Encode(registry.GetValue(RegistryHive.CurrentUser, VisualFxKey, "VisualFXSetting"));
        values[TransparencyPath] = RegistryValueCodec.Encode(registry.GetValue(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency"));
        return Task.FromResult(new Snapshot(Id, values));
    }

    public Task ApplyAsync()
    {
        foreach (var effect in Enum.GetValues<VisualEffect>())
        {
            effects.SetEnabled(effect, false);
        }

        // 3 = "Personalizar" na janela Opções de desempenho (o que ela mostra quando os efeitos são escolhidos um a um).
        registry.SetValue(RegistryHive.CurrentUser, VisualFxKey, "VisualFXSetting", 3, RegistryValueKind.DWord);
        registry.SetValue(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency", 0, RegistryValueKind.DWord);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(IsApplied());

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        foreach (var (key, value) in original.Values)
        {
            if (key.StartsWith(EffectPrefix, StringComparison.Ordinal))
            {
                effects.SetEnabled(Enum.Parse<VisualEffect>(key[EffectPrefix.Length..]), value == "1");
                continue;
            }

            var (hive, subKey, name) = RegistryPaths.Parse(key) ?? throw new InvalidOperationException($"Chave inválida no snapshot: {key}");
            var decoded = RegistryValueCodec.Decode(value);
            if (decoded is null)
            {
                registry.DeleteValue(hive, subKey, name);
            }
            else
            {
                registry.SetValue(hive, subKey, name, decoded.Data, decoded.Kind);
            }
        }

        return Task.CompletedTask;
    }

    private bool IsApplied() =>
        Enum.GetValues<VisualEffect>().All(e => !effects.IsEnabled(e))
        && registry.GetValue(RegistryHive.CurrentUser, PersonalizeKey, "EnableTransparency")?.Data is int t
        && t.ToString(CultureInfo.InvariantCulture) == "0";
}
