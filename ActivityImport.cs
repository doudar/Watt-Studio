using Fit = Dynastream.Fit;
using System.Xml;
using System.Xml.Linq;
using System.Text;

namespace WattStudio;

sealed record Metric(string Name, string Unit, bool Developer = false)
{
    public static readonly Metric Power = new("Power", "W"), Heart = new("Heart rate", "bpm"), Cadence = new("Cadence", "rpm"),
        Steps = new("Run cadence", "spm"), Altitude = new("Elevation", "m"), Distance = new("Distance", "km"),
        Gps = new("GPS tracks", "m"), Running = new("Running power", "W");
    public static readonly Metric[] Standard = [Power, Running, Heart, Cadence, Steps, Altitude, Distance, Gps];
    public override string ToString() => (Developer ? "FIT  ·  " : "") + Name + (Unit.Length == 0 || this == Gps ? "" : "  (" + Unit + ")");
}

readonly record struct Location(double Lat, double Lon, int Segment)
{
    public static double Metres(Location a, Location b)
    {
        const double k = Math.PI / 180;
        double p = Math.Sin((b.Lat - a.Lat) * k / 2), q = Math.Sin((b.Lon - a.Lon) * k / 2);
        return 12742000 * Math.Asin(Math.Sqrt(Math.Clamp(p * p + q * q * Math.Cos(a.Lat * k) * Math.Cos(b.Lat * k), 0, 1)));
    }
    public static Location? From(double? latitude, double? longitude, int segment)
        => latitude is >= -90 and <= 90 && longitude is >= -180 and <= 180 ? new(latitude.Value, longitude.Value, segment) : null;
}

sealed class ActivityPoint(long? stamp)
{
    public long? Time = stamp;
    public Location? Position;
    public readonly Dictionary<Metric, double> Values = [];
    public void Set(Metric key, double? value)
    {
        if (value is double n && double.IsFinite(n) && Math.Abs(n) < 1e30) Values[key] = n;
    }
}

sealed class Activity(string name)
{
    public string Name = name;
    public List<ActivityPoint> Points = [];
    public HashSet<Metric> Metrics = [];
    public Dictionary<string, List<string>> Details = [];
    public bool Timed;
    public long Start, End;
    public int Shift;
    public bool Hidden;
    public string Sport = "";
    public bool DerivedDistance;
    public Dictionary<Metric, Metric> Mapping = [];
    // Samples and metadata stop changing after Complete. Only the comparison
    // settings need to be independent when comparing two fields in one file.
    public Activity Duplicate(string name)
    {
        var copy = (Activity)MemberwiseClone();
        copy.Name = name;
        copy.Mapping = new(Mapping);
        return copy;
    }
    public Metric? Field(Metric m)
    {
        if (Mapping.TryGetValue(m, out var chosen)) return chosen;
        if (Metrics.Contains(m)) return m;
        // GPX exporters often omit the sport entirely. Show which watt channel was matched.
        if (m == Metric.Running && Sport == "GPX" && Metrics.Contains(Metric.Power)) return Metric.Power;
        return null;
    }
    public string Description => string.Join("  ·  ", new[] { Sport, Timed ? DateTimeOffset.FromUnixTimeSeconds(Start).UtcDateTime.ToString("MMM d, HH:mm:ss 'UTC'") : "Point order", Timed ? Theme.Time((int)(End - Start)) : Points.Count + " pts" }.Where(s => s != ""));
    public void Add(ActivityPoint p)
    {
        if (Points.Count >= 500000) throw new InvalidDataException("More than 500,000 activity points.");
        Points.Add(p);
    }
    public void Complete()
    {
        if (Points.Count == 0) throw new InvalidDataException("No activity records. Choose a recorded activity file.");
        Timed = Points.All(x => x.Time.HasValue);
        if (Timed)
        {
            Points = Points.OrderBy(p => p.Time).ToList();
            Start = Points[0].Time!.Value;
            End = Points[^1].Time!.Value;
            if (End - Start > 604800) throw new InvalidDataException("This file spans more than seven days.");
        }
        DerivedDistance = !Points.Any(p => p.Values.ContainsKey(Metric.Distance)) && Points.Any(p => p.Position != null);
        Location? previous = null;
        double metres = 0;
        foreach (var p in Points)
        {
            if (p.Position is Location here)
            {
                Metrics.Add(Metric.Gps);
                if (DerivedDistance)
                {
                    if (previous is Location prior && prior.Segment == here.Segment) metres += Location.Metres(prior, here);
                    p.Set(Metric.Distance, metres / 1000);
                    previous = here;
                }
            }
            Metrics.UnionWith(p.Values.Keys);
        }
        if (Metrics.Count == 0 && Details.Count == 0) throw new InvalidDataException("No supported data in this activity.");
    }
}

static class ActivityImport
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    internal static void CheckSize(string path)
    {
        if (new FileInfo(path).Length > 128L * 1024 * 1024) throw new InvalidDataException("File exceeds 128 MB.");
    }
    public static Activity[] Read(string path)
    {
        CheckSize(path);
        string name = Path.GetFileNameWithoutExtension(path);
        switch (Path.GetExtension(path).ToLowerInvariant())
        {
            case ".csv":
                return Ride.Open(path).Activities();
            case ".fit": return [ReadFit(path, name)];
            case ".gpx": return [ReadGpx(path, name)];
            default: throw new InvalidDataException("Use FIT, GPX or Watt-Studio CSV.");
        }
    }
    static string Clean(string? text) => (text ?? "").Replace("\0", "").Trim();
    static string Key(string text) => new(text.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
    static double? Number(string? s) => double.TryParse(s, NumberStyles.Float, Inv, out double v) && double.IsFinite(v) ? v : null;
    static bool IsRun(string s) => Key(s) is "1" or "run" or "running" or "trailrunning" or "trailrun" or "treadmill" or "virtualrun" or "roadrunning";
    static bool RunField(string key) => key is "runningpower" or "runpower" or "runningwatts" or "runningpowerw" or "runningpowerwatts" or "runningpowerinwatts" or "runwatts" or "strydpower";
    static Activity ReadGpx(string path, string name)
    {
        var a = new Activity(name);
        using var xml = XmlReader.Create(path, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 134217728 });
        xml.MoveToContent();
        if (xml.LocalName != "gpx") throw new InvalidDataException("Expected a GPX document.");
        int segment = 0;
        bool run = false;
        string? container = null;
        while (xml.Read())
        {
            if (xml.NodeType == XmlNodeType.EndElement && xml.LocalName == container) { container = null; continue; }
            if (xml.NodeType != XmlNodeType.Element) continue;
            if (xml.LocalName is "trk" or "rte")
            {
                segment++; container = xml.LocalName; run = false;
            }
            if (xml.LocalName == "trkseg") segment++;
            if (xml.LocalName == "type" && container != null && xml.Depth == 2)
            {
                using var sub = xml.ReadSubtree();
                string type = XElement.Load(sub).Value;
                run = IsRun(type);
                a.Sport = run ? "Running" : Key(type) is "cycling" or "biking" or "ride" or "virtualride" or "2" ? "Cycling" : "GPX";
            }
            if (xml.LocalName is not ("trkpt" or "rtept")) continue;
            using var subtree = xml.ReadSubtree();
            var elem = XElement.Load(subtree);
            string? time = elem.Elements().FirstOrDefault(e => e.Name.LocalName == "time")?.Value;
            long? stamp = DateTimeOffset.TryParse(time, Inv, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dto) ? dto.ToUnixTimeSeconds() : null;
            var p = new ActivityPoint(stamp) { Position = Location.From(Number((string?)elem.Attribute("lat")), Number((string?)elem.Attribute("lon")), segment) };
            foreach (var field in elem.Descendants().Where(x => !x.HasElements))
            {
                if (Number(field.Value) is not double v) continue;
                string key = Key(field.Name.LocalName);
                string unit = Key((string?)field.Attribute("unit") ?? (string?)field.Attribute("units") ?? "");
                if (key is "speed" or "speedms") p.Set(TelemetryMetrics.Speed, unit is "kmh" or "kph" ? v : v * 3.6);
                if (key is "atemp" or "temp" or "temperature") p.Set(TelemetryMetrics.Temperature, unit is "f" or "fahrenheit" ? (v - 32) / 1.8 : v);
                if (key is "battery" or "batterylevel" && v is >= 0 and <= 100) p.Set(TelemetryMetrics.Battery, v);
                if (key is "leftpower" or "powerleft") p.Set(TelemetryMetrics.LeftPower, v);
                if (key is "rightpower" or "powerright") p.Set(TelemetryMetrics.RightPower, v);
                if (key is "hr" or "heartrate" or "bpm" or "heartratebpm") p.Set(Metric.Heart, v);
                if (key is "ele" or "elevation" or "altitude") p.Set(Metric.Altitude, v);
                if (key is "distance" or "distancemeters" or "dist") p.Set(Metric.Distance, unit == "km" ? v : v / 1000);
                if (key is "power" or "watts" or "powerwatts" or "powerinwatts" or "wattage") p.Set(run ? Metric.Running : Metric.Power, v);
                if (RunField(key)) p.Set(Metric.Running, v);
                if (key is "cad" or "cadence" or "runcadence" or "stepcadence" or "runningcadence")
                {
                    bool steps = run || unit == "spm" || key is "runcadence" or "stepcadence" or "runningcadence";
                    bool strides = steps && v <= 120 && unit != "spm" && (key is "cad" or "cadence");
                    p.Set(steps ? Metric.Steps : Metric.Cadence, strides ? v * 2 : v);
                }
            }
            a.Add(p);
        }
        if (a.Sport == "") a.Sport = "GPX";
        a.Complete(); return a;
    }

    static long? Unix(Fit.DateTime? time) => time == null ? null : 631065600L + time.GetTimeStamp();
    static Activity ReadFit(string path, string name)
    {
        var a = new Activity(name);
        using var stream = File.OpenRead(path);
        var decoder = new Fit.Decode();
        if (!decoder.IsFIT(stream)) throw new InvalidDataException("Invalid FIT header.");
        stream.Position = 0;
        var sessions = new List<(long start, Fit.Sport sport)>();
        Fit.Sport? fallback = null;
        int segment = 0;
        var keys = new Dictionary<(byte, byte, int), Metric>();

        decoder.MesgEvent += (_, args) =>
        {
            var msg = args.mesg;
            ActivityPoint? p = null;
            switch (msg.Num)
            {
                case Fit.MesgNum.Session:
                    var session = new Fit.SessionMesg(msg);
                    if (session.GetSport() is Fit.Sport sport)
                        sessions.Add((Unix(session.GetStartTime()) ?? long.MinValue, sport));
                    break;
                case Fit.MesgNum.Sport: fallback = new Fit.SportMesg(msg).GetSport(); break;
                case Fit.MesgNum.Event:
                    var evt = new Fit.EventMesg(msg);
                    if (evt.GetEvent() == Fit.Event.Timer && evt.GetEventType() == Fit.EventType.Start) segment++;
                    break;
                case Fit.MesgNum.Record:
                    var r = new Fit.RecordMesg(msg);
                    p = new(Unix(r.GetTimestamp()));
                    const double degree = 180.0 / 2147483648;
                    p.Position = Location.From(r.GetPositionLat() * degree, r.GetPositionLong() * degree, segment);
                    if (r.GetPower() is ushort w && w != ushort.MaxValue) p.Set(Metric.Power, w);
                    if (r.GetHeartRate() is byte hr && hr != 255) p.Set(Metric.Heart, hr);
                    if (r.GetCadence256() is float exact && exact < 255) p.Set(Metric.Cadence, exact);
                    else if (r.GetCadence() is byte rpm && rpm != 255) p.Set(Metric.Cadence, rpm + (r.GetFractionalCadence() is float fraction && fraction < 1 ? fraction : 0));
                    p.Set(Metric.Altitude, r.GetEnhancedAltitude() ?? r.GetAltitude());
                    p.Set(Metric.Distance, r.GetDistance() / 1000.0);
                    p.Set(TelemetryMetrics.Speed, (r.GetEnhancedSpeed() ?? r.GetSpeed()) * 3.6);
                    p.Set(TelemetryMetrics.Temperature, r.GetTemperature());
                    if (r.GetLeftRightBalance() is byte lr && (lr & 127) <= 100)
                    {
                        var balance = new TelemetryFrame { Values = p.Values };
                        balance.Balance(lr & 127, true, (lr & 128) != 0);
                        foreach (var pair in balance.Details) a.Details[pair.Key] = [pair.Value];
                    }
                    foreach (var field in msg.Fields)
                    {
                        if (!field.IsNumeric() || Key(field.Name) is "" or "timestamp" or "positionlat" or "positionlong"
                            or "altitude" or "enhancedaltitude" or "heartrate" or "cadence" or "fractionalcadence"
                            or "cadence256" or "distance" or "speed" or "enhancedspeed" or "power" or "temperature"
                            or "leftrightbalance" or "compressedspeeddistance") continue;
                        int count = field.GetNumValues();
                        for (int j = 0; j < count; j++)
                        {
                            var label = field.Name + (count == 1 ? "" : $" [{j + 1}]");
                            if (field.GetValue(j) is object n && Number(Convert.ToString(n, Inv)) is double value)
                                p.Set(new Metric(label, Clean(field.Units)), value);
                        }
                    }
                    a.Add(p);
                    break;
            }
            foreach (var field in msg.DeveloperFields)
            {
                if (!field.IsDefined) continue;
                string label = Clean(field.Name);
                if (label == "") label = $"Field {field.DeveloperDataIndex}.{field.Num}";
                string unit = Clean(field.GetUnits());
                if (Key(unit) is "watt" or "watts" or "w") unit = "W";
                if (unit.Length == 0 && (RunField(Key(label)) || field.NativeOverride == 7)) unit = "W";
                int count = field.GetNumValues();
                for (int i = 0; i < count; i++)
                {
                    var value = field.GetValue(i);
                    if (value == null) continue;
                    var id = (field.DeveloperDataIndex, field.Num, i);
                    if (!keys.TryGetValue(id, out var m))
                    {
                        var display = label + (count > 1 ? $" [{i + 1}]" : "");
                        m = new Metric(display, unit, true);
                        if (keys.Values.Contains(m)) m = m with { Name = display + $" ({id.Item1}.{id.Item2})" };
                        keys[id] = m;
                    }
                    if (p != null && value is not (string or byte[]) && Number(Convert.ToString(value, Inv)) is double v)
                    {
                        p.Set(m, v);
                        if (RunField(Key(label)) && unit is "W" or "") p.Set(Metric.Running, v);
                        if ((field.NativeOverride == 7 || Key(label) is "power" or "watts") && !p.Values.ContainsKey(Metric.Power) && unit is "W" or "") p.Set(Metric.Power, v);
                        if (field.NativeOverride == 3 && !p.Values.ContainsKey(Metric.Heart)) p.Set(Metric.Heart, v);
                        if (field.NativeOverride == 4 && !p.Values.ContainsKey(Metric.Cadence)) p.Set(Metric.Cadence, v);
                    }
                    else
                    {
                        string k = $"{msg.Name} · {m}";
                        if (!a.Details.TryGetValue(k, out var values)) a.Details[k] = values = [];
                        string text = value is byte[] raw ? Encoding.UTF8.GetString(raw).TrimEnd('\0') : Convert.ToString(value, Inv) ?? "";
                        if (values.Count < 1000) values.Add(text);
                    }
                }
            }
        };
        if (!decoder.Read(stream)) throw new InvalidDataException("Could not decode FIT records.");
        sessions.Sort((x, y) => x.start.CompareTo(y.start));
        var sports = sessions.Select(s => s.sport).Distinct().ToList();

        a.Sport = sports.Count > 1 ? "Multisport" : sports.Count == 1 ? sports[0].ToString() : fallback.ToString() ?? "FIT";
        foreach (var p in a.Points)
        {
            var sport = sessions.Count == 0 ? fallback : sessions[0].sport;
            foreach (var s in sessions) { if (p.Time < s.start) break; sport = s.sport; }
            if (sport != Fit.Sport.Running) continue;
            if (p.Values.Remove(Metric.Power, out var power)) p.Set(Metric.Running, power);
            if (p.Values.Remove(Metric.Cadence, out var cadence)) p.Set(Metric.Steps, cadence * 2);
        }
        a.Complete(); return a;
    }
}
