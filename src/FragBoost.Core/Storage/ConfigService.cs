using System.Globalization;

namespace FragBoost.Core.Storage;

/// <summary>Chaves conhecidas da tabela config.</summary>
public static class ConfigKeys
{
    public const string SimulateMode = "modo_simular";
    public const string ShowExperimental = "mostrar_experimentais";
    public const string LastScore = "diagnostico.ultima_nota";
    public const string LastScanAt = "diagnostico.ultima_data";
    public const string BoosterSettings = "booster.config";
    public const string BoosterActiveChanges = "booster.mudancas_ativas";
    public const string Cs2Account = "cs2.conta";
    public const string CheckUpdates = "atualizacao.procurar";
    public const string LastUpdateCheck = "atualizacao.ultima_verificacao";
}

/// <summary>Preferências simples (chave/valor) na tabela config do SQLite.</summary>
public sealed class ConfigService(FragBoostDatabase database)
{
    public async Task<string?> GetAsync(string key, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT valor FROM config WHERE chave = $chave;";
        command.Parameters.AddWithValue("$chave", key);
        return await command.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false) as string;
    }

    public async Task SetAsync(string key, string? value, CancellationToken cancellationToken = default)
    {
        await using var connection = await database.OpenAsync(cancellationToken).ConfigureAwait(false);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO config (chave, valor) VALUES ($chave, $valor)
            ON CONFLICT(chave) DO UPDATE SET valor = excluded.valor;
            """;
        command.Parameters.AddWithValue("$chave", key);
        command.Parameters.AddWithValue("$valor", (object?)value ?? DBNull.Value);
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> GetBoolAsync(string key, bool defaultValue = false, CancellationToken cancellationToken = default) =>
        await GetAsync(key, cancellationToken).ConfigureAwait(false) switch
        {
            "1" => true,
            "0" => false,
            _ => defaultValue,
        };

    public Task SetBoolAsync(string key, bool value, CancellationToken cancellationToken = default) =>
        SetAsync(key, value ? "1" : "0", cancellationToken);

    public async Task<int?> GetIntAsync(string key, CancellationToken cancellationToken = default) =>
        int.TryParse(await GetAsync(key, cancellationToken).ConfigureAwait(false), NumberStyles.Integer, CultureInfo.InvariantCulture, out var v)
            ? v
            : null;
}
