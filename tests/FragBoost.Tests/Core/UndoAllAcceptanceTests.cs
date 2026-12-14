using FluentAssertions;
using FragBoost.Core.Engine;
using FragBoost.Core.Tweaks;
using FragBoost.Tests.Fakes;
using FragBoost.Tests.Windows;
using FragBoost.Windows.Input;
using FragBoost.Windows.Power;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace FragBoost.Tests.Core;

/// <summary>
/// Critério de aceite da Fase 2: "Desfazer tudo" restaura todos os valores originais.
/// Usa as 6 classes reais de ajuste com fakes do sistema (nada no PC é alterado).
/// </summary>
public sealed class UndoAllAcceptanceTests : IAsyncLifetime
{
    private TestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task UndoAll_RestoresEveryOriginalValue()
    {
        var fakes = new Phase2Tweaks.Fakes();
        var exe = fakes.Cs2.Locate()!.ExecutablePath;
        // Estado inicial "real": Game Mode desligado e GPU integrada escolhida para o CS2.
        fakes.Registry.SetValue(RegistryHive.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 0, RegistryValueKind.DWord);
        fakes.Registry.SetValue(RegistryHive.CurrentUser, @"Software\Microsoft\DirectX\UserGpuPreferences", exe, "GpuPreference=1;", RegistryValueKind.String);
        var tweaks = Phase2Tweaks.Create(fakes);
        var before = await CaptureAllAsync(tweaks);
        var restore = new FakeRestorePointService();
        var engine = new TweakEngine(tweaks, _db.Snapshots, _db.History, restore, NullLogger<TweakEngine>.Instance);

        foreach (var tweak in tweaks)
        {
            (await engine.ApplyAsync(tweak.Id)).Outcome.Should().Be(TweakOutcome.Aplicado, tweak.Id);
        }

        (await engine.DetectAllAsync()).Values.Should().OnlyContain(s => s == TweakState.Aplicado);
        fakes.Displays.Displays[0].Current.RefreshHz.Should().Be(165);
        restore.Calls.Should().Be(1, "um ponto de restauração por sessão");
        (await _db.Snapshots.GetAllActiveAsync()).Should().HaveCount(6);

        var results = await engine.RevertAllAsync();

        results.Should().HaveCount(6).And.OnlyContain(r => r.Outcome == TweakOutcome.Revertido);
        (await CaptureAllAsync(tweaks)).Should().BeEquivalentTo(before);
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
        fakes.Power.Active.Should().Be(KnownPowerPlans.Balanced);
        fakes.Displays.Displays[0].Current.RefreshHz.Should().Be(60);
        fakes.Mouse.Value.Should().Be(new MouseAcceleration(6, 10, 1));
        fakes.Registry.GetValue(RegistryHive.CurrentUser, @"System\GameConfigStore", "GameDVR_Enabled").Should().BeNull("o valor não existia antes");

        var history = await _db.History.GetAllAsync();
        history.Should().HaveCount(12);
        history.Should().OnlyContain(h => h.Result == "sucesso" && h.OldValuesJson != null);
    }

    [Fact]
    public async Task Simulate_ChangesNothingOnAnyTweak()
    {
        var fakes = new Phase2Tweaks.Fakes();
        var tweaks = Phase2Tweaks.Create(fakes);
        var before = await CaptureAllAsync(tweaks);
        var engine = new TweakEngine(tweaks, _db.Snapshots, _db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);

        foreach (var tweak in tweaks)
        {
            (await engine.ApplyAsync(tweak.Id, simulate: true)).Outcome.Should().Be(TweakOutcome.Simulado);
        }

        (await CaptureAllAsync(tweaks)).Should().BeEquivalentTo(before);
        fakes.Registry.WriteCount.Should().Be(0);
    }

    private static async Task<Dictionary<string, IReadOnlyDictionary<string, string?>>> CaptureAllAsync(IEnumerable<ITweak> tweaks)
    {
        var result = new Dictionary<string, IReadOnlyDictionary<string, string?>>();
        foreach (var tweak in tweaks)
        {
            result[tweak.Id] = (await tweak.CaptureAsync()).Values;
        }

        return result;
    }
}
