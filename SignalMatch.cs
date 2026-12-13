namespace WattStudio;

static class SignalMatch
{
    // Align changes, so a constant calibration difference does not move the activity.
    // Only use observed pairs. Sparse or flat signals should not imply a clock shift.
    public static int? Estimate(Ride series, int reference, int other)
    {
        var pairs = new List<(int t, double change)>();
        var rows = series.Rows;
        int stride = Math.Max(1, rows.Count / 12000);
        for (int i = 5; i < rows.Count; i += stride)
        {
            double change = rows[i][reference] - rows[i - 5][reference];
            if (double.IsFinite(change)) pairs.Add((i, change));
        }
        var scores = new List<(int shift, double r, int count)>();
        for (int shift = -90; shift <= 90; shift++)
        {
            int n = 0;
            double xx = 0, yy = 0, xy = 0, x = 0, y = 0;
            foreach (var (time, a) in pairs)
            {
                int k = time - shift;
                if (k < 5 || k >= rows.Count) continue;
                double b = rows[k][other] - rows[k - 5][other];
                if (!double.IsFinite(b)) continue;
                n++; x += a; y += b;
                xx += a * a; yy += b * b; xy += a * b;
            }
            if (n < 25) continue;
            double vx = n * xx - x * x, vy = n * yy - y * y;
            if (vx <= 1e-9 || vy <= 1e-9) continue;
            scores.Add((shift, (n * xy - x * y) / Math.Sqrt(vx * vy), n));
        }
        if (scores.Count == 0) return null;
        int minimum = scores.Max(s => s.count) * 2 / 3;
        var best = scores.Where(s => s.count >= minimum).OrderByDescending(s => s.r).ThenBy(s => Math.Abs(s.shift)).First();
        if (best.r < .65) return null;
        if (scores.Any(s => s.shift == 0 && s.count >= minimum && s.r >= best.r - .02)) return 0;
        if (scores.Any(s => s.count >= minimum && Math.Abs(s.shift - best.shift) > 3 && s.r >= best.r - .015)) return null;
        return best.shift;
    }
}
