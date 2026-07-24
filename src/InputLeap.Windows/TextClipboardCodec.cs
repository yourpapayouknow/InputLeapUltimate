using InputLeap.Protocol;
using System.Text;

namespace InputLeap.Windows;

public static class TextClipboardCodec
{
    private const uint Ascii = 1, Utf16Be = 2, Utf8 = 3;
    public static byte[] Encode(string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text); var writer = new ProtocolWriter();
        writer.WriteUInt32(1); writer.WriteUInt32(Utf8); writer.WriteUInt32((uint)bytes.Length); writer.WriteBytes(bytes);
        return writer.Data;
    }
    public static string? Decode(byte[] payload)
    {
        try
        {
            var reader = new ProtocolReader(payload); var count = reader.ReadUInt32();
            for (var i = 0; i < count; i++)
            {
                var format = reader.ReadUInt32(); var bytes = reader.ReadData();
                Encoding? encoding = format switch { Ascii => Encoding.ASCII, Utf16Be when bytes.Length % 2 == 0 => Encoding.BigEndianUnicode, Utf8 => new UTF8Encoding(false, true), _ => null };
                if (encoding is not null) return encoding.GetString(bytes);
            }
        }
        catch (ProtocolException) { }
        catch (DecoderFallbackException) { }
        return null;
    }
}
