using FanCore.Core.Models;
using FanCore.Core.Services;
using Xunit;

namespace FanCore.Tests;

public sealed class FanSafetyControllerTests
{
    [Fact]
    public void CriticalGpuTemp_OverridesManualModeTo100Percent()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();
        settings.CriticalGpuTempC = 85;

        var fan = new FanChannelState { Id = "gpu-1", Category = FanCategory.Gpu, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig { FanId = "gpu-1", Mode = FanControlMode.Manual, ManualSpeedPercent = 25 };
        var snap = new HardwareSnapshot
        {
            Gpu = new GpuSnapshot { TemperatureC = 86 }
        };

        var decision = controller.Compute(fan, cfg, snap, settings, 1.0);

        Assert.True(decision.IsFailSafeActive);
        Assert.True(decision.UseSoftwareControl);
        Assert.Equal(100, decision.TargetPercent);

        // Stays latched until temperature cools past release margin (85 - 4 = 81).
        snap.Gpu.TemperatureC = 83;
        var stillLatched = controller.Compute(fan, cfg, snap, settings, 1.0);
        Assert.True(stillLatched.IsFailSafeActive);
        Assert.Equal(100, stillLatched.TargetPercent);

        // Releases below 81°C.
        snap.Gpu.TemperatureC = 79;
        var released = controller.Compute(fan, cfg, snap, settings, 1.0);
        Assert.False(released.IsFailSafeActive);
        Assert.Equal(25, released.TargetPercent);
    }

    [Fact]
    public void CpuFan_EnforcesMinimumSafeFloor()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();
        settings.EnforceMinimumCpuFanSpeed = true;
        settings.MinimumCpuFanPercent = 30;

        var fan = new FanChannelState { Id = "cpu-1", Category = FanCategory.Cpu, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig { FanId = "cpu-1", Mode = FanControlMode.Manual, ManualSpeedPercent = 0 };
        var snap = new HardwareSnapshot { Cpu = new CpuSnapshot { TemperatureC = 45 } };

        var decision = controller.Compute(fan, cfg, snap, settings, 1.0);

        Assert.True(decision.UseSoftwareControl);
        Assert.Equal(30, decision.TargetPercent);
    }

    [Fact]
    public void CurveMode_MissingSensor_ReleasesSafelyToAuto()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();

        var fan = new FanChannelState { Id = "gpu-1", Category = FanCategory.Gpu, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig
        {
            FanId = "gpu-1",
            Mode = FanControlMode.Curve,
            SensorSource = SensorSource.Gpu,
            CurvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Balanced, FanCategory.Gpu)
        };
        var snap = new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = null } };

        var decision = controller.Compute(fan, cfg, snap, settings, 1.0);

        Assert.False(decision.UseSoftwareControl);
        Assert.Null(decision.TargetPercent);
    }

    [Fact]
    public void Hysteresis_HoldsSpeedOnSmallTempDrop_ButReactsImmediatelyToRise()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();

        var fan = new FanChannelState { Id = "sys-1", Category = FanCategory.Case, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig
        {
            FanId = "sys-1",
            Mode = FanControlMode.Curve,
            SensorSource = SensorSource.Gpu,
            HysteresisC = 4.0,
            ResponseSeconds = 0.2,
            CurvePoints = [new(30, 20), new(70, 100)]
        };

        var d1 = controller.Compute(fan, cfg, new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 50 } }, settings, 1.0);
        Assert.Equal(60, d1.TargetPercent);

        // Drop of 2°C (< hysteresis 4°C) should hold at 60%.
        var d2 = controller.Compute(fan, cfg, new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 48 } }, settings, 1.0);
        Assert.Equal(60, d2.TargetPercent);

        // Rise to 60°C should react immediately upward.
        var d3 = controller.Compute(fan, cfg, new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 60 } }, settings, 1.0);
        Assert.True(d3.TargetPercent > d2.TargetPercent);
    }

    [Fact]
    public void CategoryOverride_UsesCpuSensorAndCpuMinimumFloor()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();
        settings.EnforceMinimumCpuFanSpeed = true;
        settings.MinimumCpuFanPercent = 30;

        // Motherboard reports generic SYS 6 header as Case, user tags Role = Cpu.
        var fan = new FanChannelState { Id = "mb-sys-6", Category = FanCategory.Case, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig { FanId = "mb-sys-6", Mode = FanControlMode.Manual, ManualSpeedPercent = 10, SensorSource = SensorSource.Auto };
        var snap = new HardwareSnapshot
        {
            Cpu = new CpuSnapshot { TemperatureC = 52 },
            Gpu = new GpuSnapshot { TemperatureC = 34 }
        };

        var decision = controller.Compute(fan, cfg, snap, settings, 1.0, categoryOverride: FanCategory.Cpu);

        Assert.Equal(52, decision.EffectiveTempC);
        Assert.Equal(30, decision.TargetPercent);
        Assert.Contains("MIN", decision.Reason);
    }

    [Fact]
    public void NullPerFanHysteresis_InheritsGlobalSettings()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();
        settings.GlobalHysteresisC = 5.0;
        settings.GlobalResponseSeconds = 0.2;

        var fan = new FanChannelState { Id = "sys-1", Category = FanCategory.Case, IsAvailable = true, IsControllable = true };
        var cfg = new FanChannelConfig
        {
            FanId = "sys-1",
            Mode = FanControlMode.Curve,
            SensorSource = SensorSource.Gpu,
            HysteresisC = null,
            ResponseSeconds = null,
            CurvePoints = [new(30, 20), new(70, 100)]
        };

        var d1 = controller.Compute(fan, cfg, new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 50 } }, settings, 1.0);
        Assert.Equal(60, d1.TargetPercent);

        // Drop of 3°C (< global hysteresis 5°C) must hold at 60%.
        var d2 = controller.Compute(fan, cfg, new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 47 } }, settings, 1.0);
        Assert.Equal(60, d2.TargetPercent);
    }

    [Fact]
    public void TurboPreset_JumpsImmediatelyTo90Percent_WithoutRampLag()
    {
        var controller = new FanSafetyController();
        var settings = SettingsStore.CreateDefaultSettings();
        settings.GlobalResponseSeconds = 8.0; // Very slow ramp

        var fan = new FanChannelState { Id = "gpu-1", Category = FanCategory.Gpu, IsAvailable = true, IsControllable = true };
        var snap = new HardwareSnapshot { Gpu = new GpuSnapshot { TemperatureC = 40 } };

        // Prime _lastOutput at 30% using Balanced curve.
        var balancedCfg = new FanChannelConfig
        {
            FanId = "gpu-1",
            Mode = FanControlMode.Curve,
            Preset = SmartPreset.Balanced,
            CurvePoints = [new(30, 30), new(80, 75)]
        };
        var initial = controller.Compute(fan, balancedCfg, snap, settings, 0.5);
        Assert.True(initial.TargetPercent < 50);

        // Switching to Turbo must jump straight to 90% even with slow global ramp!
        var turboCfg = new FanChannelConfig
        {
            FanId = "gpu-1",
            Mode = FanControlMode.Curve,
            Preset = SmartPreset.Turbo,
            CurvePoints = FanCurveEngine.CreatePresetCurve(SmartPreset.Turbo, FanCategory.Gpu, 90.0)
        };
        var turboDecision = controller.Compute(fan, turboCfg, snap, settings, 0.2);
        Assert.Equal(90, turboDecision.TargetPercent);
    }
}

