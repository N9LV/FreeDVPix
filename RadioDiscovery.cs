using System.Buffers.Binary;
using System.Net;
using System.Net.Sockets;
using System.Text;

sealed record DiscoveredRadio(string Model,string Name,IPAddress Address,string Serial,string Version,string Callsign){
    public string Details=>string.Join(Environment.NewLine,new[]{("Model",Model),("Name",Name),("Call sign",Callsign),("Version",Version),("Serial",Serial)}
        .Where(field=>!string.IsNullOrWhiteSpace(field.Item2)).Select(field=>$"{field.Item1}: {field.Item2}"));
    public override string ToString()=>string.IsNullOrEmpty(Name)?$"{Model} · {Address}":$"{Model} · {Name} · {Address}";
}

static class RadioDiscovery
{
    internal static DiscoveredRadio Parse(ReadOnlySpan<byte> packet){
        if(packet.Length<16 || (packet[0]&0xF8)!=0x38 ||
           BinaryPrimitives.ReadUInt32BigEndian(packet[4..])!=0x800 ||
           BinaryPrimitives.ReadUInt32BigEndian(packet[8..])!=0x1c2d ||
           BinaryPrimitives.ReadUInt32BigEndian(packet[12..])!=0x534cffff)return null;
        int end=4*BinaryPrimitives.ReadUInt16BigEndian(packet[2..]);
        int offset=16+((packet[1]&0xc0)!=0?4:0)+((packet[1]&0x30)!=0?8:0);
        if(end>packet.Length)return null;
        if((packet[0]&4)!=0)end-=4;
        if(end<=offset)return null;
        string model="",name="",ip="",serial="",version="",callsign="";
        foreach(var field in Encoding.UTF8.GetString(packet[offset..end]).TrimEnd('\0').Split(' ',StringSplitOptions.RemoveEmptyEntries)){
            int sep=field.IndexOf('=');
            if(sep<1)continue;
            var value=field[(sep+1)..];
            switch(field[..sep]){
                case "model":model=value;break;
                case "nickname":case "name":if(value.Length>0)name=value.Replace('_',' ');break;
                case "serial":serial=value;break;
                case "version":version=value;break;
                case "callsign":callsign=value;break;
                case "ip":ip=value;break;
            }
        }
        if(model.Length==0 || !IPAddress.TryParse(ip,out var address) || address.AddressFamily!=AddressFamily.InterNetwork ||
           address.Equals(IPAddress.Any) || address.GetAddressBytes()[0]>=224)return null;
        return new(model,name,address,serial,version,callsign);
    }
    public static async Task<DiscoveredRadio[]> Find(CancellationToken token){
        using var udp=new UdpClient(AddressFamily.InterNetwork);
        udp.ExclusiveAddressUse=false;
        udp.Client.SetSocketOption(SocketOptionLevel.Socket,SocketOptionName.ReuseAddress,true);
        udp.Client.Bind(new IPEndPoint(IPAddress.Any,4992));
        return await Listen(udp,TimeSpan.FromSeconds(5),token);
    }
    internal static async Task<DiscoveredRadio[]> Listen(UdpClient udp,TimeSpan duration,CancellationToken token){
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(duration);
        var found=new Dictionary<IPAddress,DiscoveredRadio>();
        try{
            while(true){
                var message=await udp.ReceiveAsync(timeout.Token).ConfigureAwait(false);
                var radio=Parse(message.Buffer);
                if(radio!=null)found[radio.Address]=radio;
            }
        }catch(OperationCanceledException)when(!token.IsCancellationRequested){}
        return found.Values.OrderBy(r=>r.Model).ThenBy(r=>r.Name).ThenBy(r=>r.Address.ToString()).ToArray();
    }
}
