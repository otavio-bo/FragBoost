using System.Globalization;
using System.Windows;
using System.Windows.Media;
using FragBoost.Telemetry;

namespace FragBoost.App.Controls;

/// <summary>
/// Gráfico de frametime desenhado com o próprio WPF: linha laranja, grade e eixos em segundos e milissegundos.
/// Picos são travadas. Valores acima do topo do gráfico (ex.: carregamento) ficam presos na borda de cima.
/// </summary>
public sealed class FrametimeChart : FrameworkElement
{
    public static readonly DependencyProperty FrametimesProperty = DependencyProperty.Register(
        nameof(Frametimes),
        typeof(IReadOnlyList<double>),
        typeof(FrametimeChart),
        new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    private const double LeftMargin = 44;
    private const double BottomMargin = 22;
    private const double TopMargin = 8;
    private const double RightMargin = 8;

    private static readonly Brush LineBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x7A, 0x1A)));
    private static readonly Pen LinePen = Freeze(new Pen(LineBrush, 1.4) { LineJoin = PenLineJoin.Round });
    private static readonly Pen GridPen = Freeze(new Pen(Freeze(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))), 1));
    private static readonly Brush LabelBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xB0, 0xB0, 0xB0)));
    private static readonly Typeface LabelFont = new("Segoe UI");

    public IReadOnlyList<double>? Frametimes
    {
        get => (IReadOnlyList<double>?)GetValue(FrametimesProperty);
        set => SetValue(FrametimesProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        var plot = new Rect(LeftMargin, TopMargin, Math.Max(0, ActualWidth - LeftMargin - RightMargin), Math.Max(0, ActualHeight - TopMargin - BottomMargin));
        var frames = Frametimes;
        if (frames is null || frames.Count < 2 || plot.Width < 20 || plot.Height < 20)
        {
            return;
        }

        var points = FrameAnalyzer.Downsample(frames, (int)Math.Max(50, plot.Width));
        var totalSeconds = frames.Sum() / 1000;
        var top = ChartScale.Top(frames);
        var dpi = VisualTreeHelper.GetDpi(this).PixelsPerDip;

        // Grade horizontal (ms)
        var yStep = ChartScale.NiceStep(top / 4);
        for (var ms = 0d; ms <= top + 0.001; ms += yStep)
        {
            var y = plot.Bottom - (ms / top * plot.Height);
            dc.DrawLine(GridPen, new Point(plot.Left, y), new Point(plot.Right, y));
            DrawLabel(dc, ms.ToString("0.#", CultureInfo.CurrentCulture) + " ms", new Point(plot.Left - 4, y), alignRight: true, dpi);
        }

        // Grade vertical (s)
        var xStep = ChartScale.NiceStep(totalSeconds / 6);
        for (var s = 0d; s <= totalSeconds + 0.001; s += xStep)
        {
            var x = plot.Left + (s / totalSeconds * plot.Width);
            dc.DrawLine(GridPen, new Point(x, plot.Top), new Point(x, plot.Bottom));
            DrawLabel(dc, s.ToString("0", CultureInfo.CurrentCulture) + " s", new Point(x, plot.Bottom + 10), alignRight: false, dpi);
        }

        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            for (var i = 0; i < points.Count; i++)
            {
                var x = plot.Left + (points[i].Seconds / totalSeconds * plot.Width);
                var y = plot.Bottom - (Math.Min(points[i].Ms, top) / top * plot.Height);
                if (i == 0)
                {
                    ctx.BeginFigure(new Point(x, y), isFilled: false, isClosed: false);
                }
                else
                {
                    ctx.LineTo(new Point(x, y), isStroked: true, isSmoothJoin: false);
                }
            }
        }

        geometry.Freeze();
        dc.DrawGeometry(null, LinePen, geometry);
    }

    private static void DrawLabel(DrawingContext dc, string text, Point anchor, bool alignRight, double dpi)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, LabelFont, 11, LabelBrush, dpi);
        var x = alignRight ? anchor.X - formatted.Width : anchor.X - (formatted.Width / 2);
        dc.DrawText(formatted, new Point(Math.Max(0, x), anchor.Y - (formatted.Height / 2)));
    }

    private static T Freeze<T>(T freezable)
        where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}

/// <summary>Escala do gráfico (separada para testar).</summary>
public static class ChartScale
{
    /// <summary>Topo do eixo em ms: cobre as travadas comuns sem achatar o gráfico por causa de um carregamento.</summary>
    public static double Top(IReadOnlyList<double> frametimes)
    {
        var sorted = frametimes.Where(double.IsFinite).Order().ToArray();
        if (sorted.Length == 0)
        {
            return 10;
        }

        var median = sorted[sorted.Length / 2];
        var p999 = sorted[(int)Math.Min(sorted.Length - 1, Math.Floor(sorted.Length * 0.999))];
        var target = Math.Max(Math.Max(p999 * 1.2, median * 2), 5);
        var step = NiceStep(target / 4);
        return Math.Ceiling(target / step) * step;
    }

    /// <summary>1, 2, 2,5 ou 5 × potência de 10, igual ou maior que o valor.</summary>
    public static double NiceStep(double raw)
    {
        if (raw <= 0 || !double.IsFinite(raw))
        {
            return 1;
        }

        var power = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        foreach (var factor in new[] { 1, 2, 2.5, 5, 10 })
        {
            if (factor * power >= raw)
            {
                return factor * power;
            }
        }

        return 10 * power;
    }
}
