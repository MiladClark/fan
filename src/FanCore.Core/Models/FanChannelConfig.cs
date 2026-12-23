namespace FanCore.Core.Models;

public sealed class FanChannelConfig
{
    public string FanId { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public FanControlMode Mode { get; set; } = FanControlMode.Auto;
    public double ManualSpeedPercent { get; set; } = 40;
    public SensorSource SensorSource { get; set; } = SensorSource.Auto;
    public SmartPreset Preset { get; set; } = SmartPreset.Balanced;
    public double HysteresisC { get; set; } = 3.0;
    public double ResponseSeconds { get; set; } = 1.5;
    public double MinSafePercent { get; set; } = 0;
    public bool SyncWithGroup { get; set; }
    public List<CurvePoint> CurvePoints { get; set; } = new();

    public FanChannelConfig Clone() => new()
    {
        FanId = FanId,
        DisplayName = DisplayName,
        Mode = Mode,
        ManualSpeedPercent = ManualSpeedPercent,
        SensorSource = SensorSource,
        Preset = Preset,
        HysteresisC = HysteresisC,
        ResponseSeconds = ResponseSeconds,
        MinSafePercent = MinSafePercent,
        SyncWithGroup = SyncWithGroup,
        CurvePoints = CurvePoints.Select(p => p.Clone()).ToList()
    };
}
