namespace StatStudio.Core.Statistics;

public sealed record SubsetModel(
    IReadOnlyList<string> Predictors, int NumPredictors,
    double RSquared, double RSquaredAdj, double S, double MallowsCp);

public sealed record BestSubsetsResult(IReadOnlyList<SubsetModel> Models);

public sealed record StepwiseResult(RegressionResult Final, IReadOnlyList<string> Steps);

public static class RegressionExtensions
{
    /// <summary>Polynomial regression of y on x of the given degree (predictors x, x², …).</summary>
    public static RegressionResult Polynomial(double[] x, double[] y, int degree, string xName = "X", string response = "Y")
    {
        if (degree < 1 || degree >= y.Length - 1 || x.Length != y.Length)
            throw new ArgumentException("Polynomial degree requires enough paired observations.");
        var preds = new double[degree][];
        var names = new string[degree];
        for (int d = 1; d <= degree; d++)
        {
            preds[d - 1] = x.Select(v => Math.Pow(v, d)).ToArray();
            names[d - 1] = d == 1 ? xName : $"{xName}^{d}";
        }
        return Regression.Fit(y, preds, names, response);
    }

    /// <summary>All-subsets regression: every non-empty predictor subset, ranked by adjusted R².</summary>
    public static BestSubsetsResult BestSubsets(double[] y, double[][] predictors, IReadOnlyList<string> names)
    {
        int k = predictors.Length;
        if (k > 12) throw new ArgumentException("Best subsets is limited to 12 predictors.");

        var full = Regression.Fit(y, predictors, names);
        double mseFull = full.MsError;
        int n = y.Length;

        var models = new List<SubsetModel>();
        for (int mask = 1; mask < (1 << k); mask++)
        {
            var idx = Enumerable.Range(0, k).Where(b => (mask & (1 << b)) != 0).ToArray();
            var subPreds = idx.Select(b => predictors[b]).ToArray();
            var subNames = idx.Select(b => names[b]).ToList();
            try
            {
                var r = Regression.Fit(y, subPreds, subNames);
                int pParams = idx.Length + 1;
                double cp = mseFull > 0 ? r.SsError / mseFull - n + 2.0 * pParams : double.NaN;
                models.Add(new SubsetModel(subNames, idx.Length, r.RSquared, r.RSquaredAdj, r.S, cp));
            }
            catch (ArgumentException) { /* singular subset — skip */ }
        }
        return new BestSubsetsResult(models.OrderByDescending(m => m.RSquaredAdj).ToList());
    }

    /// <summary>Forward stepwise selection by p-value (enter while min p &lt; alphaEnter).</summary>
    public static StepwiseResult Stepwise(double[] y, double[][] predictors, IReadOnlyList<string> names,
        double alphaEnter = 0.15)
    {
        int k = predictors.Length;
        var inModel = new List<int>();
        var steps = new List<string>();

        while (true)
        {
            int best = -1;
            double bestP = double.PositiveInfinity;
            foreach (var cand in Enumerable.Range(0, k).Where(i => !inModel.Contains(i)))
            {
                var idx = inModel.Append(cand).ToArray();
                try
                {
                    var r = Regression.Fit(y, idx.Select(b => predictors[b]).ToArray(), idx.Select(b => names[b]).ToList());
                    double pNew = r.Terms.Last().P;  // candidate is the last predictor added
                    if (pNew < bestP) { bestP = pNew; best = cand; }
                }
                catch (ArgumentException) { /* skip singular */ }
            }
            if (best < 0 || bestP >= alphaEnter) break;
            inModel.Add(best);
            steps.Add($"Step {inModel.Count}: + {names[best]}  (p = {bestP:0.000})");
        }

        if (inModel.Count == 0)
        {
            steps.Add("No predictor met the entry criterion.");
            // An empty predictor list fits the intercept-only model.
        }

        var finalIdx = inModel.ToArray();
        var final = Regression.Fit(y, finalIdx.Select(b => predictors[b]).ToArray(), finalIdx.Select(b => names[b]).ToList());
        return new StepwiseResult(final, steps);
    }

}
