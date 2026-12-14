using FragBoost.Core.Storage;

namespace FragBoost.Tests.Fakes;

/// <summary>Banco SQLite temporário, apagado ao fim do teste.</summary>
public sealed class TestDatabase : IAsyncDisposable
{
    private readonly string _directory;

    private TestDatabase(string directory, FragBoostDatabase database)
    {
        _directory = directory;
        Database = database;
        Snapshots = new SnapshotService(database, TimeProvider.System);
        History = new HistoryService(database, TimeProvider.System);
    }

    public FragBoostDatabase Database { get; }

    public SnapshotService Snapshots { get; }

    public HistoryService History { get; }

    public static async Task<TestDatabase> CreateAsync()
    {
        var directory = Path.Combine(Path.GetTempPath(), "FragBoost.Tests", Guid.NewGuid().ToString("N"));
        var database = new FragBoostDatabase(Path.Combine(directory, "test.db"), pooling: false);
        await database.InitializeAsync();
        return new TestDatabase(directory, database);
    }

    public ValueTask DisposeAsync()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Arquivo temporário; se ainda estiver preso, o Windows limpa depois.
        }

        return ValueTask.CompletedTask;
    }
}
