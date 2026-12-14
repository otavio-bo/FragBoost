namespace FragBoost.Core.Storage;

public enum HistoryAction
{
    Aplicar,
    Reverter,
}

/// <summary>Uma linha do histórico: o que foi feito, quando, e os valores antes e depois.</summary>
public sealed record HistoryEntry(
    long Id,
    string TweakId,
    HistoryAction Action,
    string Result,
    string? OldValuesJson,
    string? NewValuesJson,
    string? Detail,
    DateTimeOffset CreatedAt);

/// <summary>Registra cada ação do motor com data, valor antigo e valor novo.</summary>
public sealed class HistoryService(FragBoostDatabase database, TimeProvider timeProvider)
{
    public async Task AddAsync(
        string tweakId,
        HistoryAction action,
        string result,
        string? oldValuesJson,
        string? newValuesJson,
        string? detail = null,
        CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO historico (tweak_id, acao, resultado, valor_antigo, valor_novo, detalhe, criado_em)
            VALUES ($tweak, $acao, $resultado, $antigo, $novo, $detalhe, $criado);
            """;
        command.Parameters.AddWithValue("$tweak", tweakId);
        command.Parameters.AddWithValue("$acao", ToDb(action));
        command.Parameters.AddWithValue("$resultado", result);
        command.Parameters.AddWithValue("$antigo", (object?)oldValuesJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$novo", (object?)newValuesJson ?? DBNull.Value);
        command.Parameters.AddWithValue("$detalhe", (object?)detail ?? DBNull.Value);
        command.Parameters.AddWithValue("$criado", FragBoostDatabase.FormatDate(timeProvider.GetUtcNow()));
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Histórico do mais novo para o mais antigo.</summary>
    public async Task<IReadOnlyList<HistoryEntry>> GetAllAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT id, tweak_id, acao, resultado, valor_antigo, valor_novo, detalhe, criado_em
            FROM historico ORDER BY id DESC;
            """;

        var result = new List<HistoryEntry>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
        {
            result.Add(new HistoryEntry(
                reader.GetInt64(0),
                reader.GetString(1),
                FromDb(reader.GetString(2)),
                reader.GetString(3),
                reader.IsDBNull(4) ? null : reader.GetString(4),
                reader.IsDBNull(5) ? null : reader.GetString(5),
                reader.IsDBNull(6) ? null : reader.GetString(6),
                FragBoostDatabase.ParseDate(reader.GetString(7))));
        }

        return result;
    }

    private static string ToDb(HistoryAction action) => action switch
    {
        HistoryAction.Aplicar => "aplicar",
        HistoryAction.Reverter => "reverter",
        _ => throw new ArgumentOutOfRangeException(nameof(action)),
    };

    private static HistoryAction FromDb(string value) => value switch
    {
        "aplicar" => HistoryAction.Aplicar,
        "reverter" => HistoryAction.Reverter,
        _ => throw new InvalidDataException($"Ação desconhecida no histórico: {value}"),
    };
}
