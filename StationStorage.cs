using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

sealed record WindowPlacement(int X,int Y,int Width,int Height,bool Maximized);

sealed class StationStorage
{
    readonly string portable, previousRoot, previousProfile, previousConfig, appDataConfig;
    public string ConfigPath {get;}
    public StationStorage(string folder,string userRoot=null,string localRoot=null){
        portable=Path.Combine(folder,"settings.json");
        var local=localRoot??(userRoot==null?Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData):userRoot);
        var root=userRoot??Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify),"FreeDVPix");
        appDataConfig=Path.Combine(local,"FreeDVSSTV","settings.json");
        var previous=userRoot??Path.Combine(local,"FlexPicture");
        previousConfig=Path.Combine(previous,"settings.json");
        ConfigPath=Path.Combine(root,"settings.json");
        previousRoot=Path.Combine(previous,"Stations");
        string id=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(folder).ToUpperInvariant())))[..16];
        previousProfile=Path.Combine(previousRoot,id,"settings.json");
    }
    public Station Read(){
        if(File.Exists(ConfigPath))return ReadFile(ConfigPath);
        string legacy=new[]{appDataConfig,previousConfig,previousProfile,portable}.FirstOrDefault(File.Exists);
        if(legacy==null && Directory.Exists(previousRoot))
            legacy=Directory.EnumerateDirectories(previousRoot).Select(p=>Path.Combine(p,"settings.json"))
                .Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if(legacy==null)return new();
        var settings=ReadFile(legacy);
        Write(ConfigPath,settings,false);
        return ReadFile(ConfigPath);

    }
    static Station ReadFile(string path)=>JsonSerializer.Deserialize<Station>(File.ReadAllText(path))
        ??throw new InvalidDataException("Empty FreeDVPix configuration: "+path);
    public void Save(Station profile)=>Update(current=>profile);
    public void Update(Func<Station,Station> edit){
        string key=Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Path.GetFullPath(ConfigPath).ToUpperInvariant())));
        using var gate=new Mutex(false,"FreeDVPix.Settings."+key);
        try{if(!gate.WaitOne(TimeSpan.FromSeconds(2)))throw new IOException("Station settings are busy. Try saving again.");}
        catch(AbandonedMutexException){/* The atomic file replacement leaves a complete profile. */}
        try{Write(ConfigPath,edit(Read()));}finally{gate.ReleaseMutex();}
    }
    string WindowPath=>Path.Combine(Path.GetDirectoryName(ConfigPath),"window.json");
    public WindowPlacement ReadWindow(){
        try{return JsonSerializer.Deserialize<WindowPlacement>(File.ReadAllText(WindowPath));}
        catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or JsonException){return null;}
    }
    public void SaveWindow(WindowPlacement placement)=>Write(WindowPath,placement);
    static void Write<T>(string path,T profile,bool overwrite=true){
        var folder=Path.GetDirectoryName(path);
        Directory.CreateDirectory(folder);
        var temp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
        try{
            File.WriteAllText(temp,JsonSerializer.Serialize(profile));
            try{File.Move(temp,path,overwrite);}catch(IOException)when(!overwrite && File.Exists(path)){}
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}



