using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

sealed record AppPackage(string Name,long Bytes,string Url)
{
    static ReadOnlySpan<byte> Prefix=>"FDP-APP/1\n"u8;
    const long MaxSize=512L*1024*1024;
    internal static bool Supported(string path)=>Path.GetExtension(path).ToLowerInvariant() is ".exe" or ".msi" or ".msix" or ".msixbundle" or ".zip" or ".pdf" or ".gif" or ".mov";
    static void Validate(string name,long bytes){
        if(string.IsNullOrWhiteSpace(name) || name.Length>180 || name.Any(c=>char.IsControl(c)||char.GetUnicodeCategory(c)==System.Globalization.UnicodeCategory.Format) ||
           name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 || !Supported(name) ||
           Regex.IsMatch(name,@"\A(?:CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|(?:COM|LPT)[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase))
            throw new IOException("Unsupported application filename.");
        if(bytes<=0 || bytes>MaxSize)throw new IOException("Choose an application package between 1 byte and 512 MiB.");
    }
    internal static async Task<byte[]> Upload(string path,Station station,string password,CancellationToken token,FileProgress progress=null){
        var folder=ServerFiles.FtpFolder(station.Upload);
        var root=Transfer.DownloadRoot(station);
        using var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        var name=Path.GetFileName(path);Validate(name,file.Length);
        string remote=Convert.ToHexString(await SHA256.HashDataAsync(file,token)).ToLowerInvariant()+".bin";
        await ServerFiles.PutFile(new Uri(folder,remote),station.User,password,station.Tls,path,token,progress);
        var package=new AppPackage(name,file.Length,new Uri(root,remote).AbsoluteUri);
        return Prefix.ToArray().Concat(JsonSerializer.SerializeToUtf8Bytes(package)).ToArray();
    }
    internal static AppPackage Decode(byte[] payload){
        if(!payload.AsSpan().StartsWith(Prefix))return null;
        var item=JsonSerializer.Deserialize<AppPackage>(payload.AsSpan(Prefix.Length))??throw new IOException("Invalid application reference.");
        Validate(item.Name,item.Bytes);
        return item;
    }
    internal async Task<string> Download(Station station,string folder,CancellationToken token,FileProgress progress=null){
        Validate(Name,Bytes);
        var uri=Transfer.FileAddress(Encoding.UTF8.GetBytes(Url??""),station,"bin");
        Directory.CreateDirectory(folder);
        string tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".partial");
        try{
            await ServerFiles.GetFile(uri,tmp,Bytes,token,progress,Bytes);
            using(var file=File.OpenRead(tmp)){
                if(file.Length!=Bytes || !Convert.ToHexString(await SHA256.HashDataAsync(file,token)).Equals(uri.Segments.Last()[..64],StringComparison.OrdinalIgnoreCase))
                    throw new IOException("Downloaded application does not match its reference.");
            }
            File.WriteAllText(tmp+":Zone.Identifier","[ZoneTransfer]\r\nZoneId=3\r\n");
            for(int n=0;;n++){
                token.ThrowIfCancellationRequested();
                var target=Path.Combine(folder,n==0?Name:$"{Path.GetFileNameWithoutExtension(Name)} ({n}){Path.GetExtension(Name)}");
                try{File.Move(tmp,target);return target;}catch(IOException)when(File.Exists(target) || Directory.Exists(target)){}
            }
        }finally{File.Delete(tmp);}
    }
}
