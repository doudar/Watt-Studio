using System.Windows.Input;

namespace WattStudio;

sealed partial class TrackView : FrameworkElement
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
        if (tiles.Count > 128) tiles.Clear();
        InvalidateVisual();
    }
    double zoom = 1, scale;
    Vector pan;
    Point? drag, hover;
    public TrackView()
    {
        ClipToBounds = true;
        IsVisibleChanged += (_, _) => { if (!IsVisible) ResetTiles(); InvalidateVisual(); };
        Cursor = Cursors.Hand;
        SizeChanged += (_, _) => Fit();
        MouseWheel += (_, e) =>
        {
            double next = Math.Clamp(zoom * Math.Pow(1.35, e.Delta / 120.0), 1, 256);
            Vector v = e.GetPosition(this) - Center;
            pan = next == 1 ? default : v - (v - pan) * (next / zoom);
            zoom = next; hover = null; MoveViewport();
        };
        MouseLeftButtonDown += (_, e) =>
        {
            if (ShowMap && Credit.Contains(e.GetPosition(this)))
            {
                try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://www.openstreetmap.org/copyright") { UseShellExecute = true }); }
                catch (System.ComponentModel.Win32Exception) { }
                return;
            }
            drag = e.GetPosition(this);
            CaptureMouse();
        };
        MouseMove += (_, e) =>
        {
            var here = e.GetPosition(this);
            if (drag is Point p) { pan += here - p; drag = here; hover = null; MoveViewport(); }
            else hover = here;
            InvalidateVisual();
        };
        MouseLeftButtonUp += (_, _) => { drag = null; ReleaseMouseCapture(); };
        LostMouseCapture += (_, _) => drag = null;
        MouseLeave += (_, _) => { hover = null; InvalidateVisual(); };
        MouseRightButtonDown += (_, _) => { pan = default; zoom = 1; MoveViewport(); };
    }
    Point Center => new(ActualWidth / 2, ActualHeight / 2);
    public void Show(Comparison data, int start, int stop)
    {
        if (study == data && start == first && end == stop) return;
        study = data; first = start; end = stop; Fit();
    }
    void Fit()
    {
        markers.Clear(); ResetTiles(); fixes.Clear(); pan = default; zoom = 1; hover = null; lines = [];
        InvalidateVisual();
        if (study == null || ActualWidth < 50 || ActualHeight < 50) return;
        var points = study.Tracks.SelectMany(t => t.Skip(first).Take(end - first)).OfType<Location>().ToList();
        if (points.Count == 0) return;
        var origin = points[0].Lon;
        var bounds = Rect.Empty;
        foreach (var p in points) bounds.Union(Project(p, origin));
        scale = Math.Min(Math.Max(64, ActualWidth - 76) / Math.Max(bounds.Width, 100 / Earth),
                         Math.Max(64, ActualHeight - 76) / Math.Max(bounds.Height, 100 / Earth));
        scale = Math.Max(128, scale);
        mid = new Point(bounds.X + bounds.Width / 2, bounds.Y + bounds.Height / 2);
        lines = new Geometry[study.Tracks.Length];
        for (int i = 0; i < lines.Length; i++)
        {
            var shape = new StreamGeometry();
            int previous = -100, seg = -1, begin = fixes.Count;
            using (var ctx = shape.Open())
                for (int j = first; j < end; j++)
                {
                    if (study.Tracks[i][j] is not Location p) continue;
                    Point pos = Center + (Project(p, origin) - mid) * scale;
                    fixes.Add((i, j, pos));
                    if (p.Segment != seg || j - previous > 30) ctx.BeginFigure(pos, false, false);
                    else ctx.LineTo(pos, true, false);
                    previous = j; seg = p.Segment;
                }
            if (fixes.Count > begin) markers.Add((i, fixes[begin].at, fixes[^1].at));
            shape.Freeze(); lines[i] = shape;
        }
    }
    Point Screen(Point p) => Center + pan + (p - Center) * zoom;
    void Text(DrawingContext dc, string value, double x, double y, Brush color, double width = 250)
    {
        var t = new FormattedText(value, CultureInfo.CurrentCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), 12, color, VisualTreeHelper.GetDpi(this).PixelsPerDip) { MaxTextWidth = width, MaxLineCount = 1, Trimming = TextTrimming.CharacterEllipsis };
        dc.DrawText(t, new(x, y));
    }
    protected override void OnRender(DrawingContext dc)
    {
        dc.DrawRectangle(Theme.Field, null, new Rect(RenderSize));
        if (study == null || fixes.Count == 0) { Text(dc, "No GPS fixes in this interval", 24, 20, Theme.Sub); return; }
        var pen = new Pen(Theme.Stripe, 1);
        for (int x = 0; x < ActualWidth; x += 60) dc.DrawLine(pen, new(x, 0), new(x, ActualHeight));
        for (int y = 0; y < ActualHeight; y += 60) dc.DrawLine(pen, new(0, y), new(ActualWidth, y));
        if (ShowMap) DrawTiles(dc);
        var matrix = Matrix.Identity;
        matrix.ScaleAt(zoom, zoom, Center.X, Center.Y); matrix.Translate(pan.X, pan.Y);
        dc.PushTransform(new MatrixTransform(matrix));
        for (int i = lines.Length - 1; i >= 0; i--)
        {
            var stroke = new Pen(Theme.Colors[i], (2.2 + i * .8) / zoom) { LineJoin = PenLineJoin.Round };
            if (i == study.Reference && lines.Length > 1) stroke.DashStyle = new DashStyle(new[] { 5.0, 2.0 }, 0);
            if (ShowMap) dc.DrawGeometry(null, new Pen(Brushes.White, stroke.Thickness + 2 / zoom) { DashStyle = stroke.DashStyle }, lines[i]);
            dc.DrawGeometry(null, stroke, lines[i]);
        }
        dc.Pop();
        foreach (var (i, start, finish) in markers)
        {
            var at = Screen(finish);
            dc.DrawRectangle(Theme.Colors[i], new Pen(Theme.Field, 2), new Rect(at.X - 6, at.Y - 6, 12, 12));
            dc.DrawEllipse(Theme.Field, new Pen(Theme.Colors[i], 2.5), Screen(start), 4, 4);
        }
        double m = 80 * MetresPerPixel;
        double unit = Math.Pow(10, Math.Floor(Math.Log10(m)));
        m = Math.Floor(m / unit) * unit;
        double h = ActualHeight - 14;
        dc.DrawLine(new Pen(Theme.Sub, 2), new(16, h), new(16 + m / MetresPerPixel, h));
        Text(dc, m >= 1000 ? $"{m / 1000:0.#} km" : $"{m:0.##} m", 16, h - 22, Theme.Sub);
        Text(dc, "N ↑", ActualWidth - 40, 10, Theme.Sub);
        DrawHover(dc, pen);
        Attribution(dc);
    }
    void DrawHover(DrawingContext dc, Pen pen)
    {
        if (study == null || hover is not Point cursor) return;
        var hit = fixes.MinBy(f => (Screen(f.at) - cursor).LengthSquared);
        if ((Screen(hit.at) - cursor).Length > 45) return;
        double x0 = cursor.X + 300 > ActualWidth ? cursor.X - 277 : cursor.X + 16;
        double y0 = Math.Max(5, Math.Min(ActualHeight - 42 - markers.Count * 19, cursor.Y - 20));
        foreach (var point in fixes.Where(f => f.time == hit.time))
            dc.DrawEllipse(Theme.Colors[point.source], new Pen(Theme.Field, 2), Screen(point.at), 6, 6);
        dc.DrawRoundedRectangle(Theme.Panel, pen, new Rect(x0, y0, 265, 35 + markers.Count * 19), 6, 6);
        Text(dc, study.Tick(hit.time) + "    ·    Distance from reference", x0 + 11, y0 + 7, Theme.Sub);
        for (int row = 0; row < markers.Count; row++)
        {
            int i = markers[row].source;
            double dist = study.Chart.Rows[hit.time][i];
            double y = y0 + 28 + row * 19;
            Text(dc, study.Labels[i], x0 + 11, y, Theme.SeriesText[i], 161);
            Text(dc, double.IsNaN(dist) ? "—" : $"{dist:0.0} m", x0 + 178, y, Theme.Text);
        }
    }
}
