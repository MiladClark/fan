using FanCore.Core.Models;

namespace FanCore.Core.Services;

public static class FanCurveEngine
{
    public const double MinTempC = 10.0;
    public const double MaxTempC = 100.0;
    public const double MinSpeedPercent = 0.0;
    public const double MaxSpeedPercent = 100.0;

    public static List<CurvePoint> Normalize(IEnumerable<CurvePoint>? points)
    {
        if (points is null)
            return CreatePresetCurve(SmartPreset.Balanced, FanCategory.Case);

        var cleaned = points
            .Where(p => double.IsFinite(p.TempC) && double.IsFinite(p.SpeedPercent))
            .Select(p => new CurvePoint(
                Math.Round(Math.Clamp(p.TempC, MinTempC, MaxTempC), 1),
                Math.Round(Math.Clamp(p.SpeedPercent, MinSpeedPercent, MaxSpeedPercent), 1)))
            .OrderBy(p => p.TempC)
            .ToList();

        if (cleaned.Count == 0)
            return CreatePresetCurve(SmartPreset.Balanced, FanCategory.Case);

        // Deduplicate identical temperatures by keeping the higher (safer) speed.
        var deduped = new List<CurvePoint>(cleaned.Count);
        foreach (var pt in cleaned)
        {
            if (deduped.Count > 0 && Math.Abs(deduped[^1].TempC - pt.TempC) < 0.5)
            {
                deduped[^1].SpeedPercent = Math.Max(deduped[^1].SpeedPercent, pt.SpeedPercent);
            }
            else
            {
                deduped.Add(pt);
            }
        }

        // Enforce non-decreasing curve safety so hotter temperatures never spin slower.
        for (int i = 1; i < deduped.Count; i++)
        {
            if (deduped[i].SpeedPercent < deduped[i - 1].SpeedPercent)
                deduped[i].SpeedPercent = deduped[i - 1].SpeedPercent;
        }

        return deduped;
    }

    public static double Evaluate(IReadOnlyList<CurvePoint>? rawPoints, double temperatureC)
    {
        if (!double.IsFinite(temperatureC))
            return 100.0; // Fail-safe: unknown temp runs full speed if software-controlled.

        var points = Normalize(rawPoints);
        if (points.Count == 1)
            return points[0].SpeedPercent;

        if (temperatureC <= points[0].TempC)
            return points[0].SpeedPercent;

        if (temperatureC >= points[^1].TempC)
            return points[^1].SpeedPercent;

        for (int i = 0; i < points.Count - 1; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            if (temperatureC >= a.TempC && temperatureC <= b.TempC)
            {
                var span = b.TempC - a.TempC;
                if (span <= 0.0001)
                    return Math.Max(a.SpeedPercent, b.SpeedPercent);

                var t = (temperatureC - a.TempC) / span;
                return Math.Clamp(a.SpeedPercent + (b.SpeedPercent - a.SpeedPercent) * t, MinSpeedPercent, MaxSpeedPercent);
            }
        }

        return points[^1].SpeedPercent;
    }

    public const double TurboSpeedPercent = 90.0;

    public static bool ShouldApplyGlobalPreset(FanCategory category, FanRole role, bool includeCaseFans)
    {
        if (role == FanRole.Fixed)
            return false;

        return category switch
        {
            FanCategory.Gpu => true,
            FanCategory.Cpu => true,
            FanCategory.Pump => true,
            FanCategory.Case => includeCaseFans,
            _ => false
        };
    }

    public static List<CurvePoint> CreatePresetCurve(SmartPreset preset, FanCategory category)
        => CreatePresetCurve(preset, category, TurboSpeedPercent, 25.0);

    public static List<CurvePoint> CreatePresetCurve(
        SmartPreset preset,
        FanCategory category,
        double turboCeilingPercent,
        double minCpuSafePercent = 25.0)
    {
        var turbo = Math.Round(Math.Clamp(turboCeilingPercent, 60.0, 100.0), 0);
        var minCpu = Math.Round(Math.Clamp(minCpuSafePercent, 15.0, 60.0), 0);
        var isCpuLike = category is FanCategory.Cpu or FanCategory.Pump;

        static double Scale(double ceiling, double ratio, double floor = 0.0)
            => Math.Round(Math.Clamp(Math.Max(ceiling * ratio, floor), 0.0, ceiling), 0);

        return preset switch
        {
            SmartPreset.ZeroRpm when !isCpuLike =>
            [
                new(30, 0),
                new(48, 0),
                new(52, Scale(turbo, 0.30, 24)),
                new(66, Scale(turbo, 0.45, 34)),
                new(78, Scale(turbo, 0.62, 48)),
                new(85, 100)
            ],
            SmartPreset.ZeroRpm =>
            [
                new(30, Scale(turbo, 0.28, minCpu)),
                new(50, Scale(turbo, 0.35, minCpu)),
                new(68, Scale(turbo, 0.52, minCpu)),
                new(80, Scale(turbo, 0.65, minCpu)),
                new(88, 100)
            ],
            SmartPreset.Silent => isCpuLike
                ? [
                    new(30, Scale(turbo, 0.28, minCpu)),
                    new(50, Scale(turbo, 0.37, minCpu)),
                    new(68, Scale(turbo, 0.54, minCpu)),
                    new(80, Scale(turbo, 0.68, minCpu)),
                    new(88, 100)
                ]
                : [
                    new(30, Scale(turbo, 0.22, 18)),
                    new(50, Scale(turbo, 0.33, 25)),
                    new(68, Scale(turbo, 0.48, 38)),
                    new(78, Scale(turbo, 0.65, 50)),
                    new(85, 100)
                ],
            SmartPreset.Turbo => isCpuLike
                ? [new(10, turbo), new(78, turbo), new(85, 100)]
                : [new(10, turbo), new(78, turbo), new(85, 100)],
            _ => isCpuLike
                ? [
                    new(30, Scale(turbo, 0.35, minCpu)),
                    new(50, Scale(turbo, 0.48, minCpu)),
                    new(68, Scale(turbo, 0.67, minCpu)),
                    new(80, Scale(turbo, 0.82, minCpu)),
                    new(88, 100)
                ]
                : [
                    new(30, Scale(turbo, 0.33, 25)),
                    new(48, Scale(turbo, 0.46, 35)),
                    new(65, Scale(turbo, 0.66, 48)),
                    new(78, Scale(turbo, 0.82, 60)),
                    new(85, 100)
                ]
        };
    }

    public static SmartPreset DetectMatchingPreset(
        IReadOnlyList<CurvePoint>? points,
        FanCategory category,
        double turboCeilingPercent = TurboSpeedPercent,
        double minCpuSafePercent = 25.0)
    {
        if (points is null || points.Count == 0)
            return SmartPreset.Balanced;

        var normalized = Normalize(points);
        SmartPreset[] candidates = [SmartPreset.ZeroRpm, SmartPreset.Silent, SmartPreset.Balanced, SmartPreset.Turbo];
        foreach (var preset in candidates)
        {
            var expected = CreatePresetCurve(preset, category, turboCeilingPercent, minCpuSafePercent);
            if (expected.Count != normalized.Count)
                continue;

            bool match = true;
            for (int i = 0; i < expected.Count; i++)
            {
                if (Math.Abs(expected[i].TempC - normalized[i].TempC) > 1.0 ||
                    Math.Abs(expected[i].SpeedPercent - normalized[i].SpeedPercent) > 1.0)
                {
                    match = false;
                    break;
                }
            }
            if (match) return preset;
        }
        return SmartPreset.Custom;
    }


    /// <summary>
    /// Generates a smooth, safe 5-point curve from user-specified idle and target temperatures.
    /// </summary>
    public static List<CurvePoint> GenerateSmoothCurve(
        double idleTempC,
        double maxTempC,
        double minSpeedPercent,
        double maxSpeedPercent,
        bool allowZeroRpm)
    {
        var startTemp = Math.Clamp(idleTempC, 20, 65);
        var endTemp = Math.Clamp(maxTempC, startTemp + 15, 95);
        var minSpd = allowZeroRpm ? 0 : Math.Clamp(minSpeedPercent, 15, 70);
        var maxSpd = Math.Clamp(maxSpeedPercent, Math.Max(minSpd + 10, 50), 100);

        if (allowZeroRpm)
        {
            var wakeTemp = Math.Clamp(startTemp + 10, startTemp + 5, endTemp - 15);
            var midTemp = Math.Round((wakeTemp + endTemp) / 2.0, 0);
            return Normalize(
            [
                new(Math.Round(startTemp, 0), 0),
                new(Math.Round(wakeTemp, 0), 0),
                new(Math.Round(wakeTemp + 4, 0), Math.Max(30, Math.Round(minSpeedPercent, 0))),
                new(midTemp, Math.Round((Math.Max(30, minSpeedPercent) + maxSpd) * 0.55, 0)),
                new(Math.Round(endTemp, 0), Math.Round(maxSpd, 0))
            ]);
        }

        var t1 = startTemp;
        var t2 = startTemp + (endTemp - startTemp) * 0.35;
        var t3 = startTemp + (endTemp - startTemp) * 0.70;
        var t4 = endTemp;

        var s1 = minSpd;
        var s2 = minSpd + (maxSpd - minSpd) * 0.25;
        var s3 = minSpd + (maxSpd - minSpd) * 0.62;
        var s4 = maxSpd;

        return Normalize(
        [
            new(Math.Round(t1, 0), Math.Round(s1, 0)),
            new(Math.Round(t2, 0), Math.Round(s2, 0)),
            new(Math.Round(t3, 0), Math.Round(s3, 0)),
            new(Math.Round(t4, 0), Math.Round(s4, 0))
        ]);
    }
}
