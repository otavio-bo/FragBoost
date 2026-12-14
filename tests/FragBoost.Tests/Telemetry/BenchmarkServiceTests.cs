using FluentAssertions;
using FragBoost.App.ViewModels;
using FragBoost.Core.Storage;
using FragBoost.Telemetry;
using FragBoost.Tests.Fakes;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging.Abstractions;

namespace FragBoost.Tests.Telemetry;

/// <summary>Gravação, histórico e comparação com o PresentMon simulado (o CS2 também é simulado).</summary>
public sealed class BenchmarkServiceTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"));
    private readonly FakeFrameCapture _capture = new();
    private readonly FakeProcessControl _processes = new();
    private FragBoostDatabase _database = null!;
    private AppPaths _paths = null!;

    public async Task InitializeAsync()
    {
        _paths = new AppPaths(_dataDir);
        _paths.EnsureCreated();
        _database = new FragBoostDatabase(_paths.DatabasePath, pooling: false);
        await _database.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_dataDir, recursive: true);
        return Task.CompletedTask;
    }

    private BenchmarkRepository Repository => new(_database, TimeProvider.System);

    private BenchmarkService Create() =>
        new(_capture, _processes, Repository, _paths, TimeProvider.System, NullLogger<BenchmarkService>.Instance);

    [Fact]
    public async Task RefusesWhenCs2IsClosed()
    {
        await Create().Invoking(s => s.RecordAsync("Antes", 60, 0, null, default))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Abra o CS2*");
        _capture.Requests.Should().BeEmpty();
    }

    [Fact]
    public async Task Record_SavesSessionAndCsv()
    {
        _processes.Add("cs2");
        _capture.Frames = [.. Enumerable.Repeat(4.0, 990), .. Enumerable.Repeat(10.0, 10)];
        var service = Create();
        var reports = new List<RecordingProgress>();

        var session = await service.RecordAsync("  Antes ", 60, 5, new Progress<RecordingProgress>(reports.Add), default);

        session.Label.Should().Be("Antes");
        session.Stats.Frames.Should().Be(1000, "as linhas do dwm.exe ficam de fora");
        session.Stats.Low1Fps.Should().BeApproximately(100, 1e-9);
        session.CsvPath.Should().StartWith(_paths.BenchmarksDirectory);
        File.Exists(session.CsvPath).Should().BeTrue();
        _capture.Requests.Should().ContainSingle().Which.Should().Be(new CaptureRequest("cs2.exe", session.CsvPath!, 60, 5));

        var saved = (await service.GetSessionsAsync()).Should().ContainSingle().Subject;
        saved.Should().BeEquivalentTo(session, o => o.Excluding(s => s.CreatedAt));
        service.LoadFrametimes(saved).Should().HaveCount(1000);
    }

    [Fact]
    public async Task NoFrames_SavesNothing_AndRemovesTheCsv()
    {
        _processes.Add("cs2");
        _capture.Frames = [];

        await Create().Invoking(s => s.RecordAsync("Antes", 60, 0, null, default))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Nenhum quadro do CS2*");

        (await Repository.GetAllAsync()).Should().BeEmpty();
        Directory.GetFiles(_paths.BenchmarksDirectory).Should().BeEmpty();
    }

    [Fact]
    public async Task Cancel_SavesNothing_AndAllowsANewRecording()
    {
        _processes.Add("cs2");
        _capture.Gate = new TaskCompletionSource();
        var service = Create();
        using var cancel = new CancellationTokenSource();

        var recording = service.RecordAsync("Antes", 60, 0, null, cancel.Token);
        service.IsRecording.Should().BeTrue();
        await service.Invoking(s => s.RecordAsync("Outra", 60, 0, null, default))
            .Should().ThrowAsync<InvalidOperationException>().WithMessage("Já existe uma gravação*");

        await cancel.CancelAsync();
        await recording.Invoking(r => r).Should().ThrowAsync<OperationCanceledException>();

        service.IsRecording.Should().BeFalse();
        (await Repository.GetAllAsync()).Should().BeEmpty();
        Directory.GetFiles(_paths.BenchmarksDirectory).Should().BeEmpty();
    }

    [Theory]
    [InlineData("", 60)]
    [InlineData("Antes", 5)]
    [InlineData("Antes", 601)]
    public async Task InvalidRequests_AreRejected(string label, int seconds)
    {
        _processes.Add("cs2");
        await Create().Invoking(s => s.RecordAsync(label, seconds, 0, null, default)).Should().ThrowAsync<ArgumentException>();
    }

    [Fact]
    public async Task Delete_RemovesSessionAndItsCsv_ButNeverFilesOutsideTheAppFolder()
    {
        _processes.Add("cs2");
        var service = Create();
        var session = await service.RecordAsync("Antes", 60, 0, null, default);

        var outside = Path.Combine(_dataDir, "fora.csv");
        File.WriteAllText(outside, "x");
        var foreign = await Repository.AddAsync("Importada", session.Stats, outside);

        await service.DeleteAsync(session);
        await service.DeleteAsync(foreign);

        File.Exists(session.CsvPath).Should().BeFalse();
        File.Exists(outside).Should().BeTrue();
        (await service.GetSessionsAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task Compare_UsesTheLabelsAsGroups()
    {
        _processes.Add("cs2");
        var service = Create();
        _capture.Frames = Enumerable.Repeat(5.0, 1000).ToList();
        for (var i = 0; i < 3; i++)
        {
            await service.RecordAsync("Antes", 60, 0, null, default);
        }

        _capture.Frames = Enumerable.Repeat(4.0, 1000).ToList();
        for (var i = 0; i < 3; i++)
        {
            await service.RecordAsync("Depois", 60, 0, null, default);
        }

        var comparison = BenchmarkService.Compare(await service.GetSessionsAsync(), "Antes", "Depois");

        comparison.RunsBefore.Should().Be(3);
        comparison.Metrics[0].Before.Should().BeApproximately(200, 1e-9);
        comparison.Metrics[0].After.Should().BeApproximately(250, 1e-9);
        comparison.Summary.Should().StartWith("FPS médio subiu 25%");
        comparison.Warning.Should().BeNull();
    }

    [Fact]
    public async Task Database_FromPhase3_IsUpgradedKeepingOldSessions()
    {
        var path = Path.Combine(_dataDir, "antigo.db");
        await using (var connection = new SqliteConnection($"Data Source={path};Pooling=False"))
        {
            await connection.OpenAsync();
            await using var command = connection.CreateCommand();
            command.CommandText = """
                CREATE TABLE sessoes_benchmark (id INTEGER PRIMARY KEY AUTOINCREMENT, rotulo TEXT NOT NULL, fps_medio REAL NULL,
                    low_1 REAL NULL, low_01 REAL NULL, frametime_p99 REAL NULL, csv_path TEXT NULL, criado_em TEXT NOT NULL);
                CREATE TABLE config (chave TEXT PRIMARY KEY, valor TEXT NULL);
                INSERT INTO config VALUES ('modo_simular', '1');
                INSERT INTO sessoes_benchmark (rotulo, fps_medio, low_1, low_01, frametime_p99, criado_em) VALUES ('Antiga', 150, 90, 60, 12, '2026-12-01T10:00:00.0000000+00:00');
                PRAGMA user_version = 1;
                """;
            await command.ExecuteNonQueryAsync();
        }

        var database = new FragBoostDatabase(path, pooling: false);
        await database.InitializeAsync();
        await database.InitializeAsync();

        var old = (await new BenchmarkRepository(database, TimeProvider.System).GetAllAsync()).Should().ContainSingle().Subject;
        old.Label.Should().Be("Antiga");
        old.Stats.AverageFps.Should().Be(150);
        old.Stats.Frames.Should().Be(0);
        (await new ConfigService(database).GetBoolAsync(ConfigKeys.SimulateMode)).Should().BeTrue("os outros dados continuam");
    }
}

public sealed class LiveMonitorServiceTests : IAsyncLifetime
{
    private readonly string _dataDir = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"));
    private FragBoostDatabase _database = null!;
    private AppPaths _paths = null!;

    public async Task InitializeAsync()
    {
        _paths = new AppPaths(_dataDir);
        _paths.EnsureCreated();
        _database = new FragBoostDatabase(_paths.DatabasePath, pooling: false);
        await _database.InitializeAsync();
    }

    public Task DisposeAsync()
    {
        Directory.Delete(_dataDir, recursive: true);
        return Task.CompletedTask;
    }

    private LiveMonitorService Create(FakeFrameCapture capture) =>
        new(capture, new FakeSensorService(), new BenchmarkRepository(_database, TimeProvider.System), _paths, TimeProvider.System, NullLogger<LiveMonitorService>.Instance);

    [Fact]
    public async Task ShowsLiveNumbers_AndSavesAReportWhenStopped()
    {
        // 40 s a 200 FPS, depois 2 s a 100 FPS.
        var capture = new FakeFrameCapture { LiveFrames = [.. Enumerable.Repeat(5.0, 8000), .. Enumerable.Repeat(10.0, 200)] };
        using var monitor = Create(capture);
        var updates = new List<MonitorSnapshot>();
        monitor.Updated += (_, s) => { lock (updates) { updates.Add(s); } };

        monitor.Start();
        await WaitForAsync(() => { lock (updates) { return updates.Any(u => u.GameDetected); } });
        var snapshot = monitor.BuildSnapshot(SensorReading.Empty);

        snapshot.GameDetected.Should().BeTrue();
        snapshot.CurrentFps.Should().BeApproximately(100, 1e-9, "o último segundo foi a 100 FPS");
        snapshot.LastFrametimeMs.Should().Be(10);
        snapshot.Low1Fps.Should().BeApproximately(100, 1e-9);
        snapshot.RecentFrametimes.Sum().Should().BeInRange(5000, 5010);
        updates.First(u => u.GameDetected).Sensors.GpuUsagePercent.Should().Be(90);

        var session = await monitor.StopAsync();

        monitor.IsRunning.Should().BeFalse();
        session!.Label.Should().Be(LiveMonitorService.SessionLabel);
        session.Stats.Frames.Should().Be(8200);
        PresentMonCsvParser.ReadFile(session.CsvPath!, "cs2.exe").Should().HaveCount(8200);
    }

    [Fact]
    public async Task GameNeverRan_NoReport()
    {
        using var monitor = Create(new FakeFrameCapture());
        monitor.Start();
        monitor.BuildSnapshot(SensorReading.Empty).GameDetected.Should().BeFalse();
        (await monitor.StopAsync()).Should().BeNull();
        (await new BenchmarkRepository(_database, TimeProvider.System).GetAllAsync()).Should().BeEmpty();
    }

    [Fact]
    public void Sparkline_FitsTheBox()
    {
        var points = MonitorViewModel.BuildSparkline([.. Enumerable.Repeat(5.0, 1000), 40, .. Enumerable.Repeat(5.0, 100)]);

        points.Should().NotBeEmpty();
        points.Should().OnlyContain(p => p.X >= 0 && p.X <= MonitorViewModel.SparkWidth + 0.001 && p.Y >= 0 && p.Y <= MonitorViewModel.SparkHeight);
        points.Min(p => p.Y).Should().BeLessThan(10, "o pico de 40 ms aparece perto do topo");
    }

    private static async Task WaitForAsync(Func<bool> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(10);
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("A condição não aconteceu em 10 s.");
            }

            await Task.Delay(20);
        }
    }
}

public sealed class PresentMonBinaryTests : IDisposable
{
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true);

    [Fact]
    public void ShippedBinary_MatchesTheOfficialHash() =>
        PresentMonBinary.Check(PresentMonBinary.DefaultPath).Should().BeNull("o binário oficial vai junto com o app");

    [Fact]
    public void AlteredBinary_IsRefused()
    {
        var copy = Path.Combine(_dir, PresentMonBinary.FileName);
        File.Copy(PresentMonBinary.DefaultPath, copy);
        var bytes = File.ReadAllBytes(copy);
        bytes[^1] ^= 0xFF; // um único byte diferente
        File.WriteAllBytes(copy, bytes);

        PresentMonBinary.Check(copy).Should().Contain("hash não confere");
        new PresentMonCapture(NullLogger<PresentMonCapture>.Instance, copy).UnavailableReason.Should().Contain("hash");
    }

    [Fact]
    public void MissingBinary_IsReported() =>
        PresentMonBinary.Check(Path.Combine(_dir, "nao-existe.exe")).Should().Contain("não foi encontrado");

    [Fact]
    public void WithoutAdmin_CaptureSaysWhy()
    {
        var reason = new PresentMonCapture(NullLogger<PresentMonCapture>.Instance).UnavailableReason;
        if (Environment.IsPrivilegedProcess)
        {
            reason.Should().BeNull();
        }
        else
        {
            reason.Should().Contain("administrador");
        }
    }
}
