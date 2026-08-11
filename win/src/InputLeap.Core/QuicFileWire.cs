using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;

namespace InputLeap.Core;

public sealed record QuicFileManifest(string FileName, string RelativePath, ulong FileSize, string Sha256, Guid? TransferId = null)
{
    public QuicFileManifest Validate()
    {
        if (string.IsNullOrWhiteSpace(FileName) || string.IsNullOrWhiteSpace(RelativePath) || Path.IsPathRooted(RelativePath) || RelativePath.Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar]).Any(part => part is "." or "..") || Sha256.Length != 64) throw new InvalidDataException("Invalid file manifest.");
        return this;
    }
}

public sealed record QuicFileMessage(string Type, IReadOnlyList<QuicFileManifest>? Manifest = null, ulong Offset = 0, byte[]? Data = null, string? Sha256 = null, string? Reason = null)
{
    public const int DefaultPort = 24801;
    public const string ApplicationProtocol = "inputleap-file";
    public const int MaximumMessageSize = 1024 * 1024;
    public const int ChunkSize = 64 * 1024;
    public const ulong MaximumFileSize = 10UL * 1024 * 1024 * 1024;
    public static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(30);
    public static QuicFileMessage Offer(IReadOnlyList<QuicFileManifest> manifest) => new("offer", Manifest: manifest);
    public static QuicFileMessage Accept() => new("accept");
    public static QuicFileMessage Reject(string reason) => new("reject", Reason: reason);
    public static QuicFileMessage Chunk(ulong offset, byte[] data) => new("chunk", Offset: offset, Data: data);
    public static QuicFileMessage Complete(string sha256) => new("complete", Sha256: sha256);
    public static QuicFileMessage Cancel() => new("cancel");
}

public static class QuicFileWire
{
    public static byte[] Encode(QuicFileMessage message)
    {
        using var stream = new MemoryStream(); using var json = new Utf8JsonWriter(stream);
        json.WriteStartObject(); json.WritePropertyName(message.Type); json.WriteStartObject();
        switch (message.Type)
        {
            case "offer":
                if (message.Manifest is not { Count: > 0 }) throw new InvalidDataException("Missing offer manifest.");
                json.WritePropertyName("manifest"); json.WriteStartArray(); foreach (var item in message.Manifest) WriteManifest(json, item.Validate()); json.WriteEndArray(); break;
            case "reject": if (string.IsNullOrEmpty(message.Reason)) throw new InvalidDataException("Missing rejection reason."); json.WriteString("reason", message.Reason); break;
            case "chunk": if (message.Data is null || message.Data.Length > QuicFileMessage.ChunkSize) throw new InvalidDataException("Invalid chunk."); json.WriteBase64String("data", message.Data); json.WriteNumber("offset", message.Offset); break;
            case "complete": if (message.Sha256?.Length != 64) throw new InvalidDataException("Invalid checksum."); json.WriteString("sha256", message.Sha256); break;
            case "accept" or "cancel": break;
            default: throw new InvalidDataException("Unknown QUIC message.");
        }
        json.WriteEndObject(); json.WriteEndObject(); json.Flush();
        if (stream.Length > QuicFileMessage.MaximumMessageSize) throw new InvalidDataException("QUIC message too large.");
        return stream.ToArray();
    }

    public static QuicFileMessage Decode(byte[] payload)
    {
        if (payload.Length is 0 or > QuicFileMessage.MaximumMessageSize) throw new InvalidDataException("Invalid QUIC message length.");
        using var document = JsonDocument.Parse(payload); var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object || root.EnumerateObject().Count() != 1) throw new InvalidDataException("Invalid QUIC message.");
        var property = root.EnumerateObject().Single(); var body = property.Value;
        return property.Name switch
        {
            "offer" => QuicFileMessage.Offer(body.GetProperty("manifest").EnumerateArray().Select(ReadManifest).ToArray()),
            "accept" when body.ValueKind == JsonValueKind.Object => QuicFileMessage.Accept(),
            "reject" => QuicFileMessage.Reject(body.GetProperty("reason").GetString() ?? throw new InvalidDataException()),
            "chunk" => QuicFileMessage.Chunk(body.GetProperty("offset").GetUInt64(), body.GetProperty("data").GetBytesFromBase64()),
            "complete" => QuicFileMessage.Complete(body.GetProperty("sha256").GetString() ?? throw new InvalidDataException()),
            "cancel" when body.ValueKind == JsonValueKind.Object => QuicFileMessage.Cancel(),
            _ => throw new InvalidDataException("Unknown QUIC message."),
        };
    }

    public static byte[] Frame(QuicFileMessage message)
    {
        var payload = Encode(message); var frame = new byte[payload.Length + 4]; BinaryPrimitives.WriteUInt32BigEndian(frame, (uint)payload.Length); payload.CopyTo(frame, 4); return frame;
    }

    public static ulong? NextReceivedSize(ulong offset, int dataLength, ulong receivedSize, ulong fileSize)
        => receivedSize <= fileSize && offset == receivedSize && dataLength <= QuicFileMessage.ChunkSize && (ulong)dataLength <= fileSize - receivedSize ? receivedSize + (ulong)dataLength : null;

    public static Task<string> Sha256HexAsync(string path, CancellationToken token = default) => Task.Run(async () =>
    {
        await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1024 * 1024, FileOptions.Asynchronous | FileOptions.SequentialScan);
        return Convert.ToHexStringLower(await SHA256.HashDataAsync(file, token));
    }, token);

    private static void WriteManifest(Utf8JsonWriter json, QuicFileManifest item)
    {
        json.WriteStartObject(); json.WriteString("fileName", item.FileName); json.WriteString("relativePath", item.RelativePath); json.WriteNumber("fileSize", item.FileSize); json.WriteString("sha256", item.Sha256); if (item.TransferId is { } id) json.WriteString("transferID", id); json.WriteEndObject();
    }

    private static QuicFileManifest ReadManifest(JsonElement element)
        => new QuicFileManifest(element.GetProperty("fileName").GetString() ?? throw new InvalidDataException(), element.GetProperty("relativePath").GetString() ?? throw new InvalidDataException(), element.GetProperty("fileSize").GetUInt64(), element.GetProperty("sha256").GetString() ?? throw new InvalidDataException(), element.TryGetProperty("transferID", out var id) ? id.GetGuid() : null).Validate();
}
