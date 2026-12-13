using System.Net;
using System.Net.Sockets;
using static WattStudio.TelemetryMetrics;

namespace WattStudio;

static class TelemetryChecks
{
    static void Verify(bool passed, string name)
    {
        if (!passed) throw new InvalidDataException("Telemetry check failed: " + name);
    }

    public static async Task Run()
    {
#if !WINDOWS
        var cps = Power.UUID(0x1818);
        var plan = Power.Subscriptions([
            new(cps, Power.UUID(0x2a63), 3, false, true, false),
            new(cps, Power.UUID(0x2a66), 5, true, true, false),
            new(cps, Guid.NewGuid(), 7, true, true, true),
            new(cps, Guid.NewGuid(), 8, false, true, true),
            new(Power.UUID(0x180f), Power.UUID(0x2a19), 11, false, false, true),
            new(Power.UUID(0x180f), Power.UUID(0x2a19), 12, false, true, true),
            new(Power.UUID(0x1812), Guid.NewGuid(), 13, false, true, true)
        ]);
        Verify(plan.Select(ch => ch.Handle).SequenceEqual([3, 8, 11, 12]) && !plan[1].Read
            && plan[2].Poll && plan[3].Instance == 2, "BLE helper excludes controls and HID, numbers battery services");
#endif
        var decoder = new GattDecoder(2000);
        TelemetryFrame Packet(int id, params byte[] bytes) => decoder.Decode(Power.UUID(id), bytes);
        var cp = Packet(0x2a63, 3, 0, 200, 0, 110);
        Verify(cp.Values[LeftPower] == 110 && cp.Values[RightPower] == 90 && cp.Values[LeftBalance] == 55
            && cp.Details["Side power"].Contains("Derived"), "CPS reference is left");
        Verify(!Packet(0x2a63, 1, 0, 200, 0, 110).Values.ContainsKey(LeftPower), "unknown balance side");
        Verify(Packet(0x2a63, 0, 0, 0, 0).Values[Metric.Power] == 0, "genuine zero");
        var shortCps = Packet(0x2a63, 32, 0, 23, 0, 0);
        Verify(shortCps.Values.Count == 1 && shortCps.Values[Metric.Power] == 23 && shortCps.Details.ContainsKey("Decode"),
            "truncated optional bytes do not suppress valid pedal watts");
        var hr = Packet(0x2a37, 31, 1, 1, 17, 0, 0, 4, 0, 3);
        Verify(hr.Values[Metric.Heart] == 257 && hr.Values[Contact] == 1 && hr.RrMilliseconds.SequenceEqual([1000d, 750d])
            && hr.Values[RR] == 875, "16-bit heart rate, contact and batched RR");
        Verify(!Packet(0x2a37, 0, 128).Values.ContainsKey(Contact), "unsupported contact");
        var initial = Packet(0x2a5b, 3, 255, 255, 255, 255, 0, 252, 255, 255, 0, 252);
        var wrap = Packet(0x2a5b, 3, 1, 0, 0, 0, 0, 0, 0, 0, 0, 0);
        Verify(!initial.Values.ContainsKey(Speed) && wrap.Values[Speed] == 14.4 && wrap.Values[Metric.Distance] == .004
            && wrap.Values[Metric.Cadence] == 60, "CSC wheel, crank and timer rollover");
        Verify(!Packet(0x2a5b, wrap.Raw).Values.ContainsKey(Metric.Cadence), "ignore duplicate crank event");
        var raw = new GattDecoder(0);
        raw.Decode(Power.UUID(0x2a63), [16, 0, 1, 0, 1, 0, 0, 0, 0, 0]);
        var wheel = raw.Decode(Power.UUID(0x2a63), [16, 0, 1, 0, 2, 0, 0, 0, 0, 8]);
        Verify(wheel.Values[new("Wheel rate", "rpm")] == 60 && !wheel.Values.ContainsKey(Speed), "CPS wheel clock and disabled estimate");
        Verify(Packet(0x2a19, 0).Values[Battery] == 0 && Packet(0x2a19, 255).Values.Count == 0, "battery zero vs invalid");
        var ft = Packet(0x2ad2, 0xfe, 31, 0x10, 14, 0, 0, 181, 0, 180, 0, 232, 3, 0, 8, 0,
            200, 0, 150, 0, 5, 0, 220, 0, 4, 150, 52, 255, 0, 10, 0);
        Verify(ft.Values[Speed] == 36 && ft.Values[Metric.Distance] == 1 && ft.Values[new("Average power", "W")] == 150
            && ft.Values[new("FTMS Power", "W")] == 200 && !ft.Values.ContainsKey(Metric.Power)
            && ft.Values[new("Remaining time", "s")] == 10, "all FTMS bike flags with concurrent CPS");
        Verify(Power.Watts(Power.UUID(0x2ad2), [0x61, 0, 8, 99, 0]) == 99, "one-byte resistance");
        Verify(Packet(0x2ad2, 0x44, 0, 255, 255, 255, 255, 0, 128).Values.Count == 0, "invalid FTMS markers");
        var combo = new GattDecoder(0);
        combo.Decode(Power.UUID(0x2a63), [32, 0, 100, 0, 1, 0, 0, 0]);
        combo.Decode(Power.UUID(0x2a63), [32, 0, 100, 0, 2, 0, 0, 4]);
        var second = combo.Decode(Power.UUID(0x2ad2), [69, 0, 120, 0, 99, 0]);
        Verify(!second.Values.ContainsKey(Metric.Cadence) && second.Values[new("FTMS Cadence", "rpm")] == 60
            && second.Values[new("FTMS Power", "W")] == 99, "FTMS and CPS duplicate cadence");
        var cross = new GattDecoder(0).Decode(Power.UUID(0x2ace), [0x81, 9, 0, 10, 200, 0, 117]);
        Verify(cross.Values[Metric.Power] == 200 && cross.Values[Metric.Heart] == 117, "cross trainer 24-bit flags");
        Verify(Packet(0x2acf, 2, 0, 5, 0, 15, 0, 70, 0).Values[new("Step rate", "spm")] == 70, "step climber");
        Verify(Packet(0x2ad0, 2, 0, 5, 0, 70, 0).Values[new("Step rate", "spm")] == 70, "stair climber");
        Verify(Packet(0x2ad1, 0, 0, 60, 42, 0).Values[new("Stroke rate", "spm")] == 30, "rower");
        Verify(Packet(0x2a29, "Test"u8.ToArray()).Details["Manufacturer"] == "Test", "device metadata");
        var opaque = decoder.Decode(Guid.NewGuid(), [0, 1, 2]);
        Verify(opaque.Values.Count == 0 && opaque.Raw.Length == 3, "vendor data stays opaque");
        CheckAnt();

        var gps = Packet(0x2a67, 0x8c, 0, 0x80, 0x96, 0x98, 0, 0x80, 0x69, 0x67, 255, 0x9c, 255, 255);
        Verify(gps.Position is { Lat: 1, Lon: -1 } && gps.Values[Metric.Altitude] == -1, "signed GPS and elevation");
        Verify(Packet(0x2a6e, 0x38, 255).Values[Temperature] == -2, "negative temperature");
        var run = new GattDecoder(0).Decode(Power.UUID(0x2a53), [7, 0, 3, 170, 121, 0, 0x10, 0x27, 0, 0]);
        Verify(run.Values[Metric.Steps] == 170 && run.Values[Metric.Distance] == 1, "RSC cadence and distance");
        Verify(Packet(0x2acd, 1, 16, 0, 0, 0x4a, 1).Values[Metric.Running] == 330, "treadmill running power");
        await MultiService();
    }

    static void CheckAnt()
    {
        var ant = new AntTelemetry(2000);
        TelemetryFrame Packet(int type, params byte[] page)
        {
            var reading = AntReading.Decode(0x4e, [0, .. page, 0x80, 1, 0, (byte)type, 5]);
            return ant.Decode(reading ?? throw new Exception("ANT+ frame"), page);
        }
        var bike = Packet(11, 16, 1, 128 + 55, 90, 0, 0, 200, 0);
        Verify(bike.Values[RightPower] == 110 && bike.Values[LeftPower] == 90 && bike.Values[Metric.Cadence] == 90,
            "ANT+ reference is right");
        Verify(Packet(11, 19, 0, 188, 196, 50, 254, 255, 255).Values[new("Pedal smoothness", "%")] == 25,
            "ANT+ combined smoothness");
        Packet(120, 0, 0, 0, 0, 0, 254, 255, 100);
        var heart = Packet(120, 7, 94, 128, 0x23, 0, 2, 0, 110);
        Verify(heart.Values[Metric.Heart] == 110 && heart.Values[Battery] == 94 && heart.Values[RR] == 1000,
            "ANT+ heart rate, battery and timing wrap");
        Packet(121, 0, 0, 0, 0, 0, 0, 0, 0);
        var sensor = Packet(121, 0, 4, 1, 0, 0, 4, 2, 0);
        Verify(sensor.Values[Speed] == 14.4 && sensor.Values[Metric.Cadence] == 60, "ANT+ dual sensor");
        Packet(17, 16, 25, 252, 255, 0, 0, 255, 4);
        var fe = Packet(17, 16, 25, 0, 1, 0x10, 0x27, 150, 4);
        Verify(fe.Values[Speed] == 36 && fe.Values[Metric.Distance] == .257 && fe.Values[Metric.Heart] == 150,
            "ANT+ FE-C distance wrap and speed");
    }

    static async Task MultiService()
    {
        using var timeout = new CancellationTokenSource(6000);
        var ct = timeout.Token;
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var src = new Source("Test", "127.0.0.1", ((IPEndPoint)listener.LocalEndpoint).Port);
        var seen = new Dictionary<Metric, double>();
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var task = Power.DirCon(src, frame =>
        {
            foreach (var (k, v) in frame.Values) seen[k] = v;
            if (seen.Count >= 3) ready.TrySetResult();
        }, _ => { }, ct);
        using var socket = await listener.AcceptTcpClientAsync(ct);
        var stream = socket.GetStream();
        async Task Reply(byte op, byte[] request, byte[] result)
        {
            byte[] header = new byte[6];
            await stream.ReadExactlyAsync(header, ct);
            byte[] payload = new byte[header[5]];
            await stream.ReadExactlyAsync(payload, ct);
            Verify(header[1] == op && payload.SequenceEqual(request), "DirCon multi-service request");
            byte[] reply = [1, op, header[2], 0, 0, (byte)result.Length, .. result];
            await stream.WriteAsync(reply, ct);
        }
        byte[] Id(int value) => Power.UUID(value).ToByteArray(true);
        byte[] first = Id(0x1818), second = Id(0x180d), last = Id(0x180f),
            power = Id(0x2a63), heart = Id(0x2a37), battery = Id(0x2a19);
        await Reply(1, [], [.. first, .. second, .. last]);
        await Reply(2, first, [.. first, .. power, 4, .. Id(0x2a66), 6]);
        await Reply(5, [.. power, 1], power);
        byte[] interleaved = [1, 6, 0, 0, 0, 20, .. power, 0, 0, 233, 0];
        await stream.WriteAsync(interleaved, ct);
        await Reply(2, second, [.. second, .. heart, 4]);
        await Reply(5, [.. heart, 1], heart);
        await Reply(2, last, [.. last, .. battery, 1]);
        await Reply(3, battery, [.. battery, 83]);
        byte[] notification = [1, 6, 0, 0, 0, 18, .. heart, 0, 141];
        await stream.WriteAsync(notification, ct);
        await ready.Task.WaitAsync(ct);
        Verify(seen[Metric.Power] == 233 && seen[Metric.Heart] == 141 && seen[Battery] == 83, "interleaved DirCon");
        timeout.Cancel();
        try { await task; } catch (OperationCanceledException) { }
    }
}
