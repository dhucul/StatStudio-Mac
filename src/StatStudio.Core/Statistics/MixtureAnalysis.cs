using MathNet.Numerics.Distributions;
using MathNet.Numerics.LinearAlgebra;

namespace StatStudio.Core.Statistics;

public sealed record MixtureResult(
    string Response, IReadOnlyList<RegressionTerm> Terms,
    double S, double RSquared, double RSquaredAdj, int N, bool Quadratic);

/// <summary>Scheffé canonical mixture-model regression (no intercept, since components sum to 1).</summary>
public static class MixtureAnalysis
{
    public static MixtureResult Fit(double[] y, double[][] components, IReadOnlyList<string> names,
        bool quadratic, string response = "Y")
    {
        int n = y.Length;
        int q = components.Length;

        if (q < 2 || names.Count != q || components.Any(c => c.Length != n))
            throw new ArgumentException("Provide one name and one value per run for each component.");
        // Accept the rounding in worksheets written by older releases (5 decimal places).
        for (int row = 0; row < n; row++)
        {
            double total = 0;
            foreach (var column in components)
            {
                double value = column[row];
                if (!double.IsFinite(value) || value < 0 || value > 1)
                    throw new ArgumentException($"Row {row + 1}: components must lie between 0 and 1.");
                total += value;
            }
            if (Math.Abs(total - 1) > q * 0.000005 + 1e-12)
                throw new ArgumentException($"Row {row + 1}: component proportions must sum to 1.");
        }

        long termCount = quadratic ? (long)q * (q + 1L) / 2 : q;
        if (n <= termCount) throw new ArgumentException($"Need more than {termCount} runs for this mixture model.");
        var cols = new List<double[]>();
        var termNames = new List<string>();
        for (int j = 0; j < q; j++) { cols.Add(components[j]); termNames.Add(names[j]); }
        if (quadratic)
            for (int i = 0; i < q; i++)
                for (int j = i + 1; j < q; j++)
                {
                    var col = new double[n];
                    for (int r = 0; r < n; r++) col[r] = components[i][r] * components[j][r];
                    cols.Add(col);
                    termNames.Add($"{names[i]}*{names[j]}");
                }

        int p = cols.Count;
        // Strict: n == p is saturated (df error 0), which silently NaNs every SE and p-value.

        var X = Matrix<double>.Build.Dense(n, p);
        for (int r = 0; r < n; r++) for (int c = 0; c < p; c++) X[r, c] = cols[c][r];
        var Y = Vector<double>.Build.DenseOfArray(y);

        var qr = X.QR(MathNet.Numerics.LinearAlgebra.Factorization.QRMethod.Thin);
        var triangular = qr.R;
        if (triangular.Svd(computeVectors: false).Rank < p)
            throw new ArgumentException("The mixture design must have full column rank.");
        var inverseR = triangular.Inverse();
        var XtXinv = inverseR * inverseR.Transpose();
        var beta = qr.Solve(Y);
        if (beta.Any(b => double.IsNaN(b) || double.IsInfinity(b)))
            throw new ArgumentException("Cannot fit — the mixture design is singular for this model.");

        var fitted = X * beta;
        var resid = Y - fitted;
        double sse = resid.DotProduct(resid);
        double yBar = y.Average();
        double sst = y.Sum(v => (v - yBar) * (v - yBar));
        int dfErr = n - p;
        double mse = dfErr > 0 ? sse / dfErr : double.NaN;
        double s = Math.Sqrt(mse);
        double r2 = sst > 0 ? 1 - sse / sst : double.NaN;
        double r2adj = (sst > 0 && dfErr > 0) ? 1 - (sse / dfErr) / (sst / (n - 1)) : double.NaN;

        var tDist = dfErr > 0 ? new StudentT(0, 1, dfErr) : null;
        var coefs = beta.ToArray();
        var terms = new List<RegressionTerm>(p);
        for (int j = 0; j < p; j++)
        {
            double se = Math.Sqrt(Math.Max(0, mse * XtXinv[j, j]));
            double t = se > 0 ? coefs[j] / se : double.NaN;
            double pv = tDist != null && !double.IsNaN(t) ? 2 * tDist.CumulativeDistribution(-Math.Abs(t)) : double.NaN;
            terms.Add(new RegressionTerm(termNames[j], coefs[j], se, t, pv));
        }
        return new MixtureResult(response, terms, s, r2, r2adj, n, quadratic);
    }
}
