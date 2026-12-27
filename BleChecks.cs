namespace WattStudio;

partial class MainWindow
{
    void CheckBleDiagnostics()
    {
        var start = DateTimeOffset.UtcNow;
        using var pedals = new Meter(new("Road pedals", Address: 0xBD2233445599, Rssi: -63, AdvertisedAt: start));
        using var strap = new Meter(new("Heart strap", Address: 222));
        var decoder = new GattDecoder(0);
        var power = Power.UUID(0x2a63);
        var watts = decoder.Decode(power, [0, 0, 220, 0]);
        var zero = decoder.Decode(power, [0, 0, 0, 0]);
        var heart = decoder.Decode(Power.UUID(0x2a37), [0, 145]);
        var tracker = new BleTracker(0, pedals);
        BleReport At(double time) => tracker.Report(start, time, false);
        tracker.Link(0, BleLink.Failed, 1);
        tracker.Link(0, BleLink.Ready, 3);
        tracker.Link(0, BleLink.Ready, 4);
        Verify(At(10) is { Gaps: 0, Failures: 1, Disconnects: 0, Samples: 0, Events.Length: 2 },
            "failed setup and duplicate readiness are not link losses or power gaps");
        tracker.Receive(0, "BLE", watts, 10);
        tracker.Receive(0, "BLE", zero, 12);
        tracker.Receive(0, "BLE", decoder.Decode(power, [1, 0, 120, 0]), 13);
        Verify(At(15.99) is { Samples: 3, Zeros: 1, DecodeErrors: 1, Gaps: 0 }, "valid watts survive a truncated optional block");
        tracker.Receive(1, "BLE", heart, 14);
        tracker.Receive(0, "BLE", decoder.Decode(Power.UUID(0x2a19), [7]), 15);
        var silent = At(16);
        Verify(silent is { Gaps: 1, Longest: 3, Disconnects: 0 } && silent.Finding.Contains("Other data")
            && silent.Finding.Contains("sensor 2") && silent.NextTest.Contains("15%"), "battery traffic and peer readings during a gap");
        tracker.Receive(0, "BLE", watts, 17);
        Verify(At(17) is { Gaps: 1, Longest: 4 }, "closing a live power gap counts it once");
        tracker.Receive(0, "BLE", decoder.Decode(power, [0]), 18);
        tracker.Receive(0, "BLE", watts, 20);
        Verify(At(20).Finding.Contains("unreadable"), "malformed mandatory power prefix explains a gap");
        tracker.Link(0, BleLink.Disconnected, 21);
        tracker.Link(1, BleLink.Disconnected, 21.1);
        tracker.Link(0, BleLink.Failed, 22);
        tracker.Link(0, BleLink.Ready, 26);
        tracker.Receive(0, "BLE", watts, 27);
        Verify(At(27) is { Gaps: 3, Longest: 7, Disconnects: 1, Failures: 2 } &&
            At(27).Finding.Contains("also disconnected") && At(27).Text().Contains("Reconnected"), "overlapping BLE losses and retry");
        tracker.Link(0, BleLink.Overflow, 29);
        Verify(At(31).Finding.Contains("browser"), "browser buffer loss is explicit");
        for (int t = 32; t < 300; t++) tracker.Link(0, BleLink.Failed, t);
        Verify(At(300) is { Events.Length: <= 251, Omitted: > 0, Failures: 270 }, "bounded log keeps aggregate counts");

        tracker = new BleTracker(0, pedals);
        tracker.Link(0, BleLink.Ready, 0);
        // The pedal reports a 16-bit cumulative crank counter. Advance through
        // rollover while power packets are missing, then send unavailable watts.
        tracker.Receive(0, "BLE", decoder.Decode(power, [32, 0, 200, 0, 253, 255, 0, 0]), 1);
        tracker.Receive(0, "BLE", decoder.Decode(power, [32, 0, 0, 0, 254, 255, 0, 4]), 2);
        Verify(At(2).Finding.Contains("positive cadence") && At(2).Gaps == 0, "zero under cadence is not radio silence");
        tracker.Receive(0, "BLE", decoder.Decode(power, [32, 0, 200, 0, 3, 0, 0, 24]), 7);
        Verify(At(7).Finding.Contains("advanced by 5"), "pedal rotation evidence across a counter rollover");
        tracker.Receive(0, "BLE", decoder.Decode(power, [0, 0, 255, 127]), 8);
        Verify(At(11).Finding.Contains("unavailable watts"), "invalid power value differs from a lost packet");
        tracker.Receive(0, "BLE", watts, 12);
        tracker.Link(0, BleLink.Interrupted, 13);
        tracker.Link(1, BleLink.Disconnected, 13.1);
        Verify(At(16).Disconnects == 0 && At(16).Finding.Contains("without a confirmed"), "connection errors do not imply a confirmed disconnect");
        tracker.Link(0, BleLink.Ready, 17);
        tracker.Receive(0, "BLE", watts, 18);
        tracker.Link(0, BleLink.Disconnected, 19);
        tracker.Link(1, BleLink.Disconnected, 60);
        Verify(!At(61).Finding.Contains("also disconnected"), "distant losses in one gap do not imply simultaneous loss");

        using var capture = new Recorder();
        capture.Begin([pedals, strap]);
        capture.Receive(pedals, decoder.Decode(Power.UUID(0x2a19), [72]));
        capture.Receive(pedals, new TelemetryFrame { Details = { ["Serial number"] = "TestPrivateId" } });
        capture.Link(pedals, BleLink.Failed);
        pedals.Connected = strap.Connected = true;
        capture.Begin([pedals, strap], folder, history: 18);
        long at = System.Diagnostics.Stopwatch.GetTimestamp();
        capture.ReceiveAt(pedals, zero, 17000, at);
        capture.ReceiveAt(pedals, watts, 16000, at);
        capture.Link(pedals, BleLink.Disconnected, 15000, at);
        capture.ReceiveAt(strap, heart, 13000, at);
        capture.Link(pedals, BleLink.Ready, 11000, at);
        capture.ReceiveAt(pedals, watts, 10000, at);
        capture.ReceiveAt(strap, heart, 5000, at);
        capture.Flush(true);
        var report = capture.Diagnostics(0);
        Verify(report is { Gaps: 2, Disconnects: 1, Failures: 0, Finished: true, Longest: >= 10 and < 11 }
            && report.Finding.Contains("sensor 2") && report.Battery.Contains("72%") && report.Scan.Contains("Scan only"),
            "preview reset, carried battery, aged arrivals and trailing gap");
        capture.Link(pedals, BleLink.Disconnected);
        capture.Receive(pedals, watts);
        string path = Path.Combine(folder, "Diagnostics", Path.GetFileNameWithoutExtension(capture.PathName) + ".txt");
        string saved = File.ReadAllText(path);
        Verify(capture.Diagnostics(0).Text() == report.Text() && saved.Contains(report.Text()) && saved.Contains("Sensor 2")
            && !saved.Contains(pedals.Source.Name) && !saved.Contains(pedals.Source.Key) && !saved.Contains("TestPrivateId"),
            "final report is frozen and contains no names, serials or device keys");
        var window = new BleWindow(capture, 0);
        Render(window, "ble-diagnostics", 760, 630);
        Render(window, "ble-narrow", 515, 380);
        window.Close();
    }
}
