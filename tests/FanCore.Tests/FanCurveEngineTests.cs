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

    [Fact]
    public void TurboPreset_Targets90PercentImmediately_AndHits100AtCriticalHeat()
    {
        var gpuCurve = FanCurveEngine.CreatePresetCurve(SmartPreset.Turbo, FanCategory.Gpu);
        var cpuCurve = FanCurveEngine.CreatePresetCurve(SmartPreset.Turbo, FanCategory.Cpu);

        Assert.Equal(90, FanCurveEngine.Evaluate(gpuCurve, 35), 1);
        Assert.Equal(90, FanCurveEngine.Evaluate(cpuCurve, 35), 1);
        Assert.Equal(100, FanCurveEngine.Evaluate(gpuCurve, 85), 1);
        Assert.Equal(100, FanCurveEngine.Evaluate(cpuCurve, 85), 1);
    }

    [Fact]
    public void ZeroRpmPreset_StopsGpuAtIdle_ButKeepsCpuSpinning()
    {
        var gpuCurve = FanCurveEngine.CreatePresetCurve(SmartPreset.ZeroRpm, FanCategory.Gpu);
        var cpuCurve = FanCurveEngine.CreatePresetCurve(SmartPreset.ZeroRpm, FanCategory.Cpu);

        Assert.Equal(0, FanCurveEngine.Evaluate(gpuCurve, 35), 1);
        Assert.True(FanCurveEngine.Evaluate(cpuCurve, 35) >= 25);
    }

    [Fact]
    public void ShouldApplyGlobalPreset_ScopesToGpuAndCpuOnlyByDefault()
    {
        Assert.True(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Gpu, FanRole.Auto, includeCaseFans: false));
        Assert.True(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Cpu, FanRole.Cpu, includeCaseFans: false));
        Assert.True(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Pump, FanRole.Pump, includeCaseFans: false));
        Assert.False(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Case, FanRole.Auto, includeCaseFans: false));
        Assert.True(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Case, FanRole.Auto, includeCaseFans: true));
        Assert.False(FanCurveEngine.ShouldApplyGlobalPreset(FanCategory.Case, FanRole.Fixed, includeCaseFans: true));
    }

    [Theory]
    [InlineData(FanCategory.Gpu)]
    [InlineData(FanCategory.Case)]
    [InlineData(FanCategory.Cpu)]
    public void StandardizedPresets_NeverExceedTurboBelowCriticalTemp(FanCategory category)
    {
        var turbo = FanCurveEngine.CreatePresetCurve(SmartPreset.Turbo, category, 90.0);
        var balanced = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, category, 90.0);
        var silent = FanCurveEngine.CreatePresetCurve(SmartPreset.Silent, category, 90.0);
        var zero = FanCurveEngine.CreatePresetCurve(SmartPreset.ZeroRpm, category, 90.0);

        foreach (var temp in new[] { 30.0, 45.0, 55.0, 65.0, 75.0, 78.0 })
        {
            var t = FanCurveEngine.Evaluate(turbo, temp);
            var b = FanCurveEngine.Evaluate(balanced, temp);
            var s = FanCurveEngine.Evaluate(silent, temp);
            var z = FanCurveEngine.Evaluate(zero, temp);

            Assert.Equal(90.0, t, 1);
            Assert.True(b < t, $"{category}@{temp}°C: balanced ({b}) must be < turbo ({t})");
            Assert.True(s <= b, $"{category}@{temp}°C: silent ({s}) must be <= balanced ({b})");
            Assert.True(z <= s + 0.5, $"{category}@{temp}°C: zero ({z}) must be <= silent ({s})");
        }
    }

    [Fact]
    public void Presets_ScaleRelativeToCustomTurboCeiling()
    {
        var turbo80 = FanCurveEngine.CreatePresetCurve(SmartPreset.Turbo, FanCategory.Gpu, 80.0);
        var balanced80 = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, FanCategory.Gpu, 80.0);
        var balanced95 = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, FanCategory.Gpu, 95.0);

        Assert.Equal(80.0, FanCurveEngine.Evaluate(turbo80, 50.0), 1);
        Assert.True(FanCurveEngine.Evaluate(balanced80, 78.0) < FanCurveEngine.Evaluate(balanced95, 78.0));
        Assert.True(FanCurveEngine.Evaluate(balanced80, 78.0) < 80.0);
    }

    [Fact]
    public void DetectMatchingPreset_IdentifiesStandardAndCustomCurves()
    {
        var silent = FanCurveEngine.CreatePresetCurve(SmartPreset.Silent, FanCategory.Gpu, 90.0);
        Assert.Equal(SmartPreset.Silent, FanCurveEngine.DetectMatchingPreset(silent, FanCategory.Gpu, 90.0));

        var custom = new List<CurvePoint> { new(25, 33), new(70, 77), new(90, 100) };
        Assert.Equal(SmartPreset.Custom, FanCurveEngine.DetectMatchingPreset(custom, FanCategory.Gpu, 90.0));
    }
}

