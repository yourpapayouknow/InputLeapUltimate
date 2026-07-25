using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    public event Action<SessionState>? SessionStateChanged;
    private ControlServer _server = new();
    private ControlClient _client = new(Environment.MachineName);
    private readonly RemoteInputApplier _remoteInput = new(new WindowsInputInjector());
    private readonly LazyFilePasteCoordinator _filePaste = new();
    private readonly InputLeapSettingsStore _settingsStore = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json"));
    private InputLeapSettings _settings = new();
    private NativeClipboardListener? _clipboard;
    private DelayedFileDropClipboard? _fileDropClipboard;
    private ServerInputCaptureSession? _serverInput;
    private ControlTlsConfiguration? _tls;
    private QuicFileTransferReceiver? _fileReceiver;
    private FileClipboardOfferSource? _outgoingFiles;
    private readonly Dictionary<Guid, FileClipboardItem> _incomingFiles = [];
    private readonly string _transferCache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "Transfers");
    private uint _clipboardSequence;
    private bool _loadingSettings;

    public MainPage()
    {
        InitializeComponent();
        try { _settings = _settingsStore.Load(); } catch { }
        _loadingSettings = true;
        RoleSelection.SelectedIndex = _settings.Role == InputLeapRole.Server ? 0 : 1; ServerHost.Text = _settings.ServerHost; PortBox.Value = _settings.Port;
        ClipboardToggle.IsOn = _settings.ClipboardSharingEnabled; FileTransferToggle.IsOn = _settings.FileTransferEnabled; TlsToggle.IsOn = _settings.UseTls; FileTransferToggle.IsEnabled = _settings.UseTls; _loadingSettings = false;
        LocalScreenName.Text = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        LeftScreenName.Text = _settings.LeftScreenName; RightScreenName.Text = _settings.RightScreenName; UpScreenName.Text = _settings.UpScreenName; DownScreenName.Text = _settings.DownScreenName;
        WireSessions();
    }

    public void AttachClipboardListener(nint window) { _clipboard = new NativeClipboardListener(window); _clipboard.TextChanged += SendClipboardAsync; _clipboard.FilesChanged += SendFileOfferAsync; _clipboard.Attach(); }
    public void DetachClipboardListener() { _clipboard?.Dispose(); _fileDropClipboard?.Dispose(); _fileReceiver?.DisposeAsync().AsTask().GetAwaiter().GetResult(); _fileReceiver = null; _serverInput?.Dispose(); _serverInput = null; _filePaste.CancelAll(); }

    private void SettingsChanged(object sender, RoutedEventArgs args) => SaveSettings();

    private void SaveSettings()
    {
        if (_loadingSettings || PortBox is null) return;
        var port = (int)PortBox.Value;
        if (port is < 1 or > 65535) return;
        var useTls = TlsToggle.IsOn; FileTransferToggle.IsEnabled = useTls; if (!useTls) FileTransferToggle.IsOn = false;
        _settings = new InputLeapSettings(Role: RoleSelection.SelectedIndex == 0 ? InputLeapRole.Server : InputLeapRole.Client, ServerHost: ServerHost.Text.Trim(), Port: port, ClipboardSharingEnabled: ClipboardToggle.IsOn, FileTransferEnabled: FileTransferToggle.IsOn, Language: _settings.Language, UseTls: useTls, LocalScreenName: LocalScreenName.Text.Trim(), LeftScreenName: LeftScreenName.Text.Trim(), RightScreenName: RightScreenName.Text.Trim(), UpScreenName: UpScreenName.Text.Trim(), DownScreenName: DownScreenName.Text.Trim());
        try { _settingsStore.Save(_settings); } catch { UpdateState(SessionState.Failed); }
    }

    private async void SendClipboardAsync(string text)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        var message = ControlMessages.Clipboard(0, unchecked(++_clipboardSequence), 0, TextClipboardCodec.Encode(text));
        try
        {
            if (RoleSelection.SelectedIndex == 0 && _server.State is SessionState.Connecting or SessionState.Handshaking or SessionState.Ready) await _server.BroadcastAsync(message);
            else if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready) await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void ApplyRemoteClipboard(Message message)
    {
        if (!_settings.ClipboardSharingEnabled) return;
        var text = ControlMessages.TryReadClipboard(message, out var data) ? TextClipboardCodec.Decode(data) : null;
        if (text is not null) DispatcherQueue.TryEnqueue(() => _clipboard?.TrySetRemoteText(text));
    }

    private void ApplyRemoteInput(Message message)
    {
        if (!_remoteInput.Apply(message)) DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed));
    }

    private void ApplyRemoteFileClipboard(Message message)
    {
        if (!_settings.FileTransferEnabled || !ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) || fileClipboard is null) return;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (fileClipboard.Type == "offer" && fileClipboard.Offer is { } offer)
            {
                foreach (var item in offer.Items) _incomingFiles[item.Id] = item;
                _filePaste.Install(offer, SendFileRequest); _fileDropClipboard?.Dispose();
                _fileDropClipboard = new DelayedFileDropClipboard(async () =>
                {
                    var paths = await Task.WhenAll(offer.Items.Select(item => _filePaste.ResolveAsync(item.Id)));
                    return paths.Where(path => path is not null).Cast<string>().ToArray();
                });
                try { _clipboard?.SuppressNextFileChange(); _fileDropClipboard.Publish(); } catch { UpdateState(SessionState.Failed); }
            }
            else if (fileClipboard.Type == "request" && fileClipboard.Request is { } fileRequest && RoleSelection.SelectedIndex == 1) SendRequestedFilesAsync(fileRequest, _settings.ServerHost);
            else if (fileClipboard.Type == "cancel" && fileClipboard.Request is { } request) _filePaste.Cancel(request);
        });
    }

    private async void SendFileRequest(FileClipboardRequest request)
    {
        var message = ControlMessages.FileClipboard(FileClipboardMessage.FromRequest(request).Encode());
        try
        {
            if (RoleSelection.SelectedIndex == 0) await _server.BroadcastAsync(message);
            else await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        SaveSettings();
        try
        {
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

    private async void StopButton_Click(object sender, RoutedEventArgs e) { _serverInput?.Dispose(); _serverInput = null; if (_fileReceiver is not null) await _fileReceiver.DisposeAsync(); _fileReceiver = null; await _client.DisconnectAsync(); await _server.StopAsync(); }

    private void StartMenu_Click(object sender, RoutedEventArgs e) => StartButton_Click(sender, e);
    private void StopMenu_Click(object sender, RoutedEventArgs e) => StopButton_Click(sender, e);
    private void SaveMenu_Click(object sender, RoutedEventArgs e) => SaveSettings();
    private void ServerConfigurationMenu_Click(object sender, RoutedEventArgs e) { ServerConfigurationExpander.IsExpanded = true; LocalScreenName.Focus(FocusState.Programmatic); }
    private async void AboutMenu_Click(object sender, RoutedEventArgs e) => await new ContentDialog { XamlRoot = XamlRoot, Title = "InputLeap", Content = "Native Windows InputLeap peer", CloseButtonText = "Close" }.ShowAsync();
    private void ExitMenu_Click(object sender, RoutedEventArgs e) => Application.Current.Exit();

    private void WireSessions()
    {
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _server.ClipboardReceived += ApplyRemoteClipboard; _client.ClipboardReceived += ApplyRemoteClipboard; _client.InputReceived += ApplyRemoteInput;
        _server.FileClipboardReceived += ApplyRemoteFileClipboard; _server.FileClipboardReceivedFrom += (peer, message) => HandleServerFileClipboard(peer, message); _client.FileClipboardReceived += ApplyRemoteFileClipboard;
    }

    private void ConfigureTlsSessions(bool serverRole)
    {
        var clientName = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        if (!_settings.UseTls) { _tls = null; _server = new ControlServer(); _client = new ControlClient(clientName); WireSessions(); return; }
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL");
        var trustedPath = Path.Combine(directory, "Fingerprints", serverRole ? "TrustedClients.txt" : "TrustedServers.txt");
        var trusted = File.Exists(trustedPath) ? InputLeapFingerprints.Read(trustedPath) : [];
        _tls = ControlTlsConfiguration.FromPem(Path.Combine(directory, "InputLeap.pem"), trusted, true, fingerprint => ConfirmTrust(trustedPath, fingerprint));
        _server = new ControlServer(_tls); _client = new ControlClient(clientName, _tls); WireSessions();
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
        if (!_settings.FileTransferEnabled) return;
        try
        {
            _outgoingFiles = FileClipboardOfferSource.FromPaths(paths);
            var message = ControlMessages.FileClipboard(FileClipboardMessage.FromOffer(_outgoingFiles.Offer).Encode());
            if (RoleSelection.SelectedIndex == 0 && _server.State is SessionState.Connecting or SessionState.Handshaking or SessionState.Ready) await _server.BroadcastAsync(message);
            else if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready) await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void HandleServerFileClipboard(ControlPeer peer, Message message)
    {
        if (ControlMessages.TryDecodeFileClipboard(message, out var fileClipboard) && fileClipboard?.Type == "request" && fileClipboard.Request is { } request) SendRequestedFilesAsync(request, peer.Host);
    }

    private async void SendRequestedFilesAsync(FileClipboardRequest request, string host)
    {
        if (_outgoingFiles is null || _tls is null) return;
        try { await new OutgoingFileTransferService(_outgoingFiles, new OutgoingFileTransferCache(Path.Combine(_transferCache, "outgoing")), _tls).SendRequestedAsync(request, host); }
        catch (InvalidDataException) { }
        catch { UpdateState(SessionState.Failed); }
    }

    private async Task StartFileReceiverAsync()
    {
        if (!_settings.FileTransferEnabled || _tls is null || _fileReceiver is not null) return;
        _fileReceiver = new QuicFileTransferReceiver(Path.Combine(_transferCache, "incoming"), _tls, CompleteIncomingFile);
        await _fileReceiver.StartAsync(24801);
    }

    private void CompleteIncomingFile(Guid? transferId, string path)
    {
        if (transferId is not { } itemId || !_incomingFiles.Remove(itemId, out var item)) return;
        try { _filePaste.Complete(itemId, new IncomingFileTransferService(Path.Combine(_transferCache, "expanded")).Complete(item, path)); }
        catch { _filePaste.CancelAll(); DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed)); }
    }

    private void UpdateState(SessionState state)
    {
        SessionStateChanged?.Invoke(state);
        StatusBar.Title = state.ToString();
        StatusBar.Message = state switch
        {
            SessionState.Connecting when RoleSelection.SelectedIndex == 0 => $"Listening for InputLeap clients on port {_settings.Port}.",
            SessionState.Connecting => "Connecting to the InputLeap server.",
            SessionState.Handshaking => "Negotiating InputLeap control channel.",
            SessionState.Ready => "InputLeap control channel is ready.",
            SessionState.Failed => "InputLeap could not start or connect.",
            _ => "InputLeap is not running.",
        };
        StatusBar.Severity = state is SessionState.Ready ? InfoBarSeverity.Success : state is SessionState.Failed ? InfoBarSeverity.Error : InfoBarSeverity.Informational;
        StartButton.IsEnabled = state is SessionState.Disconnected or SessionState.Failed;
    }
}
