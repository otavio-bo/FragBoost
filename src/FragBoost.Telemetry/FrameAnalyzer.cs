namespace FragBoost.Telemetry;

/// <summary>Números de uma gravação. Tempos em milissegundos.</summary>
/// <param name="AverageFps">Quadros / tempo total.</param>
/// <param name="Low1Fps">"1% low": FPS médio do 1% de quadros mais lentos.</param>
/// <param name="Low01Fps">"0,1% low": FPS médio do 0,1% de quadros mais lentos.</param>
/// <param name="FrametimeP99Ms">99% dos quadros ficam abaixo deste tempo.</param>
/// <param name="FrametimeStdDevMs">Variação do frametime (desvio padrão): quanto menor, mais estável.</param>
public sealed record FrameStats(
    int Frames,
    double DurationSeconds,
    double AverageFps,
    double Low1Fps,
    double Low01Fps,
    double FrametimeP99Ms,
    double FrametimeStdDevMs);

public static class FrameAnalyzer
{
    /// <summary>Menos que isso não dá um resultado confiável (menos de 1 s de jogo).</summary>
    public const int MinimumFrames = 60;

    /// <summary>Calcula os números de uma lista de frametimes. Devolve null se houver poucos quadros.</summary>
    public static FrameStats? Analyze(IEnumerable<double> frametimesMs)
    {
        var frames = frametimesMs.Where(ms => double.IsFinite(ms) && ms > 0).ToArray();
        if (frames.Length < MinimumFrames)
        {
            return null;
        }

        var totalMs = frames.Sum();
        var mean = totalMs / frames.Length;
        var variance = frames.Sum(ms => (ms - mean) * (ms - mean)) / frames.Length;

        var sorted = (double[])frames.Clone();
        Array.Sort(sorted);

        return new FrameStats(
            frames.Length,
            totalMs / 1000,
            1000 * frames.Length / totalMs,
            LowFps(sorted, 0.01),
            LowFps(sorted, 0.001),
            Percentile(sorted, 0.99),
            Math.Sqrt(variance));
    }

    /// <summary>FPS médio da fração de quadros mais lentos (pelo menos 1 quadro).</summary>
    private static double LowFps(double[] sortedAscending, double fraction)
    {
        var count = Math.Max(1, (int)Math.Floor(sortedAscending.Length * fraction));
        var slowest = sortedAscending.AsSpan(sortedAscending.Length - count);
        var sum = 0d;
        foreach (var ms in slowest)
        {
            sum += ms;
        }

        return 1000 * count / sum;
    }

    /// <summary>Percentil com interpolação linear.</summary>
    internal static double Percentile(double[] sortedAscending, double p)
    {
        var position = p * (sortedAscending.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = Math.Min(lower + 1, sortedAscending.Length - 1);
        return sortedAscending[lower] + ((position - lower) * (sortedAscending[upper] - sortedAscending[lower]));
    }

    /// <summary>
    /// Reduz a lista para no máximo <paramref name="maxPoints"/> pontos para o gráfico, guardando o pior quadro de
    /// cada trecho (as travadas continuam visíveis). Devolve (segundos desde o início, frametime).
    /// </summary>
    public static IReadOnlyList<(double Seconds, double Ms)> Downsample(IReadOnlyList<double> frametimesMs, int maxPoints)
    {
        var result = new List<(double, double)>(Math.Min(frametimesMs.Count, maxPoints));
        if (frametimesMs.Count == 0 || maxPoints <= 0)
        {
            return result;
        }

        var bucket = Math.Max(1, (int)Math.Ceiling(frametimesMs.Count / (double)maxPoints));
        var elapsedMs = 0d;
        for (var start = 0; start < frametimesMs.Count; start += bucket)
        {
            var worst = 0d;
            var bucketStartMs = elapsedMs;
            for (var i = start; i < Math.Min(start + bucket, frametimesMs.Count); i++)
            {
                worst = Math.Max(worst, frametimesMs[i]);
                elapsedMs += frametimesMs[i];
            }

            result.Add((bucketStartMs / 1000, worst));
        }

        return result;
    }
}
