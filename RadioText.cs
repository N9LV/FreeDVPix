using System.Text;

sealed record RadioText(string Sender,string Message)
{
    static ReadOnlySpan<byte> Prefix=>"FDP-TEXT/1\n"u8;
    static readonly UTF8Encoding Utf8=new(false,true);
    public const int MaxCharacters=4096;

    public byte[] Encode(){
        Validate(Message);
        return Utf8.GetBytes("FDP-TEXT/1\n"+PictureInfo.Callsign(Sender)+"\n"+Message);
    }
    public static RadioText Decode(byte[] data){
        if(!data.AsSpan().StartsWith(Prefix))return null;
        var body=data.AsSpan(Prefix.Length);
        int split=body.IndexOf((byte)'\n');
        if(split<0 || split>24)throw new InvalidDataException("Invalid text sender.");
        var message=Utf8.GetString(body[(split+1)..]);
        Validate(message);
        return new RadioText(PictureInfo.Callsign(Utf8.GetString(body[..split])),message);
    }
    static void Validate(string text){
        if(string.IsNullOrWhiteSpace(text) || text.Length>MaxCharacters || text.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            throw new InvalidDataException("Enter a plain-text message of up to 4,096 characters.");
    }
}
