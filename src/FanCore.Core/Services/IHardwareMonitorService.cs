using FanCore.Core.Models;

namespace FanCore.Core.Services;

public interface IHardwareMonitorService : IDisposable
{
    bool IsSimulated { get; }
    string StatusMessage { get; }
    HardwareSnapshot ReadSnapshot();
    bool TrySetFanSpeed(string fanId, double percent);
    bool TryRestoreFanDefault(string fanId);
    void RestoreAllToDefault();
    void Rescan() { }
}

