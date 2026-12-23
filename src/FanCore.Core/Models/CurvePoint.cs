namespace FanCore.Core.Models;

public sealed class CurvePoint
{
    public double TempC { get; set; }
    public double SpeedPercent { get; set; }

    public CurvePoint() { }

    public CurvePoint(double tempC, double speedPercent)
    {
        TempC = tempC;
        SpeedPercent = speedPercent;
    }

    public CurvePoint Clone() => new(TempC, SpeedPercent);
}
