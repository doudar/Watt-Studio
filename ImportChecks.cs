using Fit = Dynastream.Fit;
using System.Xml.Linq;
namespace WattStudio;

public partial class CompareWindow
{
    static void Expect(bool condition, string message)
    {
        if (!condition) throw new Exception("Activity test failed: " + message);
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
            for (int i = 0; i < 240; i++)
            {
                double t = i / 239.0 * 2 * Math.PI;
                double lat = 46 + .003 * Math.Sin(t) + .0009 * Math.Sin(t * 3);
                double lon = 7 + .007 * Math.Cos(t) + .001 * Math.Cos(t * 4);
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
        w.Choose(Metric.Running);
        MainWindow.Render(w, "activities", 1200, 760);
        var details = w.FieldDetails();
        MainWindow.Render(details, "field-details", 920, 510);
        details.Close();
        w.Choose(Metric.Gps);
        MainWindow.Render(w, "routes", 1200, 760);
        Expect(w.MapToggle.IsVisible && !w.Map.ShowMap, "map tiles are opt-in");
        Expect(double.IsFinite(w.data!.DistanceDelta(1, 0, 240)), "GPS path delta");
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
        w.Choose(dev); w.sources[1].Mapping[dev] = Metric.Running; w.Draw();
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
        w.Choose(Metric.Heart);
        w.Graph.Selection = (10, 60);
        w.Choose(Metric.Altitude);
        Expect(w.Graph.Bounds == (10, 60), "share selection across fields");
        w.Choose(Metric.Distance);
        Expect(w.data!.Chart.Rows[100][0] is > .399 and < .401, "distance in kilometres");
        w.Choose(Metric.Steps);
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
        single.Close();
        var bad = Path.Combine("TestRides", "not-an-activity.fit");
        File.WriteAllText(bad, "Invalid header");
        bool rejected = false;
        try { ActivityImport.Read(bad); } catch (Exception) { rejected = true; }
        Expect(rejected, "malformed input");
    }
}
