using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using System.Net.Sockets;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    public event Action<SessionState>? SessionStateChanged;
    public event Action<bool>? ServerConfigurationVisibilityChanged;
    private ControlServer _server = new();
    private ControlClient _client = new(Environment.MachineName, screenSize: DesktopSize);
    private readonly RemoteInputApplier _remoteInput = new(new WindowsInputInjector());
    private readonly LazyFilePasteCoordinator _filePaste = new();
    private readonly InputLeapSettingsStore _settingsStore = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json"));
    private InputLeapSettings _settings = new();
    private NativeClipboardListener? _clipboard;
    private DelayedFileDropClipboard? _fileDropClipboard;
    private ServerInputCaptureSession? _serverInput;
    private ControlTlsConfiguration? _tls;
    private QuicFileTransferReceiver? _fileReceiver;
    private TcpClient? _officialIpc;
    private FileClipboardOfferSource? _outgoingFiles;
    private static string TransferCache => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "Transfers");
    private string TransferDestination => string.IsNullOrWhiteSpace(_settings.FileTransferDirectory) ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "InputLeap") : _settings.FileTransferDirectory;
    private uint _clipboardSequence;
    private bool _loadingSettings;
    private bool _changingServiceToggle;
    private nint _window;
    private string?[][] _screenGrid = [];
    private DesktopBridgeConnection? _bridge;
    private CancellationTokenSource? _bridgeCancel;
    private Task? _bridgeTask;

    public MainPage()
    {
        InitializeComponent();
        ScreenGrid.NewScreenRequested += (row, column) => _ = EditScreenAsync(row, column);
        ScreenGrid.ScreenMoved += MoveScreen;
        ScreenGrid.ScreenRemoved += RemoveScreen;
        ScreenGrid.ScreenEditRequested += (row, column) => _ = EditScreenAsync(row, column);
        try { _settings = _settingsStore.Load(); } catch { }
        _loadingSettings = true;
        UacControlToggle.IsChecked = WindowsSecureDesktopService.IsElevated;
        RoleSelection.SelectedIndex = _settings.Role == InputLeapRole.Server ? 0 : 1; ServerEnabled.IsChecked = RoleSelection.SelectedIndex == 0; ClientEnabled.IsChecked = RoleSelection.SelectedIndex == 1; UpdateRoleControlAvailability(); ServerHost.Text = _settings.ServerHost; PortBox.Value = _settings.Port; NetworkAddress.Text = _settings.NetworkAddress;
        ConfigClipboardToggle.IsChecked = _settings.ClipboardSharingEnabled; FileTransferToggle.IsChecked = _settings.FileTransferEnabled; ConfigServerFileTransferToggle.IsChecked = _settings.FileTransferEnabled; TlsToggle.IsChecked = _settings.UseTls; FileTransferToggle.IsEnabled = _settings.UseTls;
        FileTransferDirectory.Text = _settings.FileTransferDirectory; MinimizeToTrayToggle.IsChecked = _settings.MinimizeToTray; HideOnStartupToggle.IsChecked = _settings.HideOnStartup; AutoStartToggle.IsChecked = _settings.AutoStart; ShowTrayIconToggle.IsChecked = _settings.ShowTrayIcon; RequireClientCertificateToggle.IsChecked = _settings.RequireClientCertificate; LogToFileToggle.IsChecked = _settings.LogToFile; LogFile.Text = _settings.LogFile; LogLevelSelection.SelectedIndex = new[] { "Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2" }.ToList().IndexOf(_settings.LogLevel); if (LogLevelSelection.SelectedIndex < 0) LogLevelSelection.SelectedIndex = 3;
        LocalScreenName.Text = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        SettingsScreenName.Text = LocalScreenName.Text;
        _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text);
        SwitchAfterWaitingToggle.IsChecked = _settings.SwitchAfterWaiting; SwitchAfterWaitingMilliseconds.Value = _settings.SwitchAfterWaitingMilliseconds; SwitchOnDoubleTapToggle.IsChecked = _settings.SwitchOnDoubleTap; SwitchOnDoubleTapMilliseconds.Value = _settings.SwitchOnDoubleTapMilliseconds; CheckClientsEveryToggle.IsChecked = _settings.CheckClientsEvery; CheckClientsEveryMilliseconds.Value = _settings.CheckClientsEveryMilliseconds; UseRelativeMouseMovesToggle.IsChecked = _settings.UseRelativeMouseMoves; SynchronizeScreenSaversToggle.IsChecked = _settings.SynchronizeScreenSavers; DontTakeForegroundWindowToggle.IsChecked = _settings.DontTakeForegroundWindow; IgnoreAutoConfigClientsToggle.IsChecked = _settings.IgnoreAutoConfigClients; DeadCornerTopLeftToggle.IsChecked = _settings.DeadCornerTopLeft; DeadCornerTopRightToggle.IsChecked = _settings.DeadCornerTopRight; DeadCornerBottomLeftToggle.IsChecked = _settings.DeadCornerBottomLeft; DeadCornerBottomRightToggle.IsChecked = _settings.DeadCornerBottomRight; DeadCornerSize.Value = _settings.DeadCornerSize;
        LanguageSelection.SelectedIndex = _settings.Language == "zh-Hans" ? 1 : 0; ApplyLanguage(); _loadingSettings = false;
        // Keep the per-user login shortcut aligned with the saved auto-start setting.
        try { WindowsStartupShortcut.Sync(_settings.AutoStart); } catch { UpdateState(SessionState.Failed); }
        BuildScreenGrid();
        IpAddressText.Text = $"IP addresses: {string.Join(", ", System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().SelectMany(network => network.GetIPProperties().UnicastAddresses).Select(address => address.Address).Where(address => address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork))}";
        UpdateFingerprint();
        FileTransferCacheCleanup.CleanStale(TransferCache, TimeSpan.FromDays(7), DateTime.UtcNow);
        WireSessions();
    }

    public bool AttachClipboardListener(nint window)
    {
        _clipboard?.Dispose(); _window = window; var listener = new NativeClipboardListener(window);
        listener.TextChanged += SendClipboardAsync; listener.FilesChanged += SendFileOfferAsync; listener.ImageChanged += SendImageAsync;
        if (!listener.Attach()) { listener.Dispose(); return false; }
        _clipboard = listener; return true;
    }
    public void DetachClipboardListener() { _clipboard?.Dispose(); ClearFileClipboardState(); _fileReceiver?.DisposeAsync().AsTask().GetAwaiter().GetResult(); _fileReceiver = null; _serverInput?.Dispose(); _serverInput = null; }

    private void SettingsChanged(object sender, RoutedEventArgs args) => SaveSettings();
    private async void AutoStartToggle_Changed(object sender, RoutedEventArgs args)
    {
        if (_loadingSettings || _changingServiceToggle) return;
        _changingServiceToggle = true;
        var previous = _settings.AutoStart;
        SaveSettings();
        try
        {
            WindowsStartupShortcut.Sync(_settings.AutoStart);
            await Task.Run(() => WindowsSecureDesktopService.Configure(_settings.AutoStart, UacControlToggle.IsChecked == true));
        }
        catch
        {
            AutoStartToggle.IsChecked = previous; SaveSettings();
            try { WindowsStartupShortcut.Sync(previous); } catch { }
            UpdateState(SessionState.Failed);
        }
        finally { _changingServiceToggle = false; }
    }
    private async void UacControlToggle_Changed(object sender, RoutedEventArgs args)
    {
        if (_loadingSettings || _changingServiceToggle) return;
        _changingServiceToggle = true;
        var requested = UacControlToggle.IsChecked == true;
        try { await Task.Run(() => WindowsSecureDesktopService.Configure(_settings.AutoStart, requested)); }
        catch { UacControlToggle.IsChecked = WindowsSecureDesktopService.IsElevated; UpdateState(SessionState.Failed); }
        finally { _changingServiceToggle = false; }
    }
    private void UpdateRoleControlAvailability()
    {
        ConfigureServerButton.IsEnabled = ServerEnabled.IsChecked == true;
        LocalScreenName.IsEnabled = ClientEnabled.IsChecked == true;
        ServerHost.IsEnabled = ClientEnabled.IsChecked == true;
    }
    private void SettingsValueChanged(object sender, RoutedEventArgs args)
    {
        if (ReferenceEquals(sender, TlsToggle))
        {
            FileTransferToggle.IsEnabled = TlsToggle.IsChecked == true;
            if (TlsToggle.IsChecked != true) FileTransferToggle.IsChecked = false;
        }
    }
    private void ScreenNameChanged(object sender, RoutedEventArgs args)
    {
        if (sender is TextBox textBox && ReferenceEquals(textBox, LocalScreenName)) SettingsScreenName.Text = LocalScreenName.Text;
        else LocalScreenName.Text = SettingsScreenName.Text;
        ReplaceLocalScreenNameInGrid();
        SaveSettings();
    }

    private async void BrowseTransferDirectory_Click(object sender, RoutedEventArgs args)
    {
        var picker = new global::Windows.Storage.Pickers.FolderPicker();
        picker.FileTypeFilter.Add("*");
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var folder = await picker.PickSingleFolderAsync();
        if (folder is null) return;
        FileTransferDirectory.Text = folder.Path;
    }
    private async void BrowseLogFile_Click(object sender, RoutedEventArgs args)
    {
        var picker = new global::Windows.Storage.Pickers.FileSavePicker { SuggestedFileName = "input-leap" };
        picker.FileTypeChoices.Add("Log file", [".log"]);
        WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var file = await picker.PickSaveFileAsync();
        if (file is not null) LogFile.Text = file.Path;
    }
    private void SettingsScreenNameChanged(object sender, RoutedEventArgs args) { LocalScreenName.Text = SettingsScreenName.Text; ReplaceLocalScreenNameInGrid(); }
    private void SettingsOk_Click(object sender, RoutedEventArgs args) { LocalScreenName.Text = SettingsScreenName.Text; SaveSettings(); BackToMain_Click(sender, args); }
    private void SettingsCancel_Click(object sender, RoutedEventArgs args) { SettingsScreenName.Text = _settings.LocalScreenName; PortBox.Value = _settings.Port; NetworkAddress.Text = _settings.NetworkAddress; TlsToggle.IsChecked = _settings.UseTls; RequireClientCertificateToggle.IsChecked = _settings.RequireClientCertificate; FileTransferToggle.IsChecked = _settings.FileTransferEnabled; FileTransferDirectory.Text = _settings.FileTransferDirectory; MinimizeToTrayToggle.IsChecked = _settings.MinimizeToTray; HideOnStartupToggle.IsChecked = _settings.HideOnStartup; AutoStartToggle.IsChecked = _settings.AutoStart; ShowTrayIconToggle.IsChecked = _settings.ShowTrayIcon; LogToFileToggle.IsChecked = _settings.LogToFile; LogFile.Text = _settings.LogFile; LogLevelSelection.SelectedIndex = new[] { "Error", "Warning", "Note", "Info", "Debug", "Debug1", "Debug2" }.ToList().IndexOf(_settings.LogLevel); SettingsView.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; }
    private void RoleEnabled_Click(object sender, RoutedEventArgs args)
    {
        if (_loadingSettings) return;
        if (sender is CheckBox checkBox && checkBox == ServerEnabled && ServerEnabled.IsChecked == true) { ClientEnabled.IsChecked = false; RoleSelection.SelectedIndex = 0; }
        else if (sender is CheckBox && ClientEnabled.IsChecked == true) { ServerEnabled.IsChecked = false; RoleSelection.SelectedIndex = 1; }
        else if (ServerEnabled.IsChecked != true && ClientEnabled.IsChecked != true)
        {
            if (RoleSelection.SelectedIndex == 0) ServerEnabled.IsChecked = true; else ClientEnabled.IsChecked = true;
        }
        UpdateRoleControlAvailability(); SaveSettings();
    }
    private void LanguageSelection_Changed(object sender, SelectionChangedEventArgs args)
    {
        if (_loadingSettings) return;
        _settings = _settings with { Language = LanguageSelection.SelectedIndex == 1 ? "zh-Hans" : "en-US" };
        ApplyLanguage(); SaveSettings();
    }

    private void SaveSettings()
    {
        if (_loadingSettings || PortBox is null) return;
        var port = (int)PortBox.Value;
        if (port is < 1 or > 65535) return;
        var useTls = TlsToggle.IsChecked == true; FileTransferToggle.IsEnabled = useTls; if (!useTls) FileTransferToggle.IsChecked = false;
        _settings = new InputLeapSettings(
            Role: RoleSelection.SelectedIndex == 0 ? InputLeapRole.Server : InputLeapRole.Client, ServerHost: ServerHost.Text.Trim(), Port: port,
            ClipboardSharingEnabled: ConfigClipboardToggle.IsChecked == true, FileTransferEnabled: FileTransferToggle.IsChecked == true, Language: _settings.Language,
            UseTls: useTls, LocalScreenName: LocalScreenName.Text.Trim(), FileTransferDirectory: FileTransferDirectory.Text.Trim(),
            MinimizeToTray: MinimizeToTrayToggle.IsChecked == true, HideOnStartup: HideOnStartupToggle.IsChecked == true, AutoStart: AutoStartToggle.IsChecked == true, ShowTrayIcon: ShowTrayIconToggle.IsChecked == true,
            NetworkAddress: NetworkAddress.Text.Trim(), RequireClientCertificate: RequireClientCertificateToggle.IsChecked == true,
            LogLevel: ((ComboBoxItem)LogLevelSelection.SelectedItem).Content?.ToString() ?? "Info", LogToFile: LogToFileToggle.IsChecked == true, LogFile: LogFile.Text.Trim(),
            SwitchAfterWaiting: SwitchAfterWaitingToggle.IsChecked == true, SwitchAfterWaitingMilliseconds: (int)SwitchAfterWaitingMilliseconds.Value,
            SwitchOnDoubleTap: SwitchOnDoubleTapToggle.IsChecked == true, SwitchOnDoubleTapMilliseconds: (int)SwitchOnDoubleTapMilliseconds.Value,
            CheckClientsEvery: CheckClientsEveryToggle.IsChecked == true, CheckClientsEveryMilliseconds: (int)CheckClientsEveryMilliseconds.Value,
            UseRelativeMouseMoves: UseRelativeMouseMovesToggle.IsChecked == true, SynchronizeScreenSavers: SynchronizeScreenSaversToggle.IsChecked == true,
            DontTakeForegroundWindow: DontTakeForegroundWindowToggle.IsChecked == true, IgnoreAutoConfigClients: IgnoreAutoConfigClientsToggle.IsChecked == true,
            DeadCornerTopLeft: DeadCornerTopLeftToggle.IsChecked == true, DeadCornerTopRight: DeadCornerTopRightToggle.IsChecked == true,
            DeadCornerBottomLeft: DeadCornerBottomLeftToggle.IsChecked == true, DeadCornerBottomRight: DeadCornerBottomRightToggle.IsChecked == true,
            DeadCornerSize: (int)DeadCornerSize.Value, ServerScreenGrid: CloneScreenGrid());
        UpdateFingerprint();
        try { _settingsStore.Save(_settings); } catch { UpdateState(SessionState.Failed); }
    }

    private void UpdateFingerprint()
    {
        SslFingerprintExpander.IsEnabled = false;
        SslFingerprintSummary.Text = SslFingerprintText.Text = "Unavailable";
        if (!_settings.UseTls) return;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL", "InputLeap.pem");
        if (!File.Exists(path)) return;
        try
        {
            using var certificate = global::System.Security.Cryptography.X509Certificates.X509Certificate2.CreateFromPemFile(path);
            var value = InputLeapFingerprints.Format(global::System.Security.Cryptography.SHA256.HashData(certificate.RawData));
            SslFingerprintSummary.Text = value;
            SslFingerprintText.Text = value;
            SslFingerprintExpander.IsEnabled = true;
        }
        catch { }
    }

    private async void SendClipboardAsync(string text)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        ClearFileClipboardState();
        try
        {
            if (TryGetClipboardTarget(out var peerName, out var minor)) await SendClipboardSnapshotAsync(new ClipboardSnapshot(text), peerName, minor);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void SendImageAsync(ClipboardImage image)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        ClearFileClipboardState();
        try
        {
            if (TryGetClipboardTarget(out var peerName, out var minor) && minor >= ControlWire.AtomicClipboardMinor)
                await SendClipboardSnapshotAsync(new ClipboardSnapshot(Image: image), peerName, minor);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void ApplyRemoteClipboard(byte[] data)
    {
        void Log(string msg)
        {
            try
            {
                var logPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "InputLeap", "debug.log");
                System.IO.File.AppendAllText(logPath, $"[{System.DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] {msg}\r\n");
            }
            catch {}
        }

        if (!_settings.ClipboardSharingEnabled) { Log("ApplyRemoteClipboard: clipboard sharing disabled in settings"); return; }
        Log($"ApplyRemoteClipboard: received packet size={data.Length}");
        var snapshot = ClipboardPayload.Decode(data); 
        if (snapshot is null) { Log("ApplyRemoteClipboard: failed to decode ClipboardPayload"); return; }
        Log($"ApplyRemoteClipboard: decoded snapshot: Text null?={snapshot.Text is null}, Image null?={snapshot.Image is null}, FileOffer null?={snapshot.FileOffer is null}");
        if (snapshot.FileOffer is { } offer) { Log("ApplyRemoteClipboard: applying remote file clipboard"); ApplyRemoteFileClipboard(FileClipboardMessage.FromOffer(offer)); return; }
        if (snapshot.Image is null && snapshot.Text is null) { Log("ApplyRemoteClipboard: both Image and Text are null"); return; }

        byte[]? dibData = null;
        if (snapshot.Image is { } image && image.Format == ClipboardPayload.PngFormat)
        {
            Log("ApplyRemoteClipboard: starting PNG to DIB conversion...");
            dibData = await PngToDibAsync(image.Data);
            Log($"ApplyRemoteClipboard: PNG to DIB conversion completed, dibData size={dibData?.Length ?? 0}");
        }

        DispatcherQueue.TryEnqueue(() =>
        {
            Log($"ApplyRemoteClipboard: enqueued on UI thread. Image null?={snapshot.Image is null}, Text null?={snapshot.Text is null}");
            ClearFileClipboardState();
            if (snapshot.Image is { } img) 
            {
                Log($"ApplyRemoteClipboard: calling TrySetRemoteImage, format={img.Format}, size={img.Data.Length}");
                var res = _clipboard?.TrySetRemoteImage(img, dibData) == true;
                Log($"ApplyRemoteClipboard: TrySetRemoteImage returned {res}");
            }
            else if (snapshot.Text is { } text) 
            {
                Log($"ApplyRemoteClipboard: calling TrySetRemoteText, length={text.Length}");
                var res = _clipboard?.TrySetRemoteText(text) == true;
                Log($"ApplyRemoteClipboard: TrySetRemoteText returned {res}");
            }
        });
    }

    private static async System.Threading.Tasks.Task<byte[]?> PngToDibAsync(byte[] pngData)
    {
        try
        {
            using var stream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            using (var writer = new global::Windows.Storage.Streams.DataWriter(stream))
            {
                writer.WriteBytes(pngData);
                await writer.StoreAsync();
                writer.DetachStream();
            }
            stream.Seek(0);
            var decoder = await global::Windows.Graphics.Imaging.BitmapDecoder.CreateAsync(stream);
            using var softwareBitmap = await decoder.GetSoftwareBitmapAsync();
            
            using var bmpStream = new global::Windows.Storage.Streams.InMemoryRandomAccessStream();
            var encoder = await global::Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(global::Windows.Graphics.Imaging.BitmapEncoder.BmpEncoderId, bmpStream);
            encoder.SetSoftwareBitmap(softwareBitmap);
            await encoder.FlushAsync();
            
            var size = (int)bmpStream.Size;
            var bmpBytes = new byte[size];
            using (var reader = new global::Windows.Storage.Streams.DataReader(bmpStream.GetInputStreamAt(0)))
            {
                await reader.LoadAsync((uint)size);
                reader.ReadBytes(bmpBytes);
                reader.DetachStream();
            }
            if (bmpBytes.Length > 14 && bmpBytes[0] == 0x42 && bmpBytes[1] == 0x4D) // 'B' and 'M'
            {
                var dibBytes = new byte[bmpBytes.Length - 14];
                Array.Copy(bmpBytes, 14, dibBytes, 0, dibBytes.Length);
                return dibBytes;
            }
            return null;
        }
        catch (Exception ex)
        {
            try
            {
                var logPath = System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "InputLeap", "debug.log");
                System.IO.File.AppendAllText(logPath, $"[PngToDibAsync Exception] {ex.Message}\r\n{ex.StackTrace}\r\n");
            }
            catch {}
            return null;
        }
    }

    private bool TryGetClipboardTarget(out string? peerName, out ushort minor)
    {
        if (_officialIpc is not null && _bridge is not null) { peerName = null; minor = ControlWire.AtomicClipboardMinor; return true; }
        if (RoleSelection.SelectedIndex == 0 && _server.TryGetClipboardPeer(out var peer)) { peerName = peer.Name; minor = peer.ProtocolMinor; return true; }
        if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready && _client.NegotiatedProtocolMinor is { } clientMinor) { peerName = null; minor = (ushort)clientMinor; return true; }
        peerName = null; minor = 0; return false;
    }

    private async Task SendClipboardSnapshotAsync(ClipboardSnapshot snapshot, string? peerName, ushort minor)
    {
        var sequence = unchecked(++_clipboardSequence); var data = ClipboardPayload.Encode(snapshot, minor == ControlWire.FileClipboardMinor);
        if (_officialIpc is not null) { if (_bridge is not null) await _bridge.SendAsync(new("clipboard", data)); return; }
        if (peerName is null) await _client.SendClipboardAsync(0, sequence, 0, data);
        else await _server.SendClipboardToClientAsync(peerName, 0, sequence, 0, data);
    }

    private void ApplyRemoteInput(Message message)
    {
        if (!_remoteInput.Apply(message)) DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed));
    }

    private void ApplyRemoteFileClipboard(FileClipboardMessage fileClipboard)
    {
        if (!_settings.FileTransferEnabled) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (fileClipboard.Type == "offer" && fileClipboard.Offer is { } offer)
            {
                _outgoingFiles = null;
                var serverRole = RoleSelection.SelectedIndex == 0;
                _filePaste.Install(offer, request => _ = SendFileRequestAsync(request, serverRole)); _fileDropClipboard?.Dispose();
                _fileDropClipboard = new DelayedFileDropClipboard(async () =>
                {
                    var paths = await Task.WhenAll(offer.Items.Select(item => _filePaste.ResolveAsync(item.Id)));
                    return paths.Where(path => path is not null).Cast<string>().ToArray();
                });
                try { _fileDropClipboard.Publish(); _clipboard?.SuppressNextFileChange(); } catch { UpdateState(SessionState.Failed); }
            }
            else if (fileClipboard.Type == "request" && fileClipboard.Request is { } fileRequest && RoleSelection.SelectedIndex == 1) SendRequestedFilesAsync(fileRequest, _settings.ServerHost, null);
            else if (fileClipboard.Type == "cancel" && fileClipboard.Request is { } request) _filePaste.Cancel(request);
        });
    }

    private async Task SendFileRequestAsync(FileClipboardRequest request, bool serverRole)
    {
        try
        {
            if (_officialIpc is not null) { if (_bridge is not null) await _bridge.SendAsync(new("file", FileClipboardMessage.FromRequest(request).Encode())); return; }
            if (serverRole) await _server.SendFileClipboardRequestToSourceAsync(request);
            else await _client.SendFileClipboardAsync(FileClipboardMessage.FromRequest(request));
        }
        catch { DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed)); }
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        try
        {
            if (WindowsSecureDesktopService.IsRunning)
            {
                await CloseServiceConnectionsAsync(false);
                ConfigureTlsSessions(RoleSelection.SelectedIndex == 0); await StartFileReceiverAsync();
                _officialIpc = new TcpClient(); await _officialIpc.ConnectAsync("127.0.0.1", OfficialIpc.Port);
                await OfficialIpc.SendHelloAsync(_officialIpc.GetStream());
                await OfficialIpc.SendCommandAsync(_officialIpc.GetStream(), $"--role {(_settings.Role == InputLeapRole.Server ? "server" : "client")} --port {_settings.Port}", WindowsSecureDesktopService.IsElevated);
                _bridgeCancel = new CancellationTokenSource(); _bridgeTask = RunDesktopBridgeAsync(_bridgeCancel.Token);
                UpdateState(SessionState.Ready); return;
            }
            if (RoleSelection.SelectedIndex == 0)
            {
                ConfigureTlsSessions(true);
                _server.ConfigureInputRouting(_settings.CreateServerScreenLayout(Environment.MachineName));
                await _server.StartAsync(_settings.Port);
                _serverInput ??= new ServerInputCaptureSession(_server);
                _serverInput.Start();
                await StartFileReceiverAsync();
            }
            else { ConfigureTlsSessions(false); await _client.ConnectAsync(_settings.ServerHost, _settings.Port); await StartFileReceiverAsync(); }
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e) { await CloseServiceConnectionsAsync(true); _serverInput?.Dispose(); _serverInput = null; if (_fileReceiver is not null) await _fileReceiver.DisposeAsync(); _fileReceiver = null; await _client.DisconnectAsync(); await _server.StopAsync(); UpdateState(SessionState.Disconnected); }

    private async Task RunDesktopBridgeAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            DesktopBridgeConnection? connection = null;
            try
            {
                connection = await DesktopBridge.ConnectAsync(token); _bridge = connection;
                await connection.ReadAsync(message => { if (message.Type == "clipboard") ApplyRemoteClipboard(message.Data); else if (message.Type == "file") ApplyRemoteFileClipboard(FileClipboardMessage.Decode(message.Data)); return Task.CompletedTask; }, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { break; }
            catch { try { await Task.Delay(250, token); } catch (OperationCanceledException) { break; } }
            finally { if (ReferenceEquals(_bridge, connection)) _bridge = null; if (connection is not null) await connection.DisposeAsync(); }
        }
    }

    private async Task CloseServiceConnectionsAsync(bool stopWorker)
    {
        if (stopWorker && _officialIpc is not null)
            try { await OfficialIpc.SendCommandAsync(_officialIpc.GetStream(), string.Empty, WindowsSecureDesktopService.IsElevated); } catch { }
        _officialIpc?.Dispose(); _officialIpc = null; _bridgeCancel?.Cancel();
        if (_bridge is not null) try { await _bridge.DisposeAsync(); } catch { }
        if (_bridgeTask is not null) try { await _bridgeTask; } catch (OperationCanceledException) { }
        _bridge = null; _bridgeTask = null; _bridgeCancel?.Dispose(); _bridgeCancel = null;
    }

    private void StartMenu_Click(object sender, RoutedEventArgs e) => StartButton_Click(sender, e);
    private void StopMenu_Click(object sender, RoutedEventArgs e) => StopButton_Click(sender, e);
    private async void ReloadButton_Click(object sender, RoutedEventArgs e)
    {
        _serverInput?.Dispose(); _serverInput = null;
        if (_fileReceiver is not null) await _fileReceiver.DisposeAsync();
        _fileReceiver = null;
        await _client.DisconnectAsync();
        await _server.StopAsync();
        StartButton_Click(sender, e);
    }

    private async void SendFileMenu_Click(object sender, RoutedEventArgs e)
    {
        var host = RoleSelection.SelectedIndex == 0 && _server.TryGetClipboardPeer(out var peer) ? peer.Host : RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready ? _settings.ServerHost : null;
        if (!_settings.FileTransferEnabled || _tls is null || host is null) return;
        var picker = new global::Windows.Storage.Pickers.FileOpenPicker(); picker.FileTypeFilter.Add("*"); WinRT.Interop.InitializeWithWindow.Initialize(picker, _window);
        var file = await picker.PickSingleFileAsync(); if (file is null) return;
        try { await QuicFileTransferSender.SendFileAsync(file.Path, host, QuicFileMessage.DefaultPort, _tls); }
        catch { UpdateState(SessionState.Failed); }
    }
    private void ServerConfigurationMenu_Click(object sender, RoutedEventArgs e) => ShowServerConfiguration();
    private void BackToMain_Click(object sender, RoutedEventArgs e) { SaveSettings(); SettingsView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; ServerConfigurationEditor.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(false); }
    private void ServerFileTransferToggle_Toggled(object sender, RoutedEventArgs e) => FileTransferToggle.IsChecked = ConfigServerFileTransferToggle.IsChecked;
    private void ServerConfigurationOk_Click(object sender, RoutedEventArgs e) { SaveSettings(); CloseServerConfiguration(); }
    private void ServerConfigurationCancel_Click(object sender, RoutedEventArgs e) { _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text); CloseServerConfiguration(); }
    private void CloseServerConfiguration() { ServerConfigurationEditor.Visibility = Visibility.Collapsed; MainView.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(false); }
    private string?[][] CloneScreenGrid() => _screenGrid.Select(row => row.ToArray()).ToArray();

    private void ReplaceLocalScreenNameInGrid()
    {
        if (_screenGrid.Length != 3) return;
        var oldName = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        var newName = LocalScreenName.Text.Trim();
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++)
        {
            if (string.Equals(_screenGrid[row][column], oldName, StringComparison.OrdinalIgnoreCase)) _screenGrid[row][column] = newName;
        }
        if (!_screenGrid.SelectMany(row => row).Any(name => string.Equals(name, newName, StringComparison.OrdinalIgnoreCase))) _screenGrid[1][2] = newName;
        BuildScreenGrid();
    }

    private void BuildScreenGrid()
    {
        if (_screenGrid.Length == 3) ScreenGrid.SetScreens(_screenGrid);
    }
    private async Task EditScreenAsync(int row, int column)
    {
        var input = new TextBox { Text = _screenGrid[row][column] ?? "", PlaceholderText = "Screen name" };
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = _screenGrid[row][column] is null ? "New Screen" : "Edit Screen", Content = input, PrimaryButtonText = "OK", CloseButtonText = "Cancel" };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        var name = input.Text.Trim();
        if (name.Length == 0 || name.IndexOfAny(['\r', '\n', '\t', ':']) >= 0 || _screenGrid.SelectMany(items => items).Any(item => !string.Equals(item, _screenGrid[row][column], StringComparison.OrdinalIgnoreCase) && string.Equals(item, name, StringComparison.OrdinalIgnoreCase))) return;
        _screenGrid[row][column] = name; BuildScreenGrid();
    }
    private void MoveScreen(string name, int targetRow, int targetColumn)
    {
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) if (string.Equals(_screenGrid[row][column], name, StringComparison.OrdinalIgnoreCase))
        {
            (_screenGrid[row][column], _screenGrid[targetRow][targetColumn]) = (_screenGrid[targetRow][targetColumn], _screenGrid[row][column]); BuildScreenGrid(); return;
        }
    }
    private void RemoveScreen(string name)
    {
        for (var row = 0; row < 3; row++) for (var column = 0; column < 5; column++) if (string.Equals(_screenGrid[row][column], name, StringComparison.OrdinalIgnoreCase)) _screenGrid[row][column] = null;
        BuildScreenGrid();
    }
    private async void AboutMenu_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "InputLeap", Content = T("Native Windows InputLeap peer"), CloseButtonText = T("Close") };
        if (Application.Current.Resources.TryGetValue("SystemControlAcrylicElementBrush", out var brush) && brush is Microsoft.UI.Xaml.Media.Brush mediaBrush)
        {
            dialog.Background = mediaBrush;
        }
        await dialog.ShowAsync();
    }
    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Application.Current.Exit();

    private void WireSessions()
    {
        _server.StateChanged += _filePaste.HandleSessionState; _client.StateChanged += _filePaste.HandleSessionState;
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _server.ClipboardReceived += ApplyRemoteClipboard; _client.ClipboardReceived += ApplyRemoteClipboard; _client.InputReceived += ApplyRemoteInput;
        _server.FileClipboardReceived += ApplyRemoteFileClipboard; _server.FileClipboardReceivedFrom += (peer, message) => HandleServerFileClipboard(peer, message); _server.FileClipboardPeerDisconnected += _ => _filePaste.CancelAll(); _client.FileClipboardReceived += ApplyRemoteFileClipboard;
    }

    private void ConfigureTlsSessions(bool serverRole)
    {
        var clientName = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        if (!_settings.UseTls) { _tls = null; _server = new ControlServer(); _client = new ControlClient(clientName, screenSize: DesktopSize); WireSessions(); return; }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL");
        var trustedPath = Path.Combine(directory, "Fingerprints", serverRole ? "TrustedClients.txt" : "TrustedServers.txt");
        var requiresPeerAuthentication = !serverRole || _settings.RequireClientCertificate || _settings.FileTransferEnabled;
        var trusted = requiresPeerAuthentication && File.Exists(trustedPath) ? InputLeapFingerprints.Read(trustedPath) : [];
        _tls = ControlTlsConfiguration.FromPem(Path.Combine(directory, "InputLeap.pem"), trusted, requiresPeerAuthentication, requiresPeerAuthentication ? fingerprint => ConfirmTrust(trustedPath, fingerprint) : null);
        _server = new ControlServer(_tls); _client = new ControlClient(clientName, _tls, DesktopSize); WireSessions();
    }

    private static (ushort Width, ushort Height) DesktopSize()
    {
        var bounds = VirtualDesktopBounds.Current;
        var size = bounds.ProtocolSize(VirtualDesktopBounds.CurrentDpi);
        return ((ushort)Math.Clamp(size.Width, 0, ushort.MaxValue), (ushort)Math.Clamp(size.Height, 0, ushort.MaxValue));
    }

    private bool ConfirmTrust(string path, byte[] fingerprint)
    {
        var decision = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!DispatcherQueue.TryEnqueue(async () =>
        {
            try
            {
                var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Trust InputLeap peer?", Content = $"Certificate fingerprint:\n{InputLeapFingerprints.Format(fingerprint)}", PrimaryButtonText = "Trust", CloseButtonText = "Reject", DefaultButton = ContentDialogButton.Close };
                if (await dialog.ShowAsync() == ContentDialogResult.Primary) { InputLeapFingerprints.Trust(path, fingerprint); decision.TrySetResult(true); }
                else decision.TrySetResult(false);
            }
            catch { decision.TrySetResult(false); }
        })) return false;
        return decision.Task.GetAwaiter().GetResult();
    }

    private async void SendFileOfferAsync(IReadOnlyList<string> paths)
    {
        ClearFileClipboardState();
        if (_officialIpc is not null)
        {
            if (!_settings.FileTransferEnabled || paths.Count == 0) return;
            try
            {
                _outgoingFiles = FileClipboardOfferSource.FromPaths(paths);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                return;
            }
            if (_bridge is not null) await _bridge.SendAsync(new("file", FileClipboardMessage.FromOffer(_outgoingFiles.Offer).Encode())); return;
        }
        if (!_settings.FileTransferEnabled || paths.Count == 0 || !TryGetClipboardTarget(out var peerName, out var minor)) return;
        try
        {
            var fallbackText = string.Join(Environment.NewLine, paths);
            if (minor < ControlWire.FileClipboardMinor) { await SendClipboardSnapshotAsync(new ClipboardSnapshot(fallbackText), peerName, minor); return; }
            try
            {
                _outgoingFiles = FileClipboardOfferSource.FromPaths(paths);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                await SendClipboardSnapshotAsync(new ClipboardSnapshot(fallbackText), peerName, minor);
                return;
            }
            var message = FileClipboardMessage.FromOffer(_outgoingFiles.Offer);
            if (minor >= ControlWire.AtomicClipboardMinor)
                await SendClipboardSnapshotAsync(new ClipboardSnapshot(fallbackText, _outgoingFiles.Offer), peerName, minor);
            else if (peerName is null) await _client.SendFileClipboardAsync(message);
            else await _server.SendFileClipboardToClientAsync(peerName, message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void HandleServerFileClipboard(ControlPeer peer, FileClipboardMessage message)
    {
        if (message.Type == "request" && message.Request is { } request) SendRequestedFilesAsync(request, peer.Host, peer.Name);
    }

    private async void SendRequestedFilesAsync(FileClipboardRequest request, string host, string? peerName)
    {
        if (_outgoingFiles is null || _tls is null) return;
        try
        {
            var failed = await new OutgoingFileTransferService(_outgoingFiles, new OutgoingFileTransferCache(Path.Combine(TransferCache, "outgoing")), _tls).SendRequestedAsync(request, host);
            foreach (var itemId in failed)
            {
                var cancel = FileClipboardMessage.FromCancel(new FileClipboardRequest(request.OfferId, [itemId]));
                if (_officialIpc is not null)
                {
                    if (_bridge is not null) await _bridge.SendAsync(new("file", cancel.Encode()));
                }
                else if (peerName is null) await _client.SendFileClipboardAsync(cancel); else await _server.SendFileClipboardToClientAsync(peerName, cancel);
            }
        }
        catch (InvalidDataException) { }
        catch { DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed)); }
    }

    private async Task StartFileReceiverAsync()
    {
        if (!_settings.FileTransferEnabled || _tls is null || _fileReceiver is not null) return;
        _fileReceiver = new QuicFileTransferReceiver(TransferDestination, _tls, CompleteIncomingFile, delayedCacheDirectory: Path.Combine(TransferCache, "incoming"), failed: FtLog);
        await _fileReceiver.StartAsync(QuicFileMessage.DefaultPort);
    }

    // Records file transfer failures in the existing diagnostic log.
    private static void FtLog(Exception error)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "debug.log");
            File.AppendAllText(path, $"[{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff}] File transfer receiver failed: {error}\r\n");
        }
        catch { }
    }

    private void CompleteIncomingFile(Guid? transferId, string path)
    {
        if (transferId is not { } itemId || _filePaste.Item(itemId) is not { } item) return;
        try { _filePaste.Complete(itemId, new IncomingFileTransferService(Path.Combine(TransferCache, "expanded")).Complete(item, path)); }
        catch { _filePaste.Fail(itemId); DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed)); }
    }

    private void ClearFileClipboardState()
    {
        _outgoingFiles = null; _filePaste.CancelAll(); _fileDropClipboard?.Dispose(); _fileDropClipboard = null;
    }

    public event Action<string>? LanguageChanged;
    public string SelectedLanguage => _settings.Language;

    private string T(string key) => UiStrings.Get(_settings.Language, key);

    private void ApplyLanguage()
    {
        LanguageChanged?.Invoke(_settings.Language);

        ServerEnabled.Content = T("Server (share this computer's mouse and keyboard)"); ClientEnabled.Content = T("Client (use another computer's mouse and keyboard)"); ScreenNameLabel.Text = T("Screen name:"); ServerHostLabel.Text = T("Server IP:"); ConfigureServerButton.Content = T("Configure Server...");
        ConfigClipboardToggle.Content = T("Enable clipboard sharing"); FileTransferToggle.Content = T("Enable file transfers"); TlsToggle.Content = T("Enable SSL");
        StartButton.Content = T("Start"); StopButton.Content = T("Stop"); ReloadButton.Content = T("Reload"); UpdateState(RoleSelection.SelectedIndex == 0 ? _server.State : _client.State);

        // Settings View
        SettingsGeneralLabel.Text = T("General");
        LanguageLabel.Text = T("Language:");
        SettingsScreenNameLabel.Text = T("Screen name:");
        MinimizeToTrayToggle.Content = T("Minimize to System Tray");
        HideOnStartupToggle.Content = T("Hide on startup");
        AutoStartToggle.Content = T("Start InputLeap when Windows starts (without sign-in)");
        UacControlToggle.Content = T("Keep connection through UAC secure desktop");
        ShowTrayIconToggle.Content = T("Show Tray Icon upon App Start");
        SettingsNetworkingLabel.Text = T("Networking");
        SettingsPortLabel.Text = T("Port:");
        SettingsAddressLabel.Text = T("Address:");
        RequireClientCertificateToggle.Content = T("Require client certificate");
        SettingsFileTransferLabel.Text = T("File Transfer");
        SettingsReceivedFilesLabel.Text = T("Received files:");
        BrowseTransferDirectoryButton.Content = T("Browse...");
        SettingsLoggingLabel.Text = T("Logging");
        SettingsLogLevelLabel.Text = T("Logging level:");
        LogToFileToggle.Content = T("Log to file:");
        BrowseLogFileButton.Content = T("Browse...");
        SettingsOkButton.Content = T("OK");
        SettingsCancelButton.Content = T("Cancel");

        // Expander
        SslFingerprintLabel.Text = T("SSL Fingerprint:");
        Sha256Label.Text = T("SHA256:");
        Sha256WarningLabel.Text = T("SHA1 is deprecated; use SHA256 when comparing peers.");
        if (SslFingerprintSummary.Text == "Unavailable" || SslFingerprintSummary.Text == "不可用")
        {
            SslFingerprintSummary.Text = T("Unavailable");
        }
    }

    public void ShowSettings() { SaveSettings(); MainView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Visible; }
    public void ShowServerConfiguration() { SaveSettings(); _screenGrid = _settings.GetServerScreenGrid(LocalScreenName.Text); BuildScreenGrid(); MainView.Visibility = Visibility.Collapsed; SettingsView.Visibility = Visibility.Collapsed; ServerConfigurationView.Visibility = Visibility.Collapsed; ServerConfigurationEditor.Visibility = Visibility.Visible; ServerConfigurationVisibilityChanged?.Invoke(true); }
    public void Start() => StartButton_Click(this, new RoutedEventArgs());
    public void Stop() => StopButton_Click(this, new RoutedEventArgs());

    public void ShowLog()
    {
        try
        {
            var logPath = _settings.LogToFile && !string.IsNullOrWhiteSpace(_settings.LogFile)
                ? _settings.LogFile
                : System.IO.Path.Combine(System.Environment.GetFolderPath(System.Environment.SpecialFolder.LocalApplicationData), "InputLeap", "debug.log");

            var dir = System.IO.Path.GetDirectoryName(logPath);
            if (!string.IsNullOrEmpty(dir))
            {
                System.IO.Directory.CreateDirectory(dir);
            }

            if (!System.IO.File.Exists(logPath))
            {
                System.IO.File.WriteAllText(logPath, $"=== InputLeap Log Session Start: {System.DateTime.Now:yyyy-MM-dd HH:mm:ss} ===\r\n");
            }

            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = logPath,
                UseShellExecute = true
            });
        }
        catch (System.Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Failed to show log: {ex.Message}");
        }
    }

    private void UpdateState(SessionState state)
    {
        if (!DispatcherQueue.HasThreadAccess) { DispatcherQueue.TryEnqueue(() => UpdateState(state)); return; }
        if (state is SessionState.Disconnected or SessionState.Connecting or SessionState.Failed) { try { _remoteInput.ReleaseModifiers(); } catch { } ClearFileClipboardState(); }
        SessionStateChanged?.Invoke(state);
        StatusTitle.Text = T(state.ToString());
        StatusMessage.Text = state switch
        {
            SessionState.Connecting when RoleSelection.SelectedIndex == 0 => string.Format(T("Listening for InputLeap clients on port {0}."), _settings.Port),
            SessionState.Connecting => T("Connecting to the InputLeap server."),
            SessionState.Handshaking => T("Negotiating InputLeap control channel."),
            SessionState.Ready => T("InputLeap control channel is ready."),
            SessionState.Failed => T("InputLeap could not start or connect."),
            _ => T("InputLeap is not running."),
        };
        StartButton.Visibility = state is SessionState.Disconnected or SessionState.Failed ? Visibility.Visible : Visibility.Collapsed;
        StopButton.Visibility = state is SessionState.Disconnected or SessionState.Failed ? Visibility.Collapsed : Visibility.Visible;
    }
}
