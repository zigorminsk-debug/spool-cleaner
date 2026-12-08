using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;

namespace SpoolCleaner.Infrastructure;

/// <summary>
/// Install / remove / control a Windows service through the native Service Control Manager.
/// Using the SCM API directly (instead of sc.exe) keeps the behaviour identical on every
/// Windows language version and avoids command-line quoting problems.
/// </summary>
internal static class WindowsServiceInstaller
{
    public const string StateNotInstalled = "not installed";
    public const string StateNotAvailable = "not available";

    private const uint SC_MANAGER_CONNECT = 0x0001;
    private const uint SC_MANAGER_CREATE_SERVICE = 0x0002;

    private const uint SERVICE_QUERY_STATUS = 0x0004;
    private const uint SERVICE_CHANGE_CONFIG = 0x0002;
    private const uint SERVICE_START = 0x0010;
    private const uint SERVICE_STOP = 0x0020;
    private const uint DELETE = 0x00010000;

    private const uint SERVICE_WIN32_OWN_PROCESS = 0x00000010;
    private const uint SERVICE_AUTO_START = 0x00000002;
    private const uint SERVICE_ERROR_NORMAL = 0x00000001;
    private const uint SERVICE_NO_CHANGE = 0xFFFFFFFF;

    private const uint SERVICE_CONTROL_STOP = 0x00000001;

    private const uint SERVICE_STOPPED = 0x00000001;
    private const uint SERVICE_START_PENDING = 0x00000002;
    private const uint SERVICE_STOP_PENDING = 0x00000003;
    private const uint SERVICE_RUNNING = 0x00000004;
    private const uint SERVICE_CONTINUE_PENDING = 0x00000005;
    private const uint SERVICE_PAUSE_PENDING = 0x00000006;
    private const uint SERVICE_PAUSED = 0x00000007;

    private const uint SERVICE_CONFIG_DESCRIPTION = 1;
    private const uint SERVICE_CONFIG_FAILURE_ACTIONS = 2;
    private const uint SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3;

    private const uint SC_ACTION_RESTART = 1;

    private const int ERROR_SERVICE_DOES_NOT_EXIST = 1060;
    private const int ERROR_SERVICE_EXISTS = 1073;
    private const int ERROR_SERVICE_ALREADY_RUNNING = 1056;
    private const int ERROR_SERVICE_NOT_ACTIVE = 1062;
    private const int ERROR_SERVICE_MARKED_FOR_DELETE = 1072;

    public static bool IsWindows => OperatingSystem.IsWindows();

    public static bool IsElevated()
    {
        if (!IsWindows)
        {
            return false;
        }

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

    /// <summary>Creates the service, or rewrites the configuration of an existing one.</summary>
    public static bool EnsureService(string serviceName, string displayName, string description, string binaryPath)
    {
        if (!IsWindows)
        {
            throw new PlatformNotSupportedException("Windows services are only available on Windows.");
        }

        if (!IsElevated())
        {
            throw new InvalidOperationException("Administrator rights are required to install a Windows service.");
        }

        var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT | SC_MANAGER_CREATE_SERVICE);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager failed.");
        }

        try
        {
            var created = false;
            var service = CreateServiceW(
                manager, serviceName, displayName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_STATUS,
                SERVICE_WIN32_OWN_PROCESS, SERVICE_AUTO_START, SERVICE_ERROR_NORMAL,
                binaryPath, null, IntPtr.Zero, null, null, null);

            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error != ERROR_SERVICE_EXISTS)
                {
                    throw new Win32Exception(error, "CreateService failed.");
                }

                service = OpenServiceW(manager, serviceName, SERVICE_CHANGE_CONFIG | SERVICE_QUERY_STATUS);
                if (service == IntPtr.Zero)
                {
                    throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenService failed.");
                }
            }
            else
            {
                created = true;
            }

            try
            {
                if (!created)
                {
                    // Keep an existing installation pointing at the current binary, auto start.
                    if (!ChangeServiceConfigW(service, SERVICE_NO_CHANGE, SERVICE_AUTO_START, SERVICE_NO_CHANGE,
                            binaryPath, null, IntPtr.Zero, null, null, null, displayName))
                    {
                        throw new Win32Exception(Marshal.GetLastWin32Error(), "ChangeServiceConfig failed.");
                    }
                }

                SetDescription(service, description);
                SetFailureActions(service);

                var delayed = new SERVICE_DELAYED_AUTO_START_INFO { fDelayedAutostart = false };
                ChangeServiceConfig2W(service, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, ref delayed);

                return created;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    public static bool DeleteService(string serviceName)
    {
        RequireElevated();

        var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager failed.");
        }

        try
        {
            var service = OpenServiceW(manager, serviceName, DELETE | SERVICE_STOP | SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ERROR_SERVICE_DOES_NOT_EXIST)
                {
                    return false;
                }

                throw new Win32Exception(error, "OpenService failed.");
            }

            try
            {
                var status = new SERVICE_STATUS();
                if (ControlService(service, SERVICE_CONTROL_STOP, ref status) ||
                    Marshal.GetLastWin32Error() == ERROR_SERVICE_NOT_ACTIVE)
                {
                    WaitForState(service, SERVICE_STOPPED, TimeSpan.FromSeconds(30));
                }

                if (!DeleteServiceW(service))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ERROR_SERVICE_MARKED_FOR_DELETE)
                    {
                        throw new Win32Exception(error, "DeleteService failed.");
                    }
                }

                return true;
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    public static bool StartService(string serviceName, TimeSpan? timeout = null)
    {
        var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager failed.");
        }

        try
        {
            var service = OpenServiceW(manager, serviceName, SERVICE_START | SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenService failed.");
            }

            try
            {
                if (!StartServiceW(service, 0, IntPtr.Zero))
                {
                    var error = Marshal.GetLastWin32Error();
                    if (error != ERROR_SERVICE_ALREADY_RUNNING)
                    {
                        throw new Win32Exception(error, "StartService failed.");
                    }
                }

                return WaitForState(service, SERVICE_RUNNING, timeout ?? TimeSpan.FromSeconds(30));
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    public static bool StopService(string serviceName, TimeSpan timeout)
    {
        var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "OpenSCManager failed.");
        }

        try
        {
            var service = OpenServiceW(manager, serviceName, SERVICE_STOP | SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
            {
                var error = Marshal.GetLastWin32Error();
                if (error == ERROR_SERVICE_DOES_NOT_EXIST)
                {
                    return true;
                }

                throw new Win32Exception(error, "OpenService failed.");
            }

            try
            {
                var status = new SERVICE_STATUS();
                if (!ControlService(service, SERVICE_CONTROL_STOP, ref status) &&
                    Marshal.GetLastWin32Error() != ERROR_SERVICE_NOT_ACTIVE)
                {
                    return false;
                }

                return WaitForState(service, SERVICE_STOPPED, timeout);
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    /// <summary>Friendly state name: Running, Stopped, StartPending, ... or "not installed".</summary>
    public static string GetState(string serviceName)
    {
        if (!IsWindows)
        {
            return StateNotAvailable;
        }

        var manager = OpenSCManagerW(null, null, SC_MANAGER_CONNECT);
        if (manager == IntPtr.Zero)
        {
            return StateNotAvailable;
        }

        try
        {
            var service = OpenServiceW(manager, serviceName, SERVICE_QUERY_STATUS);
            if (service == IntPtr.Zero)
            {
                return Marshal.GetLastWin32Error() == ERROR_SERVICE_DOES_NOT_EXIST
                    ? StateNotInstalled
                    : StateNotAvailable;
            }

            try
            {
                var status = new SERVICE_STATUS();
                if (!QueryServiceStatus(service, ref status))
                {
                    return StateNotAvailable;
                }

                return DescribeState(status.dwCurrentState);
            }
            finally
            {
                CloseServiceHandle(service);
            }
        }
        finally
        {
            CloseServiceHandle(manager);
        }
    }

    private static string DescribeState(uint state) => state switch
    {
        SERVICE_STOPPED => "Stopped",
        SERVICE_START_PENDING => "StartPending",
        SERVICE_STOP_PENDING => "StopPending",
        SERVICE_RUNNING => "Running",
        SERVICE_CONTINUE_PENDING => "ContinuePending",
        SERVICE_PAUSE_PENDING => "PausePending",
        SERVICE_PAUSED => "Paused",
        _ => $"Unknown({state})"
    };

    private static bool WaitForState(IntPtr service, uint desired, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        var status = new SERVICE_STATUS();

        while (true)
        {
            if (!QueryServiceStatus(service, ref status))
            {
                return false;
            }

            if (status.dwCurrentState == desired)
            {
                return true;
            }

            if (DateTime.UtcNow >= deadline)
            {
                return false;
            }

            Thread.Sleep(250);
        }
    }

    private static void SetDescription(IntPtr service, string description)
    {
        var info = new SERVICE_DESCRIPTIONW { lpDescription = description };
        ChangeServiceConfig2W(service, SERVICE_CONFIG_DESCRIPTION, ref info);
    }

    private static void SetFailureActions(IntPtr service)
    {
        const int count = 2;
        var size = Marshal.SizeOf<SC_ACTION>();
        var actions = Marshal.AllocHGlobal(size * count);
        try
        {
            var restart = new SC_ACTION { Type = SC_ACTION_RESTART, Delay = 60_000 };
            for (var i = 0; i < count; i++)
            {
                Marshal.StructureToPtr(restart, IntPtr.Add(actions, i * size), false);
            }

            var info = new SERVICE_FAILURE_ACTIONSW
            {
                dwResetPeriod = 3600,
                lpRebootMsg = null,
                lpCommand = null,
                cActions = count,
                lpsaActions = actions
            };

            ChangeServiceConfig2W(service, SERVICE_CONFIG_FAILURE_ACTIONS, ref info);
        }
        finally
        {
            Marshal.FreeHGlobal(actions);
        }
    }

    private static void RequireElevated()
    {
        if (!IsWindows)
        {
            throw new PlatformNotSupportedException("Windows services are only available on Windows.");
        }

        if (!IsElevated())
        {
            throw new InvalidOperationException("Administrator rights are required to manage a Windows service.");
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_STATUS
    {
        public uint dwServiceType;
        public uint dwCurrentState;
        public uint dwControlsAccepted;
        public uint dwWin32ExitCode;
        public uint dwServiceSpecificExitCode;
        public uint dwCheckPoint;
        public uint dwWaitHint;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SC_ACTION
    {
        public uint Type;
        public uint Delay;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_DESCRIPTIONW
    {
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpDescription;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SERVICE_FAILURE_ACTIONSW
    {
        public uint dwResetPeriod;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpRebootMsg;

        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpCommand;

        public uint cActions;
        public IntPtr lpsaActions;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SERVICE_DELAYED_AUTO_START_INFO
    {
        [MarshalAs(UnmanagedType.Bool)]
        public bool fDelayedAutostart;
    }

    [DllImport("advapi32.dll", EntryPoint = "OpenSCManagerW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenSCManagerW(string? machineName, string? databaseName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "CreateServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateServiceW(
        IntPtr scManager,
        string serviceName,
        string? displayName,
        uint desiredAccess,
        uint serviceType,
        uint startType,
        uint errorControl,
        string binaryPathName,
        string? loadOrderGroup,
        IntPtr tagId,
        string? dependencies,
        string? serviceStartName,
        string? password);

    [DllImport("advapi32.dll", EntryPoint = "OpenServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr OpenServiceW(IntPtr scManager, string serviceName, uint desiredAccess);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfigW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfigW(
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

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(IntPtr service, uint infoLevel, ref SERVICE_DESCRIPTIONW info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(IntPtr service, uint infoLevel, ref SERVICE_FAILURE_ACTIONSW info);

    [DllImport("advapi32.dll", EntryPoint = "ChangeServiceConfig2W", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ChangeServiceConfig2W(IntPtr service, uint infoLevel, ref SERVICE_DELAYED_AUTO_START_INFO info);

    [DllImport("advapi32.dll", EntryPoint = "DeleteService", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteServiceW(IntPtr service);

    [DllImport("advapi32.dll", EntryPoint = "StartServiceW", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool StartServiceW(IntPtr service, uint numberOfArguments, IntPtr arguments);

    [DllImport("advapi32.dll", EntryPoint = "ControlService", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ControlService(IntPtr service, uint control, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", EntryPoint = "QueryServiceStatus", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryServiceStatus(IntPtr service, ref SERVICE_STATUS status);

    [DllImport("advapi32.dll", EntryPoint = "CloseServiceHandle", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseServiceHandle(IntPtr serviceHandle);
}
