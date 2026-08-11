using System.Diagnostics;
using System.Runtime.InteropServices;

namespace InputLeap.WinUI;

internal static class WindowsSecureDesktopService
{
    private const string Name = "InputLeapUltimate";
    public static bool IsRunning => Query(4);
    public static bool IsInstalled => Query(1) || Query(2) || Query(4);
    public static void SetEnabled(bool enabled)
    {
        var service = Path.Combine(AppContext.BaseDirectory, "InputLeap.Service.exe");
        if (!File.Exists(service)) throw new FileNotFoundException("Secure desktop service is not published.", service);
        RunElevated(service, enabled ? $"--install \"{Environment.ProcessPath}\"" : "--uninstall");
        if (enabled && !IsRunning) throw new InvalidOperationException("InputLeapUltimate service did not start.");
        if (!enabled && IsInstalled) throw new InvalidOperationException("InputLeapUltimate service was not removed.");
    }
    private static void RunElevated(string file, string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(file, arguments) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory }) ?? throw new InvalidOperationException("Could not request elevation.");
        process.WaitForExit(); if (process.ExitCode != 0) throw new InvalidOperationException($"Secure desktop service operation failed ({process.ExitCode}).");
    }
    private static bool Query(int state)
    {
        var scm = OpenSCManager(null, null, 0x0004); if (scm == IntPtr.Zero) return false;
        var service = OpenService(scm, Name, 0x0004); if (service == IntPtr.Zero) { CloseHandle(scm); return false; }
        var status = new SERVICE_STATUS(); var result = QueryServiceStatus(service, ref status) && status.CurrentState == state; CloseHandle(service); CloseHandle(scm); return result;
    }
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32", SetLastError = true)] private static extern bool QueryServiceStatus(IntPtr service, ref SERVICE_STATUS status);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);
    private struct SERVICE_STATUS { public int ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint; }
}
