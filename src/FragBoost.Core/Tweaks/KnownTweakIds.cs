namespace FragBoost.Core.Tweaks;

/// <summary>Ids dos ajustes do catálogo, usados pelo diagnóstico para oferecer "Corrigir".</summary>
public static class KnownTweakIds
{
    public const string PowerHighPerformance = "windows.power.highperf";
    public const string GameMode = "windows.gamemode.on";
    public const string MaxRefreshRate = "windows.display.maxrefresh";
    public const string Cs2GpuPreference = "windows.gpu.cs2highperf";
    public const string GameDvrOff = "windows.gamedvr.off";
    public const string PointerPrecisionOff = "windows.mouse.noaccel";

    // Fase 3: CS2 (sob demanda)
    public const string Cs2Autoexec = "cs2.autoexec";
    public const string Cs2LaunchOptions = "cs2.launchoptions";
    public const string Cs2VideoPreset = "cs2.video";

    // Fase 3: Game Booster (sob demanda, desfeitos quando o jogo fecha)
    public const string BoosterPowerPlan = "booster.power";
    public const string BoosterCloseApps = "booster.closeapps";
    public const string BoosterCs2Priority = "booster.cs2priority";
    public const string BoosterPauseIndexing = "booster.indexing";

    // Fase 5: Situacionais e Experimentais
    public const string StartupApps = "windows.startupapps";
    public const string HagsOn = "windows.hags.on";
    public const string Cs2FullscreenOptimizationsOff = "windows.cs2.fso.off";
    public const string VisualEffectsMinimal = "windows.visualfx.min";
    public const string MemoryIntegrityOff = "windows.vbs.off";
    public const string NagleOff = "rede.nagle.off";
    public const string NetworkThrottlingOff = "rede.throttling.off";
}
