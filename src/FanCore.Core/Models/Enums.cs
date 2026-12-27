namespace FanCore.Core.Models;

public enum FanControlMode
{
    Auto = 0,
    Manual = 1,
    Curve = 2
}

public enum FanCategory
{
    Gpu = 0,
    Cpu = 1,
    Case = 2,
    Pump = 3
}

public enum FanRole
{
    Auto = 0,
    Cpu = 1,
    Pump = 2,
    Case = 3,
    Fixed = 4
}

public enum SensorSource
{
    Auto = 0,
    Gpu = 1,
    Cpu = 2,
    MaxCpuGpu = 3,
    Motherboard = 4
}

public enum SmartPreset
{
    Balanced = 0,
    Silent = 1,
    ZeroRpm = 2,
    Turbo = 3,
    Custom = 4
}

public enum FanPresenceState
{
    Active = 0,
    ZeroRpmIdle = 1,
    Unavailable = 2
}

