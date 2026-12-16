using Avalonia.Platform;
using SkiaSharp;

namespace WattStudio;

sealed partial class TestReport
{
    // Use the same embedded fonts and drawing commands for the browser, PDF and desktop.
    sealed class ReportInk : IDisposable
    {
        public readonly SKTypeface Regular = Load("Regular"), Bold = Load("Bold");
        public readonly SKPaint Pen = new() { IsAntialias = true, StrokeJoin = SKStrokeJoin.Round };
        public readonly SKPaint Type = new() { IsAntialias = true, SubpixelText = true };
        static SKTypeface Load(string weight)
        {
            using var input = AssetLoader.Open(new Uri($"avares://Avalonia.Fonts.Inter/Assets/Inter-{weight}.ttf"));
            using var bytes = SKData.Create(input);
            return SKTypeface.FromData(bytes) ?? throw new InvalidDataException("Cannot open the report typeface.");
        }
        public SKPaint Font(float size, bool bold = false)
        {
            Type.Typeface = bold ? Bold : Regular;
            Type.TextSize = size;
            return Type;
        }
        public SKPaint Paint(SKColor color, float width = 0)
        {
            Pen.Color = color;
            Pen.StrokeWidth = width;
            Pen.Style = width > 0 ? SKPaintStyle.Stroke : SKPaintStyle.Fill;
            return Pen;
        }
        public void Text(SKCanvas canvas, string text, float x, float baseline, float size, SKColor color,
            bool bold = false, SKTextAlign align = SKTextAlign.Left)
        {
            var font = Font(size, bold);
            font.TextAlign = align;
            font.Color = color;
            canvas.DrawText(text, x, baseline, font);
        }
        public void Dispose()
        {
            Type.Dispose();
            Pen.Dispose();
            Regular.Dispose();
            Bold.Dispose();
        }
    }

    sealed record Figure(string Title, string Caption, int Width, int Height, Action<SKCanvas> Draw)
    {
        public string Svg()
        {
            using var output = new SKDynamicMemoryWStream();
            using (var canvas = SKSvgCanvas.Create(SKRect.Create(Width, Height), output))
                Draw(canvas);
            using var bytes = output.DetachAsData();
            string svg = System.Text.Encoding.UTF8.GetString(bytes.AsSpan())
                .Replace("<svg ", $"<svg viewBox=\"0 0 {Width} {Height}\" ")
                .Replace("font-family=\"Inter\"", "font-family=\"Inter,Arial,sans-serif\"");
            return Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(svg));
        }
    }

    static readonly SKColor Ink = new(26, 26, 24), Sub = new(83, 85, 82), Grid = new(218, 218, 211),
        Paper = new(247, 247, 244), Orange = new(255, 84, 5), Rust = new(172, 53, 0);
    const int PlotWidth = 528;
    static SKColor Rgb(SolidColorBrush brush) => new(brush.Color.R, brush.Color.G, brush.Color.B);

    // Preserve first, last and both extrema in every horizontal bucket.
    // Remember the last missing index so downsampling never joins separate runs.
    readonly record struct Sample(int Index, double Value, int LastGap);
    sealed class Trace
    {
        public readonly List<Sample> Points = [];
        public double Low = double.PositiveInfinity, High = double.NegativeInfinity;
        public Trace(List<double[]> rows, int first, int end, int source, int reference = -1)
        {
            int stride = Math.Max(1, (end - first + 1399) / 1400), gap = -1;
            void Add(Sample point)
            {
                if (Points.Count == 0 || Points[^1].Index < point.Index) Points.Add(point);
            }
            for (int start = first; start < end; start += stride)
            {
                int stop = Math.Min(end, start + stride);
                Sample min = default, max = default, last = default;
                bool empty = true;
                for (int i = start; i < stop; i++)
                {
                    double y = rows[i][source];
                    if (reference >= 0) y -= rows[i][reference];
                    if (!double.IsFinite(y)) { gap = i; continue; }
                    last = new(i, y, gap);
                    if (empty) { min = max = last; Add(last); empty = false; }
                    if (y < min.Value) min = last;
                    if (y > max.Value) max = last;
                }
                if (empty) continue;
                Low = Math.Min(Low, min.Value);
                High = Math.Max(High, max.Value);
                if (min.Index < max.Index) { Add(min); Add(max); }
                else { Add(max); Add(min); }
                Add(last);
            }
        }
    }

    readonly record struct Axis(double Low, double High, int Divisions)
    {
        public double Tick(int i) => Low + i * (High - Low) / Divisions;
        public float Map(double value, float start, float finish) =>
            start + (float)((value - Low) / (High - Low)) * (finish - start);
        public string Label(int i)
        {
            double v = Tick(i);
            return Math.Abs(v) < (High - Low) * 1e-8 ? "0" : v.ToString("G5");
        }
        public static Axis For(double low, double high, int divisions = 4)
        {
            if (!double.IsFinite(low) || !double.IsFinite(high)) return new(0, 1, 2);
            if (high - low < Math.Max(1e-12, Math.Abs(high) * 1e-4))
            {
                double pad = Math.Abs(high) > 0 ? Math.Abs(high) * .05 : 1;
                low -= pad; high += pad;
            }
            double raw = (high - low) / divisions;
            double step = Math.Pow(10, Math.Floor(Math.Log10(raw)));
            step *= new[] { 1d, 2, 2.5, 5, 10 }.FirstOrDefault(n => n * step >= raw * .85, 10);
            double a = Math.Floor(low / step), b = Math.Ceiling(high / step);
            return new(a * step, b * step, Math.Clamp((int)(b - a), 1, 7));
        }
    }

    // All charts use print points. HTML embeds the same drawings as self-contained SVGs.
    sealed class Charts(TestReport report, ReportInk ink)
    {
        readonly Comparison study = report.data;
        readonly Dictionary<(int, bool), Trace> cache = [];
        const float Left = 42, Top = 8;
        const int SmallWidth = 255;
        Trace Values(int source, bool difference = false)
        {
            var key = (source, difference);
            if (!cache.TryGetValue(key, out var line))
                cache[key] = line = new(study.Chart.Rows, report.first, report.end, source, difference ? study.Reference : -1);
            return line;
        }

        static void Line(SKCanvas c, SKPath path, SensorColor color, ReportInk ink, float width = 1.15f)
        {
            if (color.NeedsOutline) c.DrawPath(path, ink.Paint(Rgb(color.Text), width + 1.1f));
            c.DrawPath(path, ink.Paint(Rgb(color.Stroke), width));
        }
        void Dot(SKCanvas c, SKPoint p, SensorColor color, float radius = 1.7f)
        {
            if (color.NeedsOutline) c.DrawCircle(p, radius + .55f, ink.Paint(Rgb(color.Text)));
            c.DrawCircle(p, radius, ink.Paint(Rgb(color.Stroke)));
        }
        void Guide(SKCanvas c, float left, float right, float y, bool dashed = false)
        {
            if (!dashed) c.DrawLine(left, y, right, y, ink.Paint(Sub, .85f));
            else
                for (float x = left; x < right; x += 5) c.DrawLine(x, y, Math.Min(right, x + 3), y, ink.Paint(Sub, .7f));
        }
        void GridLines(SKCanvas c, Axis axis, SKRect box)
        {
            for (int i = 0; i <= axis.Divisions; i++)
            {
                float y = box.Bottom - i * box.Height / axis.Divisions;
                c.DrawLine(box.Left, y, box.Right, y, ink.Paint(Grid, .55f));
                string text = axis.Label(i);
                float size = Math.Min(8.2f, 8.2f * (box.Left - 6) / ink.Font(8.2f).MeasureText(text));
                ink.Text(c, text, box.Left - 5, y + 2.7f, size, Sub, align: SKTextAlign.Right);
            }
        }
        void XLabel(SKCanvas c, SKRect box, string text, float x, float size = 8.2f)
        {
            float half = ink.Font(size).MeasureText(text) / 2;
            ink.Text(c, text, Math.Clamp(x, half + 1, box.Right + 7 - half), box.Bottom + 13, size, Sub, align: SKTextAlign.Center);
        }
        public Figure Readings() => TimePlot(false, null);
        public Figure Differences(int? only = null) => TimePlot(true, only);
        Figure TimePlot(bool difference, int? only)
        {
            var series = report.Results.Select(s => s.Source)
                .Where(i => (!difference || i != study.Reference) && (only == null || i == only)).ToArray();
            int height = only != null ? 116 : difference ? 136 : report.Gps || !report.Peers.Any() ? 218 : 166;
            string title = report.Gps ? "GPS separation" : difference ? "Difference from reference" : "Aligned readings";
            string caption = report.AxisName + "  /  " + (report.Gps ? "Distance from the reference at shared fixes."
                : difference ? "Sensor minus reference. The shaded band shows the allowed error."
                : "Unsmoothed readings. Gaps indicate missing data.");
            // A sensor page shows only its own flags. Coalesce events that
            // overlap on the page without shortening the detailed event log.
            IReadOnlyList<Finding> flags = only is int sourceIndex
                ? report.Results.First(s => s.Source == sourceIndex).Events : report.Events;
            bool marked = flags.Count > 0 && (difference || report.Gps || !report.Peers.Any(s => s.Basic.Matched > 0));
            if (marked) caption += " Orange marks flag events.";
            return new(report.InUnits(title), caption, PlotWidth, height, c =>
            {
                var box = new SKRect(Left, Top, PlotWidth - 10, height - 19);
                double low = series.Min(i => Values(i, difference).Low);
                double high = series.Max(i => Values(i, difference).High);
                if (!double.IsFinite(low))
                {
                    ink.Text(c, difference ? "No paired readings in this interval" : "No readings in this interval",
                        box.MidX, box.MidY, 10, Sub, align: SKTextAlign.Center);
                    return;
                }
                int first = report.first, last = report.end - 1;
                float X(int t) => last == first ? box.MidX : box.Left + (float)(t - first) / (last - first) * box.Width;
                if (marked)
                {
                    float start = X(flags[0].Start), finish = X(flags[0].End - 1);
                    void Mark() => c.DrawLine(start - 1, 2.5f, finish + 1, 2.5f, ink.Paint(Orange, 2.5f));
                    foreach (var e in flags)
                    {
                        float from = X(e.Start);
                        if (from > finish + 2) { Mark(); start = from; }
                        finish = Math.Max(finish, X(e.End - 1));
                    }
                    Mark();
                }
                // Leave headroom for axis rounding even at extreme user-entered tolerances.
                double Limit(double x) => Math.Min(double.MaxValue / 128,
                    Math.Max(report.Limits.Tolerance, Math.Abs(x) * (report.Limits.Relative / 100)));
                if (difference)
                {
                    var baseline = Values(study.Reference);
                    double tolerance = Math.Max(Limit(baseline.High), Limit(baseline.Low));
                    low = Math.Min(low, -tolerance); high = Math.Max(high, tolerance);
                }
                var axis = Axis.For(low, high, 5);
                float Y(double v) => axis.Map(v, box.Bottom, box.Top);
                if (difference)
                {
                    var points = Values(study.Reference).Points;
                    using var band = new SKPath();
                    for (int start = 0, stop; start < points.Count; start = stop)
                    {
                        stop = start + 1;
                        while (stop < points.Count && points[stop].LastGap < points[stop - 1].Index) stop++;
                        band.MoveTo(X(points[start].Index), Y(Limit(points[start].Value)));
                        for (int i = start + 1; i < stop; i++) band.LineTo(X(points[i].Index), Y(Limit(points[i].Value)));
                        for (int i = stop - 1; i >= start; i--) band.LineTo(X(points[i].Index), Y(-Limit(points[i].Value)));
                        band.Close();
                    }
                    c.DrawPath(band, ink.Paint(new SKColor(201, 231, 216)));
                }
                GridLines(c, axis, box);
                int ticks = Math.Min(last - first, report.Position(first).Length > 10 ? 4 : 6);
                for (int i = 0; i <= ticks; i++)
                {
                    int t = first + (int)Math.Round((last - first) * i / (double)Math.Max(1, ticks));
                    XLabel(c, box, report.Position(t), X(t));
                }
                if (difference) Guide(c, box.Left, box.Right, Y(0));
                foreach (int source in series)
                {
                    var color = study.Chart.ColorAt(source);
                    var points = Values(source, difference).Points;
                    using var path = new SKPath();
                    for (int k = 0; k < points.Count; k++)
                    {
                        var p = points[k];
                        var xy = new SKPoint(X(p.Index), Y(p.Value));
                        if (k == 0 || p.LastGap > points[k - 1].Index)
                        {
                            path.MoveTo(xy);
                            if (k + 1 == points.Count || points[k + 1].LastGap > p.Index) Dot(c, xy, color);
                        }
                        else path.LineTo(xy);
                    }
                    Line(c, path, color, ink);
                }
            });
        }

        public Figure Pair(SensorAnalysis peer, bool agreement)
        {
            const int height = 150;
            string title = agreement ? "Bland-Altman" : "Sensor vs reference";
            string caption = agreement
                ? "X is the pair mean. Y is the difference. Solid line = bias, dashed lines = 95% limits."
                : "X is the reference. Y is the sensor. The diagonal marks equal readings.";
            return new(title, caption, SmallWidth, height, c =>
            {
                var box = new SKRect(Left, Top, SmallWidth - 9, height - 20);
                var color = study.Chart.ColorAt(peer.Source);
                double xMin = double.PositiveInfinity, yMin = xMin, xMax = double.NegativeInfinity, yMax = xMax;
                (double x, double y) PairAt(int i)
                {
                    var row = study.Chart.Rows[i];
                    double x = row[study.Reference], y = row[peer.Source];
                    return agreement ? (.5 * x + .5 * y, y - x) : (x, y);
                }
                for (int i = report.first; i < report.end; i++)
                {
                    var (x, y) = PairAt(i);
                    if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
                    xMin = Math.Min(xMin, x); xMax = Math.Max(xMax, x);
                    yMin = Math.Min(yMin, y); yMax = Math.Max(yMax, y);
                }
                if (!agreement)
                {
                    xMin = yMin = Math.Min(xMin, yMin);
                    xMax = yMax = Math.Max(xMax, yMax);
                }
                else if (double.IsFinite(peer.Lower))
                {
                    yMin = Math.Min(yMin, peer.Lower);
                    yMax = Math.Max(yMax, peer.Upper);
                }
                var xAxis = Axis.For(xMin, xMax);
                var yAxis = Axis.For(yMin, yMax);
                float X(double x) => xAxis.Map(x, box.Left, box.Right);
                float Y(double y) => yAxis.Map(y, box.Bottom, box.Top);
                GridLines(c, yAxis, box);
                float labelWidth = Enumerable.Range(0, xAxis.Divisions + 1).Max(i => ink.Font(8).MeasureText(xAxis.Label(i)));
                int stride = labelWidth + 7 > box.Width / xAxis.Divisions ? 2 : 1;
                for (int i = 0; i <= xAxis.Divisions; i++)
                {
                    float x = X(xAxis.Tick(i));
                    c.DrawLine(x, box.Top, x, box.Bottom, ink.Paint(Grid, .45f));
                    if (i % stride == 0) XLabel(c, box, xAxis.Label(i), x, 8);
                }
                if (!agreement) c.DrawLine(box.Left, box.Bottom, box.Right, box.Top, ink.Paint(Sub, .85f));
                else
                {
                    Guide(c, box.Left, box.Right, Y(peer.Basic.Bias));
                    if (double.IsFinite(peer.Lower))
                    {
                        Guide(c, box.Left, box.Right, Y(peer.Lower), true);
                        Guide(c, box.Left, box.Right, Y(peer.Upper), true);
                    }
                }
                // A minute and a week can project to the same dot. Bound the
                // export by occupied screen positions without sampling the statistics.
                var seen = new HashSet<(int, int)>();
                using var dots = new SKPath();
                for (int i = report.first; i < report.end; i++)
                {
                    var (x, y) = PairAt(i);
                    if (!double.IsFinite(x) || !double.IsFinite(y)) continue;
                    float px = X(x), py = Y(y);
                    if (seen.Add(((int)px, (int)py))) dots.AddCircle(px, py, 1.25f);
                }
                if (color.NeedsOutline) c.DrawPath(dots, ink.Paint(Rgb(color.Text), .9f));
                c.DrawPath(dots, ink.Paint(Rgb(color.Stroke).WithAlpha(195)));
            });
        }

        public Figure Efforts() => new("Best sustained power (W)",
            "Best complete windows at each duration. Intervals with missing readings are excluded.", PlotWidth, 148, c =>
        {
            var box = new SKRect(Left, Top, PlotWidth - 13, 128);
            var efforts = report.Results.SelectMany(s => s.Efforts).ToArray();
            var durations = efforts.Select(e => e.Duration).Distinct().Order().ToArray();
            var axis = Axis.For(efforts.Min(e => e.Mean), efforts.Max(e => e.Mean));
            GridLines(c, axis, box);
            float X(int duration) => durations.Length == 1 ? box.MidX
                : box.Left + box.Width * Array.IndexOf(durations, duration) / (durations.Length - 1);
            foreach (int d in durations) XLabel(c, box, d < 60 ? $"{d} s" : $"{d / 60} min", X(d));
            foreach (var s in report.Results)
            {
                var color = study.Chart.ColorAt(s.Source);
                using var path = new SKPath();
                for (int i = 0; i < s.Efforts.Count; i++)
                {
                    var e = s.Efforts[i];
                    var p = new SKPoint(X(e.Duration), axis.Map(e.Mean, box.Bottom, box.Top));
                    if (i == 0) path.MoveTo(p); else path.LineTo(p);
                    Dot(c, p, color, 2.25f);
                }
                Line(c, path, color, ink);
            }
        });
    }
}
