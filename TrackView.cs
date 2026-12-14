namespace WattStudio;

sealed partial class TrackView : Control
{
    Comparison? study;
    int first, end;
    readonly List<(int source, int time, Point at)> fixes = [];
    Geometry[] lines = [];
    readonly List<(int source, Point start, Point finish)> markers = [];
    void MoveViewport()
    {
        requests?.Cancel(); requests?.Dispose(); requests = null;
        fetching.Clear();
        if (tiles.Count > 128) ClearTiles();
        InvalidateVisual();
    }
    double zoom = 1, scale;
    Vector pan;
    Point? drag, hover;
    public TrackView()
    {
        ClipToBounds = true;
        PropertyChanged += (_, change) =>
        {
            if (change.Property == IsVisibleProperty) { if (!IsVisible) ResetTiles(); InvalidateVisual(); }
        };
        DetachedFromVisualTree += (_, _) => ResetTiles();
        Cursor = new Cursor(StandardCursorType.Hand);
        SizeChanged += (_, _) => Fit();
        PointerWheelChanged += (_, e) =>
        {
            double next = Math.Clamp(zoom * Math.Pow(1.35, e.Delta.Y), 1, 256);
            Vector v = e.GetPosition(this) - Center;
            pan = next == 1 ? default : v - (v - pan) * (next / zoom);
            zoom = next; hover = null; MoveViewport();
        };
        PointerPressed += (_, e) =>
        {
            var state = e.GetCurrentPoint(this).Properties;
            if (state.IsRightButtonPressed) { pan = default; zoom = 1; MoveViewport(); return; }
            if (!state.IsLeftButtonPressed) return;
            if (ShowMap && Credit.Contains(e.GetPosition(this)))
            {
                try { Dialogs.OpenPath("https://www.openstreetmap.org/copyright"); }
                catch (System.ComponentModel.Win32Exception) { }
                return;
            }
            drag = e.GetPosition(this);
            e.Pointer.Capture(this);
        };
        PointerMoved += (_, e) =>
        {
            var here = e.GetPosition(this);
            if (drag is Point p) { pan += here - p; drag = here; hover = null; MoveViewport(); }
            else hover = here;
            InvalidateVisual();
        };
        PointerReleased += (_, e) => { drag = null; e.Pointer.Capture(null); };
        PointerCaptureLost += (_, _) => drag = null;
        PointerExited += (_, _) => { hover = null; InvalidateVisual(); };
    }
    Point Center => new(base.Bounds.Width / 2, base.Bounds.Height / 2);
    public void Show(Comparison data, int start, int stop)
    {
        if (study == data && start == first && end == stop)
        {
            InvalidateVisual(); // A color change doesn't require refitting the map.
            return;
        }
        study = data; first = start; end = stop; Fit();
    }
    void Fit()
    {
        markers.Clear(); ResetTiles(); fixes.Clear(); pan = default; zoom = 1; hover = null; lines = [];
        InvalidateVisual();
        if (study == null || base.Bounds.Width < 50 || base.Bounds.Height < 50) return;
        // Reuse the hit-test list while fitting. Large browser imports should
        // not need two more copies of every coordinate just to find bounds.
        double origin = 0, minX = double.PositiveInfinity, minY = double.PositiveInfinity;
        double maxX = double.NegativeInfinity, maxY = double.NegativeInfinity;
        for (int i = 0; i < study.Tracks.Length; i++)
            for (int j = first; j < end; j++)
            {
                if (study.Tracks[i][j] is not Location location) continue;
                if (fixes.Count == 0) origin = location.Lon;
                var point = Project(location, origin);
                fixes.Add((i, j, point));
                minX = Math.Min(minX, point.X); maxX = Math.Max(maxX, point.X);
                minY = Math.Min(minY, point.Y); maxY = Math.Max(maxY, point.Y);
            }
        if (fixes.Count == 0) return;
        var bounds = new Rect(new Point(minX, minY), new Point(maxX, maxY));
        scale = Math.Min(Math.Max(64, base.Bounds.Width - 76) / Math.Max(bounds.Width, 100 / Earth),
                         Math.Max(64, base.Bounds.Height - 76) / Math.Max(bounds.Height, 100 / Earth));
        scale = Math.Max(128, scale);
        mid = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        lines = new Geometry[study.Tracks.Length];
        int next = 0;
        for (int i = 0; i < lines.Length; i++)
        {
            var shape = new StreamGeometry();
            int previous = -100, seg = -1, begin = next;
            using (var ctx = shape.Open())
            {
                while (next < fixes.Count && fixes[next].source == i)
                {
                    var (_, j, point) = fixes[next];
                    int segment = study.Tracks[i][j]!.Value.Segment;
                    Point pos = Center + (point - mid) * scale;
                    fixes[next++] = (i, j, pos);
                    if (segment != seg || j - previous > 30)
                    {
                        if (previous >= 0) ctx.EndFigure(false);
                        ctx.BeginFigure(pos, false);
                    }
                    else ctx.LineTo(pos);
                    previous = j; seg = segment;
                }
                if (previous >= 0) ctx.EndFigure(false);
            }
            if (next > begin) markers.Add((i, fixes[begin].at, fixes[next - 1].at));
            lines[i] = shape;
        }
    }
    Point Screen(Point p) => Center + pan + (p - Center) * zoom;
    void Text(DrawingContext dc, string value, double x, double y, Brush color, double width = 250)
    {
        var t = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, Typeface.Default, 12, color) { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(t, new(x, y));
    }
    public override void Render(DrawingContext dc)
    {
        dc.DrawRectangle(WattStudio.Theme.Field, null, new Rect(base.Bounds.Size));
        if (study == null || fixes.Count == 0) { Text(dc, "No GPS fixes in this interval", 24, 20, WattStudio.Theme.Sub); return; }
        var pen = new Pen(WattStudio.Theme.Stripe, 1);
        for (int x = 0; x < base.Bounds.Width; x += 60) dc.DrawLine(pen, new(x, 0), new(x, base.Bounds.Height));
        for (int y = 0; y < base.Bounds.Height; y += 60) dc.DrawLine(pen, new(0, y), new(base.Bounds.Width, y));
        if (ShowMap) DrawTiles(dc);
        var matrix = Matrix.CreateTranslation(-Center.X, -Center.Y) * Matrix.CreateScale(zoom, zoom)
            * Matrix.CreateTranslation(Center.X + pan.X, Center.Y + pan.Y);
        using (dc.PushTransform(matrix))
            for (int i = lines.Length - 1; i >= 0; i--)
            {
                var color = study.Chart.ColorAt(i);
                var stroke = new Pen(color.Stroke, (2.2 + i * .8) / zoom) { LineJoin = PenLineJoin.Round };
                if (i == study.Reference && lines.Length > 1) stroke.DashStyle = new DashStyle(new[] { 5.0, 2.0 }, 0);
                if (ShowMap || color.NeedsOutline)
                {
                    var edge = new Pen(WattStudio.Theme.MarkerEdge(color), stroke.Thickness + 2 / zoom) { LineJoin = PenLineJoin.Round };
                    // Avalonia measures dashes in pen widths. Keep both strokes in phase.
                    double ratio = stroke.Thickness / edge.Thickness;
                    if (stroke.DashStyle != null) edge.DashStyle = new DashStyle(new[] { 5 * ratio, 2 * ratio }, 0);
                    dc.DrawGeometry(null, edge, lines[i]);
                }
                dc.DrawGeometry(null, stroke, lines[i]);
            }
        foreach (var (i, start, finish) in markers)
        {
            var at = Screen(finish);
            var color = study.Chart.ColorAt(i);
            dc.DrawRectangle(color.Stroke, new Pen(WattStudio.Theme.MarkerEdge(color), 2), new Rect(at.X - 6, at.Y - 6, 12, 12));
            if (color.NeedsOutline) dc.DrawEllipse(WattStudio.Theme.Field, new Pen(color.Text, 4.5), Screen(start), 4, 4);
            dc.DrawEllipse(color.NeedsOutline ? null : WattStudio.Theme.Field, new Pen(color.Stroke, 2.5), Screen(start), 4, 4);
        }
        double m = 80 * MetresPerPixel;
        double unit = Math.Pow(10, Math.Floor(Math.Log10(m)));
        m = Math.Floor(m / unit) * unit;
        double h = base.Bounds.Height - 14;
        dc.DrawLine(new Pen(WattStudio.Theme.Sub, 2), new(16, h), new(16 + m / MetresPerPixel, h));
        Text(dc, m >= 1000 ? $"{m / 1000:0.#} km" : $"{m:0.##} m", 16, h - 22, WattStudio.Theme.Sub);
        Text(dc, "N ↑", base.Bounds.Width - 40, 10, WattStudio.Theme.Sub);
        DrawHover(dc, pen);
        Attribution(dc);
    }
    void DrawHover(DrawingContext dc, Pen pen)
    {
        if (study == null || hover is not Point cursor) return;
        var hit = fixes.MinBy(f => ((Vector)(Screen(f.at) - cursor)).Length);
        if (((Vector)(Screen(hit.at) - cursor)).Length > 45) return;
        double x0 = cursor.X + 300 > base.Bounds.Width ? cursor.X - 277 : cursor.X + 16;
        double y0 = Math.Max(5, Math.Min(base.Bounds.Height - 42 - markers.Count * 19, cursor.Y - 20));
        foreach (var point in fixes.Where(f => f.time == hit.time))
        {
            var color = study.Chart.ColorAt(point.source);
            dc.DrawEllipse(color.Stroke, new Pen(WattStudio.Theme.MarkerEdge(color), 2), Screen(point.at), 6, 6);
        }
        dc.DrawRectangle(WattStudio.Theme.Panel, pen, new Rect(x0, y0, 265, 35 + markers.Count * 19), 6, 6);
        Text(dc, study.Tick(hit.time) + "    ·    Distance from reference", x0 + 11, y0 + 7, WattStudio.Theme.Sub);
        for (int row = 0; row < markers.Count; row++)
        {
            int i = markers[row].source;
            double dist = study.Chart.Rows[hit.time][i];
            double y = y0 + 28 + row * 19;
            Text(dc, study.Labels[i], x0 + 11, y, study.Chart.ColorAt(i).Text, 161);
            Text(dc, double.IsNaN(dist) ? "—" : $"{dist:0.0} m", x0 + 178, y, WattStudio.Theme.Text);
        }
    }
}
