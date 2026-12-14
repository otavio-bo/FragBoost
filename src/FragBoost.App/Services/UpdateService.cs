using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using FragBoost.Core.Storage;
using FragBoost.Core.Updates;
using FragBoost.Windows.Security;
using Microsoft.Extensions.Logging;

namespace FragBoost.App.Services;

/// <summary>
/// Atualização opcional (desligada por padrão). Procura só nas releases do GitHub do projeto, baixa só com
/// confirmação, confere o SHA-256 e, se este FragBoost for assinado, exige a mesma assinatura no instalador novo.
/// </summary>
public sealed class UpdateService(ConfigService config, AppPaths paths, TimeProvider time, ILogger<UpdateService> logger) : IDisposable
{
    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(60) };
    private UpdateChecker? _checker;

    /// <summary>Repositório "dono/nome" gravado no build (propriedade FragBoostUpdateRepository); vazio = não configurado.</summary>
    public static string? Repository =>
        typeof(UpdateService).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .FirstOrDefault(a => a.Key == "FragBoostUpdateRepository")?.Value is { Length: > 0 } repo ? repo : null;

    public static Version CurrentVersion => typeof(UpdateService).Assembly.GetName().Version ?? new Version(0, 0, 0);

    public bool IsConfigured => Checker.IsConfigured;

    private UpdateChecker Checker => _checker ??= new UpdateChecker(_http, Repository, CurrentVersion);

    /// <summary>Procura agora (botão) ou no máximo uma vez por dia (automático, só se a opção estiver ligada).</summary>
    public async Task<UpdateInfo?> CheckAsync(bool automatic, CancellationToken cancellationToken = default)
    {
        if (automatic)
        {
            if (!IsConfigured || !await config.GetBoolAsync(ConfigKeys.CheckUpdates).ConfigureAwait(false))
            {
                return null;
            }

            var last = await config.GetAsync(ConfigKeys.LastUpdateCheck).ConfigureAwait(false);
            if (last is not null && time.GetUtcNow() - FragBoostDatabase.ParseDate(last) < TimeSpan.FromDays(1))
            {
                return null;
            }
        }

        var update = await Checker.CheckAsync(cancellationToken).ConfigureAwait(false);
        await config.SetAsync(ConfigKeys.LastUpdateCheck, FragBoostDatabase.FormatDate(time.GetUtcNow())).ConfigureAwait(false);
        logger.LogInformation("Atualização: {Result}", update is null ? "nenhuma versão nova" : $"versão {update.Version} disponível");
        return update;
    }

    /// <summary>Baixa, confere e abre o instalador. O app deve fechar logo depois.</summary>
    public async Task DownloadAndRunAsync(UpdateInfo update, CancellationToken cancellationToken = default)
    {
        var folder = Path.Combine(paths.DataDirectory, "atualizacao");
        var setup = await Checker.DownloadAsync(update, folder, cancellationToken).ConfigureAwait(false);

        var self = Environment.ProcessPath;
        if (self is not null && Authenticode.IsTrusted(self))
        {
            var expected = Authenticode.SignerSubject(self);
            if (!Authenticode.IsTrusted(setup) || Authenticode.SignerSubject(setup) != expected)
            {
                File.Delete(setup);
                throw new InvalidDataException("O instalador baixado não tem a mesma assinatura digital deste FragBoost. Ele foi apagado.");
            }
        }

        logger.LogInformation("Abrindo o instalador da versão {Version}", update.Version);
        using (Process.Start(new ProcessStartInfo(setup) { UseShellExecute = true }))
        {
        }
    }

    public void Dispose() => _http.Dispose();
}
