using Microsoft.Data.Sqlite;

namespace FragBoost.Core.Storage;

/// <summary>Banco SQLite local (%AppData%\FragBoost\fragboost.db).</summary>
public sealed class FragBoostDatabase
{
    /// <summary>1: tabelas da especificação. 2: sessoes_benchmark ganha duração, quadros e variação.</summary>
    internal const int SchemaVersion = 2;

    private readonly string _connectionString;

    public FragBoostDatabase(string databasePath, bool pooling = true)
    {
        DatabasePath = databasePath;
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = databasePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Pooling = pooling,
        }.ToString();
    }

    public string DatabasePath { get; }

    public async Task<SqliteConnection> OpenAsync(CancellationToken cancellationToken = default)
    {
        var connection = new SqliteConnection(_connectionString);
        await connection.OpenAsync(cancellationToken).ConfigureAwait(false);
        return connection;
    }

    /// <summary>Cria as tabelas na primeira execução. Pode ser chamado várias vezes.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var directory = Path.GetDirectoryName(DatabasePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        await using var connection = await OpenAsync(cancellationToken).ConfigureAwait(false);

        await using var check = connection.CreateCommand();
        check.CommandText = "PRAGMA user_version;";
        var current = Convert.ToInt32(await check.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false));
        if (current >= SchemaVersion)
        {
            return;
        }

        await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
        if (current < 1)
        {
            await ExecuteAsync(connection, transaction, CreateVersion1, cancellationToken).ConfigureAwait(false);
        }

        if (current < 2)
        {
            await ExecuteAsync(connection, transaction, UpgradeToVersion2, cancellationToken).ConfigureAwait(false);
        }

        await ExecuteAsync(connection, transaction, $"PRAGMA user_version = {SchemaVersion};", cancellationToken).ConfigureAwait(false);
        await transaction.CommitAsync(cancellationToken).ConfigureAwait(false);
    }

    private static async Task ExecuteAsync(SqliteConnection connection, SqliteTransaction transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string UpgradeToVersion2 = """
        ALTER TABLE sessoes_benchmark ADD COLUMN duracao_s REAL NULL;
        ALTER TABLE sessoes_benchmark ADD COLUMN quadros INTEGER NULL;
        ALTER TABLE sessoes_benchmark ADD COLUMN variacao_ms REAL NULL;
        """;

    private const string CreateVersion1 = """
            CREATE TABLE IF NOT EXISTS snapshots (
                id                 INTEGER PRIMARY KEY AUTOINCREMENT,
                tweak_id           TEXT NOT NULL,
                valores_originais  TEXT NOT NULL,
                criado_em          TEXT NOT NULL,
                revertido_em       TEXT NULL
            );
            CREATE INDEX IF NOT EXISTS ix_snapshots_tweak ON snapshots (tweak_id, revertido_em);

            CREATE TABLE IF NOT EXISTS historico (
                id            INTEGER PRIMARY KEY AUTOINCREMENT,
                tweak_id      TEXT NOT NULL,
                acao          TEXT NOT NULL,
                resultado     TEXT NOT NULL,
                valor_antigo  TEXT NULL,
                valor_novo    TEXT NULL,
                detalhe       TEXT NULL,
                criado_em     TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS sessoes_benchmark (
                id             INTEGER PRIMARY KEY AUTOINCREMENT,
                rotulo         TEXT NOT NULL,
                fps_medio      REAL NULL,
                low_1          REAL NULL,
                low_01         REAL NULL,
                frametime_p99  REAL NULL,
                csv_path       TEXT NULL,
                criado_em      TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS perfis (
                id               INTEGER PRIMARY KEY AUTOINCREMENT,
                nome             TEXT NOT NULL UNIQUE,
                lista_de_tweaks  TEXT NOT NULL,
                autoexec         TEXT NULL,
                preset_video     TEXT NULL
            );

            CREATE TABLE IF NOT EXISTS config (
                chave  TEXT PRIMARY KEY,
                valor  TEXT NULL
            );
        """;

    public static string FormatDate(DateTimeOffset value) => value.ToString("O", System.Globalization.CultureInfo.InvariantCulture);

    public static DateTimeOffset ParseDate(string value) =>
        DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind);
}
