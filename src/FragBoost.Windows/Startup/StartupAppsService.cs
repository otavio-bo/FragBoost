using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Windows.Tweaks;

namespace FragBoost.Windows.Startup;

/// <summary>Lista os apps da inicialização e liga/desliga cada um pelo <see cref="TweakEngine"/> (snapshot, histórico, Simular).</summary>
public sealed class StartupAppsService(StartupAppsReader reader, StartupAppsTweak tweak, TweakEngine engine, ConfigService config)
{
    private readonly SemaphoreSlim _gate = new(1, 1);

    public Task<IReadOnlyList<StartupEntry>> ListAsync() => Task.Run(reader.List);

    public async Task<TweakResult> SetEnabledAsync(StartupEntry entry, bool enable)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsProtected && !enable)
        {
            return new TweakResult(tweak.Id, TweakOutcome.NaoSuportado, $"\"{entry.Name}\" é um programa de segurança e o FragBoost não o desliga.");
        }

        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            tweak.Pending = (entry, enable);
            var simulate = await config.GetBoolAsync(ConfigKeys.SimulateMode).ConfigureAwait(false);
            return await engine.ApplyAsync(tweak.Id, simulate).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }
}
