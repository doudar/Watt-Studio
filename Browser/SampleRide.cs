namespace WattStudio;

sealed partial class BrowserShell
{
    // A deterministic interval session with a delayed trainer, a short
    // dropout and a gradually drifting crank measurement. No user data.
    static Activity[] SampleRide()
    {
        var names = new[] { "Pedals", "Trainer", "Crank" };
        var samples = names.Select(name => new Activity(name) { Sport = "Demo" }).ToArray();
        samples[0].Details["Simulated signal"] = ["Reference power and cadence"];
        samples[1].Details["Simulated signal"] = ["3 s delay, lower readings and a 10 s gap"];
        samples[2].Details["Simulated signal"] = ["Power drifts upward over 12 minutes"];
        var start = new DateTimeOffset(2026, 5, 16, 8, 0, 0, TimeSpan.Zero).ToUnixTimeSeconds();
        static double Target(int s) => s switch
        {
            < 65 => 125 + s * 1.15,
            < 85 => 138, < 151 => 244, < 196 => 146,
            < 282 => 292, < 341 => 149, < 427 => 316,
            < 492 => 166, < 525 => 396, < 558 => 187,
            < 592 => 425, < 634 => 160, < 643 => 0,
            _ => 145 - .85 * (s - 643)
        };
        static double Watts(int s) => Math.Max(0, Target(s) + 8 * Math.Sin(s * .16) + 5 * Math.Sin(s * .65) + 3 * Math.Cos(s * 1.4));
        double heart = 96;
        for (int t = 0; t <= 720; t++)
        {
            double effort = Watts(t);
            heart += (90 + .235 * effort - heart) / 30;
            for (int i = 0; i < samples.Length; i++)
            {
                int s = Math.Max(0, t - (i == 1 ? 3 : 0));
                if (i == 1 && t is >= 374 and <= 383) continue;
                var point = new ActivityPoint(start + t);
                var value = i switch
                {
                    1 => .948 * Watts(s) + 5 * Math.Cos(t * .28),
                    2 => (1 + t * .000075) * effort + 4 * Math.Sin(t * .7),
                    _ => effort
                };
                point.Set(Metric.Power, Target(s) == 0 ? 0 : Math.Round(Math.Max(0, value)));
                point.Set(Metric.Cadence, Target(s) == 0 ? 0 : Math.Round(67 + Watts(s) * .092 + 3 * Math.Sin(s * .09) + .5 * i));
                if (i != 2) point.Set(Metric.Heart, Math.Round(heart) + i);
                samples[i].Add(point);
            }
        }
        foreach (var activity in samples) activity.Complete();
        return samples;
    }
}
