using FluentAssertions;
using FragBoost.Tests.Fakes;

namespace FragBoost.Tests.Core;

public sealed class DatabaseTests
{
    [Fact]
    public async Task Cria_as_cinco_tabelas_do_projeto_e_pode_inicializar_de_novo()
    {
        await using var db = await TestDatabase.CreateAsync();
        await db.Database.InitializeAsync(); // segunda vez não pode falhar

        await using var connection = await db.Database.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' AND name NOT LIKE 'sqlite_%' ORDER BY name;";
        var tables = new List<string>();
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            tables.Add(reader.GetString(0));
        }

        tables.Should().BeEquivalentTo("config", "historico", "perfis", "sessoes_benchmark", "snapshots");
    }

    [Fact]
    public async Task Snapshot_guarda_valor_nulo_para_valor_que_nao_existia()
    {
        await using var db = await TestDatabase.CreateAsync();
        var saved = await db.Snapshots.SaveAsync(new FragBoost.Core.Tweaks.Snapshot(
            "t", new Dictionary<string, string?> { ["a"] = null, ["b"] = "DWord:1" }));

        var loaded = await db.Snapshots.GetLatestActiveAsync("t");

        saved.Id.Should().BePositive();
        loaded!.Values.Should().BeEquivalentTo(new Dictionary<string, string?> { ["a"] = null, ["b"] = "DWord:1" });
    }
}
