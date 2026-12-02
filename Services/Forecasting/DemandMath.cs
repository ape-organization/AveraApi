namespace PharmacyAPI.Services.Forecasting
{
    /// <summary>
    /// Pure demand statistics and forecasting methods.
    /// Every series is ordered oldest -> newest, one value per period.
    /// No database access, so it can be tested in isolation.
    /// </summary>
    public static class DemandMath
    {
        public static double Mean(IReadOnlyList<double> series) =>
            series.Count == 0 ? 0 : series.Average();

        /// <summary>
        /// Sample standard deviation (0 for fewer than two values).
        /// </summary>
        public static double StdDev(IReadOnlyList<double> series)
        {
            if (series.Count < 2)
                return 0;

            var mean = Mean(series);
            var sumSquares = series.Sum(x => (x - mean) * (x - mean));

            return Math.Sqrt(sumSquares / (series.Count - 1));
        }

        /// <summary>
        /// Coefficient of variation = std dev / mean.
        /// Null when there is no demand at all.
        /// </summary>
        public static double? CoefficientOfVariation(IReadOnlyList<double> series)
        {
            var mean = Mean(series);

            return mean <= 0 ? null : StdDev(series) / mean;
        }

        // =====================================================
        // SIMPLE EXPONENTIAL SMOOTHING
        // For stable demand (X): a flat forecast at the smoothed level.
        // =====================================================

        public static double SimpleExponentialSmoothing(
            IReadOnlyList<double> series,
            double alpha = 0.3)
        {
            if (series.Count == 0)
                return 0;

            var level = series[0];

            for (var i = 1; i < series.Count; i++)
                level = alpha * series[i] + (1 - alpha) * level;

            return Math.Max(level, 0);
        }

        // =====================================================
        // HOLT (DOUBLE EXPONENTIAL SMOOTHING)
        // For variable demand (Y): level + trend, so a product that is
        // picking up or slowing down is projected that way.
        // =====================================================

        public static double[] Holt(
            IReadOnlyList<double> series,
            int horizon,
            double alpha = 0.3,
            double beta = 0.1)
        {
            if (series.Count == 0)
                return new double[horizon];

            if (series.Count == 1)
                return Enumerable.Repeat(Math.Max(series[0], 0), horizon).ToArray();

            var level = series[0];
            var trend = series[1] - series[0];

            for (var i = 1; i < series.Count; i++)
            {
                var previousLevel = level;

                level = alpha * series[i] + (1 - alpha) * (level + trend);
                trend = beta * (level - previousLevel) + (1 - beta) * trend;
            }

            // Negative demand is impossible.
            return Enumerable.Range(1, horizon)
                .Select(h => Math.Max(level + h * trend, 0))
                .ToArray();
        }

        // =====================================================
        // CROSTON (SBA VARIANT)
        // For erratic / intermittent demand (Z): smooths the size of
        // the non-zero sales and the gap between them separately.
        // Returns the expected demand per period.
        // =====================================================

        public static double Croston(
            IReadOnlyList<double> series,
            double alpha = 0.1)
        {
            double? size = null;
            double interval = 0;
            var periodsSinceDemand = 0;

            foreach (var value in series)
            {
                periodsSinceDemand++;

                if (value <= 0)
                    continue;

                if (size == null)
                {
                    size = value;
                    interval = periodsSinceDemand;
                }
                else
                {
                    size = alpha * value + (1 - alpha) * size.Value;
                    interval = alpha * periodsSinceDemand + (1 - alpha) * interval;
                }

                periodsSinceDemand = 0;
            }

            if (size == null || interval <= 0)
                return 0;

            // Syntetos-Boylan correction removes Croston's upward bias.
            return (1 - alpha / 2) * size.Value / interval;
        }

        // =====================================================
        // SERVICE LEVEL -> Z SCORE
        // Inverse standard normal CDF (Acklam's approximation,
        // accurate to ~1e-9), e.g. 0.95 -> 1.645.
        // =====================================================

        public static double ZScore(double serviceLevel)
        {
            var p = Math.Clamp(serviceLevel, 0.5, 0.9999);

            const double pHigh = 0.97575;

            double[] a =
            {
                -3.969683028665376e+01, 2.209460984245205e+02,
                -2.759285104469687e+02, 1.383577518672690e+02,
                -3.066479806614716e+01, 2.506628277459239e+00
            };
            double[] b =
            {
                -5.447609879822406e+01, 1.615858368580409e+02,
                -1.556989798598866e+02, 6.680131188771972e+01,
                -1.328068155288572e+01
            };
            double[] c =
            {
                -7.784894002430293e-03, -3.223964580411365e-01,
                -2.400758277161838e+00, -2.549732539343734e+00,
                 4.374664141464968e+00,  2.938163982698783e+00
            };
            double[] d =
            {
                7.784695709041462e-03, 3.224671290700398e-01,
                2.445134137142996e+00, 3.754408661907416e+00
            };

            if (p > pHigh)
            {
                var q = Math.Sqrt(-2 * Math.Log(1 - p));

                return -(((((c[0] * q + c[1]) * q + c[2]) * q + c[3]) * q + c[4]) * q + c[5]) /
                       ((((d[0] * q + d[1]) * q + d[2]) * q + d[3]) * q + 1);
            }

            var r = p - 0.5;
            var s = r * r;

            return (((((a[0] * s + a[1]) * s + a[2]) * s + a[3]) * s + a[4]) * s + a[5]) * r /
                   (((((b[0] * s + b[1]) * s + b[2]) * s + b[3]) * s + b[4]) * s + 1);
        }
    }
}
