using Avalonia.Platform;
using SkiaSharp;

namespace WattStudio;

sealed partial class TestReport
{
    public void ExportPdf(string path, string notes)
    {
        using var output = new SKDynamicMemoryWStream();
        using var ink = new ReportInk();
        var metadata = new SKDocumentPdfMetadata
        {
            Title = "Watt-Studio | " + Title,
            Creator = "Watt-Studio " + typeof(App).Assembly.GetName().Version?.ToString(3)
        };
        using (var doc = SKDocument.CreatePdf(output, metadata) ?? throw new IOException("Could not create the PDF."))
        {
            using var logo = AssetLoader.Open(new Uri($"avares://{typeof(App).Assembly.GetName().Name}/Brand.png"));
            using var brand = SKImage.FromEncodedData(logo);
            new PdfLayout(this, ink, doc, brand).Render(notes);
            doc.Close();
        }
        using var bytes = output.DetachAsData();
        if (bytes.Size == 0) throw new IOException("The report was empty.");
        using var file = File.Create(path);
        bytes.SaveTo(file);
    }

    // Flow the data tables independently of the fixed-size charts. Long notes
    // and multi-sensor tests can add pages without changing the scale of a graph.
    sealed class PdfLayout(TestReport report, ReportInk ink, SKDocument doc, SKImage logo)
    {
        const float Left = 34, Right = Left + PlotWidth, Bottom = 788;
        const float Body = 9.4f, Leading = 13.5f;
        readonly Charts charts = new(report, ink);
        readonly Comparison data = report.data;
        SKCanvas page = null!;
        int number;
        float y;
        string chapter = "";

        void Text(string text, float x, float baseline, float size, SKColor color, bool bold = false,
            SKTextAlign align = SKTextAlign.Left) => ink.Text(page, text, x, baseline, size, color, bold, align);
        void Rule(float top) => page.DrawLine(Left, top, Right, top, ink.Paint(Grid, .65f));

        static int Fit(SKPaint font, string text, int at, float width)
        {
            int low = 0, high = Math.Min(512, text.Length - at);
            while (low < high)
            {
                int mid = (low + high + 1) / 2;
                if (font.MeasureText(text.AsSpan(at, mid)) <= width) low = mid;
                else high = mid - 1;
            }
            if (low > 0 && char.IsHighSurrogate(text[at + low - 1])) low--;
            return low;
        }
        string Short(string text, float width, float size, bool bold = false)
        {
            var font = ink.Font(size, bold);
            if (text.Length <= 512 && font.MeasureText(text) <= width) return text;
            return text[..Fit(font, text, 0, width - font.MeasureText("…"))] + "…";
        }
        IEnumerable<string> Wrap(string text, float width, float size, bool bold = false)
        {
            foreach (var line in text.ReplaceLineEndings("\n").Replace("\t", "    ").Split('\n'))
            {
                if (line.Length == 0) yield return "";
                for (int at = 0; at < line.Length;)
                {
                    int take = Fit(ink.Font(size, bold), line, at, width);
                    if (take == 0) take = char.IsSurrogatePair(line, at) ? 2 : 1;
                    if (at + take < line.Length)
                    {
                        int space = line.LastIndexOf(' ', at + take, take);
                        if (space > at) take = space - at;
                    }
                    yield return line.Substring(at, take).TrimEnd();
                    at += take;
                    while (at < line.Length && line[at] == ' ') at++;
                }
            }
        }

        void Begin(string name)
        {
            if (number > 0) doc.EndPage();
            number++;
            chapter = name;
            page = doc.BeginPage(596, 842);
            page.DrawImage(logo, SKRect.Create(Left, 25, 22, 22));
            Text("Watt-Studio", Left + 29, 41, 13, Ink, true);
            Text(chapter, Right, 40, 9, Rust, true, SKTextAlign.Right);
            Rule(58);
            Rule(805);
            Text(Short(report.Title, 159, 8.3f, true), Left, 821, 8.3f, Sub, true);
            Text(report.Interval, Right - 45, 821, 8.3f, Sub, align: SKTextAlign.Right);
            Text(number.ToString("00"), Right, 821, 9.2f, Ink, true, SKTextAlign.Right);
            y = 76;
        }
        void Reserve(float height)
        {
            if (y + height > Bottom) Begin(chapter);
        }
        void Title(string title, string subtitle)
        {
            Text(Short(title, PlotWidth, 23, true), Left, y + 19, 23, Ink, true);
            Text(Short(subtitle, PlotWidth, 10), Left, y + 39, 10, Sub);
            y += 55;
        }
        void Heading(string text)
        {
            page.DrawRect(Left, y + 1, 3, 12, ink.Paint(Orange));
            Text(Short(text, PlotWidth - 10, 12, true), Left + 9, y + 11, 12, Ink, true);
            y += 19;
        }
        void Paragraph(string text, bool muted = false)
        {
            foreach (string line in Wrap(text, PlotWidth, Body))
            {
                Reserve(Leading);
                Text(line, Left, y + 9, Body, muted ? Sub : Ink);
                y += Leading;
            }
            y += 7;
        }
        void Marker(int index, float x, float top)
        {
            var color = data.Chart.ColorAt(index);
            page.DrawRoundRect(SKRect.Create(x, top, 8, 8), 1.5f, 1.5f, ink.Paint(Rgb(color.Stroke)));
            if (color.NeedsOutline)
                page.DrawRoundRect(SKRect.Create(x, top, 8, 8), 1.5f, 1.5f, ink.Paint(Rgb(color.Text), .65f));
        }
        void Legend()
        {
            int columns = report.Results.Length <= 6 ? 3 : 4;
            float cell = (float)PlotWidth / columns;
            for (int i = 0; i < report.Results.Length; i++)
            {
                int source = report.Results[i].Source;
                float x = Left + cell * (i % columns);
                Marker(source, x, y + 1);
                Text(Short(data.Labels[source], cell - 21, Body, true), x + 13, y + 9, Body, Ink, true);
                if ((i + 1) % columns == 0 || i == report.Results.Length - 1) y += 17;
            }
            y += 6;
        }
        void Draw(Figure fig, float x, float top)
        {
            using var state = new SKAutoCanvasRestore(page);
            page.Translate(x, top);
            fig.Draw(page);
        }
        void Graph(Figure fig)
        {
            Reserve(fig.Height + 47);
            Heading(fig.Title);
            Text(fig.Caption, Left, y + 7, 8.6f, Sub);
            y += 17;
            Draw(fig, Left, y);
            y += fig.Height + 13;
        }
        void PairGraphs(SensorAnalysis peer)
        {
            var left = charts.Pair(peer, false);
            var right = charts.Pair(peer, true);
            Reserve(left.Height + 58);
            void Half(Figure figure, float x)
            {
                Text(figure.Title, x, y + 10, 10.4f, Ink, true);
                int line = 0;
                foreach (var part in Wrap(figure.Caption, figure.Width, 8.4f))
                    Text(part, x, y + 24 + line++ * 10.5f, 8.4f, Sub);
                Draw(figure, x, y + 44);
            }
            Half(left, Left);
            Half(right, Right - right.Width);
            y += left.Height + 58;
        }

        // Numeric columns are right aligned. The first column has room for a
        // sensor key, and the inputs table preserves full source/field names.
        void Table(ReportSection section, bool names = true, bool full = false)
        {
            if (section.Rows.Count == 0) return;
            int columns = section.Headers.Length;
            float font = columns >= 9 ? 8.1f : 8.8f;
            float firstWidth = columns >= 9 ? 96 : columns >= 6 ? 118 : 151;
            if (!names) firstWidth = PlotWidth / (float)columns;
            var widths = Enumerable.Repeat((PlotWidth - firstWidth) / (columns - 1), columns).ToArray();
            widths[0] = firstWidth;
            if (section.Headers[1] == "Event")
            {
                widths[0] -= 19;
                widths[1] += 19;
            }
            if (full)
            {
                widths[1] += 48;
                for (int i = 2; i < columns; i++) widths[i] -= 48f / (columns - 2);
            }
            const float lineHeight = 11.2f, padding = 5;
            string[][] Lines(string[] row, bool head) => row.Select((value, col) =>
            {
                float room = widths[col] - padding * 2 - (col == 0 && names && !head ? 13 : 0);
                if (col == 0 && names && !head && !full) return new[] { Short(value, room, font) };
                return Wrap(value, room, font, head).ToArray();
            }).ToArray();
            void Row(string[][] lines, int start, int count, int index, int source)
            {
                bool head = index < 0;
                float height = count * lineHeight + 7;
                if (head || index % 2 == 1)
                    page.DrawRect(Left, y, PlotWidth, height, ink.Paint(head ? new SKColor(232, 232, 226) : Paper));
                float x = Left;
                for (int col = 0; col < columns; col++)
                {
                    bool left = col == 0 || (col == 1 && full);
                    float at = left ? x + padding : x + widths[col] - padding;
                    if (source >= 0 && col == 0)
                    {
                        Marker(source, at, y + 5);
                        at += 13;
                    }
                    for (int l = start; l < Math.Min(start + count, lines[col].Length); l++)
                        Text(lines[col][l], at, y + 12.4f + (l - start) * lineHeight, font, Ink, head,
                            left ? SKTextAlign.Left : SKTextAlign.Right);
                    x += widths[col];
                }
                y += height;
                Rule(y);
            }
            var headers = Lines(section.Headers, true);
            int nHeader = headers.Max(a => a.Length);
            bool hasHelp = section.Help != "";
            float helpHeight = hasHelp ? Wrap(section.Help, PlotWidth, Body).Count() * Leading + 7 : 0;
            float headHeight = 19 + nHeader * lineHeight + 7;
            var rows = section.Rows.Select(r => Lines(r, false)).ToArray();
            float height = headHeight + helpHeight + rows.Sum(row => row.Max(c => c.Length) * lineHeight + 7);
            // Move a short table as a unit. For longer tables leave at least
            // two rows on the first page and repeat the heading on later pages.
            float minimum = headHeight + helpHeight + rows.Take(2).Sum(row => row.Max(c => c.Length) * lineHeight + 7);
            Reserve(height < 220 ? height : minimum);
            Heading(section.Title);
            if (hasHelp) Paragraph(section.Help, true);
            Row(headers, 0, nHeader, -1, -1);
            for (int r = 0; r < rows.Length; r++)
            {
                int source = names ? Array.IndexOf(data.Labels, section.Rows[r][0]) : -1;
                int total = rows[r].Max(a => a.Length);
                for (int start = 0; start < total;)
                {
                    if (y + (total - start) * lineHeight + 7 > Bottom && y > 77 + headHeight)
                    {
                        Begin(chapter);
                        Heading(section.Title + "  /  continued");
                        Row(headers, 0, nHeader, -1, -1);
                    }
                    int take = Math.Min(total - start, Math.Max(1, (int)((Bottom - y - 7) / lineHeight)));
                    Row(rows[r], start, take, r, source);
                    start += take;
                }
            }
            y += 18;
        }

        void Measures(params (string Label, string Value)[] items)
        {
            float cell = (float)PlotWidth / items.Length;
            page.DrawRect(Left, y, PlotWidth, 48, ink.Paint(Paper));
            for (int i = 0; i < items.Length; i++)
            {
                float x = Left + i * cell;
                if (i > 0) page.DrawLine(x, y + 7, x, y + 41, ink.Paint(Grid, .7f));
                Text(items[i].Label, x + 9, y + 15, 8.4f, Sub);
                float valueSize = Math.Clamp(13 * (cell - 16) / Math.Max(ink.Font(13, true).MeasureText(items[i].Value), 1), 8, 13);
                Text(Short(items[i].Value, cell - 16, valueSize, true), x + 9, y + 35, valueSize, Ink, true);
            }
            y += 64;
        }

        void Summary()
        {
            Begin("COMPARISON");
            var peers = report.Peers.ToArray();
            string count = report.Results.Length == 1 ? "1 source" : $"{report.Results.Length} sources";
            string flags = report.Events.Length == 1 ? "1 flagged event" : $"{report.Events.Length:N0} flagged events";
            Title(report.Title, $"{count}   /   {flags}   /   Reference   {report.Reference}");
            Legend();
            Graph(charts.Readings());
            if (report.Tracks != null)
            {
                Table(report.Tracks);
                Paragraph("The reference has zero separation from itself. Missing fixes remain gaps. Latitude and longitude are excluded from the report.");
                return;
            }
            if (peers.Length == 0)
            {
                var stats = report.Results[0].Basic;
                Measures(("Recorded bins", stats.Count.ToString("N0")), ("Mean", F(stats.Average)),
                    ("Peak", F(stats.Peak)), ("Selected bins", (report.end - report.first).ToString("N0")));
                Paragraph("This interval has one visible source. To measure agreement, select a second source that reports this field.");
                return;
            }
            if (peers.Any(s => s.Basic.Matched > 0)) Graph(charts.Differences());
            else Paragraph("No paired readings in this interval. Check the time alignment, selected field and reference.");
            var summary = new ReportSection(report.InUnits("Agreement"), report.Tolerance,
                ["Sensor", "Pairs", "Within %", "Bias", "MAE", "P95", "Missing %", "Drift"]);
            foreach (var s in peers)
                summary.Rows.Add([data.Labels[s.Source], s.Basic.Matched.ToString("N0"), F(s.InTolerance), F(s.Basic.Bias),
                    F(s.Basic.Mae), F(s.P95), F(s.Missing), F(s.Drift)]);
            Table(summary);
            if (peers.Length <= 3)
                foreach (var s in peers)
                {
                    string summaryLine = report.Description(s);
                    string sensor = Short(data.Labels[s.Source], 98, Body, true);
                    float start = Left + 20 + ink.Font(Body, true).MeasureText(sensor);
                    var lines = Wrap(summaryLine, Right - start, Body).ToArray();
                    if (y + lines.Length * Leading > Bottom) break;
                    Marker(s.Source, Left, y + 1);
                    Text(sensor, Left + 13, y + 9, Body, Ink, true);
                    foreach (string line in lines)
                    {
                        Text(line, start, y + 9, Body, Sub);
                        y += Leading;
                    }
                    y += 6;
                }
        }

        void SensorPage(SensorAnalysis s)
        {
            Begin("SENSOR AGREEMENT");
            Title(data.Labels[s.Source], $"{s.Basic.Matched:N0} paired values   /   {report.Title}   /   Reference   {report.Reference}");
            Measures(("Within tolerance", F(s.InTolerance) + "%"), ("Bias", F(s.Basic.Bias)), ("Mean abs. error", F(s.Basic.Mae)),
                ("RMSE", F(s.Rmse)), ("95th pct. error", F(s.P95)));
            if (report.Results.Length > 4) Paragraph(report.Description(s));
            Graph(charts.Differences(s.Source));
            PairGraphs(s);
            Paragraph($"Pearson r   {F(s.Correlation)}      /      Bias   {F(s.Basic.Bias)}      /      95% limits of agreement   {F(s.Lower)} to {F(s.Upper)}", true);
            var intensity = new ReportSection(report.ByIntensity.Title, "Reference ranges with paired readings. The final range includes its upper limit.",
                ["From", "To", "Pairs", "Bias", "MAE"]);
            foreach (var band in s.Bands)
                intensity.Rows.Add([F(band.Low), F(band.High), band.Count.ToString("N0"), F(band.Bias), F(band.Mae)]);
            Table(intensity, names: false);
        }

        void PowerPage()
        {
            Begin("POWER AND ENERGY");
            Title("Power profile", $"FTP   {report.Limits.Ftp} W   /   Observed seconds only");
            var durations = report.Results.SelectMany(s => s.Efforts).Select(e => e.Duration).Distinct().Order().ToArray();
            if (durations.Length > 0)
            {
                Legend();
                if (durations.Length > 1) Graph(charts.Efforts());
                var peaks = new ReportSection("Peak windows",
                    $"Each cell shows the best mean in watts and the start of the effort ({report.AxisName}).",
                    ["Sensor", .. durations.Select(d => d < 60 ? $"{d} s" : $"{d / 60} min")]);
                foreach (var s in report.Results)
                {
                    string Value(int d)
                    {
                        var effort = s.Efforts.FirstOrDefault(e => e.Duration == d);
                        return effort.Duration == 0 ? "—" : $"{F(effort.Mean)}\n{report.Position(effort.Start)}";
                    }
                    peaks.Rows.Add([data.Labels[s.Source], .. durations.Select(Value)]);
                }
                Table(peaks);
            }
            Table(report.Power[0]);
            Table(report.Power[1]);
        }

        void Details(string notes)
        {
            Begin("TEST DETAILS");
            Title("Inputs and signal quality", report.Interval);
            Table(report.Inputs, full: true);
            if (report.Signal != null) Table(report.Signal);
            if (report.Events.Length > 0) Table(report.EventLog());
            if (!string.IsNullOrWhiteSpace(notes))
            {
                Reserve(63);
                Heading("Test notes");
                Paragraph(notes);
                y += 8;
            }
            Reserve(100);
            Heading("How to read this test");
            if (report.Results.Length > 1) Paragraph(report.Thresholds);
            Paragraph(data.Mode == Alignment.Points
                ? "Each bin is one activity point. Offsets are in points. These recordings are aligned by order, so no elapsed time, energy or duration metrics are inferred."
                : "Each bin is one second. Offsets shift a source before pairing. Missing readings stay missing. Only shared bins enter the error statistics.");
            if (report.Results.Length > 1)
            {
                Paragraph("Missing % uses bins with reference data as the denominator. Drift is the change in mean error from the first third to the final third of this interval. A dash means the value cannot be calculated.");
                if (!report.Gps)
                {
                    Paragraph("Bias is the mean of sensor minus reference. MAE is mean absolute error. P95 is the 95th percentile of absolute error. RMSE is the square root of mean squared error.");
                    Paragraph("The 95% limits are bias plus or minus 1.96 sample standard deviations of paired differences. Pearson r measures linear association, so a high value alone does not establish agreement.");
                }
            }
        }
        public void Render(string notes)
        {
            Summary();
            if (!report.Gps)
                foreach (var peer in report.Peers.Where(s => s.Basic.Matched > 0)) SensorPage(peer);
            if (report.Power.Count > 0) PowerPage();
            Details(notes);
            doc.EndPage();
        }
    }
}
