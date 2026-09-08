using System.ComponentModel;
using System.Net;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Authentication;
using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using Microsoft.Win32;

if (args.Length > 0 && args[0].Equals("--install", StringComparison.OrdinalIgnoreCase)) { Service.Install(Path.GetFullPath(args.ElementAtOrDefault(1) ?? Path.Combine(AppContext.BaseDirectory, "InputLeap.WinUI.exe")), Path.GetFullPath(args.ElementAtOrDefault(2) ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json")), args.ElementAtOrDefault(3) == "1"); return; }
if (args.Length > 0 && args[0].Equals("--uninstall", StringComparison.OrdinalIgnoreCase)) { Service.Uninstall(); return; }
if (args.Length > 0 && args[0].Equals("--worker", StringComparison.OrdinalIgnoreCase)) { Service.RunWorker(args.ElementAtOrDefault(2), args.ElementAtOrDefault(3), int.TryParse(args.ElementAtOrDefault(4), out var parent) ? parent : 0); return; }
if (args.Length > 0 && args[0].Equals("--self-test", StringComparison.OrdinalIgnoreCase)) { Service.SelfTest(); return; }
Service.Run();

internal sealed class Service
{
    private const string Name = "InputLeapUltimate";
    private const string DefaultDesktop = "Default", SecureDesktop = "Winlogon";
    private const int DefaultDesktopExit = 20, SecureDesktopExit = 21, WaitObject0 = 0, WaitTimeout = 258;
    private const int ServiceWin32OwnProcess = 0x10, ServiceAutoStart = 2, ServiceErrorNormal = 1, ServiceControlStop = 1, ServiceControlShutdown = 5, ServiceRunning = 4, ServiceStartPending = 2, ServiceStopped = 1;
    private static readonly ManualResetEvent Stop = new(false);
    private static readonly ServiceMainDelegate ServiceMainCallback = ServiceMain;
    private static readonly ServiceControlHandler ServiceControlCallback = Control;
    private static SERVICE_STATUS_HANDLE _statusHandle;
    private static string _clientPath = Path.Combine(AppContext.BaseDirectory, "InputLeap.WinUI.exe");
    private static string _settingsPath = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json");
    private static PROCESS_INFORMATION _process;
    private static readonly object ProcessGate = new();
    private static string? _targetDesktop;
    private static uint _processSession = uint.MaxValue;
    private static uint _uiLaunchSession = uint.MaxValue;
    private static DateTime _uiCheckAfterUtc = DateTime.UtcNow.AddSeconds(3);
    private static DateTime _processStartedUtc;
    private static volatile bool _elevate, _workerEnabled = true;

    public static void Run()
    {
        var commandLine = Environment.GetCommandLineArgs();
        if (commandLine.Length > 1) _clientPath = commandLine[1];
        if (commandLine.Length > 2) _settingsPath = commandLine[2];
        if (commandLine.Length > 3) _elevate = commandLine[3] == "1";
        var table = new[] { new SERVICE_TABLE_ENTRY { Name = Name, Proc = ServiceMainCallback }, new SERVICE_TABLE_ENTRY() };
        if (!StartServiceCtrlDispatcher(table)) throw new Win32Exception();
    }

    public static void RunWorker(string? settingsPath, string? desktop, int parentProcessId)
    {
        _settingsPath = settingsPath ?? _settingsPath;
        try { RunCore(desktop is DefaultDesktop or SecureDesktop ? desktop : DefaultDesktop, parentProcessId).GetAwaiter().GetResult(); }
        catch (Exception error) { Log($"worker core failed: {error}"); Environment.Exit(1); }
    }

    public static void Install(string clientPath, string settingsPath, bool elevate)
    {
        var scm = OpenSCManager(null, null, 0xF003F); if (scm == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var servicePath = Environment.ProcessPath!; var command = $"\"{servicePath}\" \"{clientPath}\" \"{settingsPath}\" {(elevate ? 1 : 0)}";
            var created = CreateService(scm, Name, "InputLeap Ultimate", 0xF01FF, ServiceWin32OwnProcess, ServiceAutoStart, ServiceErrorNormal, command, null, IntPtr.Zero, null, null, null);
            if (created == IntPtr.Zero && Marshal.GetLastWin32Error() != 1073) throw new Win32Exception();
            if (created != IntPtr.Zero) CloseServiceHandle(created);
            var service = OpenService(scm, Name, 0xF01FF); if (service == IntPtr.Zero) throw new Win32Exception();
            try
            {
                if (!ChangeServiceConfig(service, -1, ServiceAutoStart, ServiceErrorNormal, command, null, IntPtr.Zero, null, null, null, "InputLeap Ultimate")) throw new Win32Exception();
                using (var key = Registry.LocalMachine.CreateSubKey($@"SYSTEM\CurrentControlSet\Services\{Name}\Parameters")) key.SetValue("Elevate", elevate ? 1 : 0, RegistryValueKind.DWord);
                var status = new SERVICE_STATUS();
                if (QueryServiceStatus(service, ref status) && status.CurrentState != ServiceStopped)
                {
                    ControlService(service, ServiceControlStop, ref status);
                    if (!SpinWait.SpinUntil(() => QueryServiceStatus(service, ref status) && status.CurrentState == ServiceStopped, TimeSpan.FromSeconds(15))) throw new TimeoutException("InputLeapUltimate service did not stop for reconfiguration.");
                }
                if (!StartService(service, 0, IntPtr.Zero) && Marshal.GetLastWin32Error() != 1056) throw new Win32Exception();
            }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static void Uninstall()
    {
        var scm = OpenSCManager(null, null, 0xF003F); if (scm == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var service = OpenService(scm, Name, 0xF01FF); if (service == IntPtr.Zero) return;
            try { var status = new SERVICE_STATUS(); ControlService(service, ServiceControlStop, ref status); if (!DeleteService(service) && Marshal.GetLastWin32Error() != 1072) throw new Win32Exception(); }
            finally { CloseServiceHandle(service); }
        }
        finally { CloseServiceHandle(scm); }
    }

    public static void SelfTest()
    {
        if (DesktopTarget("Default") != DefaultDesktop || DesktopTarget("Winlogon") != SecureDesktop || DesktopTarget("Screen-saver") != SecureDesktop) throw new InvalidOperationException("Desktop routing self-test failed.");
        if (!ShouldLaunchUi(true, uint.MaxValue, 7, false) || ShouldLaunchUi(false, uint.MaxValue, 7, false) || ShouldLaunchUi(true, 7, 7, false) || ShouldLaunchUi(true, uint.MaxValue, 7, true) || !UiLaunchSurvived(WaitTimeout) || UiLaunchSurvived(WaitObject0)) throw new InvalidOperationException("UI auto-start self-test failed.");
        Console.WriteLine("InputLeap.Service self-test passed.");
    }

    private static void ServiceMain(int argc, IntPtr argv)
    {
        _statusHandle = RegisterServiceCtrlHandler(Name, ServiceControlCallback); Report(ServiceStartPending);
        if (argc > 1) _clientPath = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size)) ?? _clientPath;
        if (argc > 2) _settingsPath = Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, IntPtr.Size * 2)) ?? _settingsPath;
        Report(ServiceRunning); _ = Task.Run(Monitor); Stop.WaitOne(); Log("service stop requested"); StopProcess(); StopStaleWorkers(); Report(ServiceStopped); Log("service stopped cleanly");
    }

    private static async Task Monitor()
    {
        // Supervise the control worker and restore the interactive UI once per user session.
        var delay = 500;
        StopStaleWorkers();
        _ = OfficialIpcLoop();
        while (!Stop.WaitOne(0))
        {
            try
            {
                var shouldStart = false;
                lock (ProcessGate)
                {
                    var activeSession = WTSGetActiveConsoleSessionId();
                    if (_process.hProcess != IntPtr.Zero && activeSession != _processSession)
                    {
                        Log($"active session changed from {_processSession} to {activeSession}"); _targetDesktop = null; _uiLaunchSession = uint.MaxValue; _uiCheckAfterUtc = DateTime.UtcNow.AddSeconds(2); StopProcessCore(); delay = 0;
                    }
                    if (_process.hProcess != IntPtr.Zero && GetExitCodeProcess(_process.hProcess, out var code) && code != 259)
                    {
                        CloseProcessHandles();
                        if (code is DefaultDesktopExit or SecureDesktopExit) { _targetDesktop = code == DefaultDesktopExit ? DefaultDesktop : SecureDesktop; delay = 0; }
                        else delay = DateTime.UtcNow - _processStartedUtc > TimeSpan.FromSeconds(10) ? 500 : Math.Min(Math.Max(delay, 250) * 2, 5000);
                        Log($"worker exited code={code}, nextDesktop={_targetDesktop ?? "auto"}, restartDelay={delay}");
                    }
                    shouldStart = _workerEnabled && _process.hProcess == IntPtr.Zero && !Stop.WaitOne(0);
                }
                if (shouldStart) { if (delay > 0) await Task.Delay(delay); StartClient(); }
                if (DateTime.UtcNow >= _uiCheckAfterUtc) EnsureUiStarted(WTSGetActiveConsoleSessionId());
                await Task.Delay(250);
            }
            catch (Exception error) { Log($"service worker failed: {error}"); await Task.Delay(delay); delay = Math.Min(delay * 2, 5000); }
        }
    }

    private static async Task OfficialIpcLoop()
    {
        var listener = new TcpListener(IPAddress.Loopback, OfficialIpc.Port);
        try
        {
            listener.Start();
            while (!Stop.WaitOne(0))
            {
                using var client = await listener.AcceptTcpClientAsync();
                try { await OfficialIpc.ReceiveAsync(client.GetStream(), (command, elevate) => { _workerEnabled = !string.IsNullOrWhiteSpace(command); _elevate = elevate; Log($"official IPC command enabled={_workerEnabled} elevate={elevate}: {command}"); StopProcess(); if (_workerEnabled && !Stop.WaitOne(0)) StartClient(); return Task.CompletedTask; }, () => { _workerEnabled = false; StopProcess(); return Task.CompletedTask; }); }
                catch (Exception error) { Log($"official IPC failed: {error.Message}"); }
            }
        }
        catch (Exception error) { Log($"official IPC listener failed: {error}"); }
        finally { listener.Stop(); }
    }

    private static void StopStaleWorkers()
    {
        // ponytail: one service owns all interactive workers; use a job object only if multiple service instances become supported.
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(Environment.ProcessPath)))
            using (process)
                try { if (process.Id != Environment.ProcessId && process.SessionId != 0) { Log($"stopping stale worker pid={process.Id} session={process.SessionId}"); process.Kill(); process.WaitForExit(2000); } }
                catch (Exception error) { Log($"could not stop stale worker pid={process.Id}: {error.Message}"); }
    }

    private static async Task RunCore(string expectedDesktop, int parentProcessId)
    {
        ExitIfDesktopChanged(expectedDesktop);
        var settings = new InputLeapSettingsStore(_settingsPath).Load();
        Log($"worker settings role={settings.Role} host={settings.ServerHost} port={settings.Port} tls={settings.UseTls}");
        var tlsDirectory = Path.Combine(Path.GetDirectoryName(_settingsPath)!, "SSL");
        var trusted = Path.Combine(tlsDirectory, "Fingerprints", settings.Role == InputLeapRole.Server ? "TrustedClients.txt" : "TrustedServers.txt");
        var tls = settings.UseTls ? ControlTlsConfiguration.FromPem(Path.Combine(tlsDirectory, "InputLeap.pem"), File.Exists(trusted) ? InputLeapFingerprints.Read(trusted) : [], !settings.Role.Equals(InputLeapRole.Server) || settings.RequireClientCertificate || settings.FileTransferEnabled) : null;
        using var cancel = new CancellationTokenSource();
        _ = WatchDesktop(expectedDesktop, parentProcessId);
        if (settings.Role == InputLeapRole.Server)
        {
            var server = new ControlServer(tls); DesktopBridgeConnection? bridge = null;
            server.ClipboardReceived += data => _ = bridge?.SendAsync(new("clipboard", data));
            server.FileClipboardReceived += message => _ = bridge?.SendAsync(new("file", message.Encode()));
            _ = BridgeLoop(message => message.Type switch { "clipboard" => server.BroadcastAsync(ControlMessages.Clipboard(0, 0, 0, message.Data)), "file" => server.BroadcastAsync(ControlMessages.FileClipboard(message.Data)), _ => Task.CompletedTask }, value => bridge = value, cancel.Token);
            server.ConfigureInputRouting(settings.CreateServerScreenLayout(Environment.MachineName)); await server.StartAsync(settings.Port, cancel.Token);
            using var capture = new ServerInputCaptureSession(server); capture.Start();
            await Task.Run(() => Stop.WaitOne()); cancel.Cancel(); await server.StopAsync();
        }
        else
        {
            var client = new ControlClient(settings.LocalScreenName is { Length: > 0 } name ? name : Environment.MachineName, tls, DesktopSize); DesktopBridgeConnection? bridge = null;
            var failed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            // Restart this worker when a reconnect becomes unrecoverable.
            client.StateChanged += state => { Log($"client state={state}"); if (state == SessionState.Failed) failed.TrySetResult(); };
            client.ClipboardReceived += data => _ = bridge?.SendAsync(new("clipboard", data));
            client.FileClipboardReceived += message => _ = bridge?.SendAsync(new("file", message.Encode()));
            _ = BridgeLoop(message => message.Type switch { "clipboard" => client.SendClipboardAsync(0, 0, 0, message.Data), "file" => client.SendFileClipboardAsync(FileClipboardMessage.Decode(message.Data)), _ => Task.CompletedTask }, value => bridge = value, cancel.Token);
            var applier = new RemoteInputApplier(new WindowsInputInjector()); client.InputReceived += message => applier.Apply(message);
            Log("client connecting"); await client.ConnectAsync(settings.ServerHost, settings.Port, cancel.Token); Log("client connected");
            if (await Task.WhenAny(Task.Run(() => Stop.WaitOne()), failed.Task) == failed.Task) throw new AuthenticationException("Client session failed after reconnect.");
            cancel.Cancel(); applier.ReleaseModifiers(); await client.DisconnectAsync();
        }
    }

    private static async Task WatchDesktop(string expectedDesktop, int parentProcessId)
    {
        using var parent = parentProcessId > 0 ? System.Diagnostics.Process.GetProcessById(parentProcessId) : null;
        while (true)
        {
            await Task.Delay(250);
            if (parent?.HasExited == true) { Log($"worker parent {parentProcessId} exited"); Environment.Exit(0); }
            ExitIfDesktopChanged(expectedDesktop);
        }
    }

    private static void ExitIfDesktopChanged(string expectedDesktop)
    {
        var current = DesktopName(); if (current.Length == 0) return;
        var target = DesktopTarget(current); if (target.Equals(expectedDesktop, StringComparison.OrdinalIgnoreCase)) return;
        Log($"worker desktop changed from {expectedDesktop} to {current}, requesting {target}");
        Environment.Exit(target == DefaultDesktop ? DefaultDesktopExit : SecureDesktopExit);
    }

    private static string DesktopTarget(string inputDesktop) => inputDesktop.Equals(DefaultDesktop, StringComparison.OrdinalIgnoreCase) ? DefaultDesktop : SecureDesktop;

    private static async Task BridgeLoop(Func<DesktopBridgeMessage, Task> onMessage, Action<DesktopBridgeConnection?> setConnection, CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            try
            {
                await using var connection = await DesktopBridge.AcceptAsync(token); setConnection(connection);
                await connection.ReadAsync(onMessage, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch (Exception error) { Log($"desktop bridge failed: {error.Message}"); try { await Task.Delay(250, token); } catch (OperationCanceledException) { break; } }
            finally { setConnection(null); }
        }
    }

    private static (ushort Width, ushort Height) DesktopSize()
    {
        var bounds = VirtualDesktopBounds.Current; var size = bounds.ProtocolSize(VirtualDesktopBounds.CurrentDpi);
        return ((ushort)Math.Clamp(size.Width, 0, ushort.MaxValue), (ushort)Math.Clamp(size.Height, 0, ushort.MaxValue));
    }

    private static void StartClient()
    {
        lock (ProcessGate) { if (_workerEnabled && _process.hProcess == IntPtr.Zero && !Stop.WaitOne(0)) StartClientCore(); }
    }

    private static void StartClientCore()
    {
        CloseProcessHandles(); var session = WTSGetActiveConsoleSessionId(); if (session == uint.MaxValue) throw new InvalidOperationException("No active console session.");
        IntPtr userToken = IntPtr.Zero, source = IntPtr.Zero, token = IntPtr.Zero, environment = IntPtr.Zero;
        try
        {
            var hasUser = WTSQueryUserToken(session, out userToken); var desktop = _targetDesktop ?? (hasUser ? DefaultDesktop : SecureDesktop);
            if (desktop == DefaultDesktop && !_elevate && !hasUser) throw new Win32Exception(Marshal.GetLastWin32Error());
            source = desktop == SecureDesktop || _elevate ? WinlogonToken(session) : userToken;
            if (!DuplicateTokenEx(source, 0xF01FF, IntPtr.Zero, 2, 1, out token)) throw new Win32Exception();
            if (_elevate) { var uiAccess = 1; if (!SetTokenInformation(token, 26, ref uiAccess, sizeof(int))) Log($"SetTokenInformation(TokenUIAccess) failed={Marshal.GetLastWin32Error()}"); }
            if (!CreateEnvironmentBlock(out environment, token, false)) throw new Win32Exception();
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = $"winsta0\\{desktop}" }; var servicePath = Environment.ProcessPath!;
            Log($"launching session={session} desktop={desktop} elevated={_elevate} worker={servicePath}");
            if (!CreateProcessAsUser(token, servicePath, $"\"{servicePath}\" --worker \"{_clientPath}\" \"{_settingsPath}\" {desktop} {Environment.ProcessId}", IntPtr.Zero, IntPtr.Zero, false, 0x400 | 0x8000000, environment, Path.GetDirectoryName(servicePath), ref si, out _process)) { var error = Marshal.GetLastWin32Error(); Log($"CreateProcessAsUser failed={error}"); throw new Win32Exception(error); }
            _targetDesktop = desktop; _processSession = session; _processStartedUtc = DateTime.UtcNow;
        }
        finally
        {
            if (environment != IntPtr.Zero) DestroyEnvironmentBlock(environment);
            if (token != IntPtr.Zero) CloseHandle(token);
            if (source != IntPtr.Zero && source != userToken) CloseHandle(source);
            if (userToken != IntPtr.Zero) CloseHandle(userToken);
        }
    }

    private static void EnsureUiStarted(uint session)
    {
        // Start the clipboard UI when auto-start is enabled and no instance exists in this session.
        if (session == uint.MaxValue || _uiLaunchSession == session) return;
        var autoStart = new InputLeapSettingsStore(_settingsPath).Load().AutoStart;
        var exists = UiExists(session);
        if (!ShouldLaunchUi(autoStart, _uiLaunchSession, session, exists))
        {
            if (!autoStart || exists) _uiLaunchSession = session;
            return;
        }
        if (!UiShellReady(session)) { _uiCheckAfterUtc = DateTime.UtcNow.AddSeconds(1); return; }

        if (!File.Exists(_clientPath)) throw new FileNotFoundException("InputLeap UI executable was not found.", _clientPath);
        IntPtr userToken = IntPtr.Zero, token = IntPtr.Zero, environment = IntPtr.Zero;
        PROCESS_INFORMATION process = default;
        try
        {
            if (!WTSQueryUserToken(session, out userToken)) throw new Win32Exception();
            if (!DuplicateTokenEx(userToken, 0xF01FF, IntPtr.Zero, 2, 1, out token)) throw new Win32Exception();
            if (!CreateEnvironmentBlock(out environment, token, false)) throw new Win32Exception();
            var si = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), lpDesktop = $"winsta0\\{DefaultDesktop}" };
            Log($"launching UI session={session} client={_clientPath}");
            if (!CreateProcessAsUser(token, _clientPath, $"\"{_clientPath}\" --service", IntPtr.Zero, IntPtr.Zero, false, 0x400 | 0x8000000, environment, Path.GetDirectoryName(_clientPath), ref si, out process)) throw new Win32Exception();
            var wait = WaitForSingleObject(process.hProcess, 3000);
            if (!UiLaunchSurvived(wait))
            {
                GetExitCodeProcess(process.hProcess, out var exitCode);
                Log($"UI exited during startup code={exitCode}; retrying after shell settles");
                _uiCheckAfterUtc = DateTime.UtcNow.AddSeconds(5);
                return;
            }
            _uiLaunchSession = session;
        }
        finally
        {
            if (process.hProcess != IntPtr.Zero) CloseHandle(process.hProcess);
            if (process.hThread != IntPtr.Zero) CloseHandle(process.hThread);
            if (environment != IntPtr.Zero) DestroyEnvironmentBlock(environment);
            if (token != IntPtr.Zero) CloseHandle(token);
            if (userToken != IntPtr.Zero) CloseHandle(userToken);
        }
    }

    private static bool UiExists(uint session)
    {
        // Detect an existing UI before the service creates a fallback instance.
        foreach (var process in System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(_clientPath)))
            using (process)
                try { if ((uint)process.SessionId == session) return true; }
                catch { }
        return false;
    }

    private static bool ShouldLaunchUi(bool autoStart, uint launchedSession, uint activeSession, bool processExists)
    {
        // Decide whether this service instance still owes the active session one UI launch.
        return autoStart && launchedSession != activeSession && !processExists;
    }

    private static bool UiShellReady(uint session)
    {
        // Wait until the signed-in user's shell has been stable long enough to own a tray icon.
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("explorer"))
            using (process)
                try { if ((uint)process.SessionId == session && !process.HasExited && DateTime.UtcNow - process.StartTime.ToUniversalTime() >= TimeSpan.FromSeconds(5)) return true; }
                catch { }
        return false;
    }

    private static bool UiLaunchSurvived(int waitResult)
    {
        // Treat only a still-running process as a completed service fallback launch.
        return waitResult == WaitTimeout;
    }

    private static string DesktopName()
    {
        var desktop = OpenInputDesktop(0, false, 0x0001);
        if (desktop == IntPtr.Zero) return string.Empty;
        try { return ReadDesktopName(desktop); }
        finally { CloseDesktop(desktop); }
    }

    private static void StopProcess() { lock (ProcessGate) StopProcessCore(); }
    private static void StopProcessCore()
    {
        if (_process.hProcess == IntPtr.Zero) return;
        Log($"stopping worker pid={_process.dwProcessId}");
        if (!TerminateProcess(_process.hProcess, 0)) Log($"TerminateProcess failed={Marshal.GetLastWin32Error()}");
        else { var wait = WaitForSingleObject(_process.hProcess, 2000); Log($"worker stop wait={wait}"); }
        CloseProcessHandles();
    }
    private static void Log(string message) { try { var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "InputLeapUltimate", "service.log"); Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.AppendAllText(path, $"{DateTime.UtcNow:O} {message}{Environment.NewLine}"); } catch { } }
    private static IntPtr WinlogonToken(uint session)
    {
        foreach (var process in System.Diagnostics.Process.GetProcessesByName("winlogon"))
            using (process) if ((uint)process.SessionId == session)
            {
                var handle = OpenProcess(0x400, false, process.Id); if (handle == IntPtr.Zero) continue;
                try { if (OpenProcessToken(handle, 0xF01FF, out var token)) return token; }
                finally { CloseHandle(handle); }
            }
        throw new Win32Exception(1314);
    }
    private static string ReadDesktopName(IntPtr desktop)
    {
        GetUserObjectInformationPtr(desktop, 2, IntPtr.Zero, 0, out var needed);
        if (needed <= 0) return string.Empty;
        var buffer = Marshal.AllocHGlobal(needed);
        try { return GetUserObjectInformationPtr(desktop, 2, buffer, needed, out _) ? Marshal.PtrToStringUni(buffer) ?? string.Empty : string.Empty; }
        finally { Marshal.FreeHGlobal(buffer); }
    }
    private static void CloseProcessHandles() { if (_process.hProcess != IntPtr.Zero) CloseHandle(_process.hProcess); if (_process.hThread != IntPtr.Zero) CloseHandle(_process.hThread); _process = default; _processSession = uint.MaxValue; }
    private static void Control(int control) { Log($"service control={control}"); if (control is ServiceControlStop or ServiceControlShutdown) Stop.Set(); }
    private static void Report(int state) { SetServiceStatus(_statusHandle, new SERVICE_STATUS { ServiceType = ServiceWin32OwnProcess, CurrentState = state, ControlsAccepted = state == ServiceRunning ? 0x5 : 0, Win32ExitCode = 0, ServiceSpecificExitCode = 0, CheckPoint = 0, WaitHint = 0 }); }

    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenSCManager(string? machine, string? database, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr CreateService(IntPtr scm, string name, string display, int access, int type, int start, int error, string path, string? group, IntPtr tag, string? deps, string? user, string? password);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool ChangeServiceConfig(IntPtr service, int type, int start, int error, string path, string? group, IntPtr tag, string? dependencies, string? account, string? password, string display);
    [DllImport("advapi32", SetLastError = true)] private static extern bool StartService(IntPtr service, int argc, IntPtr argv);
    [DllImport("advapi32", SetLastError = true)] private static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32", SetLastError = true)] private static extern bool ControlService(IntPtr service, int control, ref SERVICE_STATUS status);
    [DllImport("advapi32", SetLastError = true)] private static extern bool QueryServiceStatus(IntPtr service, ref SERVICE_STATUS status);
    [DllImport("advapi32")] private static extern bool CloseServiceHandle(IntPtr handle);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern bool StartServiceCtrlDispatcher(SERVICE_TABLE_ENTRY[] table);
    [DllImport("advapi32", CharSet = CharSet.Unicode)] private static extern SERVICE_STATUS_HANDLE RegisterServiceCtrlHandler(string name, ServiceControlHandler handler);
    [DllImport("advapi32")] private static extern bool SetServiceStatus(SERVICE_STATUS_HANDLE handle, SERVICE_STATUS status);
    [DllImport("kernel32")] private static extern uint WTSGetActiveConsoleSessionId();
    [DllImport("wtsapi32", SetLastError = true)] private static extern bool WTSQueryUserToken(uint session, out IntPtr token);
    [DllImport("kernel32", SetLastError = true)] private static extern IntPtr OpenProcess(int access, bool inherit, int pid);
    [DllImport("advapi32", SetLastError = true)] private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("user32", SetLastError = true)] private static extern IntPtr OpenInputDesktop(int flags, bool inherit, int access);
    [DllImport("user32", SetLastError = true)] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32", EntryPoint = "GetUserObjectInformationW", SetLastError = true)] private static extern bool GetUserObjectInformationPtr(IntPtr handle, int index, IntPtr buffer, int length, out int needed);
    [DllImport("advapi32", SetLastError = true)] private static extern bool DuplicateTokenEx(IntPtr existing, int access, IntPtr attributes, int impersonation, int type, out IntPtr token);
    [DllImport("advapi32", SetLastError = true)] private static extern bool SetTokenInformation(IntPtr token, int informationClass, ref int information, int length);
    [DllImport("userenv", SetLastError = true)] private static extern bool CreateEnvironmentBlock(out IntPtr environment, IntPtr token, bool inherit);
    [DllImport("userenv")] private static extern bool DestroyEnvironmentBlock(IntPtr environment);
    [DllImport("advapi32", CharSet = CharSet.Unicode, SetLastError = true)] private static extern bool CreateProcessAsUser(IntPtr token, string? app, string command, IntPtr processAttributes, IntPtr threadAttributes, bool inherit, int flags, IntPtr environment, string? directory, ref STARTUPINFO startup, out PROCESS_INFORMATION process);
    [DllImport("kernel32", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32", SetLastError = true)] private static extern bool TerminateProcess(IntPtr process, int code);
    [DllImport("kernel32")] private static extern int WaitForSingleObject(IntPtr handle, int milliseconds);
    [DllImport("kernel32")] private static extern bool CloseHandle(IntPtr handle);

    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ServiceMainDelegate(int argc, IntPtr argv);
    [UnmanagedFunctionPointer(CallingConvention.Winapi)] private delegate void ServiceControlHandler(int control);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct SERVICE_TABLE_ENTRY { public string? Name; public ServiceMainDelegate? Proc; }
    private struct SERVICE_STATUS { public int ServiceType, CurrentState, ControlsAccepted, Win32ExitCode, ServiceSpecificExitCode, CheckPoint, WaitHint; }
    private readonly record struct SERVICE_STATUS_HANDLE(IntPtr Value);
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] private struct STARTUPINFO { public int cb; public string? lpReserved, lpDesktop, lpTitle; public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags, wShowWindow, cbReserved2; public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError; }
    private struct PROCESS_INFORMATION { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }
}
