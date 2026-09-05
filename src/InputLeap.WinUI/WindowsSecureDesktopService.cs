using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace InputLeap.WinUI;

internal static class WindowsSecureDesktopService
{
    private const string Name = "InputLeapUltimate";
    private const string RegistryPath = @"SYSTEM\CurrentControlSet\Services\InputLeapUltimate\Parameters";
    public static bool IsRunning => QueryState() == 4;
    public static bool IsInstalled => QueryState() != 0;
    public static bool IsElevated
    {
        get { try { using var key = Registry.LocalMachine.OpenSubKey(RegistryPath); return key?.GetValue("Elevate") is int value && value != 0; } catch { return false; } }
    }
    public static void Configure(bool autoStart, bool elevated)
    {
        var service = Path.Combine(AppContext.BaseDirectory, "InputLeap.Service.exe");
        if (!File.Exists(service)) throw new FileNotFoundException("Secure desktop service is not published.", service);
        var settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json");
        var enabled = autoStart || elevated;
        RunElevated(service, enabled ? ["--install", Environment.ProcessPath!, settings, elevated ? "1" : "0"] : ["--uninstall"]);
        if (!SpinWait.SpinUntil(() => enabled ? IsRunning : !IsInstalled, TimeSpan.FromSeconds(15)))
            throw new InvalidOperationException(enabled ? "InputLeapUltimate service did not start." : "InputLeapUltimate service was not removed.");
    }
    private static void RunElevated(string file, IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas", WorkingDirectory = AppContext.BaseDirectory };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not request elevation.");
        process.WaitForExit(); if (process.ExitCode != 0) throw new InvalidOperationException($"Secure desktop service operation failed ({process.ExitCode}).");
    }
    private static int QueryState()
    {
        var scm = OpenSCManager(null, null, 0x0004); if (scm == IntPtr.Zero) return 0;
        try
        {
            var service = OpenService(scm, Name, 0x0004); if (service == IntPtr.Zero) return 0;
            try { var status = new SERVICE_STATUS(); return QueryServiceStatus(service, ref status) ? status.CurrentState : 0; }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32", SetLastError = true)] private static extern bool QueryServiceStatus(IntPtr service, ref SERVICE_STATUS status);
    [DllImport("advapi32")] private static extern bool CloseServiceHandle(IntPtr handle);
    private struct SERVICE_STATUS { public int ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint; }
}
