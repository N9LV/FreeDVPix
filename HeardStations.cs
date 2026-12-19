using System.Text.Json;

sealed class HeardStations : GroupBox
{
    readonly Dictionary<string,Reception> latest=new();
    readonly ListView rows=new(){Dock=DockStyle.Fill,View=View.Details,FullRowSelect=true,
        BorderStyle=BorderStyle.None,BackColor=ConsoleStyle.Well,ForeColor=Color.LightGreen};
    readonly System.Windows.Forms.Timer clock=new(){Interval=1000};
    public HeardStations(){
        Dock=DockStyle.Top;Height=145;Padding=new Padding(6);
        rows.Columns.Add("Callsign",108);rows.Columns.Add("S/N",74);rows.Columns.Add("Last heard",100);
        Controls.Add(rows);Render();clock.Tick+=(s,e)=>Expire(DateTimeOffset.Now);clock.Start();
    }
    internal void Record(Reception report){
        string call=PictureInfo.Callsign(report.HeardCall);
        if(call.Length==0 || report.Time<=DateTimeOffset.Now.AddHours(-1))return;
        if(latest.TryGetValue(call,out var previous) && previous.Time>=report.Time)return;
        latest[call]=report;Render();
    }
    internal void Expire(DateTimeOffset now){
        var stale=latest.Where(pair=>pair.Value.Time<=now.AddHours(-1)).Select(pair=>pair.Key).ToArray();
        if(stale.Length==0)return;
        foreach(var call in stale)latest.Remove(call);
        Render();
    }
    void Render(){
        Text=$"Recently Heard ({latest.Count})";rows.BeginUpdate();
        try{
            rows.Items.Clear();
            foreach(var (call,report) in latest.OrderByDescending(pair=>pair.Value.Time)){
                string snr=report.Snr is float db?db.ToString("+0;-0;0")+" dB":"—";
                rows.Items.Add(new ListViewItem(new[]{call,snr,report.Time.ToLocalTime().ToString("HH:mm:ss")}));
            }
        }finally{rows.EndUpdate();}
    }
    public void Restore(string gallery){
        if(!Directory.Exists(gallery))return;
        foreach(var file in new DirectoryInfo(gallery).EnumerateFiles("*-RX-*.json")){
            if(file.LastWriteTimeUtc<DateTime.UtcNow.AddHours(-1))continue;
            try{var report=JsonSerializer.Deserialize<Reception>(File.ReadAllText(file.FullName));if(report!=null)Record(report);}
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or JsonException){}
        }
    }
    protected override void Dispose(bool disposing){if(disposing)clock.Dispose();base.Dispose(disposing);}
}
