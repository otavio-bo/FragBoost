using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Extensions.Logging;

namespace FragBoost.Telemetry;

/// <summary>O binário oficial do PresentMon que acompanha o app, com o hash publicado na release do GitHub.</summary>
public static class PresentMonBinary
{
    public const string Version = "2.6.1";
    public const string FileName = "PresentMon-2.6.1-x64.exe";
    public const string Sha256 = "809c339627136cb618b1c702a330045614d90bed42a9a4c74f0d817d8142845a";

    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "tools", "presentmon", FileName);

    /// <summary>Null se o arquivo existe e o hash confere; senão, o motivo em linguagem simples.</summary>
    public static string? Check(string path)
    {
        if (!File.Exists(path))
        {
            return "O PresentMon não foi encontrado na pasta do FragBoost. Reinstale o app.";
        }

        using var stream = File.OpenRead(path);
        var hash = Convert.ToHexStringLower(SHA256.HashData(stream));
        return hash == Sha256
            ? null
            : "O arquivo do PresentMon foi alterado (o hash não confere com o da versão oficial). Por segurança ele não será executado. Reinstale o app.";
    }
}

public sealed record CaptureRequest(string ProcessName, string OutputCsv, int Seconds, int DelaySeconds);

/// <summary>Mede FPS e frametime de um processo. A implementação real é o PresentMon (ETW, sem injetar nada no jogo).</summary>
public interface IFrameCapture
{
    /// <summary>Null quando pronto para gravar; senão, o motivo.</summary>
    string? UnavailableReason { get; }

    /// <summary>Grava o CSV da duração pedida. Cancelar interrompe e não deixa sessão de captura aberta.</summary>
    Task RecordAsync(CaptureRequest request, CancellationToken cancellationToken);

    /// <summary>Mede ao vivo até ser cancelado, entregando cada frametime (ms).</summary>
    Task RunLiveAsync(string processName, Action<double> onFrame, CancellationToken cancellationToken);
}

/// <summary>
/// Roda o PresentMon escondido. Só lê eventos de desempenho do Windows (ETW): não abre o processo do jogo,
/// não injeta nada e não desenha overlay. O teclado e o mouse não são rastreados (--no_track_input).
/// </summary>
public sealed class PresentMonCapture(ILogger<PresentMonCapture> logger, string? executablePath = null) : IFrameCapture
{
    private const string RecordSession = "FragBoost";
    private const string LiveSession = "FragBoostMonitor";

    private readonly string _path = executablePath ?? PresentMonBinary.DefaultPath;

    public string? UnavailableReason => PresentMonBinary.Check(_path)
        ?? (Environment.IsPrivilegedProcess ? null : "O PresentMon precisa que o FragBoost rode como administrador.");

    public async Task RecordAsync(CaptureRequest request, CancellationToken cancellationToken)
    {
        EnsureAvailable();
        Directory.CreateDirectory(Path.GetDirectoryName(request.OutputCsv)!);
        List<string> args =
        [
            "--process_name", request.ProcessName,
            "--output_file", request.OutputCsv,
            "--timed", request.Seconds.ToString(System.Globalization.CultureInfo.InvariantCulture),
            "--terminate_after_timed",
        ];
        if (request.DelaySeconds > 0)
        {
            args.AddRange(["--delay", request.DelaySeconds.ToString(System.Globalization.CultureInfo.InvariantCulture)]);
        }

        using var process = Start(RecordSession, args, redirectOutput: false);
        var stderr = process.StandardError.ReadToEndAsync(CancellationToken.None);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(request.Seconds + request.DelaySeconds + 30));
        try
        {
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            await StopAsync(process, RecordSession).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException("O PresentMon não terminou no tempo esperado.");
        }

        if (process.ExitCode != 0)
        {
            var error = (await stderr.ConfigureAwait(false)).Trim();
            logger.LogWarning("PresentMon saiu com código {Code}: {Error}", process.ExitCode, error);
            throw new InvalidOperationException($"O PresentMon falhou (código {process.ExitCode}). {error}".Trim());
        }
    }

    public async Task RunLiveAsync(string processName, Action<double> onFrame, CancellationToken cancellationToken)
    {
        EnsureAvailable();
        using var process = Start(LiveSession, ["--process_name", processName, "--output_stdout"], redirectOutput: true);
        _ = process.StandardError.ReadToEndAsync(CancellationToken.None);
        var parser = new PresentMonCsvParser(processName);
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await process.StandardOutput.ReadLineAsync(cancellationToken).ConfigureAwait(false);
                if (line is null)
                {
                    break; // o PresentMon saiu
                }

                if (parser.TryReadFrame(line, out var ms))
                {
                    onFrame(ms);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // fim normal
        }
        finally
        {
            await StopAsync(process, LiveSession).ConfigureAwait(false);
        }

        if (!cancellationToken.IsCancellationRequested && process.HasExited && process.ExitCode != 0)
        {
            throw new InvalidOperationException($"O PresentMon parou (código {process.ExitCode}).");
        }
    }

    private void EnsureAvailable()
    {
        if (UnavailableReason is { } reason)
        {
            throw new InvalidOperationException(reason);
        }
    }

    private Process Start(string session, IEnumerable<string> args, bool redirectOutput)
    {
        var info = new ProcessStartInfo(_path)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = redirectOutput,
        };
        foreach (var arg in args)
        {
            info.ArgumentList.Add(arg);
        }

        foreach (var arg in new[] { "--no_console_stats", "--no_track_input", "--session_name", session, "--stop_existing_session" })
        {
            info.ArgumentList.Add(arg);
        }

        logger.LogInformation("PresentMon {Version}: {Args}", PresentMonBinary.Version, string.Join(' ', info.ArgumentList));
        return Process.Start(info) ?? throw new InvalidOperationException("Não foi possível iniciar o PresentMon.");
    }

    /// <summary>Encerra o PresentMon e a sessão de captura do Windows que ele abriu.</summary>
    private async Task StopAsync(Process process, string session)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill();
                await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
            }

            if (PresentMonBinary.Check(_path) is null)
            {
                using var stop = Process.Start(new ProcessStartInfo(_path, ["--terminate_existing_session", "--session_name", session])
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true,
                });
                if (stop is not null)
                {
                    await stop.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false);
                }
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or TimeoutException)
        {
            logger.LogWarning(ex, "Não foi possível encerrar a sessão {Session} do PresentMon", session);
        }
    }
}
