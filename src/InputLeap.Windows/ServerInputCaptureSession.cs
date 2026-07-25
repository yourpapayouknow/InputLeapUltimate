using System.Threading.Channels;
using InputLeap.Core;
using InputLeap.Protocol;

namespace InputLeap.Windows;

/// <summary>Forwards captured local input after the server's screen router selects a remote screen.</summary>
public sealed class ServerInputCaptureSession : IDisposable
{
    private readonly ControlServer _server;
    private readonly WindowsInputCapture _capture = new();
    private readonly CapturedInputMessageMapper _mapper = new();
    private readonly Channel<Message> _messages = Channel.CreateUnbounded<Message>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = false });
    private readonly CancellationTokenSource _cancel = new();
    private Task? _sender;

    public ServerInputCaptureSession(ControlServer server)
    {
        _server = server;
        _capture.SuppressKey = QueueKey;
        _capture.SuppressMouse = QueueMouse;
    }

    public void Start()
    {
        if (_sender is not null) return;
        _sender = SendAsync();
        _capture.Start();
    }

    private bool QueueKey(ushort virtualKey, bool down) => Queue(_mapper.Key(virtualKey, down));
    private bool QueueMouse(MouseInputEvent input) => Queue(_mapper.Mouse(input));

    private bool Queue(Message? message)
    {
        if (!_server.IsInputRemote) return false;
        if (message is not null) _messages.Writer.TryWrite(message);
        return true;
    }

    private async Task SendAsync()
    {
        try
        {
            await foreach (var message in _messages.Reader.ReadAllAsync(_cancel.Token)) await _server.SendToActiveClientAsync(message, _cancel.Token);
        }
        catch (OperationCanceledException) { }
    }

    public void Dispose()
    {
        _capture.Dispose();
        _messages.Writer.TryComplete();
        _cancel.Cancel();
        try { _sender?.GetAwaiter().GetResult(); } catch (OperationCanceledException) { }
        _cancel.Dispose();
    }
}
