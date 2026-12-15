using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace NetTime.Core;

public static class SystemClock
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort Year;
        public ushort Month;
        public ushort DayOfWeek;
        public ushort Day;
        public ushort Hour;
        public ushort Minute;
        public ushort Second;
        public ushort Milliseconds;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private struct TOKEN_PRIVILEGES
    {
        public uint PrivilegeCount;
        public LUID Luid;
        public uint Attributes;
    }

    private const uint TOKEN_ADJUST_PRIVILEGES = 0x0020;
    private const uint TOKEN_QUERY = 0x0008;
    private const uint SE_PRIVILEGE_ENABLED = 0x00000002;
    private const int ERROR_NOT_ALL_ASSIGNED = 1300;

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [SupportedOSPlatform("windows")]
    private static extern bool LookupPrivilegeValue(string? systemName, string name, out LUID luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool AdjustTokenPrivileges(
        IntPtr tokenHandle,
        bool disableAllPrivileges,
        ref TOKEN_PRIVILEGES newState,
        int bufferLength,
        IntPtr previousState,
        IntPtr returnLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool SetSystemTime(ref SYSTEMTIME systemTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool SetSystemTimePreciseAsFileTime(long fileTimeUtc);

    [DllImport("kernel32.dll")]
    [SupportedOSPlatform("windows")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    [SupportedOSPlatform("windows")]
    private static extern bool CloseHandle(IntPtr handle);

    /// <summary>
    /// Sets the Windows system clock to the supplied UTC instant.
    /// Returns false with a descriptive error when the process lacks SeSystemtimePrivilege
    /// or when running outside Windows.
    /// </summary>
    public static bool TrySetSystemTimeUtc(DateTimeOffset utc, out string? error)
    {
        if (!OperatingSystem.IsWindows())
        {
            error = "Setting the system clock is only supported on Windows.";
            return false;
        }

        return TrySetSystemTimeWindows(utc, out error);
    }

    [SupportedOSPlatform("windows")]
    private static bool TrySetSystemTimeWindows(DateTimeOffset utc, out string? error)
    {
        error = null;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_ADJUST_PRIVILEGES | TOKEN_QUERY, out var token))
        {
            error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, "SeSystemtimePrivilege", out var luid))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            var privileges = new TOKEN_PRIVILEGES
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SE_PRIVILEGE_ENABLED
            };

            if (!AdjustTokenPrivileges(token, false, ref privileges, 0, IntPtr.Zero, IntPtr.Zero))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message;
                return false;
            }

            if (Marshal.GetLastWin32Error() == ERROR_NOT_ALL_ASSIGNED)
            {
                error = "The process does not hold SeSystemtimePrivilege (run elevated).";
                return false;
            }

            // Preciso (sub-segundo) si la build de Windows lo exporta; en builds
            // recientes (10.0.26300) kernel32/kernelbase ya no lo traen.
            var fileTime = utc.UtcDateTime.ToFileTimeUtc();
            var preciseError = 0;
            try
            {
                if (SetSystemTimePreciseAsFileTime(fileTime))
                    return true;
                preciseError = Marshal.GetLastWin32Error();
            }
            catch (EntryPointNotFoundException)
            {
                preciseError = -1;
            }
            catch (DllNotFoundException)
            {
                preciseError = -2;
            }

            var dt = utc.UtcDateTime;
            var systemTime = new SYSTEMTIME
            {
                Year = (ushort)dt.Year,
                Month = (ushort)dt.Month,
                DayOfWeek = (ushort)dt.DayOfWeek,
                Day = (ushort)dt.Day,
                Hour = (ushort)dt.Hour,
                Minute = (ushort)dt.Minute,
                Second = (ushort)dt.Second,
                Milliseconds = (ushort)dt.Millisecond
            };

            if (!SetSystemTime(ref systemTime))
            {
                error = new Win32Exception(Marshal.GetLastWin32Error()).Message +
                        $" (SetSystemTimePreciseAsFileTime fallo antes: {preciseError})";
                return false;
            }

            return true;
        }
        finally
        {
            CloseHandle(token);
        }
    }
}
