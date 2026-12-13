global using System.Windows;
global using System.Windows.Controls;
global using System.Windows.Media;
using System.Windows.Input;

namespace WattStudio;

static class Theme
{
    public static SolidColorBrush Ink(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString("#" + hex));
        b.Freeze();
        return b;
    }
    public static readonly Brush[] Colors = new[] { "F55004", "386274", "147446", "8551AA", "AC2556", "A97605", "255CC3", "242421" }.Select(Ink).Cast<Brush>().ToArray();
    public static readonly Brush Text = Ink("1A1A18"), Sub = Ink("595953"), Faint = Ink("64645E"),
        Grid = Ink("C9C8C2"), Stripe = Ink("E3E2DD"), Panel = Ink("F8F7F4"), Field = Ink("FFFFFF"),
        Accent = Ink("FF5405"), AccentText = Ink("A93600"), Mint = AccentText, Success = Ink("146641"), Warning = Ink("974300");
    public static readonly Brush[] SeriesText = [AccentText, Colors[1], Success, Colors[3], Colors[4], Ink("855900"), Colors[6], Colors[7]];
    public static readonly FontFamily Mono = new("Consolas");
    public static string Time(int s) => s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
}

class Plot : FrameworkElement
{
    public Ride Data = new([], DateTimeOffset.Now);
    public int Smoothing = 1, Reference, Span;
    public bool Difference;
    public (int start, int end)? Selection;
    public (int first, int end) Bounds => Selection ?? (Span > 0 ? Math.Max(0, Data.Rows.Count - Span) : 0, Data.Rows.Count);
    public Action? Changed;
    public Action<Plot, int?>? CursorMoved;
    public int? LinkedTime;
    public Comparison? Study;
    public string LiveUnit = "W";
    public bool[]? VisibleSeries;
    bool Shown(int i) => VisibleSeries == null || i < VisibleSeries.Length && VisibleSeries[i];
    string Unit => Study?.Metric.Unit ?? LiveUnit;
    string Tick(int t) => Study?.Tick(t) ?? Theme.Time(t);
    Point? pointer;
    int? anchor;
    double X1 => Study == null ? 60 : 82;
    double X2 => Math.Max(61, ActualWidth - (Study == null ? 34 : 47));
    double Y2 => Math.Max(20, ActualHeight - 34);
    const double Y1 = 20;
    int WidthSeconds => Math.Max(2, Selection?.end - Selection?.start ?? (Span == 0 ? Math.Max(Study == null ? 30 : 2, Data.Rows.Count) : Span));
    int At(double x) => Math.Clamp(Bounds.first + (int)Math.Round((x - X1) / (X2 - X1) * (WidthSeconds - 1)), Bounds.first, Math.Max(Bounds.first, Bounds.end - 1));
    double X(int s) => X1 + (s - Bounds.first) * (X2 - X1) / (WidthSeconds - 1);
    public Plot()
    {
        Cursor = Cursors.Cross;
        MouseMove += (_, e) =>
        {
            pointer = e.GetPosition(this);
            LinkedTime = null;
            CursorMoved?.Invoke(this, pointer.Value.X >= X1 && pointer.Value.X <= X2 ? At(pointer.Value.X) : null);
            InvalidateVisual();
        };
        MouseLeave += (_, _) => { pointer = null; CursorMoved?.Invoke(this, null); InvalidateVisual(); };
        MouseLeftButtonDown += (_, e) =>
        {
            if (Data.Rows.Count < 2) return;
            pointer = e.GetPosition(this);
            anchor = At(pointer.Value.X);
            CaptureMouse();
        };
        MouseLeftButtonUp += (_, e) =>
        {
            if (anchor is not int a) return;
            int b = At(e.GetPosition(this).X);
            anchor = null; ReleaseMouseCapture();
            if (Math.Abs(b - a) >= 1)
            {
                Selection = (Math.Min(a, b), Math.Max(a, b) + 1);
                Changed?.Invoke();
            }
            InvalidateVisual();
        };
        LostMouseCapture += (_, _) => { anchor = null; InvalidateVisual(); };
        MouseRightButtonDown += (_, _) => { Selection = null; Changed?.Invoke(); InvalidateVisual(); };
    }
    static readonly Typeface font = new("Consolas");
    void Label(DrawingContext dc, string text, double x, double y, Brush brush, double align = 0, double max = 180)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 12, brush, VisualTreeHelper.GetDpi(this).PixelsPerDip)
        { MaxTextWidth = max, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(t, new Point(x - t.Width * align, y - t.Height / 2));
    }

    double[][] values = [];
    (Ride, int, int, int, int, int, bool, int, int) cacheKey;
    double high, low, step;
    void Compute()
    {
        var (first, end) = Bounds;
        int mask = 0;
        for (int i = 0; i < Data.Names.Length; i++) if (Shown(i)) mask |= 1 << i;
        int divisions = Math.Clamp((int)((Y2 - Y1) / 24), 2, 5);
        var key = (Data, first, end, Smoothing, Reference, Data.Names.Length, Difference, mask, divisions);
        if (key == cacheKey) return;
        cacheKey = key;
        values = new double[Data.Names.Length][];
        bool autoScale = Study != null || Unit != "W";
        double hi = autoScale ? double.NegativeInfinity : Difference ? 10 : 100, lo = autoScale ? double.PositiveInfinity : Difference ? -10 : 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (!Shown(i)) continue;
            var line = values[i] = new double[end - first];
            double sum = 0;
            int count = 0;
            double Sample(int s) => Data.Rows[s][i] - (Difference ? Data.Rows[s][Reference] : 0);
            for (int s = Math.Max(0, first - Smoothing + 1); s < end; s++)
            {
                double v = Sample(s);
                if (double.IsNaN(v)) { sum = 0; count = 0; }
                else
                {
                    sum += v; count++;
                    if (count > Smoothing) { sum -= Sample(s - Smoothing); count--; }
                    v = sum / count;
                    if (s >= first) { hi = Math.Max(v, hi); lo = Math.Min(v, lo); }
                }
                if (s >= first) line[s - first] = v;
            }
        }
        if (!double.IsFinite(hi)) { hi = 1; lo = 0; }
        if (autoScale && hi - lo < Math.Max(0.00001, Math.Abs(hi) * 1e-10))
        {
            double pad = Math.Max(0.001, Math.Abs(hi) * .02);
            lo -= pad; hi += pad;
        }
        if (Difference) { hi = Math.Max(Math.Abs(hi), Math.Abs(lo)); lo = -hi; }
        double raw = (hi - lo) / divisions;
        double scale = Math.Pow(10, Math.Floor(Math.Log10(raw)));
        step = new[] { 1.0, 2, 2.5, 4, 5, 10 }.First(v => v * scale >= raw) * scale;
        high = Math.Ceiling(hi / step) * step; low = Math.Floor(lo / step) * step;
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (ActualWidth < 160 || ActualHeight < 90) return;
        Compute();
        var (first, end) = Bounds;
        double Y(double w) => Y2 - (w - low) * (Y2 - Y1) / (high - low);
        var grid = new Pen(Theme.Stripe, 1);
        for (double tick = low; tick <= high + step / 100; tick += step)
        {
            double y = Y(tick);
            dc.DrawLine(tick == 0 && Difference ? new Pen(Theme.Faint, 1) : grid, new(X1, y), new(X2, y));
            Label(dc, tick.ToString(step < .01 ? "0.#####" : step < 1 ? "0.##" : "0.#") + " " + (Unit.Length <= 5 ? Unit : ""), X1 - 10, y, Theme.Faint, 1);
        }
        int ticks = Math.Min(WidthSeconds - 1, Math.Clamp((int)((X2 - X1) / 105), 2, 8));
        int tickStride = (int)Math.Ceiling(WidthSeconds / (double)ticks);
        int[] units = [1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 240, 300, 600, 900, 1200, 1800, 3600, 7200, 14400];
        tickStride = units.FirstOrDefault(x => x >= tickStride, tickStride);
        for (int i = 0; i * tickStride < WidthSeconds; i++)
        {
            int second = first + i * tickStride;
            double x = X(second);
            Label(dc, Tick(second), x, Y2 + 18, Theme.Faint, .5);
        }
        for (int i = values.Length - 1; i >= 0; i--)
        {
            if (!Shown(i) || Difference && i == Reference) continue;
            var series = values[i];
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                bool open = false;
                for (int k = 0; k < series.Length; k++)
                {
                    if (double.IsNaN(series[k])) { open = false; continue; }
                    Point p = new(X(first + k), Y(series[k]));
                    if (!open)
                    {
                        ctx.BeginFigure(p, false, false);
                        if (k == series.Length - 1 || double.IsNaN(series[k + 1]))
                            dc.DrawEllipse(Theme.Colors[i], null, p, 2.3, 2.3);
                    }
                    else ctx.LineTo(p, true, false);
                    open = true;
                }
            }
            g.Freeze();
            dc.DrawGeometry(null, new Pen(Theme.Colors[i], 1.75) { LineJoin = PenLineJoin.Round }, g);
        }
        if (LinkedTime is int t && t >= first && t < end)
        {
            double linkedX = X(t);
            dc.DrawLine(new Pen(Theme.Text, 1), new(linkedX, Y1), new(linkedX, Y2));
            for (int i = 0; i < values.Length; i++)
                if (Shown(i) && (!Difference || i != Reference) && double.IsFinite(values[i][t - first]))
                    dc.DrawEllipse(Theme.Colors[i], new Pen(Theme.Field, 1.5), new(linkedX, Y(values[i][t - first])), 4, 4);
        }
        if (pointer is not Point m || end == first || m.X < X1 - 5 || m.X > X2 + 5 || m.Y > Y2 + 5) return;
        int pick = At(m.X);
        double px = X(pick);
        if (anchor is int a)
        {
            dc.DrawRectangle(Theme.Ink("23FF5405"), new Pen(Theme.Accent, 1), new Rect(new Point(px, Y1), new Point(X(a), Y2)));
            return;
        }
        dc.DrawLine(new Pen(Theme.Text, 1), new(px, Y1), new(px, Y2));
        double left = Math.Max(0, px + 265 > X2 ? px - 252 : px + 14);
        double top = 2, height = 32 + Enumerable.Range(0, values.Length).Count(Shown) * 19;
        dc.DrawRoundedRectangle(Theme.Ink("FAFFFFFF"), new Pen(Theme.Grid, 1), new Rect(left, top, 240, height), 5, 5);
        Label(dc, Tick(pick), left + 12, top + 16, Theme.Text);
        int row = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (!Shown(i)) continue;
            double value = values[i][pick - first];
            if (!double.IsNaN(value)) dc.DrawEllipse(Theme.Colors[i], new Pen(Theme.Field, 1.5), new(px, Y(value)), 4, 4);
            Label(dc, Data.Names[i], left + 12, top + 35 + row * 19, Theme.SeriesText[i], 0, 119);
            Label(dc, double.IsNaN(value) ? "—" : value.ToString(Difference ? "+0.0##;-0.0##;0" : "0.###") + " " + Unit, left + 228, top + 35 + row * 19, Theme.Text, 1, 94);
            row++;
        }
    }
}
