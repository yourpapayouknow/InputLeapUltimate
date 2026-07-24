using InputLeap.Core;
using InputLeap.Protocol;
using InputLeap.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace InputLeap.WinUI;

public sealed partial class MainPage : Page
{
    private readonly ControlServer _server = new();
    private readonly ControlClient _client = new(Environment.MachineName);
    private readonly RemoteInputApplier _remoteInput = new(new WindowsInputInjector());
    private NativeClipboardListener? _clipboard;
    private uint _clipboardSequence;

    public MainPage()
    {
        InitializeComponent();
        _server.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _client.StateChanged += state => DispatcherQueue.TryEnqueue(() => UpdateState(state));
        _server.ClipboardReceived += ApplyRemoteClipboard;
        _client.ClipboardReceived += ApplyRemoteClipboard;
        _client.InputReceived += ApplyRemoteInput;
    }

    public void AttachClipboardListener(nint window)
    {
        _clipboard = new NativeClipboardListener(window);
        _clipboard.TextChanged += SendClipboardAsync;
        _clipboard.Attach();
    }

    public void DetachClipboardListener() => _clipboard?.Dispose();

    private async void SendClipboardAsync(string text)
    {
        var message = ControlMessages.Clipboard(0, unchecked(++_clipboardSequence), 0, TextClipboardCodec.Encode(text));
        try
        {
            if (RoleSelection.SelectedIndex == 0 && _server.State is SessionState.Connecting or SessionState.Handshaking or SessionState.Ready)
                await _server.BroadcastAsync(message);
            else if (RoleSelection.SelectedIndex == 1 && _client.State == SessionState.Ready)
                await _client.SendAsync(message);
        }
        catch { UpdateState(SessionState.Failed); }
    }

    private void ApplyRemoteClipboard(Message message)
    {
        var text = ControlMessages.TryReadClipboard(message, out var data) ? TextClipboardCodec.Decode(data) : null;
        if (text is not null) DispatcherQueue.TryEnqueue(() => _clipboard?.TrySetRemoteText(text));
    }

    private void ApplyRemoteInput(Message message)
    {
        if (!_remoteInput.Apply(message)) DispatcherQueue.TryEnqueue(() => UpdateState(SessionState.Failed));
    }

    private async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        if (RoleSelection.SelectedIndex == 0) await _server.StartAsync(24800);
        else await _client.ConnectAsync(ServerHost.Text.Trim(), 24800);
    }

    private async void StopButton_Click(object sender, RoutedEventArgs e) { await _client.DisconnectAsync(); await _server.StopAsync(); }

    private void UpdateState(SessionState state)
    {
        StatusBar.Title = state.ToString();
        StatusBar.Message = state switch
        {
            SessionState.Connecting when RoleSelection.SelectedIndex == 0 => "Listening for InputLeap clients on port 24800.",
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
