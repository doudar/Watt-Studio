using Palette = WattStudio.Theme;

namespace WattStudio;

sealed class PairPlot : Control
{
    readonly List<Point> dots = [];
    bool agreement;
    SensorAnalysis? analysis;
    Ride? chart;
    double xMin, xMax, yMin, yMax;

    public void Set(Comparison data, int first, int end, SensorAnalysis sensor, bool agreementView)
    {
        dots.Clear();
        analysis = sensor;
        chart = data.Chart;
        agreement = agreementView;
        xMin = yMin = double.PositiveInfinity;
        xMax = yMax = double.NegativeInfinity;
        for (int i = first; i < end; i++)
        {
            var row = data.Chart.Rows[i];
            double x = row[data.Reference], y = row[sensor.Source];
            if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
            if (agreement) (x, y) = ((x + y) / 2, y - x);
            xMin = Math.Min(xMin, x); xMax = Math.Max(xMax, x);
            yMin = Math.Min(yMin, y); yMax = Math.Max(yMax, y);
            dots.Add(new Point(x, y));
        }
        if (!agreement)
        {
            xMin = yMin = Math.Min(xMin, yMin);
            xMax = yMax = Math.Max(xMax, yMax);
        }
        else if (double.IsFinite(sensor.Lower))
        {
            yMin = Math.Min(yMin, sensor.Lower);
            yMax = Math.Max(yMax, sensor.Upper);
        }
        static void Pad(ref double lo, ref double hi)
        {
            double margin = hi > lo ? (hi - lo) * .06 : Math.Max(.01, Math.Abs(lo) * .05);
            lo -= margin; hi += margin;
        }
        Pad(ref xMin, ref xMax);
        Pad(ref yMin, ref yMax);
        InvalidateVisual();
    }
    public override void Render(DrawingContext dc)
    {
        const int left = 84, top = 16;
        double w = Bounds.Width - left - 44, h = Bounds.Height - top - 32;
        if (analysis == null || chart == null || h < 40 || w < 80 || dots.Count == 0) return;
        double X(double value) => left + (value - xMin) * w / (xMax - xMin);
        double Y(double value) => top + (yMax - value) * h / (yMax - yMin);
        var typeface = new Typeface(Palette.Mono);
        void Label(double v, double x, double y, double align)
        {
            var text = new FormattedText(v.ToString("G5"), CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                typeface, 12, Palette.Sub);
            dc.DrawText(text, new Point(x - text.Width * align, y - text.Height / 2));
        }
        var grid = new Pen(Palette.Stripe, 1);
        for (int i = 0; i <= 5; i++)
        {
            double x = left + w * i / 5, y = top + h * i / 5;
            dc.DrawLine(grid, new(x, top), new(x, top + h));
            dc.DrawLine(grid, new(left, y), new(left + w, y));
            Label(xMin + (xMax - xMin) * i / 5, x, top + h + 16, .5);
            Label(yMax - (yMax - yMin) * i / 5, left - 10, y, 1);
        }
        var line = new Pen(Palette.Text, 1.4);
        var dash = new Pen(Palette.Text, 1) { DashStyle = DashStyle.Dash };
        if (agreement)
        {
            void Horizontal(double v, Pen pen)
            {
                if (double.IsFinite(v)) dc.DrawLine(pen, new(left, Y(v)), new(left + w, Y(v)));
            }
            Horizontal(analysis.Lower, dash);
            Horizontal(analysis.Upper, dash);
            Horizontal(analysis.Basic.Bias, line);
        }
        else dc.DrawLine(line, new(left, top + h), new(left + w, top));
        // Collapse coincident display pixels only. Axis bounds and summary
        // statistics include every pair, even on multi-day recordings.
        var pixels = new HashSet<(int, int)>();
        var color = chart.ColorAt(analysis.Source);
        var outline = color.NeedsOutline ? new Pen(color.Text, 1) : null;
        using var opacity = dc.PushOpacity(color.NeedsOutline ? .85 : .65);
        foreach (var dot in dots)
        {
            var p = new Point(X(dot.X), Y(dot.Y));
            if (pixels.Add(((int)p.X, (int)p.Y))) dc.DrawEllipse(color.Stroke, outline, p, 2.5, 2.5);
        }
    }
}
