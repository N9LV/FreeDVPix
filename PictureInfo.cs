using System.Buffers.Binary;
using System.Text;
using System.Text.RegularExpressions;

static class PictureInfo
{
    const string Prefix="FDVSSTV FROM ";
    public static string Callsign(string text){
        string value=(text??"").Trim().ToUpperInvariant();
        return Regex.IsMatch(value,@"\A(?=[A-Z0-9/]*[A-Z])(?=[A-Z0-9/]*[0-9])[A-Z0-9]+(?:/[A-Z0-9]+)*\z") && value.Length<=24?value:"";
    }
    public static byte[] Tag(byte[] jpeg,string call){
        if(call.Length==0)return jpeg;
        var tag=Encoding.ASCII.GetBytes(Prefix+call);
        var result=new byte[jpeg.Length+tag.Length+4];
        result[0]=0xff;result[1]=0xd8;result[2]=0xff;result[3]=0xfe;
        BinaryPrimitives.WriteUInt16BigEndian(result.AsSpan(4),(ushort)(tag.Length+2));
        tag.CopyTo(result,6);jpeg.AsSpan(2).CopyTo(result.AsSpan(6+tag.Length));
        return result;
    }
    public static string Sender(byte[] jpeg){
        if(jpeg.Length<6 || jpeg[0]!=255 || jpeg[1]!=216 || jpeg[2]!=255 || jpeg[3]!=254)return "";
        int length=BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(4))-2;
        if(length<=Prefix.Length || length>Prefix.Length+24 || length>jpeg.Length-6)return "";
        string text=Encoding.ASCII.GetString(jpeg,6,length);
        return text.StartsWith(Prefix,StringComparison.Ordinal)?Callsign(text[Prefix.Length..]):"";
    }
    public static string Line(byte[] jpeg,Image image,Reception rx){
        string call=Sender(jpeg),signal=rx.Snr?.ToString("+0;-0;0")+" dB";
        return $"From {(call.Length>0?call:"unknown")}     S/N {(rx.Snr.HasValue?signal:"unavailable")}     {rx.Time.LocalDateTime:dd/MM/yyyy HH:mm} local     {image.Width} × {image.Height} pixels     {jpeg.Length/1000.0:0.0} kB";
    }
}
sealed record Reception(DateTimeOffset Time,float? Snr,string HeardCall="");
