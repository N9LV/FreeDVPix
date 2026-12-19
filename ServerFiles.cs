using System.Diagnostics;
using System.Text;

// Keep FTP credentials out of process arguments, logs, and portable settings.
internal delegate void FileProgress(long bytes,int? percent,string state);

static class ServerFiles
{
    internal static string ClientPath { get; set; }
    public static Uri FtpFolder(string address,string folder=""){
        address=address.Trim();
        if(address.Length==0)throw new IOException("Enter the FTP address.");
        if(!address.Contains("://"))address="ftp://"+address;
        var root=Transfer.Folder(address);
        if(root.Scheme!="ftp" || root.UserInfo!="" || root.Query!="" || root.Fragment!="")
            throw new IOException("Enter an FTP host or FTP folder without credentials.");
        var parts=folder.Split('/',StringSplitOptions.RemoveEmptyEntries);
        if(parts.Any(p=>p=="." || p==".."))throw new IOException("Use a folder relative to the FTP login.");
        return parts.Length==0?root:new Uri(root,string.Join("/",parts.Select(Uri.EscapeDataString))+"/");
    }
    static string Quote(string value){
        if(value.Any(char.IsControl))throw new IOException("A server field contains an invalid control character.");
        return "\""+value.Replace("\\","\\\\").Replace("\"","\\\"")+"\"";
    }
    static async Task Run(Uri uri,string user,string password,bool tls,CancellationToken token,params string[] options){
        await RunWithMeter(uri,user,password,tls,token,null,options);
    }
    static async Task RunWithMeter(Uri uri,string user,string password,bool tls,CancellationToken token,Action<int> meter,params string[] options){
        var start=new ProcessStartInfo(ClientPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,
            RedirectStandardError=true,StandardInputEncoding=new UTF8Encoding(false)};
        foreach(var arg in new[]{"-q","--config","-",meter==null?"--silent":"--progress-bar","--show-error","--fail","--globoff","--connect-timeout","10","--max-time","120"})
            start.ArgumentList.Add(arg);
        if(tls)start.ArgumentList.Add("--ssl-reqd");
        foreach(var arg in options)start.ArgumentList.Add(arg);
        start.ArgumentList.Add("--url");start.ArgumentList.Add(uri.AbsoluteUri);
        var config=user.Length==0?"":"user = "+Quote(user+":"+password);
        using var process=Process.Start(start)??throw new IOException("Unable to start the transfer client.");
        using var reg=token.Register(()=>{try{process.Kill();}catch(InvalidOperationException){}});
        async Task<string> ReadErrors(){
            if(meter==null)return await process.StandardError.ReadToEndAsync();
            var errors=new StringBuilder();
            while(await process.StandardError.ReadLineAsync() is string line){
                var match=System.Text.RegularExpressions.Regex.Match(line,@"(\d+(?:\.\d+)?)%\s*$");
                if(match.Success && double.TryParse(match.Groups[1].Value,System.Globalization.NumberStyles.AllowDecimalPoint,
                    System.Globalization.CultureInfo.InvariantCulture,out double percent))meter(Math.Clamp((int)percent,0,99));
                else if(line.Contains("curl:",StringComparison.OrdinalIgnoreCase))errors.AppendLine(line.Trim());
            }
            return errors.ToString();
        }
        var error=ReadErrors();
        await process.StandardInput.WriteLineAsync(config);process.StandardInput.Close();
        await process.WaitForExitAsync();var message=(await error).Trim();
        token.ThrowIfCancellationRequested();
        if(process.ExitCode!=0)throw new IOException(message.Length==0?"Transfer failed.":message);
    }
    public static Task List(Uri folder,string user,string password,bool tls,CancellationToken token)=>
        Run(folder,user,password,tls,token,"--list-only","--output","NUL");
    public static Task CheckPublic(Uri folder,CancellationToken token)=>folder.Scheme=="ftp"
        ? List(folder,"","",false,token):Run(folder,"","",false,token,"--output","NUL");
    public static async Task PutFile(Uri uri,string user,string password,bool tls,string path,CancellationToken token,FileProgress progress=null){
        long size=new FileInfo(path).Length;
        progress?.Invoke(size,0,"Uploading");
        try{
            await RunWithMeter(uri,user,password,tls,token,progress==null?null:p=>progress(size,p,"Uploading"),"--upload-file",path,"--output","NUL");
            progress?.Invoke(size,100,"Uploaded");
        }catch{progress?.Invoke(size,null,token.IsCancellationRequested?"Canceled":"Failed");throw;}
    }
    static long BytesOnDisk(string path)=>File.Exists(path)?new FileInfo(path).Length:0;
    public static async Task GetFile(Uri uri,string path,long maxBytes,CancellationToken token,FileProgress progress=null,long? expected=null){
        progress?.Invoke(expected??0,0,"Downloading");
        try{
            var download=Run(uri,"","",false,token,"--max-filesize",maxBytes.ToString(System.Globalization.CultureInfo.InvariantCulture),"--output",path);
            if(progress!=null){
                while(await Task.WhenAny(download,Task.Delay(250))!=download){
                    long bytes=BytesOnDisk(path);
                    progress(expected??bytes,expected>0?(int)Math.Min(99,100*bytes/expected.Value):null,"Downloading");
                }
            }
            await download;
            progress?.Invoke(BytesOnDisk(path),100,"Downloaded");
        }catch{progress?.Invoke(expected??BytesOnDisk(path),null,token.IsCancellationRequested?"Canceled":"Failed");throw;}
    }
    static bool IsPicture(string name)=>System.Text.RegularExpressions.Regex.IsMatch(name,@"\A[0-9a-f]{64}\.jpg\z");
    public static async Task<string[]> UploadedPictures(Uri folder,string user,string password,bool tls,CancellationToken token){
        string tmp=Path.GetTempFileName();
        try{
            await Run(folder,user,password,tls,token,"--list-only","--output",tmp);
            return File.ReadLines(tmp).Where(IsPicture).Distinct(StringComparer.Ordinal).ToArray();
        }finally{File.Delete(tmp);}
    }
    public static Task DeletePicture(Uri folder,string user,string password,bool tls,string name,CancellationToken token){
        if(!IsPicture(name))throw new IOException("Invalid uploaded picture name.");
        return Run(folder,user,password,tls,token,"--quote","+DELE "+name,"--head","--output","NUL");
    }
    public static async Task Put(Uri target,string user,string password,bool tls,byte[] data,CancellationToken token,FileProgress progress=null){
        var tmp=Path.GetTempFileName();
        try{await File.WriteAllBytesAsync(tmp,data,token);await PutFile(target,user,password,tls,tmp,token,progress);}
        finally{File.Delete(tmp);}
    }
    public static async Task<byte[]> Get(Uri target,CancellationToken token,FileProgress progress=null){
        var tmp=Path.GetTempFileName();
        try{await GetFile(target,tmp,4194304,token,progress);return await File.ReadAllBytesAsync(tmp,token);}
        finally{File.Delete(tmp);}
    }
}
