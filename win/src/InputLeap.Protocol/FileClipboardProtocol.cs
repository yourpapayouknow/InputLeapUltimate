using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace InputLeap.Protocol;

public enum FileClipboardError { InvalidVersion, InvalidMessage, InvalidIdentifier, InvalidItemName, TooManyItems }
public sealed class FileClipboardException(FileClipboardError error) : Exception(error.ToString()) { public FileClipboardError Error { get; } = error; }
public enum FileClipboardItemKind { File, Directory }
public enum FileClipboardArchiveFormat { Zip }

public sealed record FileClipboardItem
{
    public FileClipboardItem(Guid id, string name, FileClipboardItemKind kind, ulong size, long? modifiedAtMilliseconds = null, FileClipboardArchiveFormat? archiveFormat = null)
    {
        if (string.IsNullOrEmpty(name) || name is "." or ".." || System.Text.Encoding.UTF8.GetByteCount(name) > 1024 || name.IndexOfAny(['/', '\\', '\0']) >= 0)
            throw new FileClipboardException(FileClipboardError.InvalidItemName);
        if ((kind == FileClipboardItemKind.Directory) != (archiveFormat == FileClipboardArchiveFormat.Zip))
            throw new FileClipboardException(FileClipboardError.InvalidMessage);
        Id = id; Name = name; Kind = kind; Size = size; ModifiedAtMilliseconds = modifiedAtMilliseconds; ArchiveFormat = archiveFormat;
    }
    public Guid Id { get; }
    public string Name { get; }
    public FileClipboardItemKind Kind { get; }
    public ulong Size { get; }
    public long? ModifiedAtMilliseconds { get; }
    public FileClipboardArchiveFormat? ArchiveFormat { get; }
}

public sealed record FileClipboardOffer
{
    public FileClipboardOffer(Guid id, IReadOnlyList<FileClipboardItem> items)
    {
        Validate(ids: items.Select(x => x.Id));
        Id = id; Items = items;
    }
    public Guid Id { get; }
    public IReadOnlyList<FileClipboardItem> Items { get; }
    internal static void Validate(IEnumerable<Guid> ids)
    {
        var values = ids.ToArray();
        if (values.Length == 0) throw new FileClipboardException(FileClipboardError.InvalidMessage);
        if (values.Length > 256) throw new FileClipboardException(FileClipboardError.TooManyItems);
        if (values.Distinct().Count() != values.Length) throw new FileClipboardException(FileClipboardError.InvalidIdentifier);
    }
}

public sealed record FileClipboardRequest
{
    public FileClipboardRequest(Guid offerId, IReadOnlyList<Guid> itemIds)
    {
        FileClipboardOffer.Validate(itemIds); OfferId = offerId; ItemIds = itemIds;
    }
    public Guid OfferId { get; }
    public IReadOnlyList<Guid> ItemIds { get; }
}

public sealed record FileClipboardMessage(string Type, FileClipboardOffer? Offer = null, FileClipboardRequest? Request = null)
{
    public const byte Version = 1;
    private const int MaximumEncodedSize = 256 * 1024;
    private static readonly JsonSerializerOptions WireOptions = new() { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, Converters = { new UppercaseGuidConverter() } };
    public static FileClipboardMessage FromOffer(FileClipboardOffer offer) => new("offer", Offer: offer);
    public static FileClipboardMessage FromRequest(FileClipboardRequest request) => new("request", Request: request);
    public static FileClipboardMessage FromCancel(FileClipboardRequest request) => new("cancel", Request: request);

    public byte[] Encode()
    {
        var wire = Type == "offer"
            ? new WireMessage(Version, Type, Offer!.Id, Offer.Items.Select(WireItem.From).ToArray(), null)
            : new WireMessage(Version, Type, Request!.OfferId, null, Request.ItemIds.ToArray());
        var bytes = JsonSerializer.SerializeToUtf8Bytes(wire, WireOptions);
        if (bytes.Length > MaximumEncodedSize) throw new FileClipboardException(FileClipboardError.TooManyItems);
        return bytes;
    }

    public static FileClipboardMessage Decode(byte[] bytes)
    {
        if (bytes.Length > MaximumEncodedSize) throw new FileClipboardException(FileClipboardError.TooManyItems);
        WireMessage wire;
        try { wire = JsonSerializer.Deserialize<WireMessage>(bytes, WireOptions) ?? throw new JsonException(); }
        catch (JsonException) { throw new FileClipboardException(FileClipboardError.InvalidMessage); }
        if (wire.Version != Version) throw new FileClipboardException(FileClipboardError.InvalidVersion);
        return wire.Type switch
        {
            "offer" when wire.Items is not null && wire.ItemIds is null => FromOffer(new FileClipboardOffer(wire.OfferId, wire.Items.Select(x => x.ToItem()).ToArray())),
            "request" when wire.Items is null && wire.ItemIds is not null => FromRequest(new FileClipboardRequest(wire.OfferId, wire.ItemIds)),
            "cancel" when wire.Items is null && wire.ItemIds is not null => FromCancel(new FileClipboardRequest(wire.OfferId, wire.ItemIds)),
            _ => throw new FileClipboardException(FileClipboardError.InvalidMessage),
        };
    }

    private sealed record WireMessage([property: JsonPropertyName("version"), JsonPropertyOrder(4)] byte Version, [property: JsonPropertyName("type"), JsonPropertyOrder(3)] string Type, [property: JsonPropertyName("offerID"), JsonPropertyOrder(2)] Guid OfferId, [property: JsonPropertyName("items"), JsonPropertyOrder(1)] WireItem[]? Items, [property: JsonPropertyName("itemIDs"), JsonPropertyOrder(0)] Guid[]? ItemIds);
    private sealed record WireItem([property: JsonPropertyName("id"), JsonPropertyOrder(1)] Guid Id, [property: JsonPropertyName("name"), JsonPropertyOrder(4)] string Name, [property: JsonPropertyName("kind"), JsonPropertyOrder(2)] string Kind, [property: JsonPropertyName("size"), JsonPropertyOrder(5)] ulong Size, [property: JsonPropertyName("modifiedAtMilliseconds"), JsonPropertyOrder(3)] long? ModifiedAtMilliseconds, [property: JsonPropertyName("archiveFormat"), JsonPropertyOrder(0)] string? ArchiveFormat)
    {
        public static WireItem From(FileClipboardItem item) => new(item.Id, item.Name, item.Kind == FileClipboardItemKind.File ? "file" : "directory", item.Size, item.ModifiedAtMilliseconds, item.ArchiveFormat is null ? null : "zip");
        public FileClipboardItem ToItem()
        {
            var kind = Kind switch { "file" => FileClipboardItemKind.File, "directory" => FileClipboardItemKind.Directory, _ => throw new FileClipboardException(FileClipboardError.InvalidMessage) };
            FileClipboardArchiveFormat? archive = ArchiveFormat switch { null => null, "zip" => FileClipboardArchiveFormat.Zip, _ => throw new FileClipboardException(FileClipboardError.InvalidMessage) };
            return new FileClipboardItem(Id, Name, kind, Size, ModifiedAtMilliseconds, archive);
        }
    }

    private sealed class UppercaseGuidConverter : JsonConverter<Guid>
    {
        public override Guid Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options) => reader.TryGetGuid(out var value) ? value : throw new JsonException();
        public override void Write(Utf8JsonWriter writer, Guid value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString("D").ToUpperInvariant());
    }
}
