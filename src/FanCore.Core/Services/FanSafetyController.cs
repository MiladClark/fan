using FanCore.Core.Models;

namespace FanCore.Core.Services;

public sealed record FanControlDecision(
    bool UseSoftwareControl,
    double? TargetPercent,
    double? EffectiveTempC,
    bool IsFailSafeActive,
    string Reason);

public sealed class FanSafetyController
{
    private const double FailSafeReleaseMarginC = 4.0;

    private readonly Dictionary<string, double> _latchedTemps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, double> _lastOutput = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, bool> _failSafeLatched = new(StringComparer.OrdinalIgnoreCase);

    public void ResetState()
    {
        _latchedTemps.Clear();
        _lastOutput.Clear();
        _failSafeLatched.Clear();
    }

    public void ResetFanState(string fanId)
    {
        _latchedTemps.Remove(fanId);
        _lastOutput.Remove(fanId);
    }

    public static double? ResolveTemperature(SensorSource source, FanCategory category, HardwareSnapshot snapshot)
    {
        var effectiveSource = source == SensorSource.Auto
            ? category switch
            {
                FanCategory.Gpu => SensorSource.Gpu,
                FanCategory.Cpu or FanCategory.Pump => SensorSource.Cpu,
                _ => SensorSource.MaxCpuGpu
            }
            : source;

        return effectiveSource switch
        {
            SensorSource.Gpu => snapshot.Gpu.TemperatureC,
            SensorSource.Cpu => snapshot.Cpu.TemperatureC,
            SensorSource.Motherboard => snapshot.Motherboard.SystemTempC ?? snapshot.Motherboard.VrmTempC ?? snapshot.Cpu.TemperatureC,
            SensorSource.MaxCpuGpu => MaxNullable(snapshot.Cpu.TemperatureC, snapshot.Gpu.TemperatureC),
            _ => snapshot.Cpu.TemperatureC ?? snapshot.Gpu.TemperatureC
        };
    }

    public FanControlDecision Compute(
        FanChannelState fan,
        FanChannelConfig config,
        HardwareSnapshot snapshot,
        AppSettings settings,
        double deltaSeconds,
        FanCategory? categoryOverride = null)
    {
        var category = categoryOverride ?? fan.Category;
        var temp = ResolveTemperature(config.SensorSource, category, snapshot);
        var criticalActive = EvaluateFailSafeLatch(fan.Id, category, snapshot, settings);

        // Critical temperature override ALWAYS wins over Auto/Manual/Curve.
        if (settings.FailSafeEnabled && criticalActive)
        {
            _lastOutput[fan.Id] = 100.0;
            return new FanControlDecision(
                UseSoftwareControl: true,
                TargetPercent: 100.0,
                EffectiveTempC: temp,
                IsFailSafeActive: true,
                Reason: "FAIL-SAFE 100%");
        }

        if (config.Mode == FanControlMode.Auto)
        {
            _latchedTemps.Remove(fan.Id);
            _lastOutput.Remove(fan.Id);
            return new FanControlDecision(
                UseSoftwareControl: false,
                TargetPercent: null,
                EffectiveTempC: temp,
                IsFailSafeActive: false,
                Reason: "AUTO");
        }

        if (config.Mode == FanControlMode.Manual)
        {
            var clamped = Math.Round(ApplyMinimumFloor(config.ManualSpeedPercent, category, config, settings), 0);
            var wasClamped = clamped > Math.Round(Math.Clamp(config.ManualSpeedPercent, 0, 100), 0) + 0.5;
            _lastOutput[fan.Id] = clamped;
            return new FanControlDecision(
                UseSoftwareControl: true,
                TargetPercent: clamped,
                EffectiveTempC: temp,
                IsFailSafeActive: false,
                Reason: wasClamped ? $"MAN {clamped:0}% (MIN)" : $"MAN {clamped:0}%");
        }

        // CURVE mode: if sensor reading is missing/invalid, release control safely to hardware AUTO.
        if (!temp.HasValue || !double.IsFinite(temp.Value))
        {
            _latchedTemps.Remove(fan.Id);
            _lastOutput.Remove(fan.Id);
            return new FanControlDecision(
                UseSoftwareControl: false,
                TargetPercent: null,
                EffectiveTempC: null,
                IsFailSafeActive: false,
                Reason: "NO TEMP → AUTO");
        }

        var hysteresis = Math.Clamp(config.HysteresisC ?? settings.GlobalHysteresisC, 0, 15);
        var effectiveTemp = config.Preset == SmartPreset.Turbo
            ? temp.Value
            : ApplyHysteresis(fan.Id, temp.Value, hysteresis);
        var desired = FanCurveEngine.Evaluate(config.CurvePoints, effectiveTemp);
        desired = ApplyMinimumFloor(desired, category, config, settings);

        double smoothed;
        if (config.Preset == SmartPreset.Turbo)
        {
            // Immediate response for Turbo preset (no ramp lag).
            smoothed = desired;
            _lastOutput[fan.Id] = smoothed;
        }
        else
        {
            var responseSec = Math.Clamp(config.ResponseSeconds ?? settings.GlobalResponseSeconds, 0.2, 10.0);
            smoothed = ApplyRamp(fan.Id, desired, Math.Max(deltaSeconds, 0.1), responseSec);
        }

        // Keep integer PWM steps to minimize unnecessary controller writes.
        var rounded = Math.Round(Math.Clamp(smoothed, 0, 100), 0);
        var tag = config.Preset switch
        {
            SmartPreset.Turbo => $"TURBO {rounded:0}%",
            SmartPreset.Silent => $"SILENT {rounded:0}%",
            SmartPreset.ZeroRpm when rounded <= 0.5 => "ZERO-RPM",
            SmartPreset.ZeroRpm => $"ZERO {rounded:0}%",
            SmartPreset.Balanced => $"BAL {rounded:0}%",
            _ => $"CURVE {rounded:0}%"
        };

        return new FanControlDecision(
            UseSoftwareControl: true,
            TargetPercent: rounded,
            EffectiveTempC: temp.Value,
            IsFailSafeActive: false,
            Reason: tag);
    }

    private bool EvaluateFailSafeLatch(string fanId, FanCategory category, HardwareSnapshot snapshot, AppSettings settings)
    {
        if (!settings.FailSafeEnabled)
        {
            _failSafeLatched[fanId] = false;
            return false;
        }

        var wasLatched = _failSafeLatched.GetValueOrDefault(fanId, false);
        var gpuCrit = snapshot.Gpu.TemperatureC.HasValue &&
                      snapshot.Gpu.TemperatureC.Value >= (wasLatched ? settings.CriticalGpuTempC - FailSafeReleaseMarginC : settings.CriticalGpuTempC);
        var cpuCrit = snapshot.Cpu.TemperatureC.HasValue &&
                      snapshot.Cpu.TemperatureC.Value >= (wasLatched ? settings.CriticalCpuTempC - FailSafeReleaseMarginC : settings.CriticalCpuTempC);

        bool active = category switch
        {
            FanCategory.Gpu => gpuCrit,
            FanCategory.Cpu or FanCategory.Pump => cpuCrit,
            _ => gpuCrit || cpuCrit
        };

        _failSafeLatched[fanId] = active;
        return active;
    }

    private double ApplyHysteresis(string fanId, double currentTemp, double hysteresisC)
    {
        if (!_latchedTemps.TryGetValue(fanId, out var latched))
        {
            _latchedTemps[fanId] = currentTemp;
            return currentTemp;
        }

        // Always react immediately to rising temps; delay slow-downs inside hysteresis band.
        if (currentTemp >= latched || (latched - currentTemp) >= hysteresisC)
        {
            _latchedTemps[fanId] = currentTemp;
            return currentTemp;
        }

        return latched;
    }

    private double ApplyRamp(string fanId, double desired, double deltaSeconds, double responseSeconds)
    {
        if (!_lastOutput.TryGetValue(fanId, out var previous))
        {
            _lastOutput[fanId] = desired;
            return desired;
        }

        // Step up faster than step down for thermal safety and acoustic calm.
        var maxUpPerSec = 100.0 / Math.Max(0.4, responseSeconds * 0.6);
        var maxDownPerSec = 100.0 / Math.Max(1.0, responseSeconds * 1.8);

        var diff = desired - previous;
        var next = diff >= 0
            ? previous + Math.Min(diff, maxUpPerSec * deltaSeconds)
            : previous - Math.Min(-diff, maxDownPerSec * deltaSeconds);

        next = Math.Clamp(next, 0, 100);
        _lastOutput[fanId] = next;
        return next;
    }

    private static double ApplyMinimumFloor(double speedPercent, FanCategory category, FanChannelConfig config, AppSettings settings)
    {
        var floor = Math.Clamp(config.MinSafePercent, 0, 100);
        if (settings.EnforceMinimumCpuFanSpeed && category is FanCategory.Cpu or FanCategory.Pump)
        {
            floor = Math.Max(floor, Math.Clamp(settings.MinimumCpuFanPercent, 15, 60));
        }

        return Math.Clamp(Math.Max(speedPercent, floor), 0, 100);
    }

    private static double? MaxNullable(double? a, double? b) =>
        a.HasValue && b.HasValue ? Math.Max(a.Value, b.Value) : a ?? b;
}
