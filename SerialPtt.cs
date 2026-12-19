using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

sealed record ComSettings(string Port="",int Baud=9600,int DataBits=8,string StopBits="1",string Handshake="None",string Parity="None",string CatProfile=SerialPtt.Kenwood,string TxCommand="",string RxCommand="",bool DtrHigh=false,bool RtsHigh=false);

static class SerialPtt
{
    [StructLayout(LayoutKind.Sequential)]
    internal struct Dcb {
        public uint Length,Baud,Flags;
        public ushort Reserved,XonLimit,XoffLimit;
        public byte ByteSize,Parity,StopBits,Xon,Xoff,Error,Eof,Event;
        public ushort Reserved1;
    }
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern SafeFileHandle CreateFileW(string path,uint access,uint share,IntPtr security,uint creation,uint flags,IntPtr template);
    [DllImport("kernel32",SetLastError=true)] static extern bool GetCommState(SafeFileHandle handle,ref Dcb state);
    [DllImport("kernel32",SetLastError=true)] static extern bool SetCommState(SafeFileHandle handle,ref Dcb state);

    [StructLayout(LayoutKind.Sequential)]
    struct Timeouts { public uint ReadInterval,ReadMultiplier,ReadConstant,WriteMultiplier,WriteConstant; }
    [DllImport("kernel32",SetLastError=true)] static extern bool SetCommTimeouts(SafeFileHandle handle,ref Timeouts timeouts);
    [DllImport("kernel32",SetLastError=true)] static extern bool WriteFile(SafeFileHandle handle,byte[] data,uint size,out uint written,IntPtr overlapped);
    internal const string Kenwood="Kenwood TS-2000 / SmartSDR CAT";
    internal const string KenwoodData="Kenwood TS-590S/SG (DATA SEND)";
    internal const string Ft891="Yaesu FT-891";
    internal static bool IsYaesu(string profile)=>profile is Ft891 or Yaesu;
    internal const string Yaesu="Yaesu FT-991A";
    internal const string Icom="Icom IC-7300 (CI-V 94h)";
    internal const string Custom="Custom";
    internal static readonly string[] Profiles=[Kenwood,KenwoodData,Yaesu,Ft891,Icom,Custom];
    static byte[] CustomBytes(string command,string label,int bits){
        if(string.IsNullOrWhiteSpace(command))throw new IOException($"Enter a custom {label} command.");
        byte[] bytes;
        if(command.StartsWith("hex:",StringComparison.OrdinalIgnoreCase)){
            try{bytes=Convert.FromHexString(Regex.Replace(command[4..],@"\s",""));}
            catch(FormatException){throw new IOException($"Use pairs of hexadecimal digits in the {label} command.");}
            if(bytes.Length==0)throw new IOException($"Enter bytes after hex: for {label}.");
        }else{
            if(command.Any(c=>c<' ' || c>'~'))throw new IOException($"Use ASCII text or hex: bytes for {label}.");
            bytes=System.Text.Encoding.ASCII.GetBytes(command);
        }
        if(bits<8 && bytes.Any(b=>b>=128))throw new IOException($"Select 8 data bits for the {label} command.");
        return bytes;
    }
    internal static readonly int[] Rates=[300,600,1200,2400,4800,9600,19200,38400,57600,115200,230400];
    internal static readonly string[] Parities=["None","Odd","Even","Mark","Space"];
    internal static readonly string[] Handshakes=["None","RTS/CTS","XON/XOFF","RTS/CTS + XON/XOFF"];
    internal static Dcb Configure(ComSettings s,Dcb state){
        if(!ValidPort(s.Port))throw new IOException("Select a COM port in Station settings.");
        if(!Rates.Contains(s.Baud) || s.DataBits is <5 or >8 || s.StopBits is not ("1" or "1.5" or "2") ||
           !Parities.Contains(s.Parity) || !Handshakes.Contains(s.Handshake))throw new IOException("Invalid COM settings.");
        if((s.StopBits=="1.5" && s.DataBits!=5) || (s.StopBits=="2" && s.DataBits==5))throw new IOException("Use 1 or 1.5 stop bits with 5 data bits, or 1 or 2 stop bits with 6–8 data bits.");
        bool hardware=s.Handshake.Contains("RTS/CTS"),software=s.Handshake.Contains("XON/XOFF");
        if(!Profiles.Contains(s.CatProfile))throw new IOException("Choose a supported CAT command profile.");
        if(s.CatProfile==Icom && s.DataBits!=8)throw new IOException("Icom CI-V requires 8 data bits.");
        if(s.DataBits<7)throw new IOException("CAT text commands require 7 or 8 data bits.");
        if(s.CatProfile==Custom){CustomBytes(s.TxCommand,"TX",s.DataBits);CustomBytes(s.RxCommand,"RX",s.DataBits);}
        state.Baud=(uint)s.Baud;state.ByteSize=(byte)s.DataBits;state.Parity=(byte)Array.IndexOf(Parities,s.Parity);
        state.StopBits=s.StopBits switch{"1"=>0,"1.5"=>1,_=>(byte)2};
        state.Flags=1; // Binary. Start manual control lines deasserted.
        if(state.Parity!=0)state.Flags|=2;
        if(s.DtrHigh)state.Flags|=1u<<4;
        if(hardware)state.Flags|=(1u<<2)|(2u<<12);
        else if(s.RtsHigh)state.Flags|=1u<<12;
        if(software){state.Flags|=(1u<<8)|(1u<<9);state.Xon=17;state.Xoff=19;}
        return state;
    }
    internal static bool ValidPort(string name)=>Regex.IsMatch(name??"", @"\ACOM[1-9][0-9]{0,8}\z");
    [DllImport("kernel32",CharSet=CharSet.Unicode,SetLastError=true,ExactSpelling=true)]
    static extern uint QueryDosDeviceW(string name,[Out] char[] names,uint capacity);
    public static string[] Ports(){
        var names=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        // Include virtual serial devices that publish only a Windows device alias.
        for(int capacity=16384;;capacity=checked(capacity*2)){
            var aliases=new char[capacity];
            uint length=QueryDosDeviceW(null,aliases,(uint)capacity);
            if(length!=0){
                foreach(var alias in new string(aliases,0,(int)length).Split('\0',StringSplitOptions.RemoveEmptyEntries))
                    if(ValidPort(alias.ToUpperInvariant()))names.Add(alias.ToUpperInvariant());
                break;
            }
            if(Marshal.GetLastWin32Error()!=122)break;
        }
        using var key=Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
        if(key!=null)foreach(var value in key.GetValueNames()){
            string port=(key.GetValue(value) as string)?.ToUpperInvariant();
            if(ValidPort(port))names.Add(port);
        }
        return names.OrderBy(n=>int.Parse(n[3..])).ToArray();
    }
    public static Task Transmit(ComSettings settings,Func<CancellationToken,Task> playback,CancellationToken token){
        var ui=TaskScheduler.FromCurrentSynchronizationContext();
        Task Play(CancellationToken t)=>Task.Factory.StartNew(()=>playback(t),t,TaskCreationOptions.None,ui).Unwrap();
        return Task.Run(()=>WithPort(settings,Play,token,port=>OpenForPtt(settings),Apply,Key,QueryYaesu,StopActivePort));
    }
    static SafeFileHandle OpenForPtt(ComSettings settings){
        if(IsYaesu(settings.CatProfile))CheckCatPort(settings.Port,requireEnhanced:false);
        return Open(settings.Port);
    }

    public static async Task<string> StopTest(ComSettings settings){
        Configure(settings,default);
        using var handle=OpenForPtt(settings);
        return await StopOpenPort(handle,settings);
    }
    static Task<string> StopOpenPort(SafeFileHandle handle,ComSettings settings){
        var released=settings with{Handshake="None",DtrHigh=false,RtsHigh=false};
        int queries=0;
        return StopOnPort(settings,
            ()=>Apply(handle,released),()=>Key(handle,settings,false),
            ()=>ReadTxStatus(handle,settings,++queries==1?450:1200));
    }
    static async Task<string> StopActivePort(SafeFileHandle handle,ComSettings settings){
        if(IsYaesu(settings.CatProfile)){
            // The live handle already has the working CAT settings. Send RX before changing them.
            try{Key(handle,settings,false);}catch(IOException){/* Retry below with control lines released. */}
        }
        return await StopOpenPort(handle,settings);
    }
    static async Task ReleaseAfterPlayback(SafeFileHandle handle,ComSettings settings,CancellationToken token){
        // Leave hardware handshaking active for the first CAT exchange.
        try{
            Key(handle,settings,false);
            if(!token.IsCancellationRequested && await QueryYaesu(handle,settings)==0){
                Apply(handle,settings with{Handshake="None",DtrHigh=false,RtsHigh=false});
                return;
            }
        }catch(IOException){/* Retry with hardware keying lines low. */}
        await StopOpenPort(handle,settings);
    }

    internal static async Task<string> StopOnPort(ComSettings settings,Action lowerLines,Action receive,Func<Task<int>> query){
        lowerLines();
        if(IsYaesu(settings.CatProfile)){
            await ReleaseYaesu(receive,query,settings.Port);
            return $"{settings.Port}: {settings.CatProfile} confirmed RX.";
        }
        receive();
        await Task.Delay(150);
        return $"{settings.Port}: RX command sent. Check the radio TX indicator.";
    }

    internal static async Task WithPort(ComSettings settings,Func<CancellationToken,Task> playback,CancellationToken token,
        Func<string,SafeFileHandle> open,Action<SafeFileHandle,ComSettings> apply,Action<SafeFileHandle,ComSettings,bool> key,
        Func<SafeFileHandle,ComSettings,Task<int>> query=null,
        Func<SafeFileHandle,ComSettings,Task<string>> stop=null){
        Configure(settings,default);
        token.ThrowIfCancellationRequested();
        using var handle=open(settings.Port);
        apply(handle,settings);
        bool verify=IsYaesu(settings.CatProfile) && query!=null;
        bool keyAttempted=false;
        Task playing=null;
        try{
            if(verify && await query(handle,settings)!=0){
                token.ThrowIfCancellationRequested();
                throw new IOException($"{settings.Port}: {settings.CatProfile} did not confirm receive before keying. Check Enhanced CAT port, baud and PTT inputs.");
            }
            token.ThrowIfCancellationRequested();
            keyAttempted=true;
            key(handle,settings,true);
            await Task.Delay(150,token);
            playing=playback(token);
            await playing.WaitAsync(token);
        }finally{
            try{
                if(stop!=null && token.IsCancellationRequested)await stop(handle,settings);
                else if(keyAttempted && verify && stop!=null)await ReleaseAfterPlayback(handle,settings,token);
                else if(keyAttempted)key(handle,settings,false);
                else if(verify && stop!=null)Apply(handle,settings with{Handshake="None",DtrHigh=false,RtsHigh=false});
            }finally{
                handle.Dispose();
                if(playing!=null && !playing.IsCompleted){
                    try{await playing;}catch(OperationCanceledException)when(token.IsCancellationRequested){}
                }
            }
        }
    }
    internal static async Task ReleaseYaesu(Action release,Func<Task<int>> query,string port){
        var attempts=new List<string>();
        for(int attempt=0;attempt<2;attempt++){
            try{
                release();
                await Task.Delay(50);
                int state=await query();
                if(state==0)return;
                attempts.Add(state switch{1=>"CAT still holds TX (TX1)",2=>"radio-side PTT active (TX2)",_=>"no CAT status reply"});
            }catch(IOException ex){attempts.Add(ex.Message);}
        }
        throw new IOException($"{port}: RX unconfirmed — {string.Join(" / ",attempts)}. Check the radio TX indicator.");
    }
    [DllImport("kernel32",SetLastError=true)] static extern bool PurgeComm(SafeFileHandle handle,uint flags);
    [DllImport("kernel32",SetLastError=true)] static extern bool ReadFile(SafeFileHandle handle,[Out] byte[] data,uint count,out uint read,IntPtr overlapped);
    static Task<int> QueryYaesu(SafeFileHandle handle,ComSettings settings)=>ReadTxStatus(handle,settings,450);
    static async Task<int> ReadTxStatus(SafeFileHandle handle,ComSettings settings,int timeoutMs){
        Check(PurgeComm(handle,8),settings.Port); // Discard stale input before querying.
        Write(handle,settings,"TX;"u8.ToArray());
        var timer=System.Diagnostics.Stopwatch.StartNew();
        var input=new byte[128];
        var frame=new System.Text.StringBuilder();
        var observed=new List<byte>(32);
        while(timer.ElapsedMilliseconds<timeoutMs){
            Check(ReadFile(handle,input,(uint)input.Length,out uint read,IntPtr.Zero),settings.Port);
            for(int i=0;i<read;i++){
                if(observed.Count<32)observed.Add(input[i]);
                char c=(char)input[i];
                if(c==';'){
                    if(frame.Length==3 && frame[0]=='T' && frame[1]=='X' && frame[2] is >= '0' and <= '2')
                        return frame[2]-'0';
                    frame.Clear();
                }else if(c>=32 && frame.Length<64)frame.Append(c);
            }
            await Task.Delay(20);
        }
        if(observed.Count==0)return -1;
        throw new IOException($"Unexpected CAT status bytes on {settings.Port}: {Convert.ToHexString(observed.ToArray())}");
    }
    [StructLayout(LayoutKind.Sequential)]
    struct DeviceInfo { public uint Size;public Guid Class;public uint Instance;public UIntPtr Reserved; }
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern IntPtr SetupDiGetClassDevsW(ref Guid classGuid,string enumerator,IntPtr parent,uint flags);
    [DllImport("setupapi.dll",SetLastError=true)]
    static extern bool SetupDiEnumDeviceInfo(IntPtr list,uint index,ref DeviceInfo info);
    [DllImport("setupapi.dll",SetLastError=true)]
    static extern bool SetupDiDestroyDeviceInfoList(IntPtr list);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool SetupDiGetDeviceRegistryPropertyW(IntPtr list,ref DeviceInfo info,uint property,out uint type,[Out] byte[] buffer,uint size,out uint required);
    [DllImport("setupapi.dll",CharSet=CharSet.Unicode,SetLastError=true)]
    static extern bool SetupDiGetDeviceInstanceIdW(IntPtr list,ref DeviceInfo info,System.Text.StringBuilder id,uint size,out uint required);

    internal static bool EnhancedCatDevice(string id,string name)=>
        id.StartsWith(@"USB\VID_10C4&",StringComparison.OrdinalIgnoreCase) &&
        name.Contains("Enhanced COM Port",StringComparison.OrdinalIgnoreCase);

    internal static string CheckPortNames(string port,IEnumerable<(string id,string name)> ports,bool requireEnhanced){
        string selected=null;
        bool standard=false;
        var enhanced=new List<string>();
        foreach(var (id,name) in ports){
            bool match=name.EndsWith("("+port+")",StringComparison.OrdinalIgnoreCase);
            if(EnhancedCatDevice(id,name)){
                if(match)return name;
                enhanced.Add(name);
            }
            if(match){
                selected=name;
                standard=name.Contains("Standard COM Port",StringComparison.OrdinalIgnoreCase) &&
                    (id.StartsWith(@"USB\VID_10C4&",StringComparison.OrdinalIgnoreCase) || name.Contains("Silicon Labs",StringComparison.OrdinalIgnoreCase));
            }
        }
        if(!requireEnhanced && !standard)return selected;
        string alternatives=enhanced.Count==0?"No Yaesu Enhanced COM Port found.":"Select "+string.Join(" or ",enhanced)+".";
        throw new IOException($"{selected??port}: port left closed. {alternatives}");
    }
    static string CheckCatPort(string port,bool requireEnhanced){
        var portsClass=new Guid("4d36e978-e325-11ce-bfc1-08002be10318");
        var devices=SetupDiGetClassDevsW(ref portsClass,null,IntPtr.Zero,2); // DIGCF_PRESENT
        if(devices==new IntPtr(-1))throw new IOException("Windows port identification failed; port left closed.");
        try{
            var info=new DeviceInfo{Size=(uint)Marshal.SizeOf<DeviceInfo>()};
            var buffer=new byte[1024];
            var ports=new List<(string,string)>();
            for(uint i=0;SetupDiEnumDeviceInfo(devices,i,ref info);i++){
                if(!SetupDiGetDeviceRegistryPropertyW(devices,ref info,12,out _,buffer,(uint)buffer.Length,out uint bytes))continue;
                string name=System.Text.Encoding.Unicode.GetString(buffer,0,(int)bytes).TrimEnd('\0');
                var id=new System.Text.StringBuilder(512);
                bool found=SetupDiGetDeviceInstanceIdW(devices,ref info,id,(uint)id.Capacity,out _);
                ports.Add((found?id.ToString():"",name));
            }
            return CheckPortNames(port,ports,requireEnhanced);
        }finally{SetupDiDestroyDeviceInfoList(devices);}
    }
    internal static ComSettings IdentificationSettings(ComSettings selection)=>
        selection with{CatProfile=IsYaesu(selection.CatProfile)?selection.CatProfile:Yaesu,Handshake="None",DtrHigh=false,RtsHigh=false};

    public static async Task<string> TestCat(ComSettings selection){
        var settings=IdentificationSettings(selection);
        Configure(settings,default);
        string device=CheckCatPort(settings.Port,requireEnhanced:true);
        using var handle=Open(settings.Port);
        Apply(handle,settings);
        Check(PurgeComm(handle,8),settings.Port);
        var buffer=new byte[128];
        byte[] ReadAvailable(){
            Check(ReadFile(handle,buffer,(uint)buffer.Length,out uint read,IntPtr.Zero),settings.Port);
            return buffer.AsSpan(0,(int)read).ToArray();
        }
        void SendQuery(byte[] command)=>Write(handle,settings,command);
        string reply=await IdentifyYaesu(SendQuery,ReadAvailable);
        try{
            if(reply.EndsWith("ID0670;"))reply+=" · "+await ReadAudioSettings(true,SendQuery,ReadAvailable);
            else if(reply.EndsWith("ID0650;"))reply+=" · "+await ReadAudioSettings(false,SendQuery,ReadAvailable);
        }catch(IOException ex){reply+=" · Audio settings unavailable: "+ex.Message;}
        return device+" · "+reply;
    }
    internal static async Task<string> ReadAudioSettings(bool ft991a,Action<byte[]> write,Func<byte[]> read){
        async Task<string> Value(string prefix){
            write(System.Text.Encoding.ASCII.GetBytes(prefix+";"));
            string frame="";
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(timer.ElapsedMilliseconds<650){
                foreach(byte b in read()){
                    if(b==';'){
                        if(frame.StartsWith(prefix,StringComparison.Ordinal) && frame.Length==prefix.Length+1)
                            return frame.Substring(prefix.Length);
                        frame="";
                    }else if(b>=32 && b<127 && frame.Length<64)frame+=(char)b;
                }
                await Task.Delay(15);
            }
            return "no reply";
        }
        string input=(await Value(ft991a?"EX070":"EX0809")) switch{"0"=>"MIC","1"=>"REAR",var other=>other};
        if(!ft991a)return "DATA IN (08-09) "+input;
        string port=(await Value("EX072")) switch{"1"=>"DATA jack","2"=>"USB",var other=>other};
        string mode=(await Value("MD0")) switch{"C"=>"DATA-USB","8"=>"DATA-LSB","1"=>"LSB","2"=>"USB","A"=>"DATA-FM",var other=>other};
        return $"Main mode {mode} · DATA IN (070) {input} · DATA PORT (072) {port}";
    }
    internal static async Task<string> IdentifyYaesu(Action<byte[]> write,Func<byte[]> read){
        write("ID;"u8.ToArray());
        var elapsed=System.Diagnostics.Stopwatch.StartNew();
        var transcript=new System.Text.StringBuilder();
        var raw=new List<byte>(64);
        bool retried=false;
        string frame="";
        while(elapsed.ElapsedMilliseconds<1200){
            foreach(byte b in read()){
                if(raw.Count<64)raw.Add(b);
                char c=(char)b;
                if(c<' ' || c>'~')continue;
                if(transcript.Length<160)transcript.Append(c);
                if(c==';'){
                    if(frame=="ID0650")return "FT-891 responded · ID0650;";
                    if(frame=="ID0670")return "FT-991A responded · ID0670;";
                    if(Regex.IsMatch(frame,@"^ID[0-9]{4}$"))return "Different radio ID · "+frame+";";
                    frame="";
                }else if(frame.Length<64)frame+=c;
            }
            if(!retried && elapsed.ElapsedMilliseconds>=500){
                frame="";
                write("ID;"u8.ToArray());
                retried=true;
            }
            await Task.Delay(20);
        }
        return raw.Count==0?"No response to two ID; queries":$"Unexpected reply · {transcript} · hex {Convert.ToHexString(raw.ToArray())}";
    }
    static SafeFileHandle Open(string port){
        var handle=CreateFileW(@"\\.\"+port,0xC0000000,0,IntPtr.Zero,3,0,IntPtr.Zero);
        if(!handle.IsInvalid)return handle;
        int error=Marshal.GetLastWin32Error();
        handle.Dispose();
        throw new IOException($"{port}: {new Win32Exception(error).Message}");
    }
    static void Check(bool success,string port){
        if(!success)throw new IOException($"{port}: {new Win32Exception(Marshal.GetLastWin32Error()).Message}");
    }
    static void Apply(SafeFileHandle handle,ComSettings settings){
        var state=new Dcb{Length=(uint)Marshal.SizeOf<Dcb>()};
        Check(GetCommState(handle,ref state),settings.Port);
        state=Configure(settings,state);
        Check(SetCommState(handle,ref state),settings.Port);
        var timeouts=new Timeouts{ReadInterval=uint.MaxValue,WriteConstant=250};
        Check(SetCommTimeouts(handle,ref timeouts),settings.Port);
    }
    internal static void Key(SafeFileHandle handle,ComSettings settings,bool on){
        byte[] data=settings.CatProfile switch{
            Kenwood=>on?"TX;"u8.ToArray():"RX;"u8.ToArray(),
            KenwoodData=>on?"TX1;"u8.ToArray():"RX;"u8.ToArray(),
            Yaesu or Ft891=>on?"TX1;"u8.ToArray():"TX0;"u8.ToArray(),
            Custom=>CustomBytes(on?settings.TxCommand:settings.RxCommand,on?"TX":"RX",settings.DataBits),
            Icom=>[0xFE,0xFE,0x94,0xE0,0x1C,0x00,(byte)(on?1:0),0xFD],
            _=>throw new IOException("Unsupported CAT command profile.")
        };
        Write(handle,settings,data);
    }
    static void Write(SafeFileHandle handle,ComSettings settings,byte[] data){
        Check(WriteFile(handle,data,(uint)data.Length,out uint written,IntPtr.Zero),settings.Port);
        if(written!=data.Length)throw new IOException($"{settings.Port}: CAT command timed out.");
    }
}
