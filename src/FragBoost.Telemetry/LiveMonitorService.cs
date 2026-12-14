using System.Globalization;
using FragBoost.Core.Storage;
using Microsoft.Extensions.Logging;

namespace FragBoost.Telemetry;

/// <summary>O que a janela compacta mostra a cada atualização.</summary>
public sealed record MonitorSnapshot(
    bool GameDetected,
    double? CurrentFps,
    double? Low1Fps,
    double? LastFrametimeMs,
    IReadOnlyList<double> RecentFrametimes,
    SensorReading Sensors,
    TimeSpan Elapsed,
    string? Error);

/// <summary>
/// Monitor de desempenho ao vivo para a janela "sempre no topo" (sem overlay dentro do jogo).
/// Ao parar, salva um relatório da sessão no histórico de benchmarks.
/// </summary>
public sealed class LiveMonitorService(
    IFrameCapture capture,
    ISensorService sensors,
    BenchmarkRepository repository,
    AppPaths paths,
    TimeProvider timeProvider,
    ILogger<LiveMonitorService> logger) : IDisposable
{
    public const string SessionLabel = "Sessão de jogo";

    /// <summary>Janela do "1% low" ao vivo.</summary>
    private static readonly TimeSpan LowWindow = TimeSpan.FromSeconds(30);

    private static readonly TimeSpan RecentWindow = TimeSpan.FromSeconds(5);

    private readonly Lock _lock = new();
    private readonly List<double> _frames = [];
    private CancellationTokenSource? _stop;
    private Task? _captureTask;
    private ITimer? _timer;
    private long _startedAt;
    private string? _error;
    private int _ticking;

    public event EventHandler<MonitorSnapshot>? Updated;

    public bool IsRunning => _stop is not null;

    public void Start()
    {
        if (IsRunning)
        {
            return;
        }

        lock (_lock)
        {
            _frames.Clear();
        }

        _error = null;
        _stop = new CancellationTokenSource();
        _startedAt = timeProvider.GetTimestamp();
        var token = _stop.Token;
        _captureTask = Task.Run(() => RunCaptureAsync(token), CancellationToken.None);
        _timer = timeProvider.CreateTimer(_ => Tick(), null, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
    }

    /// <summary>Para o monitor e salva o relatório da sessão (null se o jogo quase não rodou).</summary>
    public async Task<BenchmarkSession?> StopAsync()
    {
        if (_stop is not { } stop)
        {
            return null;
        }

        _timer?.Dispose();
        _timer = null;
        await stop.CancelAsync().ConfigureAwait(false);
        if (_captureTask is not null)
        {
            await _captureTask.ConfigureAwait(false);
        }

        stop.Dispose();
        _stop = null;

        double[] frames;
        lock (_lock)
        {
            frames = [.. _frames];
        }

        var stats = FrameAnalyzer.Analyze(frames);
        if (stats is null)
        {
            return null;
        }

        var csv = Path.Combine(
            paths.BenchmarksDirectory,
            $"sessao-{timeProvider.GetLocalNow().ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)}-{Guid.NewGuid().ToString("N")[..6]}.csv");
        PresentMonCsvParser.WriteFile(csv, BenchmarkService.GameExecutable, frames);
        var session = await repository.AddAsync(SessionLabel, stats, csv).ConfigureAwait(false);
        logger.LogInformation("Monitor: sessão salva com {Frames} quadros, {Fps:0.0} FPS médio", stats.Frames, stats.AverageFps);
        return session;
    }

    internal void AddFrame(double ms)
    {
        lock (_lock)
        {
            _frames.Add(ms);
        }
    }

    internal void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1)
        {
            return; // a leitura anterior ainda não terminou
        }

        try
        {
            Updated?.Invoke(this, BuildSnapshot(sensors.Read()));
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Falha ao atualizar o monitor");
        }
        finally
        {
            Volatile.Write(ref _ticking, 0);
        }
    }

    internal MonitorSnapshot BuildSnapshot(SensorReading reading)
    {
        List<double> lastWindow = [];
        lock (_lock)
        {
            var total = 0d;
            for (var i = _frames.Count - 1; i >= 0 && total < LowWindow.TotalMilliseconds; i--)
            {
                lastWindow.Add(_frames[i]);
                total += _frames[i];
            }
        }

        lastWindow.Reverse(); // do mais antigo ao mais novo
        var elapsed = timeProvider.GetElapsedTime(_startedAt);
        if (lastWindow.Count == 0)
        {
            return new MonitorSnapshot(false, null, null, null, [], reading, elapsed, _error);
        }

        var recent = TakeLast(lastWindow, RecentWindow.TotalMilliseconds);
        var lastSecond = TakeLast(lastWindow, 1000);
        var windowStats = FrameAnalyzer.Analyze(lastWindow);
        return new MonitorSnapshot(
            true,
            1000 * lastSecond.Count / lastSecond.Sum(),
            windowStats?.Low1Fps,
            lastWindow[^1],
            recent,
            reading,
            elapsed,
            _error);
    }

    private static List<double> TakeLast(List<double> frames, double totalMs)
    {
        var start = frames.Count;
        var sum = 0d;
        while (start > 0 && sum < totalMs)
        {
            start--;
            sum += frames[start];
        }

        return frames.GetRange(start, frames.Count - start);
    }

    private async Task RunCaptureAsync(CancellationToken token)
    {
        try
        {
            await capture.RunLiveAsync(BenchmarkService.GameExecutable, AddFrame, token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // parado pelo usuário
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Monitor: captura parou");
            _error = ex.Message;
        }
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _stop?.Cancel();
        _stop?.Dispose();
        _stop = null;
    }
}
