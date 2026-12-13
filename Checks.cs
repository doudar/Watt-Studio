using System.Windows.Media.Imaging;
using System.Net.Sockets;
using System.Net;
namespace WattStudio;
partial class MainWindow
{
    static void Verify(bool ok, string name)
    {
        if (!ok) throw new Exception("Check failed: " + name);
    }
    internal static void Render(Window w, string name, int width = 1180, int height = 748)
    {
        var content = (FrameworkElement)w.Content;
        content.Measure(new Size(width, height));
        content.Arrange(new Rect(0, 0, width, height));
        content.UpdateLayout();
        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        var backdrop = new DrawingVisual();
        using (var dc = backdrop.RenderOpen()) dc.DrawRectangle(w.Background, null, new Rect(0, 0, width, height));
        bitmap.Render(backdrop);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(name + ".png");
        encoder.Save(stream);
    }

    static async Task Loopback(int profile, int expected)
    {
        using var timeout = new CancellationTokenSource(6000);
        var ct = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var source = new Source("Fixture", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        var sample = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var connect = Power.DirCon(source, frame => { if (frame.Values.TryGetValue(Metric.Power, out var watts)) sample.TrySetResult((int)watts); }, _ => { }, ct);
        using var conn = await listener.AcceptTcpClientAsync(ct);
        var stream = conn.GetStream();
        var svc = Convert.FromHexString(profile == 0 ? "0000181800001000800000805F9B34FB" : "0000182600001000800000805F9B34FB");
        var chr = Convert.FromHexString(profile == 0 ? "00002A6300001000800000805F9B34FB" : "00002AD200001000800000805F9B34FB");
        foreach (byte op in new byte[] { 1, 2, 5 })
        {
            byte[] h = new byte[6]; await stream.ReadExactlyAsync(h, ct);
            byte[] body = new byte[h[5]]; await stream.ReadExactlyAsync(body, ct);
            byte[] wanted = op == 1 ? [] : op == 2 ? svc : [.. chr, 1];
            Verify(h[0] == 1 && h[1] == op && h[4] == 0 && body.SequenceEqual(wanted), "DirCon request " + op);
            byte[] payload = op == 1 ? svc : op == 2 ? [.. svc, .. chr, 4] : chr;
            byte[] answer = [1, op, h[2], 0, 0, (byte)payload.Length, .. payload];
            await stream.WriteAsync(answer.AsMemory(0, 3), ct);
            await Task.Delay(15, ct);
            await stream.WriteAsync(answer.AsMemory(3), ct);
        }
        byte[] data = profile == 0 ? [0, 0, 42, 1] : [0x64, 0, 0, 0, 176, 0, 95, 0, 225, 0];
        byte[] packet = [1, 6, 0, 0, 0, (byte)(16 + data.Length), .. chr, .. data];
        await stream.WriteAsync(packet, ct);
        await Task.WhenAny(connect, sample.Task).WaitAsync(ct);
        if (connect.IsFaulted) await connect;
        Verify(await sample.Task.WaitAsync(ct) == expected, "DirCon sample");
        timeout.Cancel();
        try { await connect; } catch (OperationCanceledException) { }
    }
    internal async Task Check()
    {
        timer.Stop();
        folder = Path.GetFullPath("TestRides");
        Render(this, "welcome");
        const string fullName = "Wattage Analysis & Trainer Testing Studio";
        string header = new System.Windows.Documents.TextRange(Expansion.ContentStart, Expansion.ContentEnd).Text;
        Verify(Title.Contains(fullName) && header == fullName, "WATTS title and header: " + header);
        DemoClick(this, new());
        Verify(n == 3 && Graph.Data.Rows.Count >= 180, "demo");
        Render(this, "demo");
        Render(this, "dashboard", 1440, 960);
        CheckUi();
        Graph.Difference = true; Graph.Reference = 1; Graph.Selection = (40, 100);
        Graph.Smoothing = 3; Refresh();
        Render(this, "comparison", 966, 606);
        RecordClick(this, new());
        await Task.Delay(1150);
        Tick();
        Stop();
        Verify(review && file != null && File.Exists(file), "autosave");
        LoadRide(file!);
        Verify(n == 3 && Graph.Data.Rows.Count >= 2, "reopen");
        if (Environment.GetEnvironmentVariable("WATTSTUDIO_TEST_RIDE") is string previous)
        {
            LoadRide(previous);
            Verify(review && opened && Graph.Data.Rows.Count != 0, "open previous release recording");
            Graph.Data.Export("roundtrip.csv", 0, Graph.Data.Rows.Count);
            Verify(File.ReadAllLines(previous).SequenceEqual(File.ReadAllLines("roundtrip.csv")), "round-trip previous ride");
        }
        var a = new Meter(new("Pedals, left", "localhost"));
        var b = new Meter(new("Crank", "other"));
        using var rec = new Recorder();
        rec.Begin([a, b], folder);
        rec.Receive(a, 80); rec.Receive(b, 110); rec.Receive(a, 120);
        rec.Flush(true);
        var test = Ride.Open(rec.PathName!);
        Verify(test.Names[0] == a.Source.Label && test.Rows[0][0] == 100, "per second average and CSV escaping");
        test.Rows.Add([double.NaN, 450]);
        test.Rows.Add([0, 0]); test.Rows.Add([120, 110]);
        var stats = test.Compare(1, 0, 0, 4);
        Verify(stats.Count == 4 && stats.Matched == 3 && stats.Bias == 0 && Math.Abs(stats.Mae - 20.0 / 3) < .001, "paired differences");
        test.Export("range.csv", 1, 4);
        var imported = Ride.Open("range.csv");
        Verify(imported.Rows.Count == 3 && double.IsNaN(imported.Rows[0][0]) && imported.Rows[1][0] == 0, "missing vs zero");
        var cp = Power.Profiles[0].Measurement; var ft = Power.Profiles[1].Measurement;
        Verify(Power.Watts(cp, [1, 0, 255, 255, 13]) == -1 && Power.Watts(cp, [0, 0, 1]) == null, "signed cycling power");
        Verify(Power.Watts(ft, [65, 0, 7, 1]) == 263 && Power.Watts(ft, [64, 0, 0, 0]) == null
            && Power.Watts(ft, [0x7e, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 10, 1]) == 266, "FTMS flags");
        await Task.WhenAll(Loopback(0, 298), Loopback(1, 225));
        var picker = new Picker([]);
        picker.AntFound(new(11, 12345, 212));
        picker.AntFound(new(17, 12345, 215));
        Render(picker, "picker", 559, 616);
        Verify(picker.Nearby.Items.Count == 2, "show independent ANT profiles");
        Render(new Receivers(false), "receivers", 545, 480);
        await CompareWindow.CheckImports();
        CheckAnt();
        await TelemetryChecks.Run();
        await CheckSessions();
        await CheckRadioSwitch();
        if (Environment.GetEnvironmentVariable("WATTSTUDIO_ANT_TEST") == "1") await CheckHardware();
        if (Environment.GetEnvironmentVariable("WATTSTUDIO_SCAN_TEST") == "1")
        {
            using var scan = new Discovery();
            int count = 0;
            string? issue = null;
            scan.Start((s, ok) => { if (ok) Interlocked.Increment(ref count); }, msg => issue = msg);
            await Task.Delay(5000);
            File.WriteAllText("scan-test.txt", issue ?? (count == 0 ? "Scan ran without detected power advertisements" : "Received meter advertisements"));
        }
    }
}
