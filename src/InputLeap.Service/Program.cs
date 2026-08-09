using System.ComponentModel;
using System.Runtime.InteropServices;

if (args.Length > 0 && args[0].Equals("--install", StringComparison.OrdinalIgnoreCase)) { Service.Install(Path.GetFullPath(args.ElementAtOrDefault(1) ?? Path.Combine(AppContext.BaseDirectory, "InputLeap.WinUI.exe"))); return; }
if (args.Length > 0 && args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) { Service.Uninstall(); return; }
Service.Run();

internal sealed class Service
{
    private const string Name = "InputLeapUltimate";
    private const int ServiceWin32OwnProcess = 0x10, ServiceAutoStart = 2, ServiceErrorNormal = 1, ServiceControlStop = 1, ServiceRunning = 4, ServiceStartPending = 2, ServiceStopped = 1;
    private static readonly ManualResetEvent Stop = new(false);
    private static SERVICE_STATUS_HANDLE _statusHandle;
    private static string _clientPath = Path.Combine(AppContext.BaseDirectory, "InputLeap.WinUI.exe");
    private static PROCESS_INFORMATION _process;

    public static void Run()
    {
        var table = new[] { new SERVICE_TABLE_ENTRY { Name = Name, Proc = ServiceMain }, new SERVICE_TABLE_ENTRY() };
        if (!StartServiceCtrlDispatcher(table)) throw new Win32Exception();
    }

    public static void Install(string clientPath)
    {
        var scm = OpenSCManager(null, null, 0xF003F); if (scm == IntPtr.Zero) throw new Win32Exception();
        var servicePath = Environment.ProcessPath!;
        var service = CreateService(scm, Name, "InputLeap Ultimate", 0xF01FF, ServiceWin32OwnProcess, ServiceAutoStart, ServiceErrorNormal, $"\"{servicePath}\" \"{clientPath}\"", null, IntPtr.Zero, null, null, null);
        if (service == IntPtr.Zero) throw new Win32Exception();
    }

    public static void Uninstall()
    {
        var scm = OpenSCManager(null, null, 0xF003F); if (scm == IntPtr.Zero) throw new Win32Exception();
        var service = OpenService(scm, Name, 0xF01FF); if (service == IntPtr.Zero) return;
        if (!DeleteService(service)) throw new Win32Exception();
    }

    private static void ServiceMain(int argc, IntPtr argv)
    {
        _statusHandle = RegisterServiceCtrlHandler(Name, Control); Report(ServiceStartPending);
        if (argc > 1) _clientPath = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)) ?? _clientPath;
        Report(ServiceRunning); _ = Task.Run(Monitor); Stop.WaitOne(); StopProcess(); Report(ServiceStopped);
    }

    private static async Task Monitor()
    {
        while (!Stop.WaitOne(0))
        {
            try { if (_process.hProcess == IntPtr.Zero) StartClient(); else if (GetExitCodeProcess(_process.hProcess, out var code) && code != 259) { Log($"client exited code={code}"); CloseProcessHandles(); } } catch (Exception error) { Log($"launch failed: {error}"); }
            await Task.Delay(1000);
        }
    }

    private static void StartClient()
    {
        CloseProcessHandles(); var session = WTSGetActiveConsoleSessionId(); var source = UserToken(session);
        if (!DuplicateTokenEx(source, 0xF01FF, IntPtr.Zero, 2, 1, out var token)) throw new Win32Exception();
        if (!CreateEnvironmentBlock(out var environment, token, false)) throw new Win32Exception(); var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = "winsta0\\Default" }; Log($"launching session={session} secure={SecureDesktop(source)} client={_clientPath}");
        if (!CreateProcessAsUser(token, _clientPath, $"\"{_clientPath}\" --service", IntPtr.Zero, IntPtr.Zero, false, 0x400 | 0x8000000, environment, Path.GetDirectoryName(_clientPath), ref si, out _process)) { var error = Marshal.GetLastWin32Error(); Log($"CreateProcessAsUser failed={error}"); throw new Win32Exception(error); }
        DestroyEnvironmentBlock(environment); CloseHandle(token); CloseHandle(source);
    }

    private static void StopProcess() { if (_process.hProcess != IntPtr.Zero) { TerminateProcess(_process.hProcess, 0); CloseProcessHandles(); } }
    private static void Log(string message) { try { var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "InputLeapUltimate", "service.log"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.AppendAllText(path, $"{DateTime.UtcNow:O} {message}{Environment.NewLine}"); } catch { } }
    private static IntPtr UserToken(uint session) { if (!WTSQueryUserToken(session, out var token)) throw new Win32Exception(); return token; }
    private static IntPtr WinlogonToken(uint session)
    {
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("winlogon"))
            using (process) if ((uint)process.SessionId == session && OpenProcessToken(OpenProcess(0x400, false, process.Id), 0xF01FF, out var token)) return token;
        throw new Win32Exception(1314);
    }
    private static bool SecureDesktop(IntPtr userToken)
    {
        if (!ImpersonateLoggedOnUser(userToken)) return true;
        try { var desktop = OpenInputDesktop(0, false, 1); if (desktop == IntPtr.Zero) return true; var buffer = new char[64]; GetUserObjectInformation(desktop, 2, buffer, buffer.Length, out _); CloseHandle(desktop); return !new string(buffer).TrimEnd('\0').Equals("Default", StringComparison.OrdinalIgnoreCase); }
        finally { RevertToSelf(); }
    }
    private static void CloseProcessHandles() { if (_process.hProcess != IntPtr.Zero) CloseHandle(_process.hProcess); if (_process.hThread != IntPtr.Zero) CloseHandle(_process.hThread); _process = default; }
    private static void Control(int control) { if (control == ServiceControlStop) Stop.Set(); }
    private static void Report(int state) { SetServiceStatus(_statusHandle, new SERVICE_STATUS { ServiceType = ServiceWin32OwnProcess, CurrentState = state, ControlsAccepted = ServiceControlStop, Win32ExitCode = 0, ServiceSpecificExitCode = 0, CheckPoint = 0, WaitHint = 0 }); }

    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateService(IntPtr scm, string name, string display, int access, int type, int start, int error, string path, string? group, IntPtr tag, string? deps, string? user, string? password);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32", SetLastError = true)] private static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern bool StartServiceCtrlDispatcher(SERVICE_TABLE_ENTRY[] table);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern SERVICE_STATUS_HANDLE RegisterServiceCtrlHandler(string name, ServiceControlHandler handler);
    [DllImport("advapi32")] private static extern bool SetServiceStatus(SERVICE_STATUS_HANDLE handle, SERVICE_STATUS status);
    [DllImport("kernel32")] private static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("wtsapi32", SetLastError = true)] private static extern bool WTSQueryUserToken(uint session, out IntPtr token);
    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("advapi32", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("advapi32", SetLastError = true)] private static extern bool ImpersonateLoggedOnUser(IntPtr token);
    [DllImport("advapi32", SetLastError = true)] private static extern bool RevertToSelf();
    [DllImport("user32", SetLastError = true)] private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool GetUserObjectInformation(IntPtr handle, int index, [Out] char[] buffer, int length, out int needed);
    [DllImport("advapi32", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr existing, int access, IntPtr attributes, int impersonation, int type, out IntPtr token);
    [DllImport("userenv", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
    [DllImport("userenv")] private static extern bool DestroyEnvironmentBlock(IntPtr environment);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessAsUser(IntPtr token, string? app, string command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, int flags, IntPtr environment, string? directory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32")] private static extern bool TerminateProcess(IntPtr process, int code);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ServiceMainDelegate(int argc, IntPtr argv);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ServiceControlHandler(int control);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct SERVICE_TABLE_ENTRY { public string? Name; public ServiceMainDelegate? Proc; }
    private struct SERVICE_STATUS { public int ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint; }
    private readonly record struct SERVICE_STATUS_HANDLE(IntPtr Value);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags, wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
}
