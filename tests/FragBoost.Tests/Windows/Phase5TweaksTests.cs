using FluentAssertions;
using FragBoost.Core.Engine;
using FragBoost.Core.Tweaks;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Display;
using FragBoost.Windows.Registry;
using FragBoost.Windows.Startup;
using FragBoost.Windows.Tweaks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Win32;

namespace FragBoost.Tests.Windows;

/// <summary>Contrato aplicar/verificar/reverter dos ajustes Situacionais e Experimentais da Fase 5, sempre sobre fakes.</summary>
public sealed class Phase5TweaksTests
{
    private const string Cs2Exe = @"D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive\game\bin\win64\cs2.exe";

    // ---- HAGS ----

    [Fact]
    public async Task Hags_ApplyVerifyRevert_WhenValueWasAbsent()
    {
        var registry = new InMemoryRegistry();
        await TweakContract.ApplyVerifyRevertAsync(new HagsTweak(registry));
        registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode").Should().BeNull();
    }

    [Fact]
    public async Task Hags_ApplyVerifyRevert_WhenItWasOff()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 1, RegistryValueKind.DWord);
        await TweakContract.ApplyVerifyRevertAsync(new HagsTweak(registry));
        registry.GetValue(RegistryHive.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode")!.Data.Should().Be(1);
    }

    // ---- Integridade da Memória (VBS) ----

    private static InMemoryRegistry VbsOn()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled", 1, RegistryValueKind.DWord);
        return registry;
    }

    [Fact]
    public async Task MemoryIntegrity_ApplyVerifyRevert()
    {
        var registry = VbsOn();
        var tweak = new MemoryIntegrityTweak(registry);
        tweak.Risk.Should().Be(RiskLevel.Alto);
        tweak.Should().BeAssignableTo<ISecurityReducingTweak>();
        tweak.SecurityWarning.Should().Contain("FACEIT").And.Contain("Vanguard");
        await TweakContract.ApplyVerifyRevertAsync(tweak);
        registry.GetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled")!.Data.Should().Be(1);
    }

    [Fact]
    public async Task MemoryIntegrity_NotSupported_WhenLockedByUefiOrPolicy()
    {
        var locked = VbsOn();
        locked.SetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Locked", 1, RegistryValueKind.DWord);
        (await new MemoryIntegrityTweak(locked).DetectAsync()).Should().Be(TweakState.NaoSuportado);

        var policy = VbsOn();
        policy.SetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.PolicyKey, "HypervisorEnforcedCodeIntegrity", 1, RegistryValueKind.DWord);
        (await new MemoryIntegrityTweak(policy).DetectAsync()).Should().Be(TweakState.NaoSuportado);
    }

    [Fact]
    public async Task Engine_RefusesSecurityReducingTweak_WithoutTheSecondConfirmation()
    {
        await using var db = await TestDatabase.CreateAsync();
        var registry = VbsOn();
        var engine = new TweakEngine([new MemoryIntegrityTweak(registry)], db.Snapshots, db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);

        var refused = await engine.ApplyAsync(KnownTweakIds.MemoryIntegrityOff);
        refused.Outcome.Should().Be(TweakOutcome.PrecisaConfirmacao);
        registry.GetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled")!.Data.Should().Be(1, "nada muda sem a confirmação dupla");
        (await db.Snapshots.GetAllActiveAsync()).Should().BeEmpty();

        var simulated = await engine.ApplyAsync(KnownTweakIds.MemoryIntegrityOff, simulate: true);
        simulated.Outcome.Should().NotBe(TweakOutcome.PrecisaConfirmacao, "o modo Simular só mostra, não altera");
        registry.GetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled")!.Data.Should().Be(1);

        var applied = await engine.ApplyAsync(KnownTweakIds.MemoryIntegrityOff, simulate: false, securityRiskAccepted: true);
        applied.Outcome.Should().Be(TweakOutcome.Aplicado);
        registry.GetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled")!.Data.Should().Be(0);

        (await engine.RevertAsync(KnownTweakIds.MemoryIntegrityOff)).Succeeded.Should().BeTrue();
        registry.GetValue(RegistryHive.LocalMachine, MemoryIntegrityTweak.ScenarioKey, "Enabled")!.Data.Should().Be(1);
    }

    // ---- Rede ----

    [Fact]
    public async Task NetworkThrottling_ApplyVerifyRevert()
    {
        var registry = new InMemoryRegistry();
        var tweak = new NetworkThrottlingTweak(registry);
        tweak.Evidence.Should().Be(Evidence.Experimental);
        await TweakContract.ApplyVerifyRevertAsync(tweak);
    }

    private static InMemoryRegistry TwoInterfaces()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{AAA}", "DhcpIPAddress", "192.168.0.10", RegistryValueKind.String);
        registry.SetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{BBB}", "IPAddress", new[] { "10.0.0.5" }, RegistryValueKind.MultiString);
        registry.SetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{CCC}", "DhcpIPAddress", "0.0.0.0", RegistryValueKind.String);
        return registry;
    }

    [Fact]
    public async Task Nagle_ApplyVerifyRevert_OnConnectedInterfacesOnly()
    {
        var registry = TwoInterfaces();
        var tweak = new NagleTweak(registry);
        tweak.Settings.Should().HaveCount(4, "duas placas conectadas × dois valores");
        await TweakContract.ApplyVerifyRevertAsync(tweak);
        registry.GetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{CCC}", "TcpAckFrequency").Should().BeNull("placa sem endereço fica de fora");
    }

    [Fact]
    public async Task Nagle_Revert_RestoresInterfacesThatDisconnectedMeanwhile()
    {
        var registry = TwoInterfaces();
        var tweak = new NagleTweak(registry);
        var original = await tweak.CaptureAsync();
        await tweak.ApplyAsync();
        registry.SetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{BBB}", "IPAddress", new[] { "0.0.0.0" }, RegistryValueKind.MultiString);

        await tweak.RevertAsync(original);
        registry.GetValue(RegistryHive.LocalMachine, NagleTweak.InterfacesKey + @"\{BBB}", "TCPNoDelay").Should().BeNull();
    }

    [Fact]
    public async Task Nagle_NotSupported_WithoutConnectedInterfaces()
    {
        (await new NagleTweak(new InMemoryRegistry()).DetectAsync()).Should().Be(TweakState.NaoSuportado);
    }

    // ---- Otimizações de tela cheia ----

    [Fact]
    public async Task FullscreenOptimizations_ApplyVerifyRevert_WhenValueWasAbsent()
    {
        var registry = new InMemoryRegistry();
        await TweakContract.ApplyVerifyRevertAsync(new Cs2FullscreenOptimizationsTweak(registry, new FakeCs2Locator(Cs2Exe)));
        registry.GetValue(RegistryHive.CurrentUser, Cs2FullscreenOptimizationsTweak.SubKey, Cs2Exe).Should().BeNull();
    }

    [Fact]
    public async Task FullscreenOptimizations_KeepsOtherCompatibilityFlags()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, Cs2FullscreenOptimizationsTweak.SubKey, Cs2Exe, "~ HIGHDPIAWARE", RegistryValueKind.String);
        var tweak = new Cs2FullscreenOptimizationsTweak(registry, new FakeCs2Locator(Cs2Exe));

        await TweakContract.ApplyVerifyRevertAsync(tweak);
        await tweak.ApplyAsync();
        var value = (string)registry.GetValue(RegistryHive.CurrentUser, Cs2FullscreenOptimizationsTweak.SubKey, Cs2Exe)!.Data;
        value.Should().StartWith("~ ").And.Contain("HIGHDPIAWARE").And.Contain(Cs2FullscreenOptimizationsTweak.Flag);
    }

    [Fact]
    public async Task FullscreenOptimizations_NotSupported_WithoutCs2()
    {
        (await new Cs2FullscreenOptimizationsTweak(new InMemoryRegistry(), new FakeCs2Locator(null)).DetectAsync())
            .Should().Be(TweakState.NaoSuportado);
    }

    // ---- Efeitos visuais ----

    [Fact]
    public async Task VisualEffects_ApplyVerifyRevert()
    {
        var effects = new FakeVisualEffects();
        effects.Values[VisualEffect.SombraDoCursor] = false; // o usuário já tinha desligado um
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, VisualEffectsTweak.PersonalizeKey, "EnableTransparency", 1, RegistryValueKind.DWord);

        await TweakContract.ApplyVerifyRevertAsync(new VisualEffectsTweak(effects, registry));

        effects.Values[VisualEffect.SombraDoCursor].Should().BeFalse();
        effects.Values.Where(kv => kv.Key != VisualEffect.SombraDoCursor).Should().OnlyContain(kv => kv.Value, "os efeitos voltam como estavam");
        registry.GetValue(RegistryHive.CurrentUser, VisualEffectsTweak.PersonalizeKey, "EnableTransparency")!.Data.Should().Be(1);
        registry.GetValue(RegistryHive.CurrentUser, VisualEffectsTweak.VisualFxKey, "VisualFXSetting").Should().BeNull();
    }

    // ---- Apps na inicialização ----

    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    private static InMemoryRegistry WithStartupApps()
    {
        var registry = new InMemoryRegistry();
        registry.SetValue(RegistryHive.CurrentUser, RunKey, "Discord", "\"C:\\Apps\\Discord\\Update.exe\" --processStart Discord.exe", RegistryValueKind.String);
        registry.SetValue(RegistryHive.CurrentUser, RunKey, "Spotify", @"C:\Apps\Spotify\Spotify.exe --autostart", RegistryValueKind.String);
        registry.SetValue(RegistryHive.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run", "SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe", RegistryValueKind.ExpandString);
        registry.SetValue(RegistryHive.CurrentUser, StartupEntry.ApprovedRoot + @"\Run", "Spotify", StartupApprovedValue.Create(false, DateTimeOffset.UnixEpoch), RegistryValueKind.Binary);
        return registry;
    }

    private static StartupAppsReader Reader(InMemoryRegistry registry, params string[] userFolder) =>
        new(registry, source => source == StartupSource.PastaDoUsuario ? userFolder : []);

    [Fact]
    public void StartupReader_ListsEntries_WithTheirStateAndProtection()
    {
        var entries = Reader(WithStartupApps(), "Atalho do App.lnk", "desktop.ini").List();

        entries.Select(e => e.Name).Should().Equal("Atalho do App.lnk", "Discord", "SecurityHealth", "Spotify");
        entries.Single(e => e.Name == "Discord").Enabled.Should().BeTrue();
        entries.Single(e => e.Name == "Spotify").Enabled.Should().BeFalse("desligado no Gerenciador de Tarefas");
        entries.Single(e => e.Name == "SecurityHealth").IsProtected.Should().BeTrue();
        entries.Single(e => e.Name == "Atalho do App.lnk").ApprovedKey.Should().EndWith(@"\StartupFolder");
    }

    [Theory]
    [InlineData("\"C:\\Program Files\\App\\app.exe\" --min", "app.exe")]
    [InlineData(@"C:\Apps\Spotify\Spotify.exe --autostart", "Spotify.exe")]
    [InlineData(@"C:\Program Files\Steam\steam.exe -silent", "steam.exe")]
    public void StartupReader_FindsTheExecutableName(string command, string expected) =>
        StartupAppsReader.ExecutableName(command).Should().Be(expected);

    [Fact]
    public void StartupReader_ProtectsSecurityAndAntiCheat_ButNotSteam()
    {
        StartupAppsReader.IsProtected("SecurityHealth", @"%windir%\system32\SecurityHealthSystray.exe").Should().BeTrue();
        StartupAppsReader.IsProtected("FACEIT", @"""C:\Program Files\FACEIT AC\faceit_ac.exe""").Should().BeTrue();
        StartupAppsReader.IsProtected("Steam", @"""C:\Program Files (x86)\Steam\steam.exe"" -silent").Should().BeFalse("abrir a Steam com o Windows é escolha do usuário");
        StartupAppsReader.IsProtected("Discord", @"C:\Apps\Discord.exe").Should().BeFalse();
    }

    [Fact]
    public async Task StartupApps_ProtectedEntryDisabledElsewhere_CanBeTurnedBackOn()
    {
        var registry = WithStartupApps();
        registry.SetValue(RegistryHive.LocalMachine, StartupEntry.ApprovedRoot + @"\Run", "SecurityHealth", StartupApprovedValue.Create(false, DateTimeOffset.UnixEpoch), RegistryValueKind.Binary);
        var entry = Reader(registry).List().Single(e => e.Name == "SecurityHealth");
        entry.Enabled.Should().BeFalse();

        await TweakContract.ApplyVerifyRevertAsync(new StartupAppsTweak(registry, TimeProvider.System) { Pending = (entry, true) });
    }

    [Fact]
    public async Task StartupApps_Disable_ApplyVerifyRevert()
    {
        var registry = WithStartupApps();
        var entry = Reader(registry).List().Single(e => e.Name == "Discord");
        var tweak = new StartupAppsTweak(registry, TimeProvider.System) { Pending = (entry, false) };

        await TweakContract.ApplyVerifyRevertAsync(tweak);
        registry.GetValue(RegistryHive.CurrentUser, StartupEntry.ApprovedRoot + @"\Run", "Discord").Should().BeNull();
        registry.GetValue(RegistryHive.CurrentUser, RunKey, "Discord").Should().NotBeNull("a entrada do programa nunca é apagada");
    }

    [Fact]
    public async Task StartupApps_Enable_ApplyVerifyRevert()
    {
        var registry = WithStartupApps();
        var entry = Reader(registry).List().Single(e => e.Name == "Spotify");
        var before = (byte[])registry.GetValue(RegistryHive.CurrentUser, StartupEntry.ApprovedRoot + @"\Run", "Spotify")!.Data;
        var tweak = new StartupAppsTweak(registry, TimeProvider.System) { Pending = (entry, true) };

        await TweakContract.ApplyVerifyRevertAsync(tweak);
        registry.GetValue(RegistryHive.CurrentUser, StartupEntry.ApprovedRoot + @"\Run", "Spotify")!.Data.Should().BeEquivalentTo(before);
    }

    [Fact]
    public async Task StartupApps_NeverDisablesProtectedEntries()
    {
        var registry = WithStartupApps();
        var entry = Reader(registry).List().Single(e => e.Name == "SecurityHealth");
        var tweak = new StartupAppsTweak(registry, TimeProvider.System) { Pending = (entry, false) };

        (await tweak.DetectAsync()).Should().Be(TweakState.NaoSuportado);
        await tweak.Invoking(t => t.ApplyAsync()).Should().ThrowAsync<InvalidOperationException>();
        registry.GetValue(RegistryHive.LocalMachine, StartupEntry.ApprovedRoot + @"\Run", "SecurityHealth").Should().BeNull();
    }

    [Fact]
    public async Task StartupAppsService_GoesThroughTheEngine_AndRespectsSimulate()
    {
        await using var db = await TestDatabase.CreateAsync();
        var registry = WithStartupApps();
        var reader = Reader(registry);
        var tweak = new StartupAppsTweak(registry, TimeProvider.System);
        var engine = new TweakEngine([tweak], db.Snapshots, db.History, new FakeRestorePointService(), NullLogger<TweakEngine>.Instance);
        var config = new FragBoost.Core.Storage.ConfigService(db.Database);
        var service = new StartupAppsService(reader, tweak, engine, config);
        var discord = reader.List().Single(e => e.Name == "Discord");

        await config.SetBoolAsync(FragBoost.Core.Storage.ConfigKeys.SimulateMode, true);
        (await service.SetEnabledAsync(discord, false)).Outcome.Should().Be(TweakOutcome.Simulado);
        reader.List().Single(e => e.Name == "Discord").Enabled.Should().BeTrue();

        await config.SetBoolAsync(FragBoost.Core.Storage.ConfigKeys.SimulateMode, false);
        (await service.SetEnabledAsync(discord, false)).Outcome.Should().Be(TweakOutcome.Aplicado);
        reader.List().Single(e => e.Name == "Discord").Enabled.Should().BeFalse();
        (await db.Snapshots.GetAllActiveAsync()).Should().ContainSingle();

        (await engine.RevertAsync(KnownTweakIds.StartupApps)).Succeeded.Should().BeTrue();
        reader.List().Single(e => e.Name == "Discord").Enabled.Should().BeTrue("Desfazer volta ao estado de antes");
    }

    [Fact]
    public void AutoStartTask_OpensMinimized_WithHighestPrivileges_ForTheCurrentUserOnly()
    {
        var xml = ScheduledTaskAutoStart.BuildXml(@"PC\Jogador", @"C:\Program Files\FragBoost\FragBoost.exe");
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        var ns = doc.Root!.Name.Namespace;
        doc.Descendants(ns + "Arguments").Single().Value.Should().Be("--minimized");
        doc.Descendants(ns + "RunLevel").Single().Value.Should().Be("HighestAvailable");
        doc.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value.Should().Be(@"PC\Jogador");
        doc.Descendants(ns + "Command").Single().Value.Should().Be(@"C:\Program Files\FragBoost\FragBoost.exe");
    }

    [Fact]
    public async Task AutoStartService_LogsEachChangeInTheHistory()
    {
        await using var db = await TestDatabase.CreateAsync();
        var fake = new FakeAutoStart();
        var service = new AutoStartService(fake, db.History);

        await service.SetAsync(true, @"C:\FragBoost\FragBoost.exe");
        fake.EnabledFor.Should().Be(@"C:\FragBoost\FragBoost.exe");
        await service.SetAsync(true, @"C:\FragBoost\FragBoost.exe"); // sem mudança, sem linha nova
        await service.SetAsync(false, @"C:\FragBoost\FragBoost.exe");
        fake.IsEnabled().Should().BeFalse();

        var history = await db.History.GetAllAsync();
        history.Should().HaveCount(2).And.OnlyContain(h => h.TweakId == AutoStartService.HistoryId);
    }
}
