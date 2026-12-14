using FluentAssertions;
using FragBoost.Core.Storage;
using FragBoost.Tests.Fakes;

namespace FragBoost.Tests.Core;

public sealed class ConfigServiceTests : IAsyncLifetime
{
    private TestDatabase _db = null!;

    public async Task InitializeAsync() => _db = await TestDatabase.CreateAsync();

    public async Task DisposeAsync() => await _db.DisposeAsync();

    [Fact]
    public async Task DefaultsAreOff_AndValuesPersist()
    {
        var config = new ConfigService(_db.Database);
        (await config.GetBoolAsync(ConfigKeys.SimulateMode)).Should().BeFalse();
        (await config.GetBoolAsync(ConfigKeys.ShowExperimental)).Should().BeFalse("Experimentais ficam ocultos por padrão");
        (await config.GetIntAsync(ConfigKeys.LastScore)).Should().BeNull();

        await config.SetBoolAsync(ConfigKeys.SimulateMode, true);
        await config.SetAsync(ConfigKeys.LastScore, "72");
        await config.SetAsync(ConfigKeys.LastScore, "85");

        var reopened = new ConfigService(_db.Database);
        (await reopened.GetBoolAsync(ConfigKeys.SimulateMode)).Should().BeTrue();
        (await reopened.GetIntAsync(ConfigKeys.LastScore)).Should().Be(85);
    }
}
