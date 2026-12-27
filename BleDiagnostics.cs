using System.Text;

namespace WattStudio;

enum BleLink { Ready, Disconnected, Failed, Interrupted, Overflow }

sealed record BleEvent(double Time, string Description)
{
    public string Elapsed => $"{Theme.Time((int)Time)}.{(int)(Time * 10) % 10}";
}

// Use timestamps, observations and sensor numbers in the shareable log.
// Never copy device names, addresses, exception messages or raw packets into it.
sealed record BleReport(int Sensor, DateTimeOffset Start, double Duration, bool Finished,
    int Samples, int Zeros, double Hz, double? Age, double Longest, int Gaps, int Disconnects,
    int Failures, int DecodeErrors, string Status, string Battery, string Scan,
    string Finding, string NextTest, BleEvent[] Events, int Omitted)
{
    public string Stream => Samples == 0 ? "No power samples" :
        $"Power samples {Samples:N0}   ·   {Zeros:N0} at 0 W" + (Samples < 2 ? "" : $"   ·   {Hz:0.00} Hz average");
    public string Last => Age == null ? "—" : $"{Age:0.0} s";
    public string Gap => Longest < BleTracker.Threshold ? "—" : $"{Longest:0.0} s";
    public const string Rule = "A gap is 3 s or more between power readings or since the last one. A reported 0 W counts as data.";
    public const string Limits = "These observations cannot prove radio interference or a pedal fault.";

    public string Text()
    {
        var text = new StringBuilder();
        text.AppendLine($"Watt-Studio BLE diagnostics  /  Sensor {Sensor}  /  {(OperatingSystem.IsBrowser() ? "Browser" : "Desktop")}");
        text.AppendLine($"Start {Ride.Stamp(Start)}   ·   {Duration:0.0} s   ·   {(Finished ? "Final" : "Live snapshot")}");
        text.AppendLine($"{Status}   ·   Disconnects {Disconnects}   ·   Setup failures {Failures}");
        text.AppendLine($"{Stream}   ·   Decode errors {DecodeErrors}");
        text.AppendLine($"Power gaps {Gaps}   ·   Longest {Gap}   ·   Last sample age {Last}");
        text.AppendLine(Battery);
        if (Scan.Length > 0) text.AppendLine(Scan);
        text.AppendLine().AppendLine(Finding).AppendLine(NextTest);
        text.AppendLine(Rule).AppendLine(Limits);
        text.AppendLine().AppendLine("Elapsed time   /   Oldest first");
        if (Omitted > 0) text.AppendLine($"{Omitted} earlier events omitted.");
        foreach (var e in Events) text.AppendLine($"{e.Elapsed}   {e.Description}");
        return text.ToString();
    }
}

// Recorder owns one tracker per BLE sensor. Work from packet arrival times,
// before one-second averaging, and keep a bounded history even in live preview.
sealed class BleTracker
{
    public const double Threshold = 3;
    const int Limit = 250;
    readonly int index;
    public int SensorIndex => index;
    readonly Queue<BleEvent> events = new();
    readonly Dictionary<Metric, (double level, double at)> batteries = [];
    readonly string scan = "";
    int samples, zeros, gaps, disconnects, failures, decodeErrors, omitted;
    double first, last, longest;
    bool ready, hadLink, interrupted, overflow, malformed, unavailable, zeroWithCadence;
    double? disconnectedAt, otherDataAt;
    (double time, int sensor)? peerLoss, peerData, otherPower;
    static readonly Metric Cranks = new("Crank revolutions", "rev");
    (string channel, int count)? crank;
    string finding = "", advice = "";

    public BleTracker(int index, Meter meter)
    {
        this.index = index;
        foreach (var (metric, reading) in meter.Latest)
            if (Battery(metric)) batteries[metric] = (reading.Value, -reading.Age);
#if !BROWSER
        if (meter.Source.Rssi is short dbm && meter.Source.AdvertisedAt is DateTimeOffset at)
            scan = $"Scan only   {dbm} dBm at {at.UtcDateTime:HH:mm:ss} UTC   ·   No live signal strength";
#endif
        if (meter.Connected) Link(index, BleLink.Ready, 0);
    }

    static bool Battery(Metric m) => m.Unit == "%" && m.Name.StartsWith("Battery", StringComparison.Ordinal);
    void Add(double time, string message)
    {
        if (events.Count == Limit) { events.Dequeue(); omitted++; }
        events.Enqueue(new(time, message));
    }

    public void Link(int sensor, BleLink state, double time)
    {
        if (sensor != index)
        {
            if (state == BleLink.Disconnected && samples > 0 && time >= last &&
                (disconnectedAt == null || time - disconnectedAt <= 2)) peerLoss = (time, sensor);
            return;
        }
        switch (state)
        {
            case BleLink.Ready:
                if (ready) return;
                Add(time, hadLink ? "Reconnected" : "Connected");
                if (!hadLink && failures > 0)
                {
                    finding = "Connected after a failed setup attempt.";
                    advice = "If this happens again, check for another app using the sensor.";
                }
                ready = hadLink = true;
                return;
            case BleLink.Overflow:
                overflow = true;
                finding = "The browser dropped queued packets.";
                advice = "Repeat with the tab visible and the screen awake. Compare with the desktop app.";
                break;
            case BleLink.Failed:
                failures++;
                finding = "Bluetooth setup failed.";
                advice = "Wake the sensor, close other apps using it and try connecting again.";
                break;
            case BleLink.Disconnected:
                disconnects++;
                disconnectedAt = time;
                finding = "Disconnected from Bluetooth.";
                advice = LinkTest;
                break;
            case BleLink.Interrupted:
                interrupted = true;
                finding = "The connection ended with an error. No Bluetooth disconnect was confirmed.";
                advice = LinkTest;
                break;
        }
        if (state != BleLink.Overflow) ready = false;
        Add(time, finding);
    }

    public void Receive(int sensor, string kind, TelemetryFrame frame, double time)
    {
        bool power = frame.Values.TryGetValue(Metric.Power, out var watts) && double.IsFinite(watts);
        if (sensor != index)
        {
            // Exclude samples close to either end of the gap. A nearby packet
            // alone is weak evidence when multiple sensors pause together.
            if (samples == 0 || time - last < 1) return;
            if (kind == "BLE" && (power || frame.Values.ContainsKey(Metric.Heart) || frame.Values.ContainsKey(Metric.Cadence)))
                peerData ??= (time, sensor);
            if (power && watts > 0) otherPower ??= (time, sensor);
            return;
        }
        foreach (var (metric, value) in frame.Values)
            if (Battery(metric) && value is >= 0 and <= 100) batteries[metric] = (value, time);
        if (frame.Details.ContainsKey("Decode"))
        {
            decodeErrors++;
            if (decodeErrors == 1) Add(time, power ? "Truncated packet. Power was readable." : "Could not decode a packet.");
        }
        if (!power)
        {
            if (frame.Channel.StartsWith("00002a63-", StringComparison.Ordinal))
            {
                if (frame.Details.ContainsKey("Decode")) malformed = true;
                else unavailable = true;
            }
            else if (samples > 0 && time - last >= 1 && frame.Raw.Length > 0) otherDataAt ??= time;
            return;
        }
        int? count = frame.Values.TryGetValue(Cranks, out var revs) ? (int)revs : null;
        if (samples == 0)
        {
            first = time;
            Add(time, $"First power reading   ·   {watts:0.#} W");
        }
        else if (time - last >= Threshold)
        {
            gaps++;
            longest = Math.Max(longest, time - last);
            (finding, advice) = Explain(time);
            // Compare only the same characteristic across an uninterrupted
            // link. Ignore implausible deltas such as a reset of the counter.
            if (!interrupted && disconnectedAt == null && crank is { } prior && prior.channel == frame.Channel && count.HasValue)
            {
                int change = (count.Value - prior.count) & 65535;
                if (change <= 6 * (time - last))
                    finding += change == 0 ? " Crank count unchanged." : $" Crank counter advanced by {change}.";
            }
            Add(time, $"Power resumed after {time - last:0.0} s   ·   {finding}");
        }
        if (watts == 0)
        {
            zeros++;
            if (!zeroWithCadence && frame.Values.TryGetValue(Metric.Cadence, out var rpm) && rpm > 0)
            {
                zeroWithCadence = true;
                Add(time, $"Received 0 W with {rpm:0} rpm in the same packet.");
            }
        }
        samples++;
        last = time;
        crank = count.HasValue ? (frame.Channel, count.Value) : null;
        interrupted = overflow = malformed = unavailable = false;
        disconnectedAt = otherDataAt = null;
        peerLoss = peerData = otherPower = null;
    }

    const string LinkTest = "Move the receiver closer to the sensor. Repeat with other Bluetooth apps closed, changing one thing at a time.";
    (string finding, string advice) Explain(double time)
    {
        if (overflow) return ("The browser dropped queued packets.", "Keep the tab visible and the screen awake, then repeat the test.");
        if (peerLoss is { } lost && disconnectedAt is double loss && Math.Abs(loss - lost.time) <= 2)
            return ($"Sensor {lost.sensor + 1} also disconnected within 2 s.", "Check the shared Bluetooth receiver and computer sleep settings. Repeat on another receiver.");
        string peer = peerData is { } p && p.time <= time - 1 ? $" BLE sensor {p.sensor + 1} still sent readings." : "";
        if (otherPower is { } w && w.time <= time - 1 && (peer.Length == 0 || w.sensor != peerData?.sensor))
            peer += $" Sensor {w.sensor + 1} reported positive power.";
        if (disconnectedAt != null) return ("Bluetooth disconnected during this gap." + peer, LinkTest);
        if (interrupted) return ("A connection error occurred without a confirmed disconnect." + peer, LinkTest);
        if (malformed) return ("A cycling power packet was unreadable." + peer, "Check pedal firmware and compare with another receiver. Keep the raw packet log.");
        if (unavailable) return ("The sensor sent a cycling power packet with unavailable watts." + peer,
            "Check pedal firmware. Compare with another receiver while pedaling steadily.");
        if (otherDataAt <= time - 1) return ("Other data from this sensor arrived without power." + peer,
            "Check the power stream and pedal firmware. Compare with another receiver while pedaling steadily.");
        return ("No disconnect was reported during this gap." + peer, peer.Length == 0
            ? "Keep pedaling steadily. Add another BLE sensor to see whether it also goes quiet."
            : "Repeat with the receiver closer to the pedals. Compare the same pedals over ANT+ if available.");
    }

    public BleReport Report(DateTimeOffset start, double end, bool finished)
    {
        double age = Math.Max(0, end - last);
        bool open = samples > 0 && age >= Threshold;
        var history = events.ToList();
        var (summary, next) = (finding, advice);
        if (open)
        {
            (summary, next) = Explain(end);
            history.Add(new(end, $"No power for {age:0.0} s   ·   {summary}"));
        }
        else if (summary.Length == 0)
        {
            if (samples == 0)
                (summary, next) = (malformed ? "A cycling power packet was unreadable." :
                    unavailable ? "The sensor sent a cycling power packet with unavailable watts." : "No power readings received.",
                    "Connection events are tracked for all BLE sensors. For power gaps, select the pedals and turn the cranks.");
            else if (zeroWithCadence)
                (summary, next) = ("The sensor sent 0 W with positive cadence. No power gaps detected.",
                    "Check whether this matches an easy spin. If it happens under load, compare against a second power meter.");
            else if (zeros > 0)
                (summary, next) = ("Zero watts arrived as data. No power gaps detected.", "Check cadence at zero watts. Coasting can produce real zeros.");
            else
                (summary, next) = ("No power gaps or disconnects detected.", "Pedal steadily until the issue occurs. Add another BLE sensor for comparison.");
        }
        if (batteries.Values.Any(b => b.level <= 15))
            next = "Battery at or below 15%. Try a fresh charge or battery first. " + next;
        string battery = batteries.Count == 0 ? "Battery unavailable" : string.Join("   ·   ",
            batteries.Select(b => $"{b.Key.Name} {b.Value.level:0}% (read {end - b.Value.at:0} s ago)"));
        return new(index + 1, start, end, finished, samples, zeros, last <= first ? 0 : (samples - 1) / (last - first),
            samples == 0 ? null : age, open ? Math.Max(longest, age) : longest, gaps + (open ? 1 : 0), disconnects,
            failures, decodeErrors, ready ? "Connected" : hadLink ? "Link down" : "Awaiting connection",
            battery, scan, summary, next, history.ToArray(), omitted);
    }
}
