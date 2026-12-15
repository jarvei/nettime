using System.Diagnostics;
using System.Security.Principal;
using Microsoft.Win32;
using NetTime.Core;

namespace NetTime.Gui;

/// <summary>Windows 10/11 integration helpers: per-user Run key and SCM service config.</summary>
public static class WindowsIntegration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

    public static bool IsAdministrator()
    {
        try
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    public static void SetRunAtLogin(bool enabled, string exePath)
    {
        if (!OperatingSystem.IsWindows())
            return;

        using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: true)
                        ?? Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
        if (key is null)
            throw new InvalidOperationException("Could not open the Windows Run registry key.");

        if (enabled)
            key.SetValue(NetTimeConstants.RunRegistryValueName, $"\"{exePath}\" --minimized");
        else
            key.DeleteValue(NetTimeConstants.RunRegistryValueName, throwOnMissingValue: false);
    }

    public static (int ExitCode, string Output) RunSc(params string[] arguments)
    {
        var startInfo = new ProcessStartInfo
        {
            FileName = "sc.exe",
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true
        };
        foreach (var argument in arguments)
            startInfo.ArgumentList.Add(argument);

        using var process = Process.Start(startInfo)
                            ?? throw new InvalidOperationException("Could not start sc.exe.");
        var stdout = process.StandardOutput.ReadToEnd();
        var stderr = process.StandardError.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, string.IsNullOrWhiteSpace(stderr) ? stdout : stdout + Environment.NewLine + stderr);
    }

    public static bool IsServiceInstalled()
    {
        if (!OperatingSystem.IsWindows())
            return false;
        var (exitCode, _) = RunSc("query", NetTimeConstants.ServiceName);
        return exitCode == 0;
    }

    public static bool? GetServiceAutoStart()
    {
        if (!OperatingSystem.IsWindows())
            return null;

        var (exitCode, output) = RunSc("qc", NetTimeConstants.ServiceName);
        if (exitCode != 0)
            return null;
        if (output.Contains("AUTO_START", StringComparison.OrdinalIgnoreCase))
            return true;
        if (output.Contains("DEMAND_START", StringComparison.OrdinalIgnoreCase))
            return false;
        return null;
    }

    public static void SetServiceAutoStart(bool autoStart)
    {
        var (exitCode, output) = RunSc(
            "config",
            NetTimeConstants.ServiceName,
            "start=",
            autoStart ? "auto" : "demand");
        if (exitCode != 0)
            throw new InvalidOperationException(
                $"Could not update the NetTime service configuration (sc.exe exit {exitCode}): {output.Trim()}");
    }
}
