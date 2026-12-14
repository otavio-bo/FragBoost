using System.Diagnostics;
using FluentAssertions;
using FragBoost.Core.Engine;
using FragBoost.Core.Storage;
using FragBoost.Core.Tweaks;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Booster;
using FragBoost.Windows.Power;
using FragBoost.Windows.Processes;
using FragBoost.Windows.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;

namespace FragBoost.Tests.Windows;

/// <summary>
/// Critério de aceite da Fase 3: o Game Booster ativa ao abrir o cs2.exe e desfaz ao fechar.
/// O jogo, os apps e o plano de energia são simulados (nada do PC é alterado).
/// </summary>
public sealed class GameBoosterServiceTests : IAsyncLifetime
{
    private TestDatabase _db = null!;
    private readonly FakePowerPlanService _power = new();
    private readonly FakeProcessControl _processes = new();
    private readonly FakeProcessWatcher _watcher = new();
    private readonly FakeServiceControl _services = new();
    private readonly FakeMemoryLists _memory = new();

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();

    public async Task DisposeAsync() => await _db.DisposeAsync();

    private ConfigService Config => new(_db.Database);

    private (GameBoosterService Booster, TweakEngine Engine) Create(params ITweak[] extra)
    {
        var powerTweak = new BoosterPowerPlanTweak(_power);
        var appsTweak = new BoosterCloseAppsTweak(_processes) { ReopenTimeout = TimeSpan.Zero };
        var priorityTweak = new Cs2PriorityTweak(_processes);
        var indexingTweak = new BoosterPauseIndexingTweak(_services);
        var engine = new TweakEngine([powerTweak, appsTweak, priorityTweak, indexingTweak, .. extra], _db.Snapshots, _db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);
        var booster = new GameBoosterService(
            engine, Config, _watcher, _power, powerTweak, appsTweak, priorityTweak, indexingTweak, _memory, TimeProvider.System, NullLogger<GameBoosterService>.Instance);
        return (booster, engine);
    }

    private static BoosterSettings Everything => new()
    {
        AutoEnabled = true,
        PowerPlanId = KnownPowerPlans.HighPerformance,
        AppsToClose = ["Discord", "OneDrive"],
        RaiseCs2Priority = true,
    };

    [Fact]
    public async Task ActivatesWhenCs2Opens_AndUndoesEverythingWhenItCloses()
    {
        _processes.Add("Discord");
        _processes.Add("OneDrive");
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything);
        booster.Status.Should().Be(BoosterStatus.AguardandoJogo);

        // O jogo abre
        var cs2 = _processes.Add("cs2");
        _watcher.GameStarted(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);

        _power.Active.Should().Be(KnownPowerPlans.HighPerformance);
        _processes.GetProcesses("Discord").Should().BeEmpty();
        _processes.GetProcesses("OneDrive").Should().BeEmpty();
        _processes.Priorities[cs2.Id].Should().Be(ProcessPriorityClass.AboveNormal);
        (await _db.Snapshots.GetAllActiveAsync()).Should().HaveCount(3);

        // O jogo fecha
        _processes.Exit(cs2.Id);
        _watcher.GameStopped(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.AguardandoJogo);

        _power.Active.Should().Be(KnownPowerPlans.Balanced);
        _processes.GetProcesses("Discord").Should().ContainSingle("o app foi reaberto");
        _processes.GetProcesses("OneDrive").Should().ContainSingle();
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
        booster.StatusText.Should().Contain("desfeitos");
    }

    [Fact]
    public async Task AutoOff_DoesNothingWhenGameOpens()
    {
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything with { AutoEnabled = false });

        _watcher.GameStarted(_processes.Add("cs2").Id);
        await Task.Delay(200);

        booster.Status.Should().Be(BoosterStatus.Desligado);
        _power.Active.Should().Be(KnownPowerPlans.Balanced);
    }

    [Fact]
    public async Task SimulateMode_ChangesNothing()
    {
        await Config.SetBoolAsync(ConfigKeys.SimulateMode, true);
        _processes.Add("Discord");
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything);

        _watcher.GameStarted(_processes.Add("cs2").Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);

        booster.StatusText.Should().Contain("Simular");
        _power.Active.Should().Be(KnownPowerPlans.Balanced);
        _processes.Closed.Should().BeEmpty();
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task DoesNotUndoTheUsersPermanentPowerPlanChange()
    {
        // O usuário aplicou "Alto desempenho" de forma permanente na tela Windows.
        var permanent = new HighPerformancePowerPlanTweak(_power);
        var (booster, engine) = Create(permanent);
        (await engine.ApplyAsync(permanent.Id)).Outcome.Should().Be(TweakOutcome.Aplicado);
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything with { AppsToClose = [], RaiseCs2Priority = false });

        var cs2 = _processes.Add("cs2");
        _watcher.GameStarted(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);
        _processes.Exit(cs2.Id);
        _watcher.GameStopped(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.AguardandoJogo);

        _power.Active.Should().Be(KnownPowerPlans.HighPerformance, "a mudança permanente do usuário continua");
        (await _db.Snapshots.GetAllActiveAsync()).Should().ContainSingle().Which.TweakId.Should().Be(permanent.Id);
    }

    [Fact]
    public async Task AppClosedMidGame_PendingChangesAreUndoneOnNextStart()
    {
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything with { AppsToClose = [], RaiseCs2Priority = false });
        var cs2 = _processes.Add("cs2");
        _watcher.GameStarted(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);
        _power.Active.Should().Be(KnownPowerPlans.HighPerformance);

        // O FragBoost "cai" sem desfazer; o jogo fecha enquanto ele está fechado.
        _processes.Exit(cs2.Id);
        _watcher.Ids.Clear();

        var (restarted, _) = Create();
        await restarted.StartAsync();

        _power.Active.Should().Be(KnownPowerPlans.Balanced);
        (await _db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();
    }

    [Fact]
    public async Task StopAsync_UndoesWhenTheAppCloses()
    {
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(Everything with { AppsToClose = [], RaiseCs2Priority = false });
        _watcher.GameStarted(_processes.Add("cs2").Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);

        await booster.StopAsync();

        _power.Active.Should().Be(KnownPowerPlans.Balanced);
        _watcher.IsWatching.Should().BeFalse();
    }

    [Fact]
    public async Task DefaultSettings_AreOff_WithHighPerformancePlanSuggested()
    {
        var (booster, _) = Create();
        var settings = await booster.LoadSettingsAsync();
        settings.AutoEnabled.Should().BeFalse("nada é aplicado sem o usuário pedir");
        settings.PowerPlanId.Should().Be(KnownPowerPlans.HighPerformance);
        settings.AppsToClose.Should().BeEmpty();
    }

    [Fact]
    public async Task PauseIndexing_StopsWindowsSearchDuringTheGame_AndStartsItAgain()
    {
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(new BoosterSettings { AutoEnabled = true, PauseIndexing = true });

        var cs2 = _processes.Add("cs2");
        _watcher.GameStarted(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.Ativo);
        _services.Running["WSearch"].Should().BeFalse();

        _processes.Exit(cs2.Id);
        _watcher.GameStopped(cs2.Id);
        await WaitForAsync(() => booster.Status == BoosterStatus.AguardandoJogo);
        _services.Running["WSearch"].Should().BeTrue("a indexação volta quando o jogo fecha");
    }

    [Fact]
    public async Task PauseIndexing_DoesNotStartTheService_WhenItWasAlreadyStopped()
    {
        _services.Running["WSearch"] = false;
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(new BoosterSettings { PauseIndexing = true });
        await booster.ActivateAsync();
        await booster.DeactivateAsync();
        _services.Running["WSearch"].Should().BeFalse("o FragBoost não liga o que o usuário deixou desligado");
    }

    [Fact]
    public void ServiceControl_RefusesServicesOutsideTheAllowList()
    {
        _services.Running["WinDefend"] = true;
        _services.Invoking(s => s.Stop("WinDefend")).Should().Throw<InvalidOperationException>();
        _services.Invoking(s => s.Stop("wuauserv")).Should().Throw<InvalidOperationException>();
        _services.Running["WinDefend"].Should().BeTrue();
    }

    [Theory]
    [InlineData(2048, 512, true)]   // muita memória em espera e pouca livre: libera
    [InlineData(2048, 4096, false)] // memória livre de sobra: não mexe
    [InlineData(512, 256, false)]   // pouca memória em espera: não mexe
    public void StandbyPurge_FollowsTheIslcLimits(long standbyMb, long freeMb, bool expected)
    {
        var (booster, _) = Create();
        _memory.Sizes = new(standbyMb << 20, freeMb << 20);
        booster.CheckMemory();
        _memory.Purges.Should().Be(expected ? 1 : 0);
    }

    [Fact]
    public async Task StandbyPurge_InSimulateMode_DoesNothing()
    {
        await Config.SetBoolAsync(ConfigKeys.SimulateMode, true);
        _memory.Sizes = new(4L << 30, 128L << 20);
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(new BoosterSettings { PurgeStandbyList = true });
        await booster.ActivateAsync();
        await Task.Delay(200);
        _memory.Purges.Should().Be(0);
        booster.LastMessages.Should().Contain(m => m.Contains("Simular"));
        await booster.DeactivateAsync();
    }

    [Fact]
    public async Task StandbyPurge_RunsWhileActive_AndStopsWhenDeactivated()
    {
        _memory.Sizes = new(4L << 30, 128L << 20);
        var (booster, _) = Create();
        await booster.StartAsync();
        await booster.SaveSettingsAsync(new BoosterSettings { PurgeStandbyList = true });
        await booster.ActivateAsync();
        await WaitForAsync(() => _memory.Purges == 1);
        await booster.DeactivateAsync();
        booster.LastMessages.Should().Contain(m => m.Contains("liberada 1 vez"));

        _memory.Sizes = new(4L << 30, 128L << 20);
        await Task.Delay(200);
        _memory.Purges.Should().Be(1, "o timer para quando o Game Booster desativa");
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

/// <summary>
/// Integração real, sem tocar no CS2: abre uma cópia do ping.exe do Windows com outro nome e
/// confere que o observador percebe a abertura e o fechamento, e que a prioridade muda e volta.
/// </summary>
public sealed class RealProcessWatcherTests : IDisposable
{
    private const string FakeGameName = "fragboost-test-game.exe";
    private readonly string _dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"))).FullName;

    public void Dispose()
    {
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(FakeGameName)))
        {
            using (p)
            {
                p.Kill();
                p.WaitForExit(5000);
            }
        }

        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // temporário
        }
    }

    [Fact]
    public async Task DetectsStartAndStop_AndChangesPriority()
    {
        var exe = Path.Combine(_dir, FakeGameName);
        File.Copy(Path.Combine(Environment.SystemDirectory, "PING.EXE"), exe);
        using var watcher = new WmiProcessWatcher(FakeGameName, NullLogger<WmiProcessWatcher>.Instance);
        var started = new TaskCompletionSource<int>();
        var stopped = new TaskCompletionSource<int>();
        watcher.Started += (_, pid) => started.TrySetResult(pid);
        watcher.Stopped += (_, pid) => stopped.TrySetResult(pid);
        watcher.Start();

        using var game = Process.Start(new ProcessStartInfo(exe, "-n 6 127.0.0.1") { CreateNoWindow = true, UseShellExecute = false })!;

        (await started.Task.WaitAsync(TimeSpan.FromSeconds(15))).Should().Be(game.Id);
        var control = new WindowsProcessControl();
        control.GetProcesses(FakeGameName).Should().ContainSingle().Which.Path.Should().Be(exe);
        control.SetPriority(game.Id, ProcessPriorityClass.AboveNormal);
        control.GetPriority(game.Id).Should().Be(ProcessPriorityClass.AboveNormal);
        control.SetPriority(game.Id, ProcessPriorityClass.Normal);

        game.Kill();
        (await stopped.Task.WaitAsync(TimeSpan.FromSeconds(15))).Should().Be(game.Id);
    }
}
