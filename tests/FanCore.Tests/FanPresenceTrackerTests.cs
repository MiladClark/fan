using FanCore.Core.Models;
using FanCore.Core.Services;
using Xunit;

namespace FanCore.Tests;

public sealed class FanPresenceTrackerTests
{
    [Fact]
    public void EmptyHeader_ZeroRpmWithPositivePwm_BecomesUnavailableAfterThreshold()
    {
        var tracker = new FanPresenceTracker(disconnectedThreshold: 3);
        var fan = new FanChannelState
        {
            Id = "mb-sys-3",
            Category = FanCategory.Case,
            HasRpmSensor = true,
            HasControlInterface = true,
            IsAvailable = true,
            IsControllable = true,
            Rpm = 0,
            Percent = 45
        };

        Assert.Equal(FanPresenceState.ZeroRpmIdle, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 45));
        Assert.Equal(FanPresenceState.ZeroRpmIdle, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 45));
        Assert.Equal(FanPresenceState.Unavailable, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 45));
    }

    [Fact]
    public void ZeroRpmGpuFan_LowDutyOrZeroPreset_StaysVisibleAsZeroRpmIdle()
    {
        var tracker = new FanPresenceTracker(disconnectedThreshold: 3);
        var fan = new FanChannelState
        {
            Id = "gpu-fan-1",
            Category = FanCategory.Gpu,
            HasRpmSensor = true,
            HasControlInterface = true,
            IsAvailable = true,
            IsControllable = true,
            Rpm = 0,
            Percent = 0
        };

        for (int i = 0; i < 6; i++)
        {
            var state = tracker.Evaluate(fan, FanControlMode.Curve, SmartPreset.ZeroRpm, 0, 38);
            Assert.Equal(FanPresenceState.ZeroRpmIdle, state);
        }
    }

    [Fact]
    public void SpinningFan_ResetsDeadCounterAndReportsActive()
    {
        var tracker = new FanPresenceTracker(disconnectedThreshold: 3);
        var fan = new FanChannelState
        {
            Id = "mb-sys-1",
            Category = FanCategory.Case,
            HasRpmSensor = true,
            HasControlInterface = true,
            IsAvailable = true,
            IsControllable = true,
            Rpm = 0,
            Percent = 50
        };

        tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 50);
        tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 50);

        fan.Rpm = 920;
        Assert.Equal(FanPresenceState.Active, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 50));

        // After spinning again, needs full 3 ticks to be marked unavailable.
        fan.Rpm = 0;
        Assert.Equal(FanPresenceState.ZeroRpmIdle, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 50));
    }

    [Fact]
    public void MissingSensorAndControl_ImmediatelyUnavailable()
    {
        var tracker = new FanPresenceTracker();
        var fan = new FanChannelState
        {
            Id = "gpu-fan-3",
            Category = FanCategory.Gpu,
            HasRpmSensor = false,
            HasControlInterface = false,
            IsAvailable = false,
            IsControllable = false,
            Rpm = null,
            Percent = null
        };

        Assert.Equal(FanPresenceState.Unavailable, tracker.Evaluate(fan, FanControlMode.Auto, SmartPreset.Balanced, null, 40));
    }
}
