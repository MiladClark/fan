namespace FanCore.Core.Models;

public sealed class FanProfile
{
    public int Slot { get; set; } = 1;
    public string Name { get; set; } = "Profile 1";
    public Dictionary<string, FanChannelConfig> Channels { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public FanProfile Clone() => new()
    {
        Slot = Slot,
        Name = Name,
        Channels = Channels.ToDictionary(
            kv => kv.Key,
            kv => kv.Value.Clone(),
            StringComparer.OrdinalIgnoreCase)
    };
}

public sealed class AppSettings
{
    public int ActiveProfileSlot { get; set; } = 1;
    public int RefreshIntervalMs { get; set; } = 1000;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartWithWindows { get; set; }
    public bool StartMinimizedToTray { get; set; } = true;
    public bool AutoSaveChanges { get; set; } = true;
    public bool HideUnavailableFans { get; set; } = true;
    public bool FailSafeEnabled { get; set; } = true;
    public double CriticalGpuTempC { get; set; } = 85.0;
    public double CriticalCpuTempC { get; set; } = 92.0;
    public double GlobalHysteresisC { get; set; } = 3.0;
    public double GlobalResponseSeconds { get; set; } = 1.5;
    public double TurboSpeedPercent { get; set; } = 90.0;
    public bool EnforceMinimumCpuFanSpeed { get; set; } = true;
    public double MinimumCpuFanPercent { get; set; } = 25.0;
    public bool IncludeCaseFansInGlobalPresets { get; set; }
    public bool PreferSimulationMode { get; set; }
    public string Language { get; set; } = "en";
    public string Theme { get; set; } = "dark";
    public Dictionary<string, FanRole> FanRoles { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> FanDisplayNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, string> SectionNames { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> HiddenFanIds { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public List<FanProfile> Profiles { get; set; } =
    [
        new() { Slot = 1, Name = "1" },
        new() { Slot = 2, Name = "2" },
        new() { Slot = 3, Name = "3" }
    ];

    public FanProfile GetProfile(int slot)
    {
        var profile = Profiles.FirstOrDefault(p => p.Slot == slot);
        if (profile is null)
        {
            profile = new FanProfile { Slot = slot, Name = slot.ToString() };
            Profiles.Add(profile);
        }
        return profile;
    }

    public string GetSectionName(string key, string defaultName)
    {
        if (SectionNames.TryGetValue(key, out var custom) && !string.IsNullOrWhiteSpace(custom))
            return custom.Trim();
        return defaultName;
    }
}

