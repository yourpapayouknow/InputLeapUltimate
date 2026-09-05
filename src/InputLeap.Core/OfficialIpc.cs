using System.Buffers.Binary;
using System.Net.Sockets;
using System.Text;

namespace InputLeap.Core;

// Uses the Input Leap IPC wire format on a private localhost service port.
public static class OfficialIpc
{
    public const int Port = 24803;
    public static async Task SendHelloAsync(NetworkStream stream, CancellationToken token = default)
        => await stream.WriteAsync("IHEL\x01"u8.ToArray(), token);

    public static async Task SendCommandAsync(NetworkStream stream, string command, bool elevate, CancellationToken token = default)
    {
        var payload = Encoding.UTF8.GetBytes(command);
        var header = new byte[8];
        Encoding.ASCII.GetBytes("ICMD").CopyTo(header, 0);
        BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(4, 4), payload.Length);
        await stream.WriteAsync(header, token);
        await stream.WriteAsync(payload, token);
        await stream.WriteAsync(new[] { elevate ? (byte)1 : (byte)0 }, token);
    }

    public static Task SendShutdownAsync(NetworkStream stream, CancellationToken token = default)
        => stream.WriteAsync("ISDN"u8.ToArray(), token).AsTask();

    public static async Task ReceiveAsync(NetworkStream stream, Func<string, bool, Task> command, Func<Task> shutdown, CancellationToken token = default)
    {
        var code = new byte[4];
        await ReadExactly(stream, code, token);
        if (Encoding.ASCII.GetString(code) != "IHEL") throw new InvalidDataException("Invalid Input Leap IPC hello.");
        var type = new byte[1]; await ReadExactly(stream, type, token);
        while (!token.IsCancellationRequested)
        {
            await ReadExactly(stream, code, token);
            var name = Encoding.ASCII.GetString(code);
            if (name == "ISDN") { await shutdown(); return; }
            if (name != "ICMD") throw new InvalidDataException($"Unknown Input Leap IPC message: {name}");
            var header = new byte[4]; await ReadExactly(stream, header, token);
            var length = BinaryPrimitives.ReadInt32BigEndian(header);
            if (length < 0 || length > 1_048_576) throw new InvalidDataException("Invalid Input Leap IPC command length.");
            var payload = new byte[length]; await ReadExactly(stream, payload, token);
            var elevate = new byte[1]; await ReadExactly(stream, elevate, token);
            await command(Encoding.UTF8.GetString(payload), elevate[0] != 0);
        }
    }

    private static async Task ReadExactly(NetworkStream stream, byte[] buffer, CancellationToken token)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(offset), token);
            if (count == 0) throw new EndOfStreamException();
            offset += count;
        }
    }
}
