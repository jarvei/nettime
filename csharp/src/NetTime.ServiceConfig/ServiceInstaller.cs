using NetTime.Core;
using NetTime.Gui;

namespace NetTime.ServiceConfig;

public sealed record InstallResult(bool Success, string Message);

public static class ServiceInstaller
{
    public static InstallResult Install(string installDir, ServerConfig config)
    {
        if (!OperatingSystem.IsWindows())
            return new InstallResult(false, "The NetTime service can only be installed on Windows.");

        if (!WindowsIntegration.IsAdministrator())
            return new InstallResult(false, "Administrator privileges are required to install the NetTime service.");

        installDir = Path.GetFullPath(installDir);
        if (!installDir.EndsWith(Path.DirectorySeparatorChar))
            installDir += Path.DirectorySeparatorChar;

        var serviceExe = Path.Combine(installDir, "NetTime.Service.exe");
        if (!File.Exists(serviceExe))
        {
            var local = Path.Combine(AppContext.BaseDirectory, "NetTime.Service.exe");
            if (File.Exists(local))
                serviceExe = local;
            else
                return new InstallResult(false, $"NetTime.Service.exe was not found in {installDir}.");
        }

        try
        {
            new ConfigStore().Save(config);
        }
        catch (Exception ex)
        {
            return new InstallResult(false, "Could not save the NetTime configuration: " + ex.Message);
        }

        var startMode = config.ServiceOnBoot ? "auto" : "demand";
        var quotedServiceExe = $"\"{serviceExe}\"";

        if (WindowsIntegration.IsServiceInstalled())
        {
            WindowsIntegration.RunSc("stop", NetTimeConstants.ServiceName);
            WaitForStopped();

            var (configExit, configOutput) = WindowsIntegration.RunSc(
                "config",
                NetTimeConstants.ServiceName,
                "binPath=", quotedServiceExe,
                "start=", startMode,
                "DisplayName=", NetTimeConstants.DisplayName);
            if (configExit != 0)
                return new InstallResult(false, "Could not update the NetTime service: " + configOutput.Trim());
        }
        else
        {
            var (createExit, createOutput) = WindowsIntegration.RunSc(
                "create",
                NetTimeConstants.ServiceName,
                "binPath=", quotedServiceExe,
                "start=", startMode,
                "DisplayName=", NetTimeConstants.DisplayName);
            if (createExit != 0)
                return new InstallResult(false, "Could not create the NetTime service: " + createOutput.Trim());
        }

        // Restart on failure; best-effort.
        WindowsIntegration.RunSc(
            "failure",
            NetTimeConstants.ServiceName,
            "reset=", "86400",
            "actions=", "restart/5000/restart/5000/restart/5000");

        var guardNotes = CompetingTimeServices.EnforceOnce();
        var (startExit, startOutput) = WindowsIntegration.RunSc("start", NetTimeConstants.ServiceName);

        try
        {
            var trayExe = Path.Combine(installDir, "NetTime.exe");
            WindowsIntegration.SetRunAtLogin(config.LoadOnLogin, trayExe);
        }
        catch (Exception ex)
        {
            return new InstallResult(false,
                "The service was installed, but the logon setting could not be updated: " + ex.Message);
        }

        if (startExit != 0)
        {
            return new InstallResult(false,
                "The service was installed but could not be started: " + startOutput.Trim() +
                FormatNotes(guardNotes));
        }

        return new InstallResult(true,
            "The NetTime service has been installed and started." + FormatNotes(guardNotes));
    }

    public static InstallResult Uninstall(string installDir)
    {
        if (!OperatingSystem.IsWindows())
            return new InstallResult(false, "The NetTime service can only be uninstalled on Windows.");

        if (!WindowsIntegration.IsAdministrator())
            return new InstallResult(false, "Administrator privileges are required to uninstall the NetTime service.");

        var messages = new List<string>();

        try
        {
            WindowsIntegration.SetRunAtLogin(false, "");
        }
        catch (Exception ex)
        {
            messages.Add("Could not remove the logon entry: " + ex.Message);
        }

        if (WindowsIntegration.IsServiceInstalled())
        {
            WindowsIntegration.RunSc("stop", NetTimeConstants.ServiceName);
            WaitForStopped();
            var (exitCode, output) = WindowsIntegration.RunSc("delete", NetTimeConstants.ServiceName);
            if (exitCode != 0)
                messages.Add("Could not delete the service: " + output.Trim());
            else
                messages.Add("The NetTime service has been stopped and removed.");
        }
        else
        {
            messages.Add("The NetTime service is not installed.");
        }

        messages.AddRange(CompetingTimeServices.RestoreOnUninstall());

        var success = messages.All(m => !m.Contains("Could not", StringComparison.OrdinalIgnoreCase));
        return new InstallResult(success, string.Join(Environment.NewLine, messages));
    }

    private static string FormatNotes(IReadOnlyList<string> notes) =>
        notes.Count == 0 ? "" : Environment.NewLine + string.Join(Environment.NewLine, notes);

    private static void WaitForStopped()
    {
        for (var i = 0; i < 40; i++)
        {
            var (exitCode, output) = WindowsIntegration.RunSc("query", NetTimeConstants.ServiceName);
            if (exitCode != 0 || output.Contains("STOPPED", StringComparison.OrdinalIgnoreCase))
                return;
            Thread.Sleep(250);
        }
    }
}
