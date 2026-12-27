using System.Text.Json;
using System.Text.Json.Serialization;
using FanCore.Core.Models;

namespace FanCore.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Converters = { new JsonStringEnumConverter() }
    };

    public string FilePath { get; }

    public SettingsStore(string? customPath = null)
    {
        if (!string.IsNullOrWhiteSpace(customPath))
        {
            FilePath = customPath;
        }
        else
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            FilePath = Path.Combine(appData, "FanCore", "settings.json");
        }
    }

    public AppSettings Load()
    {
        try
        {
            if (!File.Exists(FilePath))
                return CreateDefaultSettings();

            var json = File.ReadAllText(FilePath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            return Sanitize(settings ?? CreateDefaultSettings());
        }
        catch
        {
            return CreateDefaultSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var safeSettings = Sanitize(settings);
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var tempPath = FilePath + ".tmp";
        var json = JsonSerializer.Serialize(safeSettings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, FilePath, overwrite: true);
    }

    public void ExportTo(AppSettings settings, string targetPath)
    {
        var safeSettings = Sanitize(settings);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(safeSettings, JsonOptions);
        File.WriteAllText(targetPath, json);
    }

    public AppSettings ImportFrom(string sourcePath)
    {
        var json = File.ReadAllText(sourcePath);
        var imported = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions)
                       ?? throw new InvalidDataException("Settings file is empty or invalid.");
        var sanitized = Sanitize(imported);
        Save(sanitized);
        return sanitized;
    }

    public static AppSettings CreateDefaultSettings()
    {
        return Sanitize(new AppSettings());
    }

    public static AppSettings Sanitize(AppSettings settings)
    {
        settings.ActiveProfileSlot = Math.Clamp(settings.ActiveProfileSlot, 1, 3);
        settings.RefreshIntervalMs = Math.Clamp(settings.RefreshIntervalMs, 500, 5000);
        settings.CriticalGpuTempC = Math.Clamp(settings.CriticalGpuTempC, 70, 100);
        settings.CriticalCpuTempC = Math.Clamp(settings.CriticalCpuTempC, 75, 105);
        settings.GlobalHysteresisC = Math.Clamp(settings.GlobalHysteresisC, 0, 15);
        settings.GlobalResponseSeconds = Math.Clamp(settings.GlobalResponseSeconds, 0.2, 10.0);
        settings.TurboSpeedPercent = Math.Clamp(settings.TurboSpeedPercent, 60.0, 100.0);
        settings.MinimumCpuFanPercent = Math.Clamp(settings.MinimumCpuFanPercent, 15, 60);
        settings.Language = string.Equals(settings.Language, "fa", StringComparison.OrdinalIgnoreCase) ? "fa" : "en";
        settings.Theme = string.Equals(settings.Theme, "light", StringComparison.OrdinalIgnoreCase) ? "light" : "dark";

        settings.FanRoles = settings.FanRoles is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(settings.FanRoles, StringComparer.OrdinalIgnoreCase);

        settings.FanDisplayNames = settings.FanDisplayNames is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(settings.FanDisplayNames
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key, kv => kv.Value.Trim(), StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

        settings.SectionNames = settings.SectionNames is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(settings.SectionNames
                .Where(kv => !string.IsNullOrWhiteSpace(kv.Key) && !string.IsNullOrWhiteSpace(kv.Value))
                .ToDictionary(kv => kv.Key, kv => kv.Value.Trim(), StringComparer.OrdinalIgnoreCase),
                StringComparer.OrdinalIgnoreCase);

        settings.HiddenFanIds = settings.HiddenFanIds is null
            ? new(StringComparer.OrdinalIgnoreCase)
            : new(settings.HiddenFanIds.Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.OrdinalIgnoreCase);

        settings.Profiles ??= new List<FanProfile>();

        for (int slot = 1; slot <= 3; slot++)
        {
            if (settings.Profiles.All(p => p.Slot != slot))
            {
                settings.Profiles.Add(new FanProfile { Slot = slot, Name = slot.ToString() });
            }
        }

        settings.Profiles = settings.Profiles
            .Where(p => p.Slot is >= 1 and <= 3)
            .OrderBy(p => p.Slot)
            .Select(p =>
            {
                p.Name = string.IsNullOrWhiteSpace(p.Name) ? p.Slot.ToString() : p.Name.Trim();
                p.Channels = p.Channels is null
                    ? new(StringComparer.OrdinalIgnoreCase)
                    : new(p.Channels, StringComparer.OrdinalIgnoreCase);
                foreach (var cfg in p.Channels.Values)
                {
                    if (cfg.HysteresisC.HasValue)
                        cfg.HysteresisC = Math.Clamp(cfg.HysteresisC.Value, 0, 15);
                    if (cfg.ResponseSeconds.HasValue)
                        cfg.ResponseSeconds = Math.Clamp(cfg.ResponseSeconds.Value, 0.2, 10.0);
                    cfg.MinSafePercent = Math.Clamp(cfg.MinSafePercent, 0, 100);
                }
                return p;
            })
            .ToList();

        return settings;
    }
}

