using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Text.Json;
using System.Drawing.Imaging;
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

record Station(string Tx="",string Rx="",string Host="",string Upload="ftp.qsl.net",string Download="https://www.qsl.net/{username}/",string User="",bool Tls=true,string Caption="",string DigiAddress="ftp.qsl.net",string DigiUser="",string DigiFolder="",bool DigiOn=false,bool DigiTls=true,int TxLevel=50,string TxPasswordBlob="",string DigiPasswordBlob="",string ReceiveFolders="",string Callsign="",int PictureEdge=1280,bool UseHybrid=true,bool WeakSignal=true,bool IdAfterPicture=false,bool LowerSidebandId=true,bool UseFlexPtt=true,ComSettings Com=null,string TxArchive="",string RxArchive="",string RxApps="",string FlexDetails="",string TxDeviceName="",string RxDeviceName="",bool RememberTx=true,bool RememberDigi=true,string DigiUrl="https://www.qsl.net/{username}/",int DisplayGain=50);
static class Transfer
{
    public static Uri Folder(string value) => new Uri(value.TrimEnd('/')+"/", UriKind.Absolute);
    public static byte[] Prepare(Image source, string caption, bool hybrid,string callsign="",int maximumEdge=0)
    {
        int edge=maximumEdge>0?maximumEdge:Math.Max(source.Width,source.Height);
        {
            double scale=Math.Min(1,(double)edge/Math.Max(source.Width,source.Height));
            using var image=new Bitmap(Math.Max(1,(int)Math.Round(source.Width*scale)),Math.Max(1,(int)Math.Round(source.Height*scale)));
            using(var g=Graphics.FromImage(image)){
                g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.Clear(Color.White); g.DrawImage(source,0,0,image.Width,image.Height);
                if(caption.Length>0){
                    using var font=new Font("Segoe UI",Math.Max(8,image.Width/30f),GraphicsUnit.Pixel);
                    var h=g.MeasureString(caption,font,image.Width).Height+6;
                    g.FillRectangle(Brushes.Black,0,image.Height-h,image.Width,h);
                    g.DrawString(caption,font,Brushes.White,new RectangleF(3,image.Height-h+2,image.Width-6,h));
                }
            }
            var codec=ImageCodecInfo.GetImageEncoders().Single(c=>c.FormatID==ImageFormat.Jpeg.Guid);
            var call=PictureInfo.Callsign(callsign);
            foreach(long quality in new long[]{90,75,60,45,30,18,10}){
                using var options=new EncoderParameters(1);
                options.Param[0]=new EncoderParameter(System.Drawing.Imaging.Encoder.Quality,quality);
                using var stream=new MemoryStream();
                image.Save(stream,codec,options);
                var jpeg=PictureInfo.Tag(stream.ToArray(),call);
                if(jpeg.Length<=PayloadLimit(hybrid) || quality==10)return jpeg;
            }
            throw new InvalidOperationException("JPEG encoding failed.");
        }
    }
    internal static int PayloadLimit(bool hybrid)=>hybrid?4*1024*1024:32768;
    public static async Task<byte[]> Upload(byte[] jpeg,Station s,string password,CancellationToken token,FileProgress progress=null)
    {
        var folder=ServerFiles.FtpFolder(s.Upload);
        if(folder.Scheme!="ftp" || folder.UserInfo!="")throw new IOException("Enter an ftp:// upload folder without credentials.");
        var root=DownloadRoot(s);
        string name=Convert.ToHexString(SHA256.HashData(jpeg)).ToLowerInvariant()+".jpg";
        await ServerFiles.Put(new Uri(folder,name),s.User,password,s.Tls,jpeg,token,progress);
        return Encoding.UTF8.GetBytes(new Uri(root,name).AbsoluteUri);
    }
    internal static bool HybridConfigured(Station profile){
        if(string.IsNullOrWhiteSpace(profile.Upload) || string.IsNullOrWhiteSpace(profile.Download))return false;
        try{return ServerFiles.FtpFolder(profile.Upload).Host.Length>0 && DownloadRoot(profile).Host.Length>0;}
        catch(Exception ex)when(ex is UriFormatException || ex is IOException){return false;}
    }
    internal static Uri DownloadRoot(Station s){
        var address=s.Download;
        if(address.Contains("{username}")){
            if(string.IsNullOrWhiteSpace(s.User))throw new IOException("Enter the FTP user name for the QSL.net URL.");
            address=address.Replace("{username}",Uri.EscapeDataString(s.User.Trim().ToLowerInvariant()));
        }
        var root=Folder(address);
        if(root.Scheme=="http" && root.IsDefaultPort && root.Host.Equals("www.qsl.net",StringComparison.OrdinalIgnoreCase))root=new UriBuilder(root){Scheme="https",Port=-1}.Uri;
        if(root.UserInfo!="" || root.Query!="" || root.Fragment!="" || !(root.Scheme=="https" || root.Scheme=="ftp"))
            throw new IOException("Use an HTTPS or anonymous FTP download folder.");
        return root;
    }
    internal static Uri PictureAddress(byte[] reference,Station s)=>FileAddress(reference,s,"jpg");
    internal static Uri FileAddress(byte[] reference,Station s,string extension){
        if(reference.Length>2048 || !Uri.TryCreate(Encoding.UTF8.GetString(reference),UriKind.Absolute,out var uri) ||
            !(uri.Scheme=="https" || uri.Scheme=="ftp") || uri.UserInfo!="" || uri.Query!="" || uri.Fragment!="")
            throw new IOException("Decoded link has an unsupported picture address.");
        string name=uri.Segments.Last();
        if(!Regex.IsMatch(name,@"\A[a-f0-9]{64}\."+Regex.Escape(extension)+@"\z"))throw new IOException("Decoded link has an invalid picture filename.");
        if(uri.Scheme=="https" && uri.IsDefaultPort && uri.IdnHost=="www.qsl.net" &&
            Regex.IsMatch(uri.AbsolutePath,@"\A/(?:[A-Za-z0-9_-]+/)+[a-f0-9]{64}\."+Regex.Escape(extension)+@"\z"))return uri;
        var senderFolder=new Uri(uri,".");
        foreach(string folder in (s.Download+";"+s.ReceiveFolders).Split(';',StringSplitOptions.TrimEntries|StringSplitOptions.RemoveEmptyEntries)){
            if(Uri.TryCreate(folder.TrimEnd('/')+"/",UriKind.Absolute,out var approved) && approved==senderFolder)return uri;
        }
        throw new IOException($"Link decoded. The sender folder {senderFolder.AbsoluteUri} is outside your configured download locations.");
    }
    public static async Task<byte[]> Download(byte[] reference,Station s,CancellationToken token,FileProgress progress=null){
        var uri=PictureAddress(reference,s);string name=uri.Segments.Last();
        var jpeg=await ServerFiles.Get(uri,token,progress);
        if(!Convert.ToHexString(SHA256.HashData(jpeg)).Equals(name[..64],StringComparison.OrdinalIgnoreCase))throw new IOException("Downloaded image checksum mismatch.");
        return jpeg;
    }
}
sealed class Radio:IDisposable
{
    TcpClient client=new(); StreamReader input; StreamWriter output; int seq; bool? dax; string interlock="";
    public static async Task TestPtt(string host,CancellationToken token,int port=4992){
        token.ThrowIfCancellationRequested();
        using var radio=new Radio();
        await radio.Connect(host,port);
        await radio.Transmit(t=>Task.Delay(1000,t),token);
    }
    public async Task Connect(string host,int port=4992){
        await client.ConnectAsync(host,port).WaitAsync(TimeSpan.FromSeconds(4));
        var stream=client.GetStream();input=new(stream);output=new(stream,new UTF8Encoding(false)){AutoFlush=true,NewLine="\n"};
        await Command("sub radio all"); await Command("sub tx all");
        using var timeout=new CancellationTokenSource(4000);
        while(dax==null || interlock=="")await Read(timeout.Token);
    }
    async Task<string> Read(CancellationToken t){
        var line=await input.ReadLineAsync(t)??throw new IOException("FlexRadio disconnected.");
        if(line.StartsWith("S") && line.Contains("|transmit ")){
            var m=Regex.Match(line,@"\bdax=([01])\b");if(m.Success)dax=m.Groups[1].Value=="1";
        }
        if(line.StartsWith("S") && line.Contains("|interlock ")){
            var match=Regex.Match(line,@"\bstate=(\w+)");if(match.Success)interlock=match.Groups[1].Value;
        }
        return line;
    }
    public async Task Command(string cmd){
        int id=++seq;using var timeout=new CancellationTokenSource(4000);
        await output.WriteLineAsync($"C{id}|{cmd}".AsMemory(),timeout.Token);
        while(true){
            var line=await Read(timeout.Token);
            if(!line.StartsWith($"R{id}|"))continue;
            if(line.Split('|')[1].Trim('0')!="")throw new IOException("FlexRadio rejected "+cmd+" ("+line+")");
            return;
        }
    }
    public async Task Transmit(Func<CancellationToken,Task> audio,CancellationToken token){
        if(interlock!="READY")throw new IOException("Radio is not ready for a picture transmission: "+interlock);
        bool restore=dax==false,attempted=false;
        async Task WaitState(Func<bool> reached){
            using var timeout=new CancellationTokenSource(5000);
            while(!reached())await Read(timeout.Token);
        }
        try{
            token.ThrowIfCancellationRequested();if(restore)await Command("transmit set dax=1");
            token.ThrowIfCancellationRequested();attempted=true;await Command("xmit 1");
            await WaitState(()=>interlock=="TRANSMITTING");token.ThrowIfCancellationRequested();
            using var playbackStop=CancellationTokenSource.CreateLinkedTokenSource(token);
            var playing=audio(playbackStop.Token);
            try{
                while(!playing.IsCompleted){
                    if(await Task.WhenAny(playing,Task.Delay(1500,playbackStop.Token))==playing)break;
                    playbackStop.Token.ThrowIfCancellationRequested();await Command("ping");
                    if(interlock!="TRANSMITTING")throw new IOException("Radio left transmit during the picture.");
                }
                await playing;
            }finally{
                playbackStop.Cancel();
                try{await playing;}catch(OperationCanceledException)when(playbackStop.IsCancellationRequested){}
            }
        } finally{
            if(attempted){await Command("xmit 0");await WaitState(()=>interlock=="READY" || interlock=="NOT_READY");}
            if(restore)await Command("transmit set dax=0");
        }
    }
    public void Dispose()=>client.Dispose();
}

sealed class Listener : IDisposable
{
    WasapiCapture capture; Decoder standard,weak; BufferedWaveProvider buffer; ISampleProvider samples;
    readonly float[] floats=new float[2048];
    readonly short[] pcm=new short[2048];
    Dictionary<(uint,ushort,int), Dictionary<ushort,byte[]>> transfers=new();
    readonly float[] window=new float[512];
    int windowAt;
    long lastDisplay;
    const double DisplayGainDb=20;

    public event Action<byte[],int,float?> Spectrum;
    public event Action<int,int,int,int> Progress;
    void Analyze(float[] input,int count){
        for(int i=0;i<count;i++){
            window[windowAt++]=input[i];if(windowAt!=window.Length)continue;
            windowAt=0;
            if(Spectrum==null || Environment.TickCount64-lastDisplay<100)continue;
            lastDisplay=Environment.TickCount64;
            var fft=new NAudio.Dsp.Complex[512];float peak=0;
            for(int j=0;j<512;j++){fft[j].X=window[j]*(float)NAudio.Dsp.FastFourierTransform.HannWindow(j,512);peak=Math.Max(peak,Math.Abs(window[j]));}
            NAudio.Dsp.FastFourierTransform.FFT(true,9,fft);
            var levels=new byte[256];
            for(int j=0;j<256;j++){double gain=j==0?2:4;double db=10*Math.Log10(gain*gain*(fft[j].X*fft[j].X+fft[j].Y*fft[j].Y)+1e-12);levels[j]=(byte)Math.Clamp((db+DisplayGainDb+80)*255/80,0,255);}
            Spectrum(levels,(int)Math.Round(Math.Clamp(20*Math.Log10(peak+1e-8),-100,0)),standard.LastSnr ?? weak.LastSnr);
        }
    }
    public event Action<byte[],bool,float?> Complete;
    public event Action<string> Status;
    public event Action<string> Failed;
    public Listener(MMDevice device){
        try{
            capture=new WasapiCapture(device); Configure(capture.WaveFormat);
            capture.DataAvailable+=Data;
            capture.RecordingStopped+=(s,e)=>{if(e.Exception!=null)Failed?.Invoke(e.Exception.Message);};
        }catch{Dispose();throw;}
    }
    internal Listener(WaveFormat format){try{Configure(format);}catch{Dispose();throw;}}
    void Configure(WaveFormat format){
            standard=new Decoder(PictureBench.FrameBytes);
            weak=new Decoder(PictureBench.WeakFrameBytes);
            buffer=new BufferedWaveProvider(format){ReadFully=false};
            samples=buffer.ToSampleProvider();
            if(samples.WaveFormat.Channels>1)samples=new MultiplexingSampleProvider(new[]{samples},1);
            samples=new WdlResamplingSampleProvider(samples,8000);
    }
    public void Start()=>capture.StartRecording();
    void Data(object sender,WaveInEventArgs e){
        Feed(e.Buffer,e.BytesRecorded);
    }
    internal void Feed(byte[] chunk,int size){
        buffer.AddSamples(chunk,0,size);
        int n;
        while((n=samples.Read(floats,0,floats.Length))>0){
            Analyze(floats,n);
            for(int i=0;i<n;i++)pcm[i]=(short)(Math.Clamp(floats[i],-1,1)*32767);
            standard.Feed(pcm,n,Accept);
            weak.Feed(pcm,n,Accept);
        }
    }
    sealed class Decoder : IDisposable {
        readonly IntPtr modem;
        readonly Queue<short> pending=new();
        readonly short[] block;
        readonly byte[] frame;
        public float? LastSnr {get;private set;}
        int samplesSinceSync;
        public Decoder(int frameBytes){
            frame=new byte[frameBytes];
            modem=PictureBench.Open(frameBytes);
            try{block=new short[PictureBench.freedv_get_n_max_modem_samples(modem)];}
            catch{PictureBench.freedv_close(modem);throw;}
        }
        public void Feed(short[] pcm,int count,Action<byte[],float?> accept){
            for(int i=0;i<count;i++)pending.Enqueue(pcm[i]);
            int needed;
            while(pending.Count >= (needed=PictureBench.NextInputSize(modem,block))){
                for(int i=0;i<needed;i++)block[i]=pending.Dequeue();
                int decoded=PictureBench.freedv_rawdatarx(modem,frame,block);
                PictureBench.freedv_get_modem_stats(modem,out int sync,out float snr);
                if(sync!=0 && float.IsFinite(snr)){LastSnr=snr;samplesSinceSync=0;}
                else if(LastSnr.HasValue && (samplesSinceSync+=needed)>16000)LastSnr=null;
                if(decoded==frame.Length)accept(frame,LastSnr);
            }
        }
        public void Dispose()=>PictureBench.freedv_close(modem);
    }
    internal void Accept(byte[] f,float? measuredSnr=null){
        if(BitConverter.ToUInt32(f)!=0x31505846)return;
        var key=(BitConverter.ToUInt32(f,4),BitConverter.ToUInt16(f,10),f.Length);
        int len=key.Item2&32767;if(len==0)len=32768;
        int payloadBytes=PictureBench.PayloadSize(f.Length);
        int count=(len+32+payloadBytes-1)/payloadBytes;
        ushort index=BitConverter.ToUInt16(f,8);if(index>=count)return;
        if(!transfers.TryGetValue(key,out var chunks)){
            if(transfers.Count>=16)transfers.Remove(transfers.Keys.First());
            transfers[key]=chunks=new();
        }
        chunks[index]=(byte[])f.Clone();Progress?.Invoke(len,chunks.Count,count,f.Length);Status?.Invoke($"Receiving picture · {chunks.Count} of {count} frames");
        if(chunks.Count==count){
            transfers.Remove(key);
            try{var data=PictureBench.Unpack(chunks.Values.ToArray(),out bool hybrid);Complete?.Invoke(data,hybrid,measuredSnr);}
            catch(InvalidDataException ex){Status?.Invoke(ex.Message);}
        }
    }
    public void Dispose(){
        if(capture!=null){capture.DataAvailable-=Data;capture.Dispose();capture=null;}
        standard?.Dispose();standard=null;weak?.Dispose();weak=null;
    }
}





