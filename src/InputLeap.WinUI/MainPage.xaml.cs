using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    private ControlServer _server = new();
    private ControlClient _client = new(Environment.MachineName);
    private readonly RemoteInputApplier _remoteInput = new(new WindowsInputInjector());
    private readonly LazyFilePasteCoordinator _filePaste = new();
    private readonly InputLeapSettingsStore _settingsStore = new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "settings.json"));
    private InputLeapSettings _settings = new();
    private NativeClipboardListener? _clipboard;
    private DelayedFileDropClipboard? _fileDropClipboard;
    private ServerInputCaptureSession? _serverInput;
    private uint _clipboardSequence;
    private bool _loadingSettings;

    public MainPage()
    {
        InitializeComponent();
        try { _settings = _settingsStore.Load(); } catch { }
        _loadingSettings = true;
        RoleSelection.SelectedIndex = _settings.Role == InputLeapRole.Server ? 0 : 1; ServerHost.Text = _settings.ServerHost; PortBox.Value = _settings.Port;
        ClipboardToggle.IsOn = _settings.ClipboardSharingEnabled; FileTransferToggle.IsOn = _settings.FileTransferEnabled; _loadingSettings = false;
        LocalScreenName.Text = string.IsNullOrWhiteSpace(_settings.LocalScreenName) ? Environment.MachineName : _settings.LocalScreenName;
        LeftScreenName.Text = _settings.LeftScreenName; RightScreenName.Text = _settings.RightScreenName; UpScreenName.Text = _settings.UpScreenName; DownScreenName.Text = _settings.DownScreenName;
        WireSessions();
    }

    public void AttachClipboardListener(nint window) { _clipboard = new NativeClipboardListener(window); _clipboard.TextChanged += SendClipboardAsync; _clipboard.Attach(); }
    public void DetachClipboardListener() { _clipboard?.Dispose(); _fileDropClipboard?.Dispose(); _serverInput?.Dispose(); _serverInput = null; _filePaste.CancelAll(); }

    private void SettingsChanged(object sender, RoutedEventArgs args) => SaveSettings();

    private void SaveSettings()
    {
        if (_loadingSettings || PortBox is null) return;
        var port = (int)PortBox.Value;
        if (port is < 1 or > 65535) return;
        _settings = new InputLeapSettings(RoleSelection.SelectedIndex == 0 ? InputLeapRole.Server : InputLeapRole.Client, ServerHost.Text.Trim(), port, ClipboardToggle.IsOn, FileTransferToggle.IsOn, _settings.Language, LocalScreenName.Text.Trim(), LeftScreenName.Text.Trim(), RightScreenName.Text.Trim(), UpScreenName.Text.Trim(), DownScreenName.Text.Trim());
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
                _filePaste.Install(offer, SendFileRequest); _fileDropClipboard?.Dispose();
                _fileDropClipboard = new DelayedFileDropClipboard(async () =>
                {
                    var paths = await Task.WhenAll(offer.Items.Select(item => _filePaste.ResolveAsync(item.Id)));
                    return paths.Where(path => path is not null).Cast<string>().ToArray();
                });
                try { _fileDropClipboard.Publish(); } catch { UpdateState(SessionState.Failed); }
            }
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
            }
            else { ConfigureTlsSessions(false); await _client.ConnectAsync(_settings.ServerHost, _settings.Port); }
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e) { _serverInput?.Dispose(); _serverInput = null; await _client.DisconnectAsync(); await _server.StopAsync(); }

    private void WireSessions()
    {
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _server.ClipboardReceived += ApplyRemoteClipboard; _client.ClipboardReceived += ApplyRemoteClipboard; _client.InputReceived += ApplyRemoteInput;
        _server.FileClipboardReceived += ApplyRemoteFileClipboard; _client.FileClipboardReceived += ApplyRemoteFileClipboard;
    }

    private void ConfigureTlsSessions(bool serverRole)
    {
        var directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "InputLeap", "SSL");
        var trustedPath = Path.Combine(directory, "Fingerprints", serverRole ? "TrustedClients.txt" : "TrustedServers.txt");
        var trusted = File.Exists(trustedPath) ? InputLeapFingerprints.Read(trustedPath) : [];
        var tls = ControlTlsConfiguration.FromPem(Path.Combine(directory, "InputLeap.pem"), trusted, true, fingerprint => ConfirmTrust(trustedPath, fingerprint));
        _server = new ControlServer(tls); _client = new ControlClient(Environment.MachineName, tls); WireSessions();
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

    private void UpdateState(SessionState state)
    {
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
