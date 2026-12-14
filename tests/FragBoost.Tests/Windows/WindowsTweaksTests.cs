using FluentAssertions;
using FragBoost.Core.Tweaks;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Display;
using FragBoost.Windows.Gpu;
using FragBoost.Windows.Input;
using FragBoost.Windows.Power;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Tweaks;
using Microsoft.Win32;

namespace FragBoost.Tests.Windows;

/// <summary>Contrato aplicar/verificar/reverter de cada ajuste "Comprovado" da Fase 2, sempre sobre fakes.</summary>
public class WindowsTweaksTests
{
    // ---- Plano de energia ----

    [Fact]
    public async Task PowerPlan_ApplyVerifyRevert()
    {
        var power = new FakePowerPlanService();
        await TweakContract.ApplyVerifyRevertAsync(new HighPerformancePowerPlanTweak(power));
        power.Active.Should().Be(KnownPowerPlans.Balanced);
    }

    [Fact]
    public async Task PowerPlan_PrefersUltimatePerformance()
    {
        var power = new FakePowerPlanService();
        power.Plans.Add(new PowerPlan(KnownPowerPlans.UltimatePerformance, "Desempenho Máximo", true));
        await new HighPerformancePowerPlanTweak(power).ApplyAsync();
        power.Active.Should().Be(KnownPowerPlans.UltimatePerformance);
    }

    [Fact]
    public async Task PowerPlan_NotSupported_WhenNoHighPerformancePlanExists()
    {
        var power = new FakePowerPlanService();
        power.Plans.RemoveAll(p => p.IsHighPerformance);
        (await new HighPerformancePowerPlanTweak(power).DetectAsync()).Should().Be(TweakState.NaoSuportado);
    }

    [Fact]
    public async Task PowerPlan_RevertFails_WhenOriginalPlanWasDeleted()
    {
        var power = new FakePowerPlanService();
        var tweak = new HighPerformancePowerPlanTweak(power);
        var original = await tweak.CaptureAsync();
        await tweak.ApplyAsync();
        power.Plans.RemoveAll(p => p.Id == KnownPowerPlans.Balanced);

        await tweak.Invoking(t => t.RevertAsync(original)).Should().ThrowAsync<InvalidOperationException>();
    }

    // ---- Taxa de atualização ----

    [Fact]
    public async Task MaxRefreshRate_ApplyVerifyRevert()
    {
        var displays = new FakeDisplayService();
        await TweakContract.ApplyVerifyRevertAsync(new MaxRefreshRateTweak(displays));
        displays.Displays[0].Current.RefreshHz.Should().Be(60);
    }

    [Fact]
    public async Task MaxRefreshRate_SetsMaxHz_KeepingResolution()
    {
        var displays = new FakeDisplayService();
        await new MaxRefreshRateTweak(displays).ApplyAsync();
        displays.Displays[0].Current.Should().Be(new DisplayMode(1920, 1080, 32, 165));
    }

    [Fact]
    public async Task MaxRefreshRate_OnlyTouchesDisplaysBelowMax()
    {
        var displays = new FakeDisplayService();
        displays.Displays.Add(new DisplayOutput(@"\\.\DISPLAY2", "Segundo", new DisplayMode(2560, 1440, 32, 144), 144));
        var tweak = new MaxRefreshRateTweak(displays);

        await TweakContract.ApplyVerifyRevertAsync(tweak);
        displays.Displays[1].Current.RefreshHz.Should().Be(144);
    }

    [Fact]
    public async Task MaxRefreshRate_ThrowsWhenWindowsRefuses()
    {
        var displays = new FakeDisplayService { RefuseChanges = true };
        await new MaxRefreshRateTweak(displays).Invoking(t => t.ApplyAsync()).Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task MaxRefreshRate_NotSupported_WithoutDisplays()
    {
        var displays = new FakeDisplayService();
        displays.Displays.Clear();
        (await new MaxRefreshRateTweak(displays).DetectAsync()).Should().Be(TweakState.NaoSuportado);
    }

    [Fact]
    public void DisplayMode_RoundTripsThroughText() =>
        DisplayMode.Parse(new DisplayMode(1920, 1080, 32, 165).ToString()).Should().Be(new DisplayMode(1920, 1080, 32, 165));

    // ---- Game DVR ----

    [Fact]
    public async Task GameDvr_ApplyVerifyRevert_WhenValuesAbsent()
    {
        var registry = new InMemoryRegistry();
        await TweakContract.ApplyVerifyRevertAsync(new GameDvrTweak(registry));
        registry.GetValue(RegistryHive.CurrentUser, GameDvrTweak.GameDvrEnabled.SubKey, GameDvrTweak.GameDvrEnabled.ValueName).Should().BeNull();
    }

    [Fact]
    public async Task GameDvr_ApplyVerifyRevert_WhenValuesExist()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, GameDvrTweak.GameDvrEnabled.SubKey, GameDvrTweak.GameDvrEnabled.ValueName, 1, RegistryValueKind.DWord);
        registry.SetValue(RegistryHive.CurrentUser, GameDvrTweak.AppCaptureEnabled.SubKey, GameDvrTweak.AppCaptureEnabled.ValueName, 1, RegistryValueKind.DWord);

        await TweakContract.ApplyVerifyRevertAsync(new GameDvrTweak(registry));
        registry.GetValue(RegistryHive.CurrentUser, GameDvrTweak.GameDvrEnabled.SubKey, GameDvrTweak.GameDvrEnabled.ValueName)!.Data.Should().Be(1);
    }

    [Fact]
    public async Task GameDvr_AbsentValues_CountAsEnabled()
    {
        (await new GameDvrTweak(new InMemoryRegistry()).DetectAsync()).Should().Be(TweakState.NaoAplicado);
    }

    [Fact]
    public async Task GameDvr_WritesBothValuesAsZero()
    {
        var registry = new InMemoryRegistry();
        await new GameDvrTweak(registry).ApplyAsync();
        foreach (var s in new[] { GameDvrTweak.GameDvrEnabled, GameDvrTweak.AppCaptureEnabled })
        {
            registry.GetValue(s.Hive, s.SubKey, s.ValueName).Should().Be(new RegistryValue(0, RegistryValueKind.DWord));
        }
    }

    // ---- Precisão do ponteiro ----

    [Fact]
    public async Task PointerPrecision_ApplyVerifyRevert()
    {
        var mouse = new FakeMouseSettings();
        await TweakContract.ApplyVerifyRevertAsync(new PointerPrecisionTweak(mouse));
        mouse.Value.Should().Be(new MouseAcceleration(6, 10, 1));
    }

    [Fact]
    public async Task PointerPrecision_AlreadyOff_IsApplied()
    {
        var mouse = new FakeMouseSettings { Value = MouseAcceleration.Off };
        (await new PointerPrecisionTweak(mouse).DetectAsync()).Should().Be(TweakState.Aplicado);
    }

    // ---- GPU dedicada para o CS2 ----

    [Fact]
    public async Task Cs2Gpu_ApplyVerifyRevert_WhenNoPreferenceExists()
    {
        var registry = new InMemoryRegistry();
        var locator = new FakeCs2Locator();
        await TweakContract.ApplyVerifyRevertAsync(new Cs2GpuPreferenceTweak(registry, new FakeGpuAdapterInfo(), locator));
        registry.GetValueNames(RegistryHive.CurrentUser, Cs2GpuPreferenceTweak.SubKey).Should().BeEmpty();
    }

    [Fact]
    public async Task Cs2Gpu_ApplyVerifyRevert_KeepsExistingWindowsOptions()
    {
        var registry = new InMemoryRegistry();
        var exe = new FakeCs2Locator().Locate()!.ExecutablePath;
        registry.SetValue(RegistryHive.CurrentUser, Cs2GpuPreferenceTweak.SubKey, exe, "SwapEffectUpgradeEnable=1;GpuPreference=1;", RegistryValueKind.String);
        var tweak = new Cs2GpuPreferenceTweak(registry, new FakeGpuAdapterInfo(), new FakeCs2Locator());

        await tweak.ApplyAsync();
        registry.GetValue(RegistryHive.CurrentUser, Cs2GpuPreferenceTweak.SubKey, exe)!.Data
            .Should().Be("SwapEffectUpgradeEnable=1;GpuPreference=2;");

        registry.SetValue(RegistryHive.CurrentUser, Cs2GpuPreferenceTweak.SubKey, exe, "SwapEffectUpgradeEnable=1;GpuPreference=1;", RegistryValueKind.String);
        await TweakContract.ApplyVerifyRevertAsync(tweak);
    }

    [Theory]
    [InlineData(null, "GpuPreference=2;")]
    [InlineData("", "GpuPreference=2;")]
    [InlineData("GpuPreference=0;", "GpuPreference=2;")]
    [InlineData("SwapEffectUpgradeEnable=1;", "SwapEffectUpgradeEnable=1;GpuPreference=2;")]
    [InlineData("VRROptimizeEnable=0;GpuPreference=1;", "VRROptimizeEnable=0;GpuPreference=2;")]
    public void Cs2Gpu_Merge(string? existing, string expected) =>
        Cs2GpuPreferenceTweak.Merge(existing).Should().Be(expected);

    [Fact]
    public async Task Cs2Gpu_NotSupported_WhenCs2IsMissing() =>
        (await new Cs2GpuPreferenceTweak(new InMemoryRegistry(), new FakeGpuAdapterInfo(), new FakeCs2Locator(null)).DetectAsync())
            .Should().Be(TweakState.NaoSuportado);

    [Fact]
    public async Task Cs2Gpu_NotSupported_WithSingleGpu()
    {
        var gpus = new FakeGpuAdapterInfo();
        gpus.Adapters.RemoveAt(0);
        gpus.Adapters.Add(new GpuAdapter("Microsoft Basic Display Adapter", null, null)); // virtual, não conta
        (await new Cs2GpuPreferenceTweak(new InMemoryRegistry(), gpus, new FakeCs2Locator()).DetectAsync())
            .Should().Be(TweakState.NaoSuportado);
    }

    // ---- Catálogo ----

    [Fact]
    public void AllPhase2Tweaks_HaveExpectedIdsAndTexts()
    {
        var tweaks = Phase2Tweaks.Create(new Phase2Tweaks.Fakes());
        tweaks.Select(t => t.Id).Should().BeEquivalentTo(
        [
            KnownTweakIds.PowerHighPerformance, KnownTweakIds.GameMode, KnownTweakIds.MaxRefreshRate,
            KnownTweakIds.Cs2GpuPreference, KnownTweakIds.GameDvrOff, KnownTweakIds.PointerPrecisionOff,
        ]);
        tweaks.Should().OnlyContain(t => t.Evidence == Evidence.Comprovado && t.Category == TweakCategory.Windows);
        tweaks.Should().OnlyContain(t => !string.IsNullOrWhiteSpace(t.Name) && !string.IsNullOrWhiteSpace(t.Description) && !string.IsNullOrWhiteSpace(t.WhatChanges));
    }
}

/// <summary>Os 6 ajustes reais da Fase 2 montados sobre fakes, para os testes de motor e aceitação.</summary>
public static class Phase2Tweaks
{
    public sealed class Fakes
    {
        public InMemoryRegistry Registry { get; } = new();

        public FakePowerPlanService Power { get; } = new();

        public FakeDisplayService Displays { get; } = new();

        public FakeMouseSettings Mouse { get; } = new();

        public FakeGpuAdapterInfo Gpus { get; } = new();

        public FakeCs2Locator Cs2 { get; } = new();
    }

    public static IReadOnlyList<ITweak> Create(Fakes f) =>
    [
        new HighPerformancePowerPlanTweak(f.Power),
        new GameModeTweak(f.Registry),
        new MaxRefreshRateTweak(f.Displays),
        new Cs2GpuPreferenceTweak(f.Registry, f.Gpus, f.Cs2),
        new GameDvrTweak(f.Registry),
        new PointerPrecisionTweak(f.Mouse),
    ];
}
