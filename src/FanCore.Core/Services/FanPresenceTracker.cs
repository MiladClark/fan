using FanCore.Core.Models;

namespace FanCore.Core.Services;

/// <summary>
/// Distinguishes actively spinning fans, legitimately parked Zero-RPM fans,
/// and disconnected / powered-off / phantom SuperIO headers using multi-signal hysteresis.
/// </summary>
public sealed class FanPresenceTracker
{
    public const int DefaultDisconnectedTickThreshold = 3;
    public const double SpinningRpmThreshold = 50.0;
    public const double ExpectSpinningPwmThreshold = 25.0;
    public const double ExpectSpinningTempC = 55.0;

    private sealed class TrackState
    {
        public bool EverSpun { get; set; }
        public int DeadZeroTicks { get; set; }
        public FanPresenceState LastState { get; set; } = FanPresenceState.Active;
    }

    private readonly Dictionary<string, TrackState> _states = new(StringComparer.OrdinalIgnoreCase);
    private readonly int _disconnectedThreshold;

    public FanPresenceTracker(int disconnectedThreshold = DefaultDisconnectedTickThreshold)
    {
        _disconnectedThreshold = Math.Max(1, disconnectedThreshold);
    }

    public void Reset() => _states.Clear();

    public void RemoveMissing(ISet<string> presentIds)
    {
        var stale = _states.Keys.Where(id => !presentIds.Contains(id)).ToList();
        foreach (var id in stale)
            _states.Remove(id);
    }

    public FanPresenceState Evaluate(
        FanChannelState fan,
        FanControlMode mode,
        SmartPreset preset,
        double? commandedPercent,
        double? referenceTempC)
    {
        if (!_states.TryGetValue(fan.Id, out var st))
        {
            st = new TrackState();
            _states[fan.Id] = st;
        }

        var hasRpmValue = fan.Rpm.HasValue && double.IsFinite(fan.Rpm.Value);
        var rpm = hasRpmValue ? fan.Rpm!.Value : -1;
        var reportedPct = fan.Percent.HasValue && double.IsFinite(fan.Percent.Value) ? fan.Percent!.Value : -1;

        // Signal 1: Physically spinning -> definitely Active.
        if (rpm >= SpinningRpmThreshold)
        {
            st.EverSpun = true;
            st.DeadZeroTicks = 0;
            st.LastState = FanPresenceState.Active;
            return FanPresenceState.Active;
        }

        // Signal 2: No RPM sensor AND no control interface -> absent / phantom.
        if (!fan.HasRpmSensor && !fan.HasControlInterface && !fan.IsControllable)
        {
            st.DeadZeroTicks = _disconnectedThreshold;
            st.LastState = FanPresenceState.Unavailable;
            return FanPresenceState.Unavailable;
        }

        // Signal 3: Explicitly flagged unavailable with no RPM and no valid percent.
        if (!fan.IsAvailable && rpm <= 0 && reportedPct <= 0)
        {
            st.DeadZeroTicks = _disconnectedThreshold;
            st.LastState = FanPresenceState.Unavailable;
            return FanPresenceState.Unavailable;
        }

        // Signal 4: No tach reading at all (rpm == null).
        if (!hasRpmValue)
        {
            // Keep PWM-only header only if it reports a live positive duty cycle or software command.
            bool hasLiveDuty = reportedPct > 0 || (commandedPercent.HasValue && commandedPercent.Value > 0 && st.EverSpun);
            if (!hasLiveDuty)
            {
                st.DeadZeroTicks++;
                st.LastState = st.DeadZeroTicks >= _disconnectedThreshold
                    ? FanPresenceState.Unavailable
                    : FanPresenceState.Active;
                return st.LastState;
            }
            st.DeadZeroTicks = 0;
            st.LastState = FanPresenceState.Active;
            return FanPresenceState.Active;
        }

        // Signal 5: rpm is reported as 0 (or < SpinningRpmThreshold).
        // Distinguish Zero-RPM idle (legitimately stopped) from an empty/off header!
        var effectiveDuty = commandedPercent ?? (reportedPct >= 0 ? reportedPct : (double?)null);
        bool isLowDuty = effectiveDuty.HasValue && effectiveDuty.Value < ExpectSpinningPwmThreshold;
        bool isZeroRpmCapable = fan.Category is FanCategory.Gpu or FanCategory.Case;
        bool zeroRpmExpected =
            (preset == SmartPreset.ZeroRpm && mode == FanControlMode.Curve && isZeroRpmCapable) ||
            (isLowDuty && (st.EverSpun || isZeroRpmCapable) && (!referenceTempC.HasValue || referenceTempC.Value < ExpectSpinningTempC));

        if (zeroRpmExpected)
        {
            st.DeadZeroTicks = 0;
            st.LastState = FanPresenceState.ZeroRpmIdle;
            return FanPresenceState.ZeroRpmIdle;
        }

        // Otherwise we expect the fan to be spinning (duty >= 25%, or Auto under warm temp, or CPU/Pump).
        st.DeadZeroTicks++;
        if (st.DeadZeroTicks >= _disconnectedThreshold)
        {
            st.LastState = FanPresenceState.Unavailable;
            return FanPresenceState.Unavailable;
        }

        // Keep briefly while confirming to avoid UI flicker on startup/transition.
        return st.LastState == FanPresenceState.Unavailable
            ? FanPresenceState.Unavailable
            : FanPresenceState.ZeroRpmIdle;
    }
}
