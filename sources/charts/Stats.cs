namespace SinewPlugins.Charts;

/// <summary>The statistics the marks draw: quantiles, kernel densities and fitted trends.</summary>
public static class Stats
{
    /// <summary>The quantile at <paramref name="p"/> of sorted values, interpolated between neighbours (type 7, as R and Excel).</summary>
    public static double Quantile(IReadOnlyList<double> sorted, double p)
    {
        if (sorted.Count == 0)
        {
            return double.NaN;
        }

        double h = (sorted.Count - 1) * p;
        int lo = (int)Math.Floor(h);
        int hi = Math.Min(lo + 1, sorted.Count - 1);
        return sorted[lo] + ((h - lo) * (sorted[hi] - sorted[lo]));
    }

    public static double StandardDeviation(IReadOnlyList<double> values)
    {
        if (values.Count < 2)
        {
            return 0;
        }

        double mean = values.Average();
        return Math.Sqrt(values.Sum(v => (v - mean) * (v - mean)) / (values.Count - 1));
    }

    /// <summary>Silverman's rule of thumb, times <paramref name="adjust"/>.</summary>
    public static double Bandwidth(IReadOnlyList<double> sorted, double adjust)
    {
        double sd = StandardDeviation(sorted);
        double iqr = Quantile(sorted, 0.75) - Quantile(sorted, 0.25);
        double spread = Math.Min(sd, iqr / 1.34);
        if (spread <= 0)
        {
            spread = sd > 0 ? sd : Math.Abs(sorted.Count > 0 ? sorted[0] : 1) * 0.1 + 1e-9;
        }

        return 0.9 * spread * Math.Pow(sorted.Count, -0.2) * adjust;
    }

    /// <summary>A Gaussian kernel density at <paramref name="points"/> points from <paramref name="from"/> to <paramref name="to"/>.</summary>
    public static List<(double X, double Density)> Density(IReadOnlyList<double> values, double bandwidth, double from, double to, int points = 96)
    {
        var result = new List<(double, double)>(points);
        double norm = 1 / (values.Count * bandwidth * Math.Sqrt(2 * Math.PI));
        for (int i = 0; i < points; i++)
        {
            double x = points == 1 ? from : from + ((to - from) * i / (points - 1));
            double sum = 0;
            foreach (double v in values)
            {
                double u = (x - v) / bandwidth;
                sum += Math.Exp(-0.5 * u * u);
            }

            result.Add((x, sum * norm));
        }

        return result;
    }

    /// <summary>A straight line by least squares, with the 95% confidence band of the mean at each point.</summary>
    public static List<(double X, double Y, double Low, double High)> Linear(IReadOnlyList<(double X, double Y)> data, double from, double to, int points = 64)
    {
        int n = data.Count;
        double mx = data.Average(d => d.X), my = data.Average(d => d.Y);
        double sxx = data.Sum(d => (d.X - mx) * (d.X - mx));
        double slope = sxx == 0 ? 0 : data.Sum(d => (d.X - mx) * (d.Y - my)) / sxx;
        double intercept = my - (slope * mx);
        double residual = n > 2 ? Math.Sqrt(data.Sum(d => Math.Pow(d.Y - (intercept + (slope * d.X)), 2)) / (n - 2)) : 0;
        double t = TQuantile(Math.Max(1, n - 2));
        var result = new List<(double, double, double, double)>(points);
        for (int i = 0; i < points; i++)
        {
            double x = from + ((to - from) * i / Math.Max(1, points - 1));
            double y = intercept + (slope * x);
            double se = n > 2 && sxx > 0 ? residual * Math.Sqrt((1.0 / n) + ((x - mx) * (x - mx) / sxx)) : 0;
            result.Add((x, y, y - (t * se), y + (t * se)));
        }

        return result;
    }

    /// <summary>
    /// A local linear fit (loess, tricube weights over the nearest <paramref name="span"/> of the points), with an
    /// approximate 95% band from the weighted spread of the residuals around each fit.
    /// </summary>
    public static List<(double X, double Y, double Low, double High)> Loess(IReadOnlyList<(double X, double Y)> data, double span, double from, double to, int points = 64)
    {
        int n = data.Count;
        int k = Math.Clamp((int)Math.Ceiling(span * n), Math.Min(3, n), n);
        var result = new List<(double, double, double, double)>(points);
        for (int i = 0; i < points; i++)
        {
            double x = from + ((to - from) * i / Math.Max(1, points - 1));
            var near = data.Select(d => (d.X, d.Y, Distance: Math.Abs(d.X - x))).OrderBy(d => d.Distance).Take(k).ToList();
            double reach = Math.Max(near[^1].Distance, 1e-12) * 1.0001;
            double sw = 0, swx = 0, swy = 0, swxx = 0, swxy = 0;
            var weights = new List<double>(near.Count);
            foreach (var (px, py, distance) in near)
            {
                double u = distance / reach;
                double w = Math.Pow(1 - (u * u * u), 3);
                weights.Add(w);
                sw += w;
                swx += w * px;
                swy += w * py;
                swxx += w * px * px;
                swxy += w * px * py;
            }

            double denominator = (sw * swxx) - (swx * swx);
            double slope = Math.Abs(denominator) < 1e-12 ? 0 : ((sw * swxy) - (swx * swy)) / denominator;
            double intercept = (swy - (slope * swx)) / sw;
            double y = intercept + (slope * x);
            double spread = 0;
            for (int j = 0; j < near.Count; j++)
            {
                double fit = intercept + (slope * near[j].X);
                spread += weights[j] * Math.Pow(near[j].Y - fit, 2);
            }

            double se = Math.Sqrt(spread / sw) / Math.Sqrt(Math.Max(1, sw));
            result.Add((x, y, y - (1.96 * se), y + (1.96 * se)));
        }

        return result;
    }

    /// <summary>The 97.5th percentile of Student's t with <paramref name="df"/> degrees of freedom.</summary>
    private static double TQuantile(int df) => df switch
    {
        1 => 12.706,
        2 => 4.303,
        3 => 3.182,
        4 => 2.776,
        5 => 2.571,
        6 => 2.447,
        7 => 2.365,
        8 => 2.306,
        9 => 2.262,
        10 => 2.228,
        < 15 => 2.16,
        < 20 => 2.11,
        < 30 => 2.06,
        < 60 => 2.02,
        < 120 => 1.99,
        _ => 1.96,
    };
}
