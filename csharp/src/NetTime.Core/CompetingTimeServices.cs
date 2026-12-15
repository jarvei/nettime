using System.ComponentModel;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text;
using System.Text.Json;

namespace NetTime.Core;

public sealed record CompetingServiceInfo(string Name, string DisplayName, uint State, uint StartType);

public sealed class DisabledServiceRecord
{
    public string Name { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public uint OriginalStartType { get; set; }
}

public sealed class DisabledServiceState
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true
    };

    public List<DisabledServiceRecord> Services { get; set; } = new();

    public static string DefaultPath =>
        Path.Combine(ConfigStore.DefaultDirectory, "disabled-services.json");

    public static DisabledServiceState Load(string? path = null)
    {
        try
        {
            var file = path ?? DefaultPath;
            if (!File.Exists(file))
                return new DisabledServiceState();
            var json = File.ReadAllText(file);
            return JsonSerializer.Deserialize<DisabledServiceState>(json, JsonOptions) ?? new DisabledServiceState();
        }
        catch
        {
            return new DisabledServiceState();
        }
    }

    public void Save(string? path = null)
    {
        var file = path ?? DefaultPath;
        var directory = Path.GetDirectoryName(file);
        if (!string.IsNullOrEmpty(directory))
            Directory.CreateDirectory(directory);
        var temporary = file + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(this, JsonOptions));
        File.Move(temporary, file, overwrite: true);
    }

    public DisabledServiceRecord? Find(string name) =>
        Services.FirstOrDefault(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Stops and disables competing clock synchronization services (starting with
/// Windows Time, w32time) while NetTime's service is running, and watches for a
/// service being re-enabled or restarted. Original start types are remembered in
/// %ProgramData%\NetTime\disabled-services.json so uninstall can restore them.
/// </summary>
public static class CompetingTimeServices
{
    public const string WindowsTimeService = "w32time";
    public const uint ServiceStopped = 1;
    public const uint ServiceStartPending = 2;
    public const uint ServiceStopPending = 3;
    public const uint ServiceRunning = 4;
    public const uint ServiceContinuePending = 5;
    public const uint ServicePausePending = 6;
    public const uint ServicePaused = 7;

    private const uint ServiceDisabled = 4;
    private const uint ServiceAutoStart = 2;
    private const uint ServiceDemandStart = 3;

    public static readonly IReadOnlySet<string> KnownServiceNames =
        new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "w32time",
            "vmictimesync",
            "D4",
            "D4Service",
            "Dimension4",
            "Dimension 4",
            "AboutTime",
            "NTPClock",
            "TimeSync",
            "SPTimeSync",
            "AtomicClockSync",
            "Tardis",
            "ntp",
            "ntpd",
            "chronyd",
            "openntpd"
        };

    private static readonly HashSet<string> IgnoredServiceNames = new(StringComparer.OrdinalIgnoreCase)
    {
        NetTimeConstants.ServiceName,
        "TimeBrokerSvc",
        "tzautoupdate"
    };

    /// <summary>
    /// Pure detection rule: true for dedicated clock synchronization services,
    /// false for NetTime itself plus Windows' Time Broker and time-zone updater.
    /// </summary>
    public static bool IsCompetingService(string serviceName, string? displayName)
    {
        if (string.IsNullOrWhiteSpace(serviceName))
            return false;

        var name = serviceName.Trim();
        if (IgnoredServiceNames.Contains(name))
            return false;
        if (string.Equals(name, NetTimeConstants.ServiceName, StringComparison.OrdinalIgnoreCase))
            return false;
        if (KnownServiceNames.Contains(name))
            return true;

        var display = Normalize(displayName);
        if (display.Length == 0)
            return false;

        if (display.Contains("time broker", StringComparison.Ordinal) ||
            display.Contains("broker de tiempo", StringComparison.Ordinal) ||
            display.Contains("time zone", StringComparison.Ordinal) ||
            display.Contains("zona horaria", StringComparison.Ordinal))
        {
            return false;
        }

        return display.Contains("time synchronization", StringComparison.Ordinal) ||
               display.Contains("clock synchronization", StringComparison.Ordinal) ||
               display.Contains("time sync", StringComparison.Ordinal) ||
               display.Contains("clock sync", StringComparison.Ordinal) ||
               display.Contains("sincronizacion de hora", StringComparison.Ordinal) ||
               display.Contains("sincronizacion de reloj", StringComparison.Ordinal) ||
               display.Contains("sincronizacion horaria", StringComparison.Ordinal) ||
               display.Equals("windows time", StringComparison.Ordinal) ||
               display.Equals("hora de windows", StringComparison.Ordinal);
    }

    private static string Normalize(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return "";

        var decomposed = value.Trim().Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var ch in decomposed)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark)
                continue;
            builder.Append(char.ToLowerInvariant(ch));
        }
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    public static IReadOnlyList<string> EnforceOnce(Action<string>? log = null, string? statePath = null)
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<string>();
        return EnforceOnceWindows(log, statePath);
    }

    public static IReadOnlyList<string> RestoreOnUninstall(Action<string>? log = null, string? statePath = null)
    {
        if (!OperatingSystem.IsWindows())
            return Array.Empty<string>();
        return RestoreOnUninstallWindows(log, statePath);
    }

    // ---------------------------------------------------------------------
    // Windows service control manager interop
    // ---------------------------------------------------------------------

    private const uint ScManagerAllAccess = 0xF003F;
    private const uint ServiceQueryConfig = 0x0001;
    private const uint ServiceChangeConfig = 0x0002;
    private const uint ServiceQueryStatus = 0x0004;
    private const uint ServiceStop = 0x0020;
    private const int ServiceControlStop = 0x00000001;
    private const uint ServiceWin32 = 0x00000030;
    private const uint ServiceStateAll = 0x00000003;
    private const int ScEnumProcessInfo = 0;
    private const uint ServiceNoChange = 0xFFFFFFFF;
    private const int ErrorMoreData = 234;
    private const int ErrorServiceDoesNotExist = 1060;
    private const int ErrorServiceNotActive = 1062;

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatusProcess
    {
        public uint ServiceType;
        public uint CurrentState;
        public uint ControlsAccepted;
        public uint Win32ExitCode;
        public uint ServiceSpecificExitCode;
        public uint CheckPoint;
        public uint WaitHint;
        public uint ProcessId;
        public uint ServiceFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct EnumServiceStatusProcess
    {
        public IntPtr ServiceName;
        public IntPtr DisplayName;
        public ServiceStatusProcess Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct QueryServiceConfig
    {
        public uint ServiceType;
        public uint StartType;
        public uint ErrorControl;
        public IntPtr BinaryPathName;
        public IntPtr LoadOrderGroup;
        public uint TagId;
        public IntPtr Dependencies;
        public IntPtr ServiceStartName;
        public IntPtr DisplayName;
    }

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern IntPtr OpenSCManager(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern IntPtr OpenService(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool CloseServiceHandle(IntPtr handle);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool EnumServicesStatusEx(
        IntPtr scManager,
        int infoLevel,
        uint serviceType,
        uint serviceState,
        IntPtr services,
        uint bufferSize,
        out uint bytesNeeded,
        out uint servicesReturned,
        ref uint resumeHandle,
        string? groupName);

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool QueryServiceStatus(IntPtr service, out ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool ControlService(IntPtr service, int control, ref ServiceStatus status);

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool QueryServiceConfigNative(
        IntPtr service,
        IntPtr serviceConfig,
        uint bufferSize,
        out uint bytesNeeded);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool ChangeServiceConfig(
        IntPtr service,
        uint serviceType,
        uint startType,
        uint errorControl,
        string? binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password,
        string? displayName);

    [SupportedOSPlatform("windows")]
    private static List<CompetingServiceInfo> EnumerateServices(IntPtr scManager)
    {
        var services = new List<CompetingServiceInfo>();
        var bufferSize = 1024 * 1024;
        var buffer = Marshal.AllocHGlobal(bufferSize);
        try
        {
            uint resume = 0;
            while (true)
            {
                if (!EnumServicesStatusEx(
                        scManager,
                        ScEnumProcessInfo,
                        ServiceWin32,
                        ServiceStateAll,
                        buffer,
                        (uint)bufferSize,
                        out var needed,
                        out var returned,
                        ref resume,
                        null))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ErrorMoreData || needed > bufferSize)
                        break;

                    bufferSize = (int)needed;
                    Marshal.FreeHGlobal(buffer);
                    buffer = Marshal.AllocHGlobal(bufferSize);
                    continue;
                }

                var stride = Marshal.SizeOf<EnumServiceStatusProcess>();
                for (var i = 0; i < returned; i++)
                {
                    var entry = Marshal.PtrToStructure<EnumServiceStatusProcess>(
                        IntPtr.Add(buffer, i * stride));
                    var name = Marshal.PtrToStringUni(entry.ServiceName) ?? "";
                    var display = Marshal.PtrToStringUni(entry.DisplayName) ?? "";
                    if (name.Length == 0)
                        continue;
                    services.Add(new CompetingServiceInfo(name, display,
                        entry.Status.CurrentState, 0));
                }

                if (returned == 0 || resume == 0)
                    break;
            }
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }

        return services;
    }

    [SupportedOSPlatform("windows")]
    private static bool TryQueryStartType(IntPtr service, out uint startType)
    {
        startType = 0;
        if (QueryServiceConfigNative(service, IntPtr.Zero, 0, out var needed))
            return false;
        var error = Marshal.GetLastWin32Error();
        if (error != 122 || needed == 0) // ERROR_INSUFFICIENT_BUFFER
            return false;

        var buffer = Marshal.AllocHGlobal((int)needed);
        try
        {
            if (!QueryServiceConfigNative(service, buffer, needed, out _))
                return false;

            var config = Marshal.PtrToStructure<QueryServiceConfig>(buffer);
            startType = config.StartType;
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool TryChangeStartType(IntPtr service, uint startType, out string? error)
    {
        if (ChangeServiceConfig(
                service,
                ServiceNoChange,
                startType,
                ServiceNoChange,
                null, null, IntPtr.Zero, null, null, null, null))
        {
            error = null;
            return true;
        }

        error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static bool TryStopService(IntPtr service, TimeSpan timeout, out string? error)
    {
        error = null;
        if (!QueryServiceStatus(service, out var status))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        if (status.CurrentState == ServiceStopped)
            return true;

        var stopRequested = true;
        if (status.CurrentState != ServiceStopPending)
        {
            stopRequested = ControlService(service, ServiceControlStop, ref status);
            if (!stopRequested)
            {
                var code = Marshal.GetLastWin32Error();
                if (code != ErrorServiceNotActive)
                {
                    error = new Win32Exception(code).Message;
                    return false;
                }
            }
        }

        var deadline = Environment.TickCount64 + (long)timeout.TotalMilliseconds;
        while (Environment.TickCount64 < deadline)
        {
            if (!QueryServiceStatus(service, out status))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }
            if (status.CurrentState == ServiceStopped)
                return true;
            Thread.Sleep(250);
        }

        error = "timed out waiting for the service to stop";
        return false;
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> EnforceOnceWindows(Action<string>? log, string? statePath)
    {
        var actions = new List<string>();
        var path = statePath ?? DisabledServiceState.DefaultPath;

        var scManager = OpenSCManager(null, null, ScManagerAllAccess);
        if (scManager == IntPtr.Zero)
        {
            var message = "Could not open the Service Control Manager: " +
                          new Win32Exception(Marshal.GetLastWin32Error()).Message;
            log?.Invoke(message);
            actions.Add(message);
            return actions;
        }

        try
        {
            var state = DisabledServiceState.Load(path);
            var stateChanged = false;

            foreach (var info in EnumerateServices(scManager))
            {
                if (!IsCompetingService(info.Name, info.DisplayName))
                    continue;

                var service = OpenService(
                    scManager,
                    info.Name,
                    ServiceStop | ServiceQueryStatus | ServiceQueryConfig | ServiceChangeConfig);
                if (service == IntPtr.Zero)
                {
                    var code = Marshal.GetLastWin32Error();
                    if (code != ErrorServiceDoesNotExist)
                    {
                        var message = $"Could not open time service '{info.Name}': " +
                                      new Win32Exception(code).Message;
                        log?.Invoke(message);
                        actions.Add(message);
                    }
                    continue;
                }

                try
                {
                    if (!TryQueryStartType(service, out var startType))
                        continue;

                    var display = string.IsNullOrWhiteSpace(info.DisplayName)
                        ? info.Name
                        : info.DisplayName;
                    var needsStop = info.State != ServiceStopped;
                    var needsDisable = startType != ServiceDisabled;

                    if (!needsStop && !needsDisable)
                        continue;

                    if (needsDisable && state.Find(info.Name) is null)
                    {
                        state.Services.Add(new DisabledServiceRecord
                        {
                            Name = info.Name,
                            DisplayName = display,
                            OriginalStartType = startType
                        });
                        stateChanged = true;
                    }

                    if (needsStop)
                    {
                        if (TryStopService(service, TimeSpan.FromSeconds(10), out var stopError))
                        {
                            var message = $"Stopped competing time service '{display}' ({info.Name}).";
                            log?.Invoke(message);
                            actions.Add(message);
                        }
                        else
                        {
                            var message = $"Could not stop competing time service '{display}' ({info.Name}): {stopError}";
                            log?.Invoke(message);
                            actions.Add(message);
                        }
                    }

                    if (needsDisable)
                    {
                        if (TryChangeStartType(service, ServiceDisabled, out var disableError))
                        {
                            var message = $"Disabled competing time service '{display}' ({info.Name}); previous start type {startType}.";
                            log?.Invoke(message);
                            actions.Add(message);
                        }
                        else
                        {
                            var message = $"Could not disable competing time service '{display}' ({info.Name}): {disableError}";
                            log?.Invoke(message);
                            actions.Add(message);
                        }
                    }
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }

            if (stateChanged)
            {
                try
                {
                    state.Save(path);
                }
                catch (Exception ex)
                {
                    log?.Invoke("Could not save disabled time service state: " + ex.Message);
                }
            }
        }
        finally
        {
            CloseServiceHandle(scManager);
        }

        return actions;
    }

    [SupportedOSPlatform("windows")]
    private static IReadOnlyList<string> RestoreOnUninstallWindows(Action<string>? log, string? statePath)
    {
        var actions = new List<string>();
        var path = statePath ?? DisabledServiceState.DefaultPath;
        var state = DisabledServiceState.Load(path);
        if (state.Services.Count == 0)
            return actions;

        var scManager = OpenSCManager(null, null, ScManagerAllAccess);
        if (scManager == IntPtr.Zero)
        {
            var message = "Could not open the Service Control Manager to restore time services: " +
                          new Win32Exception(Marshal.GetLastWin32Error()).Message;
            log?.Invoke(message);
            actions.Add(message);
            return actions;
        }

        var allOk = true;
        try
        {
            foreach (var record in state.Services)
            {
                var service = OpenService(
                    scManager,
                    record.Name,
                    ServiceQueryStatus | ServiceQueryConfig | ServiceChangeConfig);
                if (service == IntPtr.Zero)
                {
                    var code = Marshal.GetLastWin32Error();
                    if (code == ErrorServiceDoesNotExist)
                        continue;
                    allOk = false;
                    var message = $"Could not open time service '{record.Name}' for restore: " +
                                  new Win32Exception(code).Message;
                    log?.Invoke(message);
                    actions.Add(message);
                    continue;
                }

                try
                {
                    if (!TryQueryStartType(service, out var currentStartType))
                        continue;

                    // Do not override a start type someone changed after NetTime.
                    if (currentStartType != ServiceDisabled)
                        continue;

                    var restore = record.OriginalStartType;
                    if (restore is not (ServiceAutoStart or ServiceDemandStart))
                    {
                        var message = $"Left time service '{record.Name}' disabled: original start type {restore} cannot be restored automatically.";
                        log?.Invoke(message);
                        actions.Add(message);
                        allOk = false;
                        continue;
                    }

                    if (TryChangeStartType(service, restore, out var restoreError))
                    {
                        var message = $"Restored time service '{record.DisplayName}' ({record.Name}) to {StartTypeName(restore)}.";
                        log?.Invoke(message);
                        actions.Add(message);
                    }
                    else
                    {
                        var message = $"Could not restore time service '{record.DisplayName}' ({record.Name}): {restoreError}";
                        log?.Invoke(message);
                        actions.Add(message);
                        allOk = false;
                    }
                }
                finally
                {
                    CloseServiceHandle(service);
                }
            }
        }
        finally
        {
            CloseServiceHandle(scManager);
        }

        if (allOk)
        {
            try
            {
                File.Delete(path);
            }
            catch
            {
                // Non-fatal: the next uninstall can retry with the saved state.
            }
        }

        return actions;
    }

    private static string StartTypeName(uint startType) => startType switch
    {
        ServiceAutoStart => "automatic",
        ServiceDemandStart => "manual",
        ServiceDisabled => "disabled",
        _ => startType.ToString(CultureInfo.InvariantCulture)
    };
}

public sealed class CompetingTimeServiceGuard : IAsyncDisposable
{
    private readonly TimeSpan _interval;
    private readonly Action<string>? _log;
    private readonly string? _statePath;
    private readonly CancellationTokenSource _cts = new();
    private Task? _loop;

    public CompetingTimeServiceGuard(
        TimeSpan? interval = null,
        Action<string>? log = null,
        string? statePath = null)
    {
        _interval = interval ?? TimeSpan.FromSeconds(10);
        _log = log;
        _statePath = statePath;
    }

    public void Start()
    {
        EnforceOnce();
        _loop = Task.Run(() => LoopAsync(_cts.Token));
    }

    public void EnforceOnce()
    {
        try
        {
            CompetingTimeServices.EnforceOnce(_log, _statePath);
        }
        catch (Exception ex)
        {
            _log?.Invoke("Could not enforce exclusive time service: " + ex.Message);
        }
    }

    private async Task LoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    await Task.Delay(_interval, cancellationToken).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                try
                {
                    CompetingTimeServices.EnforceOnce(_log, _statePath);
                }
                catch (Exception ex)
                {
                    _log?.Invoke("Could not enforce exclusive time service: " + ex.Message);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown.
        }
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        if (_loop is not null)
        {
            try
            {
                await _loop.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Ignore shutdown timeout.
            }
        }
        _cts.Dispose();
    }
}
