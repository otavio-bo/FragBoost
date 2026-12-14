using FragBoost.Core.Tweaks;
using FragBoost.Windows.Input;

namespace FragBoost.Windows.Tweaks;

/// <summary>Desliga "Aumentar precisão do ponteiro" (aceleração do mouse do Windows).</summary>
public sealed class PointerPrecisionTweak(IMouseSettings mouse) : ITweak
{
    public const string SnapshotKey = "mouse.acceleration";

    public string Id => "windows.mouse.noaccel";

    public string Name => "Desligar \"Aumentar precisão do ponteiro\"";

    public string Description =>
        "Com a aceleração ligada, a mesma distância movida no mouse vira distâncias diferentes na tela, "
        + "dependendo da velocidade. Desligar deixa a mira consistente. Não muda o FPS.";

    public string WhatChanges =>
        "Desmarca \"Aumentar precisão do ponteiro\" (Painel de Controle > Mouse > Opções do ponteiro). "
        + "O ponteiro do Windows pode parecer um pouco diferente no começo.";

    public TweakCategory Category => TweakCategory.Windows;

    public RiskLevel Risk => RiskLevel.Baixo;

    public Evidence Evidence => Evidence.Comprovado;

    public bool RequiresReboot => false;

    public Task<TweakState> DetectAsync() =>
        Task.FromResult(mouse.Get().Enabled ? TweakState.NaoAplicado : TweakState.Aplicado);

    public Task<Snapshot> CaptureAsync() =>
        Task.FromResult(new Snapshot(Id, new Dictionary<string, string?> { [SnapshotKey] = mouse.Get().ToString() }));

    public Task ApplyAsync()
    {
        mouse.Set(MouseAcceleration.Off);
        return Task.CompletedTask;
    }

    public Task<bool> VerifyAsync() => Task.FromResult(!mouse.Get().Enabled);

    public Task RevertAsync(Snapshot original)
    {
        ArgumentNullException.ThrowIfNull(original);
        var value = original.Get(SnapshotKey) ?? throw new InvalidOperationException("O snapshot não tem a configuração do mouse.");
        mouse.Set(MouseAcceleration.Parse(value));
        return Task.CompletedTask;
    }
}
