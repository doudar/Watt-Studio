namespace WattStudio;

readonly record struct TestLimits(double Tolerance, double Relative, double ZeroAbove, double Jump, double Ftp)
{
    public static TestLimits Default(Metric metric) => metric.Unit switch
    {
        "W" => new(5, 2, 40, 50, 250),
        "km" => new(.01, 0, .1, .1, 250),
        "bpm" or "rpm" or "spm" => new(2, 0, 30, 15, 250),
        _ => new(5, 0, 10, 10, 250)
    };
    public bool Contains(double value, double baseline) =>
        Math.Abs(value - baseline) <= Math.Max(Tolerance, Math.Abs(baseline) * Relative / 100);
}

readonly record struct Finding(int Source, int Start, int End, string Kind);
readonly record struct Band(double Low, double High, int Count, double Bias, double Mae);
readonly record struct BestEffort(int Duration, int Start, double Mean);

// Each index is an unsmoothed, aligned one-second bin (or a point for untimed
// activities). Never carry stale values forward or convert missing data to zero.
sealed class SensorAnalysis
{
    public int Source { get; }
    public Stats Basic { get; }
    public double InTolerance { get; }
    public double Rmse { get; }
    public double P95 { get; }
    public double Lower { get; }
    public double Upper { get; }
    public double Correlation { get; }
    public int Expected { get; }
    public int LongestGap { get; }
    public int Zeros { get; }
    public int Spikes { get; }
    public double Missing => Expected == 0 ? double.NaN : 100.0 * (Expected - Basic.Matched) / Expected;
    public double Drift { get; }
    public List<Finding> Events { get; } = [];
    public List<Band> Bands { get; } = [];
    public List<BestEffort> Efforts { get; } = [];
    public double Work { get; } = double.NaN;
    public int[] Zones { get; } = new int[6];
    public static readonly double[] Boundaries = [.55, .75, .9, 1.05, 1.2];

    public SensorAnalysis(Comparison data, int source, int first, int end, TestLimits limits)
    {
        Source = source;
        int reference = data.Reference;
        var rows = data.Chart.Rows;
        Basic = data.Chart.Compare(source, reference, first, end);
        if (source != reference)
        {
            int within = 0, count = 0;
            var errors = new double[Basic.Matched];
            double squares = 0, refMean = 0, mean = 0, xx = 0, yy = 0, xy = 0, variance = 0;
            for (int i = first; i < end; i++)
            {
                double x = rows[i][reference], y = rows[i][source];
                if (!double.IsFinite(x)) continue;
                Expected++;
                if (!double.IsFinite(y)) continue;
                if (limits.Contains(y, x)) within++;
                double diff = y - x;
                errors[count++] = Math.Abs(diff);
                squares += diff * diff;
                variance += (diff - Basic.Bias) * (diff - Basic.Bias);
                double dx = x - refMean, dy = y - mean;
                refMean += dx / count;
                mean += dy / count;
                xx += dx * (x - refMean);
                yy += dy * (y - mean);
                xy += dx * (y - mean);
            }
            InTolerance = 100.0 * within / count;
            Rmse = Math.Sqrt(squares / count);
            Array.Sort(errors);
            P95 = count > 0 ? errors[(int)Math.Ceiling(count * .95) - 1] : double.NaN;
            double margin = count > 1 ? 1.96 * Math.Sqrt(variance / (count - 1)) : double.NaN;
            Lower = Basic.Bias - margin;
            Upper = Basic.Bias + margin;
            Correlation = xx > 0 && yy > 0 ? Math.Clamp(xy / Math.Sqrt(xx * yy), -1, 1) : double.NaN;

            double Delta(int i) => rows[i][source] - rows[i][reference];
            bool gps = data.Metric == Metric.Gps;
            for (int i = first; i < end; i++)
            {
                double x = rows[i][reference], y = rows[i][source];
                if (!double.IsFinite(x)) continue;
                if (!double.IsFinite(y))
                {
                    int start = i;
                    while (i + 1 < end && double.IsFinite(rows[i + 1][reference]) && !double.IsFinite(rows[i + 1][source])) i++;
                    LongestGap = Math.Max(LongestGap, i + 1 - start);
                    Events.Add(new(source, start, i + 1, "Gap"));
                }
                else if (!gps && y == 0 && x > limits.ZeroAbove)
                {
                    int start = i;
                    while (i + 1 < end && rows[i + 1][source] == 0 && rows[i + 1][reference] > limits.ZeroAbove) i++;
                    Zeros += i + 1 - start;
                    Events.Add(new(source, start, i + 1, "Unexpected zero"));
                }
                else if (i > first && i + 1 < end)
                {
                    // A simultaneous change in both meters should cancel out.
                    double left = Delta(i - 1), right = Delta(i + 1);
                    if (Math.Abs(left - right) <= limits.Jump * .5 &&
                        Math.Abs(Delta(i) - left) >= limits.Jump && Math.Abs(Delta(i) - right) >= limits.Jump)
                    {
                        Spikes++;
                        Events.Add(new(source, i, i + 1, "Isolated spike"));
                    }
                }
            }
            int third = (end - first) / 3;
            Drift = third == 0 ? double.NaN : data.Chart.Compare(source, reference, end - third, end).Bias
                - data.Chart.Compare(source, reference, first, first + third).Bias;
            if (!gps && count > 0)
            {
                // Same reference range and bin edges for every sensor.
                double min = double.PositiveInfinity, max = double.NegativeInfinity;
                for (int i = first; i < end; i++)
                {
                    double x = rows[i][reference];
                    if (!double.IsFinite(x)) continue;
                    min = Math.Min(min, x); max = Math.Max(max, x);
                }
                int bins = min == max ? 1 : 5;
                double width = (max - min) / bins;
                var n = new int[bins];
                var signed = new double[bins];
                var absolute = new double[bins];
                for (int i = first; i < end; i++)
                {
                    double diff = Delta(i);
                    if (!double.IsFinite(diff)) continue;
                    int k = width == 0 ? 0 : Math.Min(bins - 1, (int)((rows[i][reference] - min) / width));
                    n[k]++; signed[k] += diff; absolute[k] += Math.Abs(diff);
                }
                for (int k = 0; k < bins; k++)
                    if (n[k] > 0)
                        Bands.Add(new(min + k * width, min + (k + 1) * width, n[k], signed[k] / n[k], absolute[k] / n[k]));
            }
        }
        if (data.Mode == Alignment.Points || data.Metric.Unit != "W") return;
        foreach (int duration in new[] { 1, 5, 15, 30, 60, 300, 1200, 3600 })
        {
            if (duration > end - first) break;
            int start = -1, consecutive = 0;
            double sum = 0, best = double.NegativeInfinity;
            for (int i = first; i < end; i++)
            {
                double watts = rows[i][source];
                if (!double.IsFinite(watts)) { consecutive = 0; sum = 0; continue; }
                sum += watts;
                if (++consecutive > duration) sum -= rows[i - duration][source];
                if (consecutive >= duration && sum > best)
                {
                    best = sum;
                    start = i - duration + 1;
                }
            }
            if (start >= 0) Efforts.Add(new(duration, start, best / duration));
        }
        Work = Basic.Count * Basic.Average / 1000;
        for (int i = first; i < end; i++)
        {
            double watts = rows[i][source];
            if (!double.IsFinite(watts)) continue;
            int z = 0;
            while (z < Boundaries.Length && watts > limits.Ftp * Boundaries[z]) z++;
            Zones[z]++;
        }
    }
}
