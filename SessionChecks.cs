using System.Net.Http;

namespace WattStudio;

sealed partial class TrackView
{
    internal bool HasStreetTiles => tiles.Values.Any(tile => tile != null);
    internal bool StreetTilesReady => tiles.Count > 0 && fetching.Count == 0 && tiles.Values.All(tile => tile != null);
}

partial class MainWindow
{
    sealed class MockTiles : HttpMessageHandler
    {
        public int Calls;
        public bool Fail;
        public bool Viewport;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Interlocked.Increment(ref Calls);
            if (Fail) throw new HttpRequestException("Offline");
            Verify((Viewport || request.RequestUri?.AbsoluteUri == "https://tile.openstreetmap.org/2/1/1.png") &&
                request.Headers.UserAgent.ToString().Contains("Watt-Studio"), "map attribution request");
            var response = new HttpResponseMessage { Content = new ByteArrayContent(File.ReadAllBytes("picker.png")) };
            response.Headers.CacheControl = new() { MaxAge = TimeSpan.FromDays(7) };
            return Task.FromResult(response);
        }
    }
    async Task CheckSessions()
    {
        var rules = new FieldVisibility();
        rules.SetGlobal(Metric.Heart, false);
        rules.SetOverride("strap", Metric.Heart, true);
        rules.SetOverride("strap", Metric.Power, false);
        rules.Save("visibility.json");
        rules.Reset(); rules.Load("visibility.json");
        Verify(!rules.Visible("a", Metric.Heart) && rules.Visible("strap", Metric.Heart) &&
            !rules.Visible("strap", Metric.Power) && rules.Visible("a", Metric.Power), "field priority + roundtrip");
        rules.SetOverride("strap", Metric.Heart, null);
        Verify(!rules.Visible("strap", Metric.Heart), "inherit field selection");

        using var a = new Meter(new("Device", "a"));
        using var b = new Meter(new("Device", "b"));
        using var capture = new Recorder();
        capture.Begin([a, b], folder, 2);
        capture.Flush();
        var frame = new TelemetryFrame
        {
            Channel = "Heart",
            Raw = [0x10, 0x90],
            Position = new(42.1, -90.2, 0),
            Values = { [Metric.Heart] = 144, [TelemetryMetrics.Battery] = 0 },
            Details = { ["Make"] = "Test" }
        };
        frame.Intervals([400, 420]);
        capture.Receive(a, frame);
        var other = new TelemetryFrame { Values = { [Metric.Heart] = 146 } };
        other.Intervals([440]);
        capture.Receive(a, other);
        capture.Receive(b, 0);
        capture.Flush(true);
        var ride = Ride.Open(capture.PathName!);
        Verify(ride.Names[0] != ride.Names[1] && ride.Has(0, Metric.Heart) && !ride.Has(1, Metric.Heart), "identical names and late channels");
        Verify(!ride.Has(0, Metric.Power) && double.IsNaN(ride.Rows[2][0]) && ride.Rows[2][1] == 0, "no fabricated power");
        Verify(ride.For(Metric.Heart).Rows[2][0] == 145 && double.IsNaN(ride.For(Metric.Heart).Rows[0][0]), "hidden fields saved, padded with gaps");
        Verify(ride.For(TelemetryMetrics.RR).Rows[2][0] == 420 && ride.For(TelemetryMetrics.Battery).Rows[2][0] == 0, "weighted RR and zero battery");
        Verify(ride.Info(0)["Make"] == "Test" && a.Info["Raw · Heart"] == "1090" && a.Latest[Metric.Heart].Count == 2, "sensor diagnostics");
        var imports = ActivityImport.Read(capture.PathName!);
        Verify(imports[0].Points[2].Position == frame.Position && imports[0].Metrics.Contains(Metric.Gps), "session to GPS");
        ride.ExportAll("all.csv", 2, 3);
        Verify(File.ReadLines("all.csv").First().Contains("Heart rate") && File.ReadLines("all.csv").Count() == 2, "full export");
        var packets = Path.Combine(folder, "Raw", "Packets " + Path.GetFileName(capture.PathName!));
        Verify(File.ReadAllText(packets).Contains("1090,400 420"), "raw payload and ordered RR");
        var center = TrackView.Project(new(0, 0, 0), 0);
        Verify(center == new Point(.5, .5) && Math.Abs(TrackView.Project(new(0, -179, 0), 179).X - 1) < .01, "map origin and date line");
        var handler = new MockTiles();
        using var http = new HttpClient(handler);
        var cache = new TileCache(http, Path.Combine(folder, Guid.NewGuid().ToString()));
        var key = new Tile(2, 1, 1);
        Verify(await cache.Get(key, default) != null, "map tile decode");
        handler.Fail = true;
        Verify(await cache.Get(key, default) != null && handler.Calls == 1, "cache hit offline");
        Verify(await cache.Get(new(2, 1, 0), default) == null, "offline map fallback");
        handler.Fail = false;
        handler.Viewport = true;
        int initial = handler.Calls;
        var map = new TrackView { Provider = cache };
        var host = new Window { Content = map };
        map.Show(Comparison.Build(imports, Metric.Gps, Alignment.Clock, 0), 0, 3);
        Render(host, "map-off", 480, 320);
        await Task.Delay(320);
        Verify(handler.Calls == initial, "default offline mode");
        map.ShowMap = true;
        Render(host, "map-layer", 480, 320);
        for (int n = 0; n < 50 && !map.HasStreetTiles; n++) await Task.Delay(40);
        Verify(map.HasStreetTiles && handler.Calls > initial && handler.Calls - initial < 20, "only visible map tiles requested");
        map.ShowMap = false;
        Render(host, "map-off", 480, 320);
        Verify(!map.HasStreetTiles, "layer toggle clears tiles");
        host.Close();
    }
}
