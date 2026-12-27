using System.Diagnostics;
using System.IO;
using System.Security;
using Microsoft.Win32;

namespace FanCore.App.Services;

public sealed record StartupResult(bool Success, bool IsEnabled, string Message);

/// <summary>
/// Manages Windows startup using Task Scheduler (RunLevel=HighestAvailable) so an elevated
/// requireAdministrator app launches reliably on user logon without being silently blocked
/// by Windows UAC or the HKCU\...\Run key.
/// </summary>
public static class StartupManager
{
    private const string TaskName = "FanCore";
    private const string LegacyRunKeyPath = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    public const string MinimizedArg = "--minimized";

    public static bool IsEnabled()
    {
        try
        {
            var (exitCode, output) = RunSchtasks($"/Query /TN \"{TaskName}\" /FO CSV /NH");
            return exitCode == 0 && output.Contains(TaskName, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex)
        {
            AppLogger.Warn($"Startup query failed: {ex.Message}");
            return false;
        }
    }

    public static StartupResult SetEnabled(bool enabled, bool startMinimized = true)
    {
        RemoveLegacyRunEntry();

        if (!enabled)
        {
            try
            {
                var (exitCode, output) = RunSchtasks($"/Delete /TN \"{TaskName}\" /F");
                if (exitCode == 0 || output.Contains("cannot find", StringComparison.OrdinalIgnoreCase) ||
                    output.Contains("does not exist", StringComparison.OrdinalIgnoreCase))
                {
                    AppLogger.Info("Windows startup task removed.");
                    return new StartupResult(true, false, "Startup disabled");
                }

                AppLogger.Warn($"Failed to remove startup task: {output.Trim()}");
                return new StartupResult(false, IsEnabled(), $"Startup remove failed: {output.Trim()}");
            }
            catch (Exception ex)
            {
                AppLogger.Error("Startup disable failed", ex);
                return new StartupResult(false, IsEnabled(), ex.Message);
            }
        }

        var exePath = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
        {
            return new StartupResult(false, false, "Executable path not found");
        }

        var workDir = Path.GetDirectoryName(exePath) ?? string.Empty;
        var args = startMinimized ? MinimizedArg : string.Empty;
        var xml = BuildTaskXml(exePath, args, workDir);
        var tempXmlPath = Path.Combine(Path.GetTempPath(), $"fancore-startup-{Guid.NewGuid():N}.xml");

        try
        {
            File.WriteAllText(tempXmlPath, xml, System.Text.Encoding.Unicode);
            var (exitCode, output) = RunSchtasks($"/Create /TN \"{TaskName}\" /XML \"{tempXmlPath}\" /F");
            if (exitCode == 0)
            {
                AppLogger.Info($"Windows startup task registered (minimized={startMinimized}).");
                return new StartupResult(true, true, startMinimized ? "Startup enabled (tray)" : "Startup enabled");
            }

            AppLogger.Warn($"Startup task create failed (code {exitCode}): {output.Trim()}");
            return new StartupResult(false, IsEnabled(), $"Startup failed: {output.Trim()}");
        }
        catch (Exception ex)
        {
            AppLogger.Error("Startup task registration failed", ex);
            return new StartupResult(false, IsEnabled(), ex.Message);
        }
        finally
        {
            try
            {
                if (File.Exists(tempXmlPath))
                    File.Delete(tempXmlPath);
            }
            catch
            {
                // Ignore temp cleanup failure.
            }
        }
    }

    private static string BuildTaskXml(string exePath, string arguments, string workingDirectory)
    {
        var escExe = SecurityElement.Escape(exePath) ?? exePath;
        var escArgs = SecurityElement.Escape(arguments) ?? string.Empty;
        var escDir = SecurityElement.Escape(workingDirectory) ?? string.Empty;
        var escUser = SecurityElement.Escape($"{Environment.UserDomainName}\\{Environment.UserName}") ?? Environment.UserName;

        var argsNode = string.IsNullOrWhiteSpace(escArgs)
            ? string.Empty
            : $"      <Arguments>{escArgs}</Arguments>{Environment.NewLine}";
        var dirNode = string.IsNullOrWhiteSpace(escDir)
            ? string.Empty
            : $"      <WorkingDirectory>{escDir}</WorkingDirectory>{Environment.NewLine}";

        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Description>FanCore automatic startup with elevated hardware monitoring privileges.</Description>
              </RegistrationInfo>
              <Triggers>
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{escUser}</UserId>
                  <Delay>PT5S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{escUser}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>HighestAvailable</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowHardTerminate>true</AllowHardTerminate>
                <StartWhenAvailable>true</StartWhenAvailable>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <Enabled>true</Enabled>
                <Hidden>false</Hidden>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
                <Priority>7</Priority>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{escExe}</Command>
            {argsNode}{dirNode}    </Exec>
              </Actions>
            </Task>
            """;
    }

    private static void RemoveLegacyRunEntry()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(LegacyRunKeyPath, writable: true);
            key?.DeleteValue(TaskName, throwOnMissingValue: false);
        }
        catch
        {
            // Legacy cleanup is best-effort.
        }
    }

    private static (int ExitCode, string Output) RunSchtasks(string arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "schtasks.exe",
                Arguments = arguments,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            }
        };

        process.Start();
        var stdOut = process.StandardOutput.ReadToEnd();
        var stdErr = process.StandardError.ReadToEnd();
        if (!process.WaitForExit(5000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            return (-1, "schtasks timed out");
        }

        var combined = string.IsNullOrWhiteSpace(stdErr) ? stdOut : $"{stdOut} {stdErr}";
        return (process.ExitCode, combined);
    }
}
