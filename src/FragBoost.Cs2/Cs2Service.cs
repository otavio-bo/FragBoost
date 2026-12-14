using System.Diagnostics;
using FragBoost.Core.Cs2;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;
using FragBoost.Windows.Processes;
using Microsoft.Extensions.Logging;

namespace FragBoost.Cs2;

/// <summary>
/// Tudo o que a tela CS2 faz. Leituras são diretas; toda gravação passa pelo <see cref="TweakEngine"/>
/// (snapshot do conteúdo original, histórico e modo Simular).
/// </summary>
public sealed class Cs2Service(
    ICs2Locator locator,
    IProcessControl processes,
    TweakEngine engine,
    ConfigService config,
    AutoexecTweak autoexec,
    VideoConfigTweak video,
    LaunchOptionsTweak launchOptions,
    ILogger<Cs2Service> logger)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Cs2Installation? Locate() => locator.Locate();

    public IReadOnlyList<SteamAccount> Accounts(Cs2Installation install) =>
        SteamAccounts.Read(install.SteamPath, install.SteamAccountIds);

    public bool IsSteamRunning => processes.GetProcesses("steam").Count > 0;

    public bool IsCs2Running => processes.GetProcesses("cs2").Count > 0;

    public Task<string?> GetSelectedAccountAsync() => config.GetAsync(ConfigKeys.Cs2Account);

    public Task SetSelectedAccountAsync(string accountId) => config.SetAsync(ConfigKeys.Cs2Account, accountId);

    // ---- Autoexec ----

    public string? ReadAutoexec(Cs2Installation install) => AtomicFile.ReadOrNull(Cs2Paths.Autoexec(install));

    public Task<TweakResult> SaveAutoexecAsync(Cs2Installation install, string content) =>
        RunAsync(autoexec, () => autoexec.Pending = (Cs2Paths.Autoexec(install), content));

    // ---- Opções de inicialização ----

    public string? ReadLaunchOptions(Cs2Installation install, string accountId)
    {
        var path = Cs2Paths.LocalConfig(install, accountId);
        return File.Exists(path) ? LaunchOptionsTweak.Read(path) : null;
    }

    public Task<TweakResult> SaveLaunchOptionsAsync(Cs2Installation install, string accountId, string value)
    {
        var problems = new LaunchOptionsLine(value).Problems();
        if (problems.Count > 0)
        {
            return Task.FromResult(new TweakResult(launchOptions.Id, TweakOutcome.NaoSuportado, "Não gravado: " + string.Join(" ", problems)));
        }

        var path = Cs2Paths.LocalConfig(install, accountId);
        if (!File.Exists(path))
        {
            return Task.FromResult(new TweakResult(launchOptions.Id, TweakOutcome.NaoSuportado,
                "Esta conta ainda não tem configurações da Steam. Entre nela na Steam uma vez e tente de novo."));
        }

        return RunAsync(launchOptions, () => launchOptions.Pending = (path, value.Trim()));
    }

    /// <summary>Fecha a Steam do jeito dela (steam.exe -shutdown) e espera até 30 s.</summary>
    public async Task<bool> CloseSteamAsync(Cs2Installation install)
    {
        if (!IsSteamRunning)
        {
            return true;
        }

        var exe = Path.Combine(install.SteamPath, "steam.exe");
        if (!File.Exists(exe))
        {
            return false;
        }

        logger.LogInformation("Pedindo para a Steam fechar");
        using (Process.Start(new ProcessStartInfo(exe, "-shutdown") { UseShellExecute = false }))
        {
        }

        for (var i = 0; i < 60 && IsSteamRunning; i++)
        {
            await Task.Delay(500).ConfigureAwait(false);
        }

        return !IsSteamRunning;
    }

    // ---- Presets de vídeo ----

    public string VideoConfigPath(Cs2Installation install, string accountId) => Cs2Paths.VideoConfig(install, accountId);

    /// <summary>O que o preset mudaria; <c>null</c> se o arquivo ainda não existe (abra o CS2 uma vez).</summary>
    public IReadOnlyList<VideoChange>? PreviewVideoPreset(Cs2Installation install, string accountId, VideoPreset preset)
    {
        var text = AtomicFile.ReadOrNull(Cs2Paths.VideoConfig(install, accountId));
        return text is null ? null : VideoPresets.Apply(text, preset).Changes;
    }

    public Task<TweakResult> ApplyVideoPresetAsync(Cs2Installation install, string accountId, VideoPreset preset)
    {
        var path = Cs2Paths.VideoConfig(install, accountId);
        var text = AtomicFile.ReadOrNull(path);
        if (text is null)
        {
            return Task.FromResult(new TweakResult(video.Id, TweakOutcome.NaoSuportado,
                "O arquivo de vídeo desta conta ainda não existe. Abra o CS2 uma vez com esta conta e tente de novo."));
        }

        var (updated, changes) = VideoPresets.Apply(text, preset);
        if (changes.Count == 0)
        {
            return Task.FromResult(new TweakResult(video.Id, TweakOutcome.JaAplicado, $"O preset \"{preset.Name}\" já está aplicado."));
        }

        return RunAsync(video, () => video.Pending = (path, updated));
    }

    private async Task<TweakResult> RunAsync(ITweak tweak, Action setPending)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            setPending();
            var simulate = await config.GetBoolAsync(ConfigKeys.SimulateMode).ConfigureAwait(false);
            return await engine.ApplyAsync(tweak.Id, simulate).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
