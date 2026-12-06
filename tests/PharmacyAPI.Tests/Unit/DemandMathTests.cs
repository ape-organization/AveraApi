using PharmacyAPI.Services.Forecasting;

namespace PharmacyAPI.Tests.Unit;

public class DemandMathTests
{
    [Fact]
    public void Mean_and_sample_std_dev()
    {
        double[] s = [2, 4, 4, 4, 5, 5, 7, 9];

        Assert.Equal(5, DemandMath.Mean(s), 10);
        // Sample (n-1) standard deviation of this series is 2.138...
        Assert.Equal(2.1380899, DemandMath.StdDev(s), 6);
    }

    [Fact]
    public void Empty_and_single_value_series_are_safe()
    {
        Assert.Equal(0, DemandMath.Mean([]));
        Assert.Equal(0, DemandMath.StdDev([]));
        Assert.Equal(0, DemandMath.StdDev([5]));
        Assert.Null(DemandMath.CoefficientOfVariation([]));
        Assert.Null(DemandMath.CoefficientOfVariation([0, 0, 0]));
        Assert.Equal(0, DemandMath.SimpleExponentialSmoothing([]));
        Assert.Equal(0, DemandMath.Croston([]));
        Assert.Equal(new double[3], DemandMath.Holt([], 3));
        Assert.Equal([4, 4, 4], DemandMath.Holt([4], 3));
    }

    [Fact]
    public void Coefficient_of_variation_separates_stable_from_erratic()
    {
        var stable = DemandMath.CoefficientOfVariation([10, 11, 9, 10, 12, 10, 9, 11])!.Value;
        var erratic = DemandMath.CoefficientOfVariation([0, 0, 8, 0, 1, 0, 0, 0])!.Value;

        Assert.True(stable < 0.5, $"stable CV {stable}");
        Assert.True(erratic > 1, $"erratic CV {erratic}");
    }

    [Fact]
    public void Ses_of_a_constant_series_is_that_constant()
    {
        Assert.Equal(7, DemandMath.SimpleExponentialSmoothing([7, 7, 7, 7]), 10);
    }

    [Fact]
    public void Ses_weights_recent_periods_more()
    {
        // Level: 10 -> 0.3*20 + 0.7*10 = 13
        Assert.Equal(13, DemandMath.SimpleExponentialSmoothing([10, 20]), 10);
    }

    [Fact]
    public void Holt_follows_a_linear_trend_and_never_goes_negative()
    {
        var up = DemandMath.Holt([1, 2, 3, 4, 5, 6, 7, 8], 3);
        Assert.Equal(9, up[0], 6);
        Assert.Equal(10, up[1], 6);
        Assert.Equal(11, up[2], 6);

        var down = DemandMath.Holt([8, 6, 4, 2, 0], 5);
        Assert.All(down, v => Assert.True(v >= 0));
    }

    [Fact]
    public void Croston_estimates_intermittent_demand()
    {
        // 6 pieces every 3 weeks -> about 2 a week, with the SBA correction (1 - 0.1/2).
        double[] s = [0, 0, 6, 0, 0, 6, 0, 0, 6];
        Assert.Equal(2 * 0.95, DemandMath.Croston(s), 6);
    }

    [Theory]
    [InlineData(0.50, 0.0)]
    [InlineData(0.85, 1.0364)]
    [InlineData(0.90, 1.2816)]
    [InlineData(0.95, 1.6449)]
    [InlineData(0.99, 2.3263)]
    public void ZScore_matches_the_normal_table(double serviceLevel, double expected)
    {
        Assert.Equal(expected, DemandMath.ZScore(serviceLevel), 3);
    }

    [Fact]
    public void ZScore_is_clamped()
    {
        Assert.Equal(0, DemandMath.ZScore(0.1), 6);
        Assert.True(DemandMath.ZScore(1.5) < 4);
    }
}
