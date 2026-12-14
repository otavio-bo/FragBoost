using System.Globalization;
using FragBoost.Core.Storage;
using FragBoost.Windows.Processes;
using Microsoft.Extensions.Logging;

namespace FragBoost.Telemetry;

public sealed record RecordingProgress(int SecondsElapsed, int SecondsTotal, bool CountingDown);

/// <summary>Benchmark A/B: grava o CS2 com o PresentMon, salva a sessão e compara grupos de gravações.</summary>
public sealed class BenchmarkService(
    IFrameCapture capture,
    IProcessControl processes,
    BenchmarkRepository repository,
    AppPaths paths,
    TimeProvider timeProvider,
    ILogger<BenchmarkService> logger)
{
    public const string GameExecutable = "cs2.exe";
    public const int MinimumSeconds = 10;
    public const int MaximumSeconds = 600;

    private readonly SemaphoreSlim _recording = new(1, 1);

    public string? UnavailableReason => capture.UnavailableReason;

    public bool IsRecording => _recording.CurrentCount == 0;

    public bool IsGameRunning => processes.GetProcesses(GameExecutable).Count > 0;

    public async Task<BenchmarkSession> RecordAsync(
        string label,
        int seconds,
        int delaySeconds,
        IProgress<RecordingProgress>? progress,
        CancellationToken cancellationToken)
    {
        label = label.Trim();
        if (label.Length == 0)
        {
            throw new ArgumentException("Dê um nome à gravação (ex.: Antes ou Depois).", nameof(label));
        }

        if (seconds is < MinimumSeconds or > MaximumSeconds)
        {
            throw new ArgumentOutOfRangeException(nameof(seconds), $"A gravação dura de {MinimumSeconds} a {MaximumSeconds} segundos.");
        }

        if (!IsGameRunning)
        {
            throw new InvalidOperationException("Abra o CS2 e carregue o mapa de benchmark antes de gravar.");
        }

        if (!await _recording.WaitAsync(0, cancellationToken).ConfigureAwait(false))
        {
            throw new InvalidOperationException("Já existe uma gravação em andamento.");
        }

        var csv = Path.Combine(
            paths.BenchmarksDirectory,
            $"benchmark-{timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..6]}.csv");
        using var progressStop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            logger.LogInformation("Benchmark \"{Label}\": gravando {Seconds} s (espera de {Delay} s)", label, seconds, delaySeconds);
            var ticker = ReportProgressAsync(seconds, delaySeconds, progress, progressStop.Token);
            await capture.RecordAsync(new CaptureRequest(GameExecutable, csv, seconds, delaySeconds), cancellationToken).ConfigureAwait(false);
            await progressStop.CancelAsync().ConfigureAwait(false);
            await ticker.ConfigureAwait(false);

            var frames = File.Exists(csv) ? PresentMonCsvParser.ReadFile(csv, GameExecutable) : [];
            var stats = FrameAnalyzer.Analyze(frames);
            if (stats is null)
            {
                DeleteFile(csv);
                throw new InvalidOperationException(
                    "Nenhum quadro do CS2 foi gravado (ou foram muito poucos). O jogo precisa estar aberto e rodando o mapa durante toda a gravação.");
            }

            var session = await repository.AddAsync(label, stats, csv, CancellationToken.None).ConfigureAwait(false);
            logger.LogInformation(
                "Benchmark \"{Label}\" salvo: {Fps:0.0} FPS médio, 1% low {Low1:0.0}, {Frames} quadros",
                label, stats.AverageFps, stats.Low1Fps, stats.Frames);
            return session;
        }
        catch (OperationCanceledException)
        {
            DeleteFile(csv);
            logger.LogInformation("Benchmark \"{Label}\" cancelado", label);
            throw;
        }
        finally
        {
            await progressStop.CancelAsync().ConfigureAwait(false);
            _recording.Release();
        }
    }

    public Task<IReadOnlyList<BenchmarkSession>> GetSessionsAsync() => repository.GetAllAsync();

    /// <summary>Apaga a sessão e o CSV dela (só se o CSV estiver na pasta de benchmarks do app).</summary>
    public async Task DeleteAsync(BenchmarkSession session)
    {
        await repository.DeleteAsync(session.Id).ConfigureAwait(false);
        if (session.CsvPath is { } path && IsInsideBenchmarks(path))
        {
            DeleteFile(path);
        }
    }

    /// <summary>Frametimes da gravação para o gráfico. Vazio se o CSV não existir mais.</summary>
    public IReadOnlyList<double> LoadFrametimes(BenchmarkSession session)
    {
        try
        {
            return session.CsvPath is { } path && File.Exists(path) ? PresentMonCsvParser.ReadFile(path, GameExecutable) : [];
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Não foi possível ler {Path}", session.CsvPath);
            return [];
        }
    }

    public static BenchmarkComparison Compare(IEnumerable<BenchmarkSession> sessions, string beforeLabel, string afterLabel)
    {
        var list = sessions.ToList();
        return BenchmarkComparer.Compare(
            beforeLabel,
            list.Where(s => s.Label == beforeLabel).Select(s => s.Stats).ToList(),
            afterLabel,
            list.Where(s => s.Label == afterLabel).Select(s => s.Stats).ToList());
    }

    private bool IsInsideBenchmarks(string path)
    {
        var folder = Path.GetFullPath(paths.BenchmarksDirectory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(folder, StringComparison.OrdinalIgnoreCase);
    }

    private void DeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning(ex, "Não foi possível apagar {Path}", path);
        }
    }

    private async Task ReportProgressAsync(int seconds, int delaySeconds, IProgress<RecordingProgress>? progress, CancellationToken cancellationToken)
    {
        if (progress is null)
        {
            return;
        }

        var started = timeProvider.GetTimestamp();
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var elapsed = (int)timeProvider.GetElapsedTime(started).TotalSeconds;
                progress.Report(elapsed < delaySeconds
                    ? new RecordingProgress(delaySeconds - elapsed, delaySeconds, CountingDown: true)
                    : new RecordingProgress(Math.Min(seconds, elapsed - delaySeconds), seconds, CountingDown: false));
                await Task.Delay(TimeSpan.FromMilliseconds(500), timeProvider, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // fim da gravação
        }
    }
}
