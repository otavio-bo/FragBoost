using FragBoost.Core.Tweaks;
using FragBoost.Windows.Display;

namespace FragBoost.Windows.Tweaks;

/// <summary>
/// Coloca cada monitor na maior taxa de atualização que ele suporta na resolução atual.
/// Pega o caso comum de monitor de 144/165/240 Hz rodando a 60 Hz.
/// </summary>
public sealed class MaxRefreshRateTweak(IDisplayService displays) : ITweak
{
    public const string KeyPrefix = "display:";

    public string Id => "windows.display.maxrefresh";

    public string Name => "Monitor na taxa de atualização máxima";

    public string Description =>
        "Muitos monitores de 144 Hz ou mais vêm configurados em 60 Hz. Na taxa máxima, você vê mais quadros "
        + "por segundo, com menos atraso e movimento mais nítido.";

    public string WhatChanges =>
        "Muda a taxa de atualização de cada monitor para a maior suportada na resolução atual "
        + "(Configurações > Sistema > Vídeo > Vídeo avançado). A resolução não muda.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync()
    {
        var list = displays.GetDisplays();
        if (list.Count == 0)
        {
            return Task.FromResult(TweakState.NaoSuportado);
        }

        return Task.FromResult(list.All(IsAtMax) ? TweakState.Aplicado : TweakState.NaoAplicado);
    }

    public Task<Snapshot> CaptureAsync() =>
        Task.FromResult(new Snapshot(Id, displays.GetDisplays().ToDictionary(
            d => KeyPrefix + d.DeviceName,
            d => (string?)d.Current.ToString())));

    public Task ApplyAsync()
    {
        foreach (var display in displays.GetDisplays().Where(d => !IsAtMax(d)))
        {
            var target = display.Current with { RefreshHz = display.MaxRefreshHz };
            if (!displays.SetMode(display.DeviceName, target))
            {
                throw new InvalidOperationException(
                    $"O Windows recusou {target.RefreshHz} Hz no monitor {display.FriendlyName}.");
            }
        }

        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(displays.GetDisplays().All(IsAtMax));

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        var current = displays.GetDisplays().ToDictionary(d => KeyPrefix + d.DeviceName);
        foreach (var (key, value) in original.Values)
        {
            if (value is null || !current.TryGetValue(key, out var display))
            {
                continue; // monitor desconectado desde então
            }

            var mode = DisplayMode.Parse(value);
            if (display.Current != mode && !displays.SetMode(display.DeviceName, mode))
            {
                throw new InvalidOperationException($"O Windows recusou voltar o monitor {display.FriendlyName} para {mode.RefreshHz} Hz.");
            }
        }

        return Task.CompletedTask;
    }

    private static bool IsAtMax(DisplayOutput d) => d.Current.RefreshHz >= d.MaxRefreshHz;
}
