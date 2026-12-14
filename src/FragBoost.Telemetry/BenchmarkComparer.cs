using System.Globalization;

namespace FragBoost.Telemetry;

/// <summary>Uma linha do antes vs. depois. Os valores são a mediana das gravações de cada lado.</summary>
public sealed record MetricComparison(
    string Name,
    string Unit,
    double Before,
    double After,
    double MarginPercent,
    bool HigherIsBetter)
{
    public double DeltaPercent => Before == 0 ? 0 : (After - Before) / Before * 100;

    public bool WithinMargin => Math.Abs(DeltaPercent) <= MarginPercent;

    public bool Improved => !WithinMargin && (HigherIsBetter ? After > Before : After < Before);

    public bool Worsened => !WithinMargin && !Improved;

    public string DeltaText => WithinMargin
        ? string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"{DeltaPercent:+0.0;-0.0;0.0}% (dentro da margem de ±{MarginPercent:0.#}%)")
        : string.Create(CultureInfo.GetCultureInfo("pt-BR"), $"{DeltaPercent:+0.0;-0.0;0.0}% ({(Improved ? "melhor" : "pior")})");
}

public sealed record BenchmarkComparison(
    string BeforeLabel,
    string AfterLabel,
    int RunsBefore,
    int RunsAfter,
    IReadOnlyList<MetricComparison> Metrics,
    string Summary,
    string? Warning);

/// <summary>
/// Compara dois grupos de gravações (ex.: "Antes" e "Depois"). Usa a mediana de cada grupo e considera
/// "dentro da margem de erro" a diferença menor que a variação entre gravações do mesmo grupo
/// (ou que uma margem mínima por métrica, se houver só uma gravação).
/// </summary>
public static class BenchmarkComparer
{
    public const int RecommendedRuns = 3;

    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public static BenchmarkComparison Compare(
        string beforeLabel,
        IReadOnlyList<FrameStats> before,
        string afterLabel,
        IReadOnlyList<FrameStats> after)
    {
        if (before.Count == 0 || after.Count == 0)
        {
            throw new ArgumentException("Cada lado precisa de pelo menos uma gravação.");
        }

        var metrics = new List<MetricComparison>
        {
            Metric("FPS médio", "FPS", before, after, s => s.AverageFps, minimumMargin: 3, higherIsBetter: true),
            Metric("1% low", "FPS", before, after, s => s.Low1Fps, minimumMargin: 5, higherIsBetter: true),
            Metric("0,1% low", "FPS", before, after, s => s.Low01Fps, minimumMargin: 10, higherIsBetter: true),
            Metric("Variação do frametime", "ms", before, after, s => s.FrametimeStdDevMs, minimumMargin: 10, higherIsBetter: false),
        };

        var warning = before.Count < RecommendedRuns || after.Count < RecommendedRuns
            ? $"Faça {RecommendedRuns} gravações de cada lado (tem {before.Count} e {after.Count}). Com menos, a margem de erro é só uma estimativa."
            : null;

        return new BenchmarkComparison(beforeLabel, afterLabel, before.Count, after.Count, metrics, Summarize(metrics[0], metrics[1]), warning);
    }

    private static MetricComparison Metric(
        string name,
        string unit,
        IReadOnlyList<FrameStats> before,
        IReadOnlyList<FrameStats> after,
        Func<FrameStats, double> value,
        double minimumMargin,
        bool higherIsBetter)
    {
        var a = before.Select(value).ToArray();
        var b = after.Select(value).ToArray();
        var margin = Math.Max(minimumMargin, Math.Max(SpreadPercent(a), SpreadPercent(b)));
        return new MetricComparison(name, unit, Median(a), Median(b), margin, higherIsBetter);
    }

    private static string Summarize(MetricComparison average, MetricComparison low1)
    {
        if (average.WithinMargin && low1.WithinMargin)
        {
            return "A diferença está dentro da margem de erro: não dá para dizer que o desempenho mudou.";
        }

        var parts = new List<string>();
        if (!average.WithinMargin)
        {
            parts.Add(string.Create(PtBr, $"FPS médio {(average.Improved ? "subiu" : "caiu")} {Math.Abs(average.DeltaPercent):0.#}% ({average.Before:0} → {average.After:0})"));
        }

        if (!low1.WithinMargin)
        {
            parts.Add(string.Create(PtBr, $"1% low {(low1.Improved ? "subiu" : "caiu")} {Math.Abs(low1.DeltaPercent):0.#}% ({low1.Before:0} → {low1.After:0})"));
        }

        return string.Join("; ", parts) + ".";
    }

    /// <summary>(maior − menor) / mediana, em %. Zero com uma gravação só.</summary>
    internal static double SpreadPercent(double[] values)
    {
        if (values.Length < 2)
        {
            return 0;
        }

        var median = Median(values);
        return median == 0 ? 0 : (values.Max() - values.Min()) / median * 100;
    }

    internal static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        var middle = sorted.Length / 2;
        return sorted.Length % 2 == 1 ? sorted[middle] : (sorted[middle - 1] + sorted[middle]) / 2;
    }
}
