using FanCore.Core.Models;
using FanCore.Core.Services;
using Xunit;

namespace FanCore.Tests;

public sealed class SettingsStoreTests
{
    [Fact]
    public void SaveAndLoad_RoundTripsProfilesAndClampsUnsafeBounds()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"fancore-test-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempFile);
            var settings = SettingsStore.CreateDefaultSettings();
            settings.ActiveProfileSlot = 2;
            settings.CriticalGpuTempC = 140; // Unsafe -> sanitized to 100.
            settings.MinimumCpuFanPercent = 5; // Too low -> sanitized to 15.

            var p2 = settings.GetProfile(2);
            p2.Channels["gpu-1"] = new FanChannelConfig
            {
                FanId = "gpu-1",
                Mode = FanControlMode.Curve,
                Preset = SmartPreset.Custom,
                CurvePoints = [new(35, 30), new(75, 90)]
            };

            store.Save(settings);
            var loaded = store.Load();

            Assert.Equal(2, loaded.ActiveProfileSlot);
            Assert.Equal(100, loaded.CriticalGpuTempC);
            Assert.Equal(15, loaded.MinimumCpuFanPercent);
            Assert.True(loaded.GetProfile(2).Channels.ContainsKey("gpu-1"));
            Assert.Equal(2, loaded.GetProfile(2).Channels["gpu-1"].CurvePoints.Count);
        }
        finally
        {
            if (File.Exists(tempFile))
                File.Delete(tempFile);
        }
    }

    [Fact]
    public void Defaults_HideUnavailableFansAndSetTurboTo90()
    {
        var defaults = SettingsStore.CreateDefaultSettings();
        Assert.True(defaults.HideUnavailableFans);
        Assert.True(defaults.StartMinimizedToTray);
        Assert.True(defaults.AutoSaveChanges);
        Assert.Equal(90.0, defaults.TurboSpeedPercent);
    }

    [Fact]
    public void SaveLoadExportImport_PreservesRenameMapsAndHiddenFansCaseInsensitively()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"fancore-test-{Guid.NewGuid():N}.json");
        var exportFile = Path.Combine(Path.GetTempPath(), $"fancore-export-{Guid.NewGuid():N}.json");
        try
        {
            var store = new SettingsStore(tempFile);
            var settings = SettingsStore.CreateDefaultSettings();
            settings.TurboSpeedPercent = 88;
            settings.FanDisplayNames["mb-sys-1"] = "Front Intake";
            settings.SectionNames["gpu"] = "Main GPU";
            settings.HiddenFanIds.Add("mb-sys-4");
            settings.GetProfile(1).Name = "Gaming";
            settings.Language = "fa";

            store.Save(settings);
            store.ExportTo(settings, exportFile);
            var loaded = store.ImportFrom(exportFile);

            Assert.Equal(88, loaded.TurboSpeedPercent);
            Assert.Equal("fa", loaded.Language);
            Assert.Equal("Gaming", loaded.GetProfile(1).Name);
            Assert.Equal("Front Intake", loaded.FanDisplayNames["MB-SYS-1"]);
            Assert.Equal("Main GPU", loaded.SectionNames["GPU"]);
            Assert.Contains("MB-SYS-4", loaded.HiddenFanIds);
        }
        finally
        {
            if (File.Exists(tempFile)) File.Delete(tempFile);
            if (File.Exists(exportFile)) File.Delete(exportFile);
        }
    }
}

