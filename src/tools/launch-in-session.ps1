param(
    [Parameter(Mandatory = $true)][string]$CommandLine,
    [string]$Application = $null,
    [string]$WorkingDirectory = 'C:\',
    [string]$SourceProcess = 'explorer'
)

$ErrorActionPreference = 'Stop'

$signature = @'
using System;
using System.Runtime.InteropServices;

public static class SessionLauncher {
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct STARTUPINFO {
        public int cb;
        public string lpReserved;
        public string lpDesktop;
        public string lpTitle;
        public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
        public short wShowWindow, cbReserved2;
        public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct PROCESS_INFORMATION {
        public IntPtr hProcess, hThread;
        public int dwProcessId, dwThreadId;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID { public uint LowPart; public int HighPart; }

    [StructLayout(LayoutKind.Sequential)]
    public struct TOKEN_PRIVILEGES { public uint PrivilegeCount; public LUID Luid; public uint Attributes; }

    [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)] public static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] public static extern bool CloseHandle(IntPtr handle);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool DuplicateTokenEx(IntPtr token, uint access, IntPtr attributes, int impersonationLevel, int tokenType, out IntPtr newToken);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool LookupPrivilegeValue(string system, string name, out LUID luid);
    [DllImport("advapi32.dll", SetLastError = true)] public static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TOKEN_PRIVILEGES newState, uint bufferLength, IntPtr previousState, IntPtr returnLength);
    [DllImport("userenv.dll", SetLastError = true)] public static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
    [DllImport("userenv.dll")] public static extern bool DestroyEnvironmentBlock(IntPtr environment);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool CreateProcessAsUser(IntPtr token, string application, string commandLine, IntPtr processAttributes, IntPtr threadAttributes, bool inheritHandles, uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);
    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)] public static extern bool CreateProcessWithTokenW(IntPtr token, uint logonFlags, string application, string commandLine, uint flags, IntPtr environment, string currentDirectory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);

    public static void EnablePrivilege(string name) {
        IntPtr token;
        if (!OpenProcessToken(GetCurrentProcess(), 0x0020 | 0x0008, out token)) return;
        try {
            LUID luid;
            if (!LookupPrivilegeValue(null, name, out luid)) return;
            var state = new TOKEN_PRIVILEGES { PrivilegeCount = 1, Luid = luid, Attributes = 0x0002 };
            AdjustTokenPrivileges(token, false, ref state, 0, IntPtr.Zero, IntPtr.Zero);
        } finally { CloseHandle(token); }
    }
}
'@
Add-Type $signature

[SessionLauncher]::EnablePrivilege('SeAssignPrimaryTokenPrivilege')
[SessionLauncher]::EnablePrivilege('SeIncreaseQuotaPrivilege')

$source = Get-Process -Name $SourceProcess -ErrorAction SilentlyContinue |
    Where-Object { $_.SessionId -ne 0 } |
    Select-Object -First 1
if (-not $source) { throw "No interactive $SourceProcess process found." }

$processHandle = [SessionLauncher]::OpenProcess(0x0400, $false, $source.Id)
if ($processHandle -eq [IntPtr]::Zero) { throw "OpenProcess failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
try {
    $token = [IntPtr]::Zero
    if (-not [SessionLauncher]::OpenProcessToken($processHandle, 0x0002 -bor 0x0001 -bor 0x0008, [ref]$token)) {
        throw "OpenProcessToken failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
    }
    try {
        $primary = [IntPtr]::Zero
        if (-not [SessionLauncher]::DuplicateTokenEx($token, 0xF01FF, [IntPtr]::Zero, 2, 1, [ref]$primary)) {
            throw "DuplicateTokenEx failed: $([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
        }
        try {
            $environment = [IntPtr]::Zero
            [SessionLauncher]::CreateEnvironmentBlock([ref]$environment, $primary, $false) | Out-Null
            $startup = New-Object SessionLauncher+STARTUPINFO
            $startup.cb = [Runtime.InteropServices.Marshal]::SizeOf([type][SessionLauncher+STARTUPINFO])
            $startup.lpDesktop = 'winsta0\Default'
            $info = New-Object SessionLauncher+PROCESS_INFORMATION
            $created = [SessionLauncher]::CreateProcessAsUser(
                $primary, $Application, $CommandLine, [IntPtr]::Zero, [IntPtr]::Zero, $false,
                0x00000400, $environment, $WorkingDirectory, [ref]$startup, [ref]$info
            )
            if (-not $created) {
                $errorCode = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
                $created = [SessionLauncher]::CreateProcessWithTokenW(
                    $primary, 0, $Application, $CommandLine, 0x00000400, $environment,
                    $WorkingDirectory, [ref]$startup, [ref]$info
                )
                if (-not $created) { throw "CreateProcess failed: $errorCode / $([Runtime.InteropServices.Marshal]::GetLastWin32Error())" }
            }
            if ($environment -ne [IntPtr]::Zero) { [SessionLauncher]::DestroyEnvironmentBlock($environment) | Out-Null }
            [SessionLauncher]::CloseHandle($info.hProcess) | Out-Null
            [SessionLauncher]::CloseHandle($info.hThread) | Out-Null
            Write-Output "pid=$($info.dwProcessId) session=$($source.SessionId)"
        } finally { [SessionLauncher]::CloseHandle($primary) | Out-Null }
    } finally { [SessionLauncher]::CloseHandle($token) | Out-Null }
} finally { [SessionLauncher]::CloseHandle($processHandle) | Out-Null }
