using MathNet.Numerics.Distributions;
using StatStudio.Core.Data;

namespace StatStudio.Core.Statistics;

public sealed record CorrelationResult(
    IReadOnlyList<string> Names, double[,] R, double[,] P, int[,] N, bool Spearman);

public static class Correlation
{
    public static (double R, double P, int N) Pearson(double[] x, double[] y)
    {
        int n = Math.Min(x.Length, y.Length);
        if (n < 2) return (double.NaN, double.NaN, n);
        double sx = 0, sy = 0;
        for (int i = 0; i < n; i++)
        {
            sx = Math.Max(sx, Math.Abs(x[i]));
            sy = Math.Max(sy, Math.Abs(y[i]));
        }
        if (sx == 0 || sy == 0) return (double.NaN, double.NaN, n);
        // Exact power-of-two rescaling also preserves nearby floating-point values.
        int ex = Math.ILogB(sx), ey = Math.ILogB(sy);
        double x0 = Math.ScaleB(x[0], -ex), y0 = Math.ScaleB(y[0], -ey);
        double mx = 0, my = 0;
        for (int i = 0; i < n; i++)
        {
            mx += Math.ScaleB(x[i], -ex) - x0;
            my += Math.ScaleB(y[i], -ey) - y0;
        }
        mx /= n;
        my /= n;
        double sxy = 0, sxx = 0, syy = 0;
        for (int i = 0; i < n; i++)
        {
            double dx = (Math.ScaleB(x[i], -ex) - x0) - mx;
            double dy = (Math.ScaleB(y[i], -ey) - y0) - my;
            sxy += dx * dy;
            sxx += dx * dx;
            syy += dy * dy;
        }
        double r = sxx > 0 && syy > 0
            ? Math.Clamp(sxy / (Math.Sqrt(sxx) * Math.Sqrt(syy)), -1, 1) : double.NaN;
        return (r, PFromR(r, n), n);
    }

    public static (double R, double P, int N) Spearman(double[] x, double[] y)
    {
        int n = Math.Min(x.Length, y.Length);
        if (n < 2) return (double.NaN, double.NaN, n);
        var rx = Ranking.Average(x.Take(n).ToArray());
        var ry = Ranking.Average(y.Take(n).ToArray());
        var (r, _, _) = Pearson(rx, ry);
        return (r, PFromR(r, n), n);
    }

    /// <summary>Pairwise correlation matrix over the columns (complete pairs per cell).</summary>
    public static CorrelationResult Matrix(IReadOnlyList<DataColumn> cols, bool spearman)
    {
        int k = cols.Count;
        var R = new double[k, k];
        var P = new double[k, k];
        var N = new int[k, k];
        for (int i = 0; i < k; i++)
        {
            var values = cols[i].NumericValues();
            R[i, i] = values.Length >= 2 && values.Any(v => v != values[0]) ? 1 : double.NaN;
            P[i, i] = double.NaN;
            N[i, i] = values.Length;
            for (int j = i + 1; j < k; j++)
            {
                var (xs, ys) = Columns.Pairwise(cols[i], cols[j]);
                var (r, p, n) = spearman ? Spearman(xs, ys) : Pearson(xs, ys);
                R[i, j] = R[j, i] = r;
                P[i, j] = P[j, i] = p;
                N[i, j] = N[j, i] = n;
            }
        }
        return new CorrelationResult(cols.Select(c => c.Name).ToList(), R, P, N, spearman);
    }

    private static double PFromR(double r, int n)
    {
        if (n < 3 || double.IsNaN(r)) return double.NaN;
        if (Math.Abs(r) >= 1.0) return 0.0;
        double t = r * Math.Sqrt((n - 2) / (1 - r * r));
        return 2 * new StudentT(0, 1, n - 2).CumulativeDistribution(-Math.Abs(t));
    }
}
