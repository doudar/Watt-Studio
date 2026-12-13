namespace WattStudio;
partial class MainWindow
{
    static async Task CheckRadioSwitch()
    {
        var a = new Radio("old", "Bluetooth A", 0, true);
        var b = new Radio("new", "Bluetooth B", 31, false);
        foreach (string scenario in new[] { "cancel", "reject", "accept", "error" })
        {
            string current = a.Id;
            List<string> commands = [];
            Radio[] Inventory() => [a with { Started = current == a.Id }, b with { Started = current == b.Id, Problem = current == b.Id ? 0 : 31 }];
            Task Change(string action, string id)
            {
                commands.Add(action + " " + id);
                if (action == "/disable-device") current = "";
                else if (scenario == "error" && id == b.Id) throw new IOException("Simulated device error");
                else current = id;
                return Task.CompletedTask;
            }
            try
            {
                bool accepted = await SwitchRadio.Execute(a.Id, b.Id, (_, _) => Task.FromResult(scenario != "cancel"), _ => Task.FromResult(scenario == "accept"), Inventory, Change);
                Verify(accepted == (scenario == "accept") && scenario != "error", "radio confirmation");
            }
            catch (IOException ex) when (scenario == "error" && ex.Message == "Simulated device error") { }
            Verify(current == (scenario == "accept" ? b.Id : a.Id), "radio restored on " + scenario);
            if (scenario == "cancel") Verify(commands.Count == 0, "no switch before consent");
        }
    }
    static void CheckAnt()
    {
        var frames = new AntFrames();
        List<AntReading> decoded = [];
        var decoder = new AntDecoder();
        void Read(byte id, byte[] data) { if (decoder.Decode(id, data) is AntReading a) decoded.Add(a); }
        byte[] standard = [0, 16, 5, 255, 90, 0, 0, 0x2c, 1, 0x80, 0x34, 0x12, 11, 5];
        var bytes = AntFrames.Packet(0x4e, standard);
        var bad = bytes.ToArray(); bad[^1] ^= 1;
        frames.Feed([0, 0x12, .. bad, .. bytes[..6]], Read);
        Verify(decoded.Count == 0, "ignore bad checksum and partial ANT messages");
        frames.Feed([.. bytes[6..], .. bytes], Read);
        Verify(decoded.Count == 2 && decoded[0] == new AntReading(11, 4660, 300), "ANT+ standard power");
        Read(0x4e, [0, 25, 1, 85, 0, 0, 0xc8, 0x31, 0, 0x80, 0x34, 0x12, 17, 5]);
        Verify(decoded[^1] == new AntReading(17, 4660, 456), "FE-C 12-bit power and device type");
        Read(0x4e, [0, 25, 1, 85, 0, 0, 255, 15, 0, 0x80, 0x34, 0x12, 17, 5]);
        Verify(decoded[^1].Watts == null, "FE-C unavailable");
        Read(0x4e, [0, 18, 255, 1, 60, 0, 252, 0, 254, 0x80, 5, 0, 11, 5]);
        Read(0x4e, [0, 18, 6, 1, 60, 0, 2, 0, 1, 0x80, 6, 0, 11, 5]);
        Verify(decoded[^1].Watts == null, "separate ANT+ counters");
        byte[] crank = [0, 18, 0, 2, 60, 0, 4, 0, 2, 0x80, 5, 0, 11, 5];
        Read(0x4e, crank);
        Verify(decoded[^1].Watts == 201, "ANT+ torque rollover");
        Read(0x4e, crank);
        Verify(decoded[^1].Watts == null, "ignore duplicate crank event");
    }
    async Task CheckHardware()
    {
        var seen = new TaskCompletionSource<AntReading>(TaskCreationOptions.RunContinuationsAsynchronously);
        string status = "";
        using var watch = AntHub.Subscribe(s => { if (s.Watts.HasValue) seen.TrySetResult(s); }, (s, _) => status = s);
        if (await Task.WhenAny(seen.Task, Task.Delay(7000)) != seen.Task)
        {
            File.WriteAllText("ANT-test.txt", status + " (no watts during test)");
            return;
        }
        var sensor = await seen.Task;
        using var meter = new Meter(new Source($"Power #{sensor.Number}", AntId: sensor.Number, AntType: sensor.Type));
        using var session = new Recorder();
        session.Begin([meter], folder);
        meter.Start(session.Receive);
        await Task.Delay(6000);
        session.Flush(true);
        var saved = Ride.Open(session.PathName!);
        var result = saved.Compare(0, 0, 0, saved.Rows.Count);
        File.WriteAllText("ANT-test.txt", $"{status} / {saved.Names[0]} / {result.Count} seconds with readings, average {result.Average:0.0} W");
        Verify(saved.Names[0].EndsWith(" [ANT+]"), "ANT+ file label");
        LoadRide(session.PathName!);
        Render(this, "ant-review");
    }
}
