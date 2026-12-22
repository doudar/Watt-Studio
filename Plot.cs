namespace WattStudio;

static class Theme
{
    public static SolidColorBrush Ink(string hex) => new(Color.Parse("#" + hex));
    public static readonly Brush Text = Ink("1A1A18"), Sub = Ink("595953"), Faint = Ink("64645E"),
        Grid = Ink("C9C8C2"), Stripe = Ink("E3E2DD"), Panel = Ink("F8F7F4"), Field = Ink("FFFFFF"),
        Accent = Ink("FF5405"), AccentText = Ink("A93600"), Mint = AccentText, Success = Ink("146641"), Warning = Ink("974300");
    public static Brush MarkerEdge(SensorColor color) => color.NeedsOutline ? color.Text : Field;
    public static readonly FontFamily Mono = new(OperatingSystem.IsWindows() ? "Consolas" : OperatingSystem.IsMacOS() ? "Menlo" : "DejaVu Sans Mono");
    public static string Time(int s) => s >= 3600 ? $"{s / 3600}:{s / 60 % 60:00}:{s % 60:00}" : $"{s / 60:00}:{s % 60:00}";
}

class Plot : Control
{
    public Ride Data = new([], DateTimeOffset.Now);
    public int Smoothing = 1, Reference, Span;
    public bool Difference;
    public (int start, int end)? Selection;
    public new (int first, int end) Bounds => Selection ?? (Span > 0 ? Math.Max(0, Data.Rows.Count - Span) : 0, Data.Rows.Count);
    public Action? Changed;
    public Action<Plot, int?>? CursorMoved { get; set; }
    public int? LinkedTime;
    public Comparison? Study;
    public string LiveUnit = "W";
    public bool[]? VisibleSeries;
    bool Shown(int i) => VisibleSeries == null || i < VisibleSeries.Length && VisibleSeries[i];
    string Unit => Study?.Metric.Unit ?? LiveUnit;
    string Tick(int t) => Study?.Tick(t) ?? WattStudio.Theme.Time(t);
    Point? pointer;
    int? anchor;
    const double X1 = 82;
    double X2 => Math.Max(X1 + 1, base.Bounds.Width - (Study == null ? 34 : 47));
    double Y2 => Math.Max(20, base.Bounds.Height - (base.Bounds.Height < 135 ? 26 : 34));
    double Y1 => base.Bounds.Height < 135 ? 12 : 20;
    int WidthSeconds => Math.Max(2, Selection?.end - Selection?.start ?? (Span == 0 ? Math.Max(Study == null ? 30 : 2, Data.Rows.Count) : Span));
    int At(double x) => Math.Clamp(Bounds.first + (int)Math.Round((x - X1) / (X2 - X1) * (WidthSeconds - 1)), Bounds.first, Math.Max(Bounds.first, Bounds.end - 1));
    double X(int s) => X1 + (s - Bounds.first) * (X2 - X1) / (WidthSeconds - 1);
    public Plot()
    {
        Cursor = new Cursor(StandardCursorType.Cross);
        ClipToBounds = true;
        PointerMoved += (_, e) =>
        {
            pointer = e.GetPosition(this);
            LinkedTime = null;
            CursorMoved?.Invoke(this, pointer.Value.X >= X1 && pointer.Value.X <= X2 ? At(pointer.Value.X) : null);
            InvalidateVisual();
        };
        PointerExited += (_, _) => { pointer = null; CursorMoved?.Invoke(this, null); InvalidateVisual(); };
        PointerPressed += (_, e) =>
        {
            var state = e.GetCurrentPoint(this).Properties;
            if (state.IsRightButtonPressed) { Selection = null; Changed?.Invoke(); InvalidateVisual(); return; }
            if (!state.IsLeftButtonPressed || Data.Rows.Count < 2) return;
            pointer = e.GetPosition(this);
            anchor = At(pointer.Value.X);
            e.Pointer.Capture(this);
        };
        PointerReleased += (_, e) =>
        {
            if (anchor is not int a) return;
            int b = At(e.GetPosition(this).X);
            anchor = null; e.Pointer.Capture(null);
            if (Math.Abs(b - a) >= 1)
            {
                Selection = (Math.Min(a, b), Math.Max(a, b) + 1);
                Changed?.Invoke();
            }
            InvalidateVisual();
        };
        PointerCaptureLost += (_, _) => { anchor = null; InvalidateVisual(); };
    }
    static readonly Typeface font = new(WattStudio.Theme.Mono);
    void Label(DrawingContext dc, string text, double x, double y, Brush brush, double align = 0, double max = 180)
    {
        var t = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, font, 12, brush)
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
    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(base.Bounds.Size));
        if (base.Bounds.Width < 160 || base.Bounds.Height < 90) return;
        Compute();
        var (first, end) = Bounds;
        double Y(double w) => Y2 - (w - low) * (Y2 - Y1) / (high - low);
        var grid = new Pen(WattStudio.Theme.Stripe, 1);
        for (double tick = low; tick <= high + step / 100; tick += step)
        {
            double y = Y(tick);
            dc.DrawLine(tick == 0 && Difference ? new Pen(WattStudio.Theme.Faint, 1) : grid, new(X1, y), new(X2, y));
            string value = tick.ToString(step < .01 ? "0.#####" : step < 1 ? "0.##" : "0.#");
            if (Unit.Length > 0 && value.Length + Unit.Length < 10) value += " " + Unit;
            Label(dc, value, X1 - 10, y, WattStudio.Theme.Faint, 1);
        }
        int ticks = Math.Min(WidthSeconds - 1, Math.Clamp((int)((X2 - X1) / 105), 2, 8));
        int tickStride = (int)Math.Ceiling(WidthSeconds / (double)ticks);
        int[] units = [1, 2, 3, 5, 10, 15, 20, 30, 45, 60, 90, 120, 180, 240, 300, 600, 900, 1200, 1800, 3600, 7200, 14400];
        tickStride = units.FirstOrDefault(x => x >= tickStride, tickStride);
        for (int i = 0; i * tickStride < WidthSeconds; i++)
        {
            int second = first + i * tickStride;
            double x = X(second);
            Label(dc, Tick(second), x, Y2 + (base.Bounds.Height < 135 ? 14 : 18), WattStudio.Theme.Faint, .5);
        }
        for (int i = values.Length - 1; i >= 0; i--)
        {
            if (!Shown(i) || Difference && i == Reference) continue;
            var series = values[i];
            var color = Data.ColorAt(i);
            var outline = color.NeedsOutline ? new Pen(color.Text, 1) : null;
            var g = new StreamGeometry();
            using (var ctx = g.Open())
            {
                bool open = false;
                for (int k = 0; k < series.Length; k++)
                {
                    if (double.IsNaN(series[k]))
                    {
                        if (open) ctx.EndFigure(false);
                        open = false;
                        continue;
                    }
                    Point p = new(X(first + k), Y(series[k]));
                    if (!open)
                    {
                        ctx.BeginFigure(p, false);
                        if (k == series.Length - 1 || double.IsNaN(series[k + 1]))
                            dc.DrawEllipse(color.Stroke, outline, p, 2.3, 2.3);
                    }
                    else ctx.LineTo(p);
                    open = true;
                }
                if (open) ctx.EndFigure(false);
            }
            if (color.NeedsOutline)
                dc.DrawGeometry(null, new Pen(color.Text, 3.75) { LineJoin = PenLineJoin.Round }, g);
            dc.DrawGeometry(null, new Pen(color.Stroke, 1.75) { LineJoin = PenLineJoin.Round }, g);
        }
        void Marker(SensorColor color, double x, double value) =>
            dc.DrawEllipse(color.Stroke, new Pen(WattStudio.Theme.MarkerEdge(color), 1.5), new(x, Y(value)), 4, 4);
        if (LinkedTime is int t && t >= first && t < end)
        {
            double linkedX = X(t);
            dc.DrawLine(new Pen(WattStudio.Theme.Text, 1), new(linkedX, Y1), new(linkedX, Y2));
            for (int i = 0; i < values.Length; i++)
                if (Shown(i) && (!Difference || i != Reference) && double.IsFinite(values[i][t - first]))
                    Marker(Data.ColorAt(i), linkedX, values[i][t - first]);
        }
        if (pointer is not Point m || end == first || m.X < X1 - 5 || m.X > X2 + 5 || m.Y > Y2 + 5) return;
        int pick = At(m.X);
        double px = X(pick);
        if (anchor is int a)
        {
            dc.DrawRectangle(WattStudio.Theme.Ink("23FF5405"), new Pen(WattStudio.Theme.Accent, 1), new Rect(new Point(px, Y1), new Point(X(a), Y2)).Normalize());
            return;
        }
        dc.DrawLine(new Pen(WattStudio.Theme.Text, 1), new(px, Y1), new(px, Y2));
        double left = Math.Max(0, px + 265 > X2 ? px - 252 : px + 14);
        double top = 2, height = 32 + Enumerable.Range(0, values.Length).Count(Shown) * 19;
        dc.DrawRectangle(WattStudio.Theme.Ink("FAFFFFFF"), new Pen(WattStudio.Theme.Grid, 1), new Rect(left, top, 240, height), 5, 5);
        Label(dc, Tick(pick), left + 12, top + 16, WattStudio.Theme.Text);
        int row = 0;
        for (int i = 0; i < values.Length; i++)
        {
            if (!Shown(i)) continue;
            double value = values[i][pick - first];
            var color = Data.ColorAt(i);
            if (!double.IsNaN(value)) Marker(color, px, value);
            Label(dc, Data.Names[i], left + 12, top + 35 + row * 19, color.Text, 0, 119);
            Label(dc, double.IsNaN(value) ? "—" : value.ToString(Difference ? "+0.0##;-0.0##;0" : "0.###") + " " + Unit, left + 228, top + 35 + row * 19, WattStudio.Theme.Text, 1, 94);
            row++;
        }
    }
}
