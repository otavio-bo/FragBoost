using FragBoost.Core.Storage;
using Microsoft.Data.Sqlite;

namespace FragBoost.Telemetry;

/// <summary>Uma gravação salva. O rótulo agrupa as gravações para a comparação (ex.: "Antes", "Depois").</summary>
public sealed record BenchmarkSession(long Id, string Label, FrameStats Stats, string? CsvPath, DateTimeOffset CreatedAt);

/// <summary>Tabela sessoes_benchmark do SQLite local.</summary>
public sealed class BenchmarkRepository(FragBoostDatabase database, TimeProvider timeProvider)
{
    public async Task<BenchmarkSession> AddAsync(string label, FrameStats stats, string? csvPath, CancellationToken cancellationToken = default)
    {
        var createdAt = timeProvider.GetUtcNow();
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO sessoes_benchmark (rotulo, fps_medio, low_1, low_01, frametime_p99, csv_path, criado_em, duracao_s, quadros, variacao_ms)
            VALUES ($rotulo, $fps, $low1, $low01, $p99, $csv, $criado, $duracao, $quadros, $variacao);
            SELECT last_insert_rowid();
            """;
        command.Parameters.AddWithValue("$rotulo", label);
        command.Parameters.AddWithValue("$fps", stats.AverageFps);
        command.Parameters.AddWithValue("$low1", stats.Low1Fps);
        command.Parameters.AddWithValue("$low01", stats.Low01Fps);
        command.Parameters.AddWithValue("$p99", stats.FrametimeP99Ms);
        command.Parameters.AddWithValue("$csv", (object?)csvPath ?? DBNull.Value);
        command.Parameters.AddWithValue("$criado", FragBoostDatabase.FormatDate(createdAt));
        command.Parameters.AddWithValue("$duracao", stats.DurationSeconds);
        command.Parameters.AddWithValue("$quadros", stats.Frames);
        command.Parameters.AddWithValue("$variacao", stats.FrametimeStdDevMs);
        var id = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        return new BenchmarkSession(id, label, stats, csvPath, createdAt);
    }

    /// <summary>Da mais nova para a mais antiga.</summary>
    public async Task<IReadOnlyList<BenchmarkSession>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, rotulo, fps_medio, low_1, low_01, frametime_p99, csv_path, criado_em, duracao_s, quadros, variacao_ms
            FROM sessoes_benchmark ORDER BY id DESC;
            """;

        var result = new List<BenchmarkSession>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            var stats = new FrameStats(
                reader.IsDBNull(9) ? 0 : reader.GetInt32(9),
                Double(reader, 8),
                Double(reader, 2),
                Double(reader, 3),
                Double(reader, 4),
                Double(reader, 5),
                Double(reader, 10));
            result.Add(new BenchmarkSession(
                reader.GetInt64(0),
                reader.GetString(1),
                stats,
                reader.IsDBNull(6) ? null : reader.GetString(6),
                FragBoostDatabase.ParseDate(reader.GetString(7))));
        }

        return result;
    }

    public async Task DeleteAsync(long id, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM sessoes_benchmark WHERE id = $id;";
        command.Parameters.AddWithValue("$id", id);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private static double Double(SqliteDataReader reader, int ordinal) => reader.IsDBNull(ordinal) ? 0 : reader.GetDouble(ordinal);
}
