using Fit = Dynastream.Fit;
using System.Xml.Linq;
namespace WattStudio;

public partial class CompareWindow
{
    static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception("Activity test failed: " + message);
    }

    // Simulate a run up Fifth Avenue and back via Madison, Lexington and Third.
    // Map reference © OpenStreetMap contributors, https://www.openstreetmap.org/copyright
    static IEnumerable<Location> UpperEastSideLoop(int seconds)
    {
        Location[] path =
        [
            new(40.78407, -73.95855, 0),
            new(40.78791, -73.95578, 0),
            new(40.78724, -73.95417, 0),
            new(40.78594, -73.95512, 0),
            new(40.78460, -73.95189, 0),
            new(40.78333, -73.95280, 0),
            new(40.78266, -73.95119, 0),
            new(40.78013, -73.95301, 0),
            new(40.78281, -73.95946, 0),
            new(40.78407, -73.95855, 0)
        ];
        double[] distance = new double[path.Length];
        for (int i = 1; i < path.Length; i++)
            distance[i] = distance[i - 1] + Location.Metres(path[i - 1], path[i]);
        int leg = 1;
        for (int i = 0; i <= seconds; i++)
        {
            double at = distance[^1] * ((double)i / seconds);
            while (at > distance[leg]) leg++;
            var a = path[leg - 1];
            var b = path[leg];
            double f = (at - distance[leg - 1]) / (distance[leg] - distance[leg - 1]);
            yield return new(a.Lat + f * (b.Lat - a.Lat), a.Lon + f * (b.Lon - a.Lon), 0);
        }
    }

    internal static async Task CheckImports()
    {
        Directory.CreateDirectory("TestRides");
        string fit = "TestRides/Running watch.fit", gpx = "TestRides/Foot pod.gpx";
        const uint time = 1100000000;
        var utc = DateTimeOffset.FromUnixTimeSeconds(time + 631065600);
        using (var file = File.Create(fit))
        {
            var encoder = new Fit.Encode(Fit.ProtocolVersion.V20);
            encoder.Open(file);
            var ident = new Fit.FileIdMesg();
            ident.SetType(Fit.File.Activity); ident.SetTimeCreated(new Fit.DateTime(time)); ident.SetManufacturer(1);
            encoder.Write(ident);
            var app = new Fit.DeveloperDataIdMesg();
            app.SetDeveloperDataIndex(0);
            for (int i = 0; i < 16; i++) app.SetApplicationId(i, (byte)(i + 1));
            encoder.Write(app);
            var desc = new Fit.FieldDescriptionMesg();
            desc.SetDeveloperDataIndex(0); desc.SetFieldDefinitionNumber(0);
            desc.SetFitBaseTypeId(Fit.Fit.UInt16); desc.SetFieldName(0, "Running Power"); desc.SetUnits(0, "W"); desc.SetScale(10);
            encoder.Write(desc);
            var summary = new Fit.SessionMesg(); summary.SetSport(Fit.Sport.Running); summary.SetStartTime(new Fit.DateTime(time));
            var segment = new XElement("trkseg");
            XNamespace ext = "http://www.garmin.com/xmlschemas/TrackPointExtension/v1";
            var loop = UpperEastSideLoop(640).ToArray();
            for (int i = 0; i < loop.Length; i++)
            {
                double t = i / (loop.Length - 1.0) * 2 * Math.PI;
                var (lat, lon, _) = loop[i];
                int watts = (int)(225 + 45 * Math.Sin(t * 3) + 13 * Math.Sin(t * 13) + 5 * Math.Sin(t * 42));
                var r = new Fit.RecordMesg();
                r.SetTimestamp(new Fit.DateTime(time + (uint)i));
                r.SetHeartRate((byte)(120 + i / 10)); r.SetCadence(85); r.SetFractionalCadence(0.5f);
                r.SetDistance(i * 4); r.SetEnhancedAltitude(850 + i / 3f);
                r.SetPositionLat((int)(lat * 2147483648 / 180)); r.SetPositionLong((int)(lon * 2147483648 / 180));
                if (i != 3) r.SetPower((ushort)watts);
                var field = new Fit.DeveloperField(desc, app);
                field.SetRawValue(0, (ushort)((watts + 2) * 10));
                r.SetDeveloperField(field);
                encoder.Write(r);
                if (i == 17) continue;
                segment.Add(new XElement("trkpt", new XAttribute("lat", lat + .00007 * Math.Cos(17 * t)), new XAttribute("lon", lon + .00009 * Math.Sin(12 * t)),
                    new XElement("ele", 855 + i / 3.0), new XElement("time", utc.AddSeconds(i + 2).ToString("O")),
                    new XElement("extensions", new XElement(ext + "TrackPointExtension", new XElement(ext + "hr", 121 + i / 10), new XElement(ext + "cad", 86)),
                    new XElement("power", watts + 9 + (int)(5 * Math.Sin(t * 6))))));
            }
            encoder.Write(summary); encoder.Close();
            new XElement("gpx", new XElement("trk", new XElement("type", "Running"), segment)).Save(gpx);
        }
        var a = ActivityImport.Read(fit).Single();
        var b = ActivityImport.Read(gpx).Single();
        var dev = a.Metrics.Single(m => m.Developer);
        Expect(a.Points[0].Time == utc.ToUnixTimeSeconds() && b.Start == a.Start + 2, "FIT epoch and GPX time");
        Expect(a.Points[0].Values[Metric.Steps] == 171, "FIT fractional running cadence");
        Expect(a.Points[0].Values[dev] == 227, "developer scale " + a.Points[0].Values[dev]);
        Expect(Math.Abs(a.Points[3].Values[Metric.Running] - a.Points[3].Values[dev]) < .001, "developer running power fallback " + string.Join(" / ", a.Points[3].Values.Select(k => k.Key + "=" + k.Value)));
        Expect(b.Points[0].Values[Metric.Heart] == 121 && b.Points[0].Values[Metric.Steps] == 172, "GPX extensions");
        Expect(a.Points[0].Values[Metric.Altitude] == 850 && Math.Abs(a.Points[200].Values[Metric.Distance] - .8) < .001 && b.DerivedDistance, "elevation and distance");
        var copy = a.Duplicate("Developer channel");
        copy.Mapping[Metric.Running] = dev;
        var intra = Comparison.Build([a, copy], Metric.Running, Alignment.Elapsed, 0);
        Expect(intra.Chart.Rows[0][1] - intra.Chart.Rows[0][0] == 2, "match developer and native power in one activity");
        var set = new[] { a, b };
        var alternate = new Metric("Chest strap", "bpm", true);
        var watch = new Activity("Review") { Mapping = { [Metric.Heart] = alternate } };
        var sample = new ActivityPoint(a.Start);
        sample.Set(Metric.Heart, 128);
        sample.Set(alternate, 150);
        watch.Add(sample);
        watch.Complete();
        var rules = new FieldVisibility();
        Comparison Heart() => Comparison.Build([a, watch], Metric.Heart, Alignment.Clock, 0, rules);
        Expect(Heart().Chart.Rows[0][1] == 150, "matched non-power field");
        rules.SetGlobal(alternate, false);
        Expect(Heart().Fields[1] == null, "global hide applies to mapped heart rate");
        rules.SetOverride(watch.Name, alternate, true);
        Expect(Heart().Chart.Rows[0][1] == 150, "explicit heart rate override");
        rules.SetOverride(watch.Name, Metric.Heart, false);
        var masked = Heart();
        Expect(double.IsNaN(masked.Chart.Rows[0][1]) && new TestReport(masked, 0, 1, TestLimits.Default(Metric.Heart), [0, 0]).Results.Length == 1,
            "hidden comparison excluded from chart and report despite manual match");
        var c = Comparison.Build(set, Metric.Running, Alignment.Clock, 0);
        Expect(double.IsNaN(c.Chart.Rows[0][1]) && c.Chart.Rows[2][1] == 234, "UTC alignment");
        Expect(SignalMatch.Estimate(c.Chart, 0, 1) == -2, "match a known clock delay");
        b.Shift = -2;
        c = Comparison.Build(set, Metric.Running, Alignment.Clock, 0);
        Expect(c.Chart.Rows[0][0] == 225 && c.Chart.Rows[0][1] == 234 && c.Chart.Compare(1, 0, 0, 240).Matched == 239, "time shift and gaps");
        c = Comparison.Build(set, Metric.Gps, Alignment.Clock, 0);
        Expect(c.Chart.Rows[0][1] is > 7 and < 9, "GPS separation in metres");
        var gpsReport = new TestReport(c, 10, 220, TestLimits.Default(Metric.Gps), [0, -2]);
        gpsReport.ExportHtml("TestRides/gps.html", "Simulated GPS track.");
        gpsReport.ExportPdf("TestRides/gps.pdf", "Simulated GPS track.");
        string gpsHtml = File.ReadAllText("TestRides/gps.html");
        Expect(gpsHtml.Contains("GPS track comparison") && gpsHtml.Contains("GPS separation") &&
            !gpsHtml.Contains("Bland-Altman") && !gpsHtml.Contains("Power zones"), "GPS-specific report");
        c.Export("TestRides/gps.csv", 0, 10);
        Expect(File.ReadLines("TestRides/gps.csv").Count() == 11, "GPS export");
        var untimed = "TestRides/points.gpx";
        File.WriteAllText(untimed, "<gpx><trk><trkseg><trkpt lat='0' lon='0'><extensions><watts>0</watts></extensions></trkpt><trkpt lat='0' lon='0.001'/></trkseg><trkseg><trkpt lat='1' lon='1'/></trkseg></trk></gpx>");
        var route = ActivityImport.Read(untimed).Single();
        Expect(route.Points[0].Values[Metric.Power] == 0 && Comparison.Suggest([a, route]) == Alignment.Points && route.Points.Last().Values[Metric.Distance] is > 0.11 and < 0.12, "untimed tracks, zero power and segment breaks");
        var w = new CompareWindow();
        await w.Import([fit, gpx]);
        Expect(w.sources.Count == 2, "multiple file selection");
        w.sources[1].Shift = -2;
        w.panes.Select(0, Metric.Running);
        MainWindow.Render(w, "activities", 1200, 760);
        var details = w.FieldDetails();
        MainWindow.Render(details, "field-details", 920, 510);
        details.Close();
        CheckReportPanes(w);
        w.panes.Select(0, Metric.Gps);
        MainWindow.Render(w, "routes", 1200, 900);
        Expect(w.MapToggle.IsVisible && !w.Map.ShowMap, "map tiles are opt-in");
        if (Environment.GetEnvironmentVariable("WATTSTUDIO_MAP_SCREENSHOT") == "1")
        {
            w.MapToggle.IsChecked = true;
            w.MapToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            MainWindow.Render(w, "routes-loading", 1200, 900);
            for (int n = 0; n < 300 && !w.Map.StreetTilesReady; n++) await Task.Delay(100);
            MainWindow.Render(w, "routes-osm", 1200, 900);
            Expect(w.Map.StreetTilesReady, "load the OpenStreetMap screenshot");
            w.MapToggle.IsChecked = false;
            w.MapToggle.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }
        Expect(double.IsFinite(w.data!.DistanceDelta(1, 0, 240)), "GPS path delta");
        w.sources[0].Hidden = true;
        w.Draw();
        Expect(w.reference == 1 && w.data!.Tracks[0].All(t => t == null) && w.visibility.Visible(w.sources[0].Name, Metric.Gps),
            "sensor visibility filters the map independently of track settings");
        w.sources[0].Hidden = false;
        w.reference = 0;
        w.visibility.SetOverride(w.sources[0].Name, Metric.Gps, false);
        w.UpdateVisibility();
        Expect(w.reference == 1 && w.data!.Tracks[0].All(t => t == null), "hidden routes and reference fallback");
        w.visibility.SetGlobal(Metric.Gps, false);
        w.Draw();
        Expect(w.data!.Tracks.All(t => t.All(p => !p.HasValue)) && !w.MapToggle.IsEnabled && !w.AnalysisButton.IsEnabled,
            "all tracks hidden");
        MainWindow.Render(w, "hidden-routes", 1000, 660);
        w.UpdateVisibility();
        Expect(!w.Choices.Contains(Metric.Gps), "global GPS visibility");
        w.visibility.SetOverride(w.sources[0].Name, Metric.Gps, true);
        w.UpdateVisibility();
        Expect(w.Choices.Contains(Metric.Gps), "show one hidden source");
        w.visibility.Reset();
        w.reference = 0;
        w.panes.Select(0, dev); w.sources[1].Mapping[dev] = Metric.Running; w.Draw();
        Expect(w.data!.Chart.Rows[0][1] == 234, "manual field mapping");
        w.visibility.SetOverride(w.sources[1].Name, Metric.Running, false);
        w.UpdateVisibility();
        Expect(double.IsNaN(w.data!.Chart.Rows[0][1]), "hidden mapped field");
        w.data.Export("TestRides/visible.csv", 0, 1);
        Expect(!File.ReadAllText("TestRides/visible.csv").Contains(w.sources[1].Name), "export visible sources");
        w.visibility.Reset();
        w.Draw();
        w.Graph.Difference = true; w.Refresh();
        MainWindow.Render(w, "developer", 984, 615);
        w.panes.Select(0, Metric.Heart);
        w.Graph.Selection = (10, 60);
        w.panes.Select(0, Metric.Altitude);
        Expect(w.Graph.Bounds == (10, 60), "share selection across fields");
        w.panes.Select(0, Metric.Distance);
        Expect(w.data!.Chart.Rows[100][0] is > .399 and < .401, "distance in kilometres");
        w.panes.Select(0, Metric.Steps);
        Expect(w.data!.Chart.Compare(1, 0, 0, 240).Bias == 1, "step cadence comparison");
        w.Close();
        CheckAnalysis();
        var csv = Path.Combine("TestRides", "native.csv");
        var ride = new Ride(["Trainer"], utc);
        ride.Rows.Add([218]); ride.Rows.Add([0]); ride.Export(csv, 0, 2);
        var native = ActivityImport.Read(csv).Single();
        Expect(native.Timed && native.Points[1].Values[Metric.Power] == 0, "Watt-Studio plus foreign activities");
        var single = new CompareWindow();
        await single.Import([csv]);
        await single.Import([fit, gpx]);
        Expect(single.sources.Count == 3 && single.mode == Alignment.Elapsed, "append non-overlapping recordings");
        single.Show();
        var import = single.Import(["TestRides/events.csv"]);
        for (int i = 0; i < 200 && single.OwnedWindows.Count == 0 && !import.IsCompleted; i++) await Task.Delay(10);
        var viewer = single.OwnedWindows.OfType<EventWindow>().Single();
        MainWindow.Render(viewer, "imported-events", 1080, 580);
        var grid = viewer.FindControl<DataGrid>("EventList");
        Expect(grid is { IsReadOnly: true, ItemsSource: List<EventCsv.Entry> { Count: 4 } },
            "import the exported event list for review");
        viewer.Close();
        await import;
        Expect(single.sources.Count == 3 && single.mode == Alignment.Elapsed, "events leave the comparison in place");
        single.Close();
        var bad = Path.Combine("TestRides", "not-an-activity.fit");
        File.WriteAllText(bad, "Invalid header");
        bool rejected = false;
        try { ActivityImport.Read(bad); } catch (Exception) { rejected = true; }
        Expect(rejected, "malformed input");
    }
}
