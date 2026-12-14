using FragBoost.Core.Tweaks;

namespace FragBoost.Core.Storage;

/// <summary>Guarda os valores originais de cada ajuste antes da mudança.</summary>
public sealed class SnapshotService(FragBoostDatabase database, TimeProvider timeProvider)
{
    public async Task<Snapshot> SaveAsync(Snapshot snapshot, CancellationToken cancellationToken = default)
    {
        var createdAt = timeProvider.GetUtcNow();
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO snapshots (tweak_id, valores_originais, criado_em)
            VALUES ($tweak, $valores, $criado)
            RETURNING id;
            """;
        command.Parameters.AddWithValue("$tweak", snapshot.TweakId);
        command.Parameters.AddWithValue("$valores", snapshot.ToJson());
        command.Parameters.AddWithValue("$criado", FragBoostDatabase.FormatDate(createdAt));
        var id = (long)(await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false))!;
        return snapshot with { Id = id, CreatedAt = createdAt };
    }

    /// <summary>Snapshot mais recente ainda não revertido deste ajuste, ou <c>null</c>.</summary>
    public async Task<Snapshot?> GetLatestActiveAsync(string tweakId, CancellationToken cancellationToken = default)
    {
        var list = await QueryActiveAsync(tweakId, cancellationToken).ConfigureAwait(false);
        return list.Count > 0 ? list[0] : null;
    }

    /// <summary>Todos os snapshots ainda não revertidos, do mais novo para o mais antigo.</summary>
    public Task<IReadOnlyList<Snapshot>> GetAllActiveAsync(CancellationToken cancellationToken = default) =>
        QueryActiveAsync(null, cancellationToken);

    public async Task MarkRevertedAsync(long snapshotId, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "UPDATE snapshots SET revertido_em = $quando WHERE id = $id;";
        command.Parameters.AddWithValue("$quando", FragBoostDatabase.FormatDate(timeProvider.GetUtcNow()));
        command.Parameters.AddWithValue("$id", snapshotId);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private async Task<IReadOnlyList<Snapshot>> QueryActiveAsync(string? tweakId, CancellationToken cancellationToken)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, tweak_id, valores_originais, criado_em
            FROM snapshots
            WHERE revertido_em IS NULL AND ($tweak IS NULL OR tweak_id = $tweak)
            ORDER BY id DESC;
            """;
        command.Parameters.AddWithValue("$tweak", (object?)tweakId ?? DBNull.Value);

        var result = new List<Snapshot>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new Snapshot(reader.GetString(1), Snapshot.DeserializeValues(reader.GetString(2)))
            {
                Id = reader.GetInt64(0),
                CreatedAt = FragBoostDatabase.ParseDate(reader.GetString(3)),
            });
        }

        return result;
    }
}
