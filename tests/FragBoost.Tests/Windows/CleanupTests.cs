using FluentAssertions;
using FragBoost.Core.Storage;
using FragBoost.Tests.Fakes;
using FragBoost.Windows.Cleanup;
using Microsoft.Extensions.Logging.Abstractions;

namespace FragBoost.Tests.Windows;

/// <summary>Limpeza sempre numa pasta temporária, com uma Lixeira de teste que só apaga dentro dela.</summary>
public sealed class CleanupTests : IAsyncLifetime
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", "limpeza-" + Guid.NewGuid().ToString("N"));
    private readonly FakeProcessControl _processes = new();
    private TestDatabase _db = null!;
    private FakeRecycleBin _bin = null!;
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    public async Task InitializeAsync()
    {
        Directory.CreateDirectory(_root);
        _bin = new FakeRecycleBin(_root);
        _db = await TestDatabase.CreateAsync();
    }

    public async Task DisposeAsync()
    {
        await _db.DisposeAsync();
        Directory.Delete(_root, recursive: true);
    }

    private string Folder(string name)
    {
        var path = Path.Combine(_root, name);
        Directory.CreateDirectory(path);
        return path;
    }

    private static void Write(string path, int bytes, TimeSpan age)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, new byte[bytes]);
        File.SetLastWriteTimeUtc(path, (Now - age).UtcDateTime);
    }

    private CleanupService Service(params CleanupTarget[] targets) =>
        new(_bin, _processes, _db.History, NullLogger<CleanupService>.Instance, () => targets);

    private static CleanupTarget Temp(string folder, bool needsCs2Closed = false) =>
        new("temp", "Temporários", "teste", [folder], true, null, TimeSpan.FromDays(1), needsCs2Closed);

    [Fact]
    public void Scan_MeasuresOldItems_AndSkipsRecentOnes()
    {
        var temp = Folder("Temp");
        Write(Path.Combine(temp, "velho.tmp"), 1000, TimeSpan.FromDays(3));
        Write(Path.Combine(temp, "instalador", "a.bin"), 2000, TimeSpan.FromDays(5));
        Write(Path.Combine(temp, "instalador", "b.bin"), 500, TimeSpan.FromDays(5));
        Directory.SetLastWriteTimeUtc(Path.Combine(temp, "instalador"), (Now - TimeSpan.FromDays(5)).UtcDateTime);
        Write(Path.Combine(temp, "em-uso.tmp"), 4000, TimeSpan.FromHours(1));

        var scan = Service().Scan(Temp(temp), Now);

        scan.Bytes.Should().Be(3500);
        scan.Files.Should().Be(3);
        scan.Items.Select(Path.GetFileName).Should().BeEquivalentTo(["velho.tmp", "instalador"]);
    }

    [Fact]
    public void Scan_SkipsFolders_ChangedRecently()
    {
        var temp = Folder("Temp");
        Write(Path.Combine(temp, "instalando", "velho.bin"), 2000, TimeSpan.FromDays(5));
        Directory.SetLastWriteTimeUtc(Path.Combine(temp, "instalando"), (Now - TimeSpan.FromMinutes(5)).UtcDateTime);

        Service().Scan(Temp(temp), Now).Items.Should().BeEmpty("uma pasta mexida agora pode ser de um instalador rodando");
    }

    [Fact]
    public async Task Simulate_DeletesNothing_ButLogs()
    {
        var temp = Folder("Temp");
        Write(Path.Combine(temp, "velho.tmp"), 1000, TimeSpan.FromDays(3));
        var service = Service();
        var scan = service.Scan(Temp(temp), Now);

        var result = await service.CleanAsync(scan, simulate: true);

        result.Simulated.Should().BeTrue();
        File.Exists(Path.Combine(temp, "velho.tmp")).Should().BeTrue();
        _bin.Sent.Should().BeEmpty();
        (await _db.History.GetAllAsync()).Should().ContainSingle(h => h.Result == "simulado");
    }

    [Fact]
    public async Task Clean_SendsToRecycleBin_KeepsTheFolder_AndSkipsFilesInUse()
    {
        var temp = Folder("Temp");
        Write(Path.Combine(temp, "velho.tmp"), 1000, TimeSpan.FromDays(3));
        Write(Path.Combine(temp, "travado.tmp"), 300, TimeSpan.FromDays(3));
        _bin.InUse.Add(Path.Combine(temp, "travado.tmp"));
        var service = Service();

        var result = await service.CleanAsync(service.Scan(Temp(temp), Now), simulate: false);

        result.BytesRemoved.Should().Be(1000);
        result.ItemsRemoved.Should().Be(1);
        result.ItemsSkipped.Should().Be(1);
        Directory.Exists(temp).Should().BeTrue("só o conteúdo é limpo");
        File.Exists(Path.Combine(temp, "travado.tmp")).Should().BeTrue();
        (await _db.History.GetAllAsync()).Should().ContainSingle(h => h.TweakId == CleanupService.HistoryId && h.Result == "sucesso");
    }

    [Fact]
    public async Task Clean_RefusesItemsOutsideTheTargetFolders()
    {
        var temp = Folder("Temp");
        var other = Folder("Outra");
        Write(Path.Combine(other, "importante.txt"), 10, TimeSpan.FromDays(10));
        var service = Service();
        var forged = new CleanupScan(Temp(temp), 10, 1, [Path.Combine(other, "importante.txt")]);

        await service.Invoking(s => s.CleanAsync(forged, simulate: false)).Should().ThrowAsync<InvalidOperationException>();
        File.Exists(Path.Combine(other, "importante.txt")).Should().BeTrue();
    }

    [Fact]
    public async Task ShaderCache_IsBlockedWhileCs2IsRunning()
    {
        var cache = Folder("D3DSCache");
        Write(Path.Combine(cache, "cache.bin"), 100, TimeSpan.FromDays(3));
        var service = Service();
        var target = Temp(cache, needsCs2Closed: true);
        _processes.Add("cs2");

        service.BlockReason(target).Should().Contain("Feche o CS2");
        await service.Invoking(s => s.CleanAsync(service.Scan(target, Now), simulate: false)).Should().ThrowAsync<InvalidOperationException>();
        File.Exists(Path.Combine(cache, "cache.bin")).Should().BeTrue();
    }

    [Fact]
    public void DefaultTargets_NeverPointInsideTheGameFolder()
    {
        var targets = CleanupService.DefaultTargets(new FakeCs2Locator());
        var folders = targets.SelectMany(t => t.Folders).ToList();
        folders.Should().NotContain(f => f.Contains(@"steamapps\common", StringComparison.OrdinalIgnoreCase));
        targets.Single(t => t.Id == "shader.cs2").Folders.Should().ContainSingle()
            .Which.Should().Be(@"D:\SteamLibrary\steamapps\shadercache\730");
        targets.Where(t => t.Id.StartsWith("shader", StringComparison.Ordinal)).Should().OnlyContain(t => !t.SelectedByDefault && t.NeedsCs2Closed);
    }
}
