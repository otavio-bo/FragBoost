namespace FragBoost.Core.Storage;

/// <summary>Pastas locais do app. Nenhum dado sai do PC.</summary>
public sealed class AppPaths
{
    public AppPaths(string dataDirectory)
    {
        DataDirectory = dataDirectory;
    }

    /// <summary>%AppData%\FragBoost</summary>
    public static AppPaths Default { get; } = new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FragBoost"));

    public string DataDirectory { get; }

    public string DatabasePath => Path.Combine(DataDirectory, "fragboost.db");

    public string LogsDirectory => Path.Combine(DataDirectory, "logs");

    /// <summary>CSVs do PresentMon de cada gravação de benchmark.</summary>
    public string BenchmarksDirectory => Path.Combine(DataDirectory, "benchmarks");

    public void EnsureCreated()
    {
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(LogsDirectory);
        Directory.CreateDirectory(BenchmarksDirectory);
    }
}
