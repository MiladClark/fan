using FanCore.Core.Models;
using FanCore.Core.Services;
using Xunit;

namespace FanCore.Tests;

public sealed class FanCurveEngineTests
{
    [Fact]
    public void Normalize_SortsAndEnforcesMonotonicNonDecreasing()
    {
        var input = new List<CurvePoint>
        {
            new(70, 60),
            new(30, 40),
            new(50, 20), // Lower than 40 -> must be lifted to 40 for safety.
            new(120, 140) // Out of range -> clamped to 100, 100.
        };

        var result = FanCurveEngine.Normalize(input);

        Assert.Equal(4, result.Count);
        Assert.Equal(30, result[0].TempC);
        Assert.Equal(40, result[0].SpeedPercent);
        Assert.Equal(50, result[1].TempC);
        Assert.Equal(40, result[1].SpeedPercent);
        Assert.Equal(70, result[2].TempC);
        Assert.Equal(60, result[2].SpeedPercent);
        Assert.Equal(100, result[3].TempC);
        Assert.Equal(100, result[3].SpeedPercent);
    }

    [Fact]
    public void Evaluate_InterpolatesLinearlyBetweenPoints()
    {
        var curve = new List<CurvePoint>
        {
            new(40, 20),
            new(80, 100)
        };

        Assert.Equal(20, FanCurveEngine.Evaluate(curve, 30), 1);
        Assert.Equal(60, FanCurveEngine.Evaluate(curve, 60), 1);
        Assert.Equal(100, FanCurveEngine.Evaluate(curve, 95), 1);
    }

    [Fact]
    public void Evaluate_ReturnsFailSafe100_OnNaNTemperature()
    {
        var curve = new List<CurvePoint> { new(30, 20), new(80, 80) };
        Assert.Equal(100, FanCurveEngine.Evaluate(curve, double.NaN));
    }

    [Fact]
    public void GenerateSmoothCurve_ZeroRpm_StartsAtZeroAndRampsUp()
    {
        var curve = FanCurveEngine.GenerateSmoothCurve(30, 80, 35, 95, allowZeroRpm: true);
        Assert.True(curve.Count >= 4);
        Assert.Equal(0, curve[0].SpeedPercent);
        Assert.Equal(95, curve[^1].SpeedPercent);
    }
}
