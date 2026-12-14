using System.Globalization;

namespace FragBoost.Telemetry;

/// <summary>
/// Lê o CSV do PresentMon (2.x e 1.x). O frametime vem de MsBetweenPresents (presente nas duas versões); na falta
/// dela, MsBetweenAppStart ou FrameTime. Linhas com "NA" ou de outro processo são ignoradas.
/// </summary>
public sealed class PresentMonCsvParser
{
    private static readonly string[] FrametimeColumns = ["MsBetweenPresents", "MsBetweenAppStart", "FrameTime"];

    private readonly string? _application;
    private int _frametimeColumn = -1;
    private int _applicationColumn = -1;

    /// <param name="application">Só aceita quadros deste executável (ex.: cs2.exe). Null aceita todos.</param>
    public PresentMonCsvParser(string? application = null)
    {
        _application = application;
    }

    public bool HasHeader => _frametimeColumn >= 0;

    /// <summary>Lê uma linha. Devolve o frametime em ms se for um quadro válido.</summary>
    public bool TryReadFrame(string? line, out double frametimeMs)
    {
        frametimeMs = 0;
        if (string.IsNullOrWhiteSpace(line))
        {
            return false;
        }

        var fields = line.Split(',');
        if (!HasHeader)
        {
            ReadHeader(fields);
            return false;
        }

        if (fields.Length <= _frametimeColumn)
        {
            return false;
        }

        if (_application is not null && _applicationColumn >= 0
            && !string.Equals(fields[_applicationColumn].Trim(), _application, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return double.TryParse(fields[_frametimeColumn], NumberStyles.Float, CultureInfo.InvariantCulture, out frametimeMs)
            && double.IsFinite(frametimeMs)
            && frametimeMs > 0;
    }

    private void ReadHeader(string[] fields)
    {
        var names = fields.Select(f => f.Trim()).ToList();
        foreach (var column in FrametimeColumns)
        {
            var index = names.FindIndex(n => string.Equals(n, column, StringComparison.OrdinalIgnoreCase));
            if (index >= 0)
            {
                _frametimeColumn = index;
                break;
            }
        }

        _applicationColumn = names.FindIndex(n => string.Equals(n, "Application", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>Lê o arquivo inteiro. Lança <see cref="InvalidDataException"/> se não for um CSV do PresentMon.</summary>
    public static List<double> ReadFile(string path, string? application = null)
    {
        var parser = new PresentMonCsvParser(application);
        var frames = new List<double>();
        foreach (var line in File.ReadLines(path))
        {
            if (parser.TryReadFrame(line, out var ms))
            {
                frames.Add(ms);
            }
        }

        if (!parser.HasHeader && new FileInfo(path).Length > 0)
        {
            throw new InvalidDataException("O arquivo não tem a coluna de frametime do PresentMon.");
        }

        return frames;
    }

    /// <summary>Grava frametimes num CSV mínimo que este leitor entende (usado pelo monitor ao vivo).</summary>
    public static void WriteFile(string path, string application, IEnumerable<double> frametimesMs)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var writer = new StreamWriter(path);
        writer.WriteLine("Application,MsBetweenPresents");
        foreach (var ms in frametimesMs)
        {
            writer.Write(application);
            writer.Write(',');
            writer.WriteLine(ms.ToString("0.####", CultureInfo.InvariantCulture));
        }
    }
}
