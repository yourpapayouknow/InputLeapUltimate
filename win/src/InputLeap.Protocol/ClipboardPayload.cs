using System.Text;
namespace InputLeap.Protocol;
public sealed record ClipboardImage(uint Format, byte[] Data);
public sealed record ClipboardSnapshot(string? Text = null, FileClipboardOffer? FileOffer = null, ClipboardImage? Image = null);
public static class ClipboardPayload
{
    public const uint TextFormat=0, BitmapFormat=2, PngFormat=3, LegacyNativeTextFormat=3, FileOfferFormat=0x494C4643;
    public static byte[] Encode(ClipboardSnapshot snapshot, bool useLegacyNativeFormat=false)
    {
        var formats=new List<(uint,byte[])>();
        if(snapshot.Text is { } text) formats.Add((useLegacyNativeFormat?LegacyNativeTextFormat:TextFormat,Encoding.UTF8.GetBytes(text)));
        if(!useLegacyNativeFormat&&snapshot.FileOffer is { } offer) formats.Add((FileOfferFormat,FileClipboardMessage.FromOffer(offer).Encode()));
        if(!useLegacyNativeFormat&&snapshot.Image is { } image) formats.Add((image.Format,image.Data));
        var writer=new ProtocolWriter(); writer.WriteUInt32((uint)formats.Count);
        foreach(var (format,data) in formats){writer.WriteUInt32(format);writer.WriteData(data);}
        return writer.Data;
    }
    public static ClipboardSnapshot? Decode(byte[] payload,bool allowLegacyNativeFormat=false)
    {
        try
        {
            var reader=new ProtocolReader(payload); var count=reader.ReadUInt32();
            string? text=null; FileClipboardOffer? offer=null; ClipboardImage? image=null;
            for(var i=0u;i<count;i++)
            {
                var format=reader.ReadUInt32(); var data=reader.ReadData();
                if(format==TextFormat) text??=Utf8(data);
                else if(format==LegacyNativeTextFormat&&allowLegacyNativeFormat) text??=Utf8(data);
                else if(format is BitmapFormat or PngFormat) image??=new(format,data);
                else if(format==FileOfferFormat) try { var message=FileClipboardMessage.Decode(data); if(message.Type=="offer") offer??=message.Offer; } catch(FileClipboardException){}
            }
            return new(text,offer,image);
        }
        catch(ProtocolException){return null;}
        catch(DecoderFallbackException){return null;}
    }
    private static string Utf8(byte[] data)=>new UTF8Encoding(false,true).GetString(data);
}
