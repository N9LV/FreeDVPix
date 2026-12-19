using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

sealed class AudioScope : Control
{
    const int Bins=256, Rows=112;
    const int DisplayBins=192; // 3000 Hz at 8000 samples/s and 512 FFT points.
    readonly Bitmap history=new(Bins,Rows,PixelFormat.Format32bppArgb);
    readonly int[] pixels=new int[Bins*Rows];
    readonly byte[] samples=new byte[Bins*Rows];
    readonly byte[] scale=new byte[256];
    int filledRows;
    internal double GainFactor {get;private set;}
    internal void SetGain(int value){
        GainFactor=Math.Pow(4,(Math.Clamp(value,0,100)-50)/50.0);
        for(int i=0;i<scale.Length;i++)scale[i]=(byte)Math.Min(255,Math.Round(i*GainFactor));
        RenderHistory();
    }
    readonly Color[] palette=new Color[256];
    bool active;
    public AudioScope(){
        DoubleBuffered=true;Height=215;Dock=DockStyle.Bottom;
        BackColor=ConsoleStyle.Well;ForeColor=ConsoleStyle.Muted;
        var stops=new[]{BackColor,Color.FromArgb(9,22,86),Color.FromArgb(0,66,203),Color.Cyan,Color.Yellow,Color.OrangeRed};
        for(int i=0;i<256;i++){
            double pos=i*(stops.Length-1)/255.0;int j=Math.Min((int)pos,stops.Length-2);
            var a=stops[j];var b=stops[j+1];double t=pos-j;
            palette[i]=Color.FromArgb((int)(a.R+t*(b.R-a.R)),(int)(a.G+t*(b.G-a.G)),(int)(a.B+t*(b.B-a.B)));
        }
        Reset();SetGain(50);
    }
    public void Reset(){active=false;Array.Fill(pixels,palette[0].ToArgb());Array.Clear(samples);filledRows=0;Invalidate();}
    public void UpdateFrame(byte[] bins){
        active=true;
        Array.Copy(samples,0,samples,Bins,samples.Length-Bins);
        bins.CopyTo(samples,0);filledRows=Math.Min(Rows,filledRows+1);
        Array.Copy(pixels,0,pixels,Bins,pixels.Length-Bins);
        for(int i=0;i<Bins;i++)pixels[i]=palette[scale[samples[i]]].ToArgb();
        PaintHistory();
    }
    void RenderHistory(){
        for(int i=0;i<filledRows*Bins;i++)pixels[i]=palette[scale[samples[i]]].ToArgb();
        PaintHistory();
    }
    void PaintHistory(){
        var bits=history.LockBits(new Rectangle(0,0,Bins,Rows),ImageLockMode.WriteOnly,history.PixelFormat);
        try{Marshal.Copy(pixels,0,bits.Scan0,pixels.Length);}finally{history.UnlockBits(bits);}
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e){
        var g=e.Graphics;int x=4,right=Width-4,top=8,bottom=Height/2,w=right-x,h=bottom-top;
        if(w<10 || h<8)return;
        using var grid=new Pen(Color.FromArgb(43,64,83)){DashStyle=DashStyle.Dot};
        for(int n=0;n<=4;n++){
            float y=top+n*h/4f;
            g.DrawLine(grid,x,y,right,y);
        }
        for(int n=0;n<=3;n++){
            float tick=x+n*w/3f;g.DrawLine(grid,tick,top,tick,bottom);
        }
        if(!active)return;
        var points=new PointF[DisplayBins+1];
        for(int i=0;i<=DisplayBins;i++)points[i]=new PointF(x+i*w/(float)DisplayBins,bottom-scale[samples[i]]*h/255f);
        using var path=new GraphicsPath();path.AddLines(points);path.AddLine(right,bottom,x,bottom);path.CloseFigure();
        using var fill=new LinearGradientBrush(new Rectangle(x,top,w,h),Color.FromArgb(106,25,232,155),Color.FromArgb(52,0,85,229),90f);
        g.FillPath(fill,path);
        using var stroke=new LinearGradientBrush(new Rectangle(x,top,w,h),Color.LimeGreen,Color.DeepSkyBlue,90f);
        using var pen=new Pen(stroke,1.5f);
        g.SmoothingMode=SmoothingMode.AntiAlias;g.DrawLines(pen,points);
        int y0=bottom+3;g.InterpolationMode=InterpolationMode.NearestNeighbor;
        g.DrawImage(history,new Rectangle(x,y0,w,Height-y0-3),new Rectangle(0,0,DisplayBins,Rows),GraphicsUnit.Pixel);
    }
    protected override void Dispose(bool disposing){if(disposing)history.Dispose();base.Dispose(disposing);}
}

sealed class SignalPanel : Panel
{
    readonly Label level=new(),txState=new(),rxState=new(),txSize=new(),rxSize=new(),txProgress=new(),rxProgress=new();
    readonly Label txFileBytes=new(){Text="—"},rxFileBytes=new(){Text="—"},txFileProgress=new(){Text="—"},rxFileProgress=new(){Text="—"};
    public void FileTransfer(bool tx,long bytes,int? percent,string state){
        (tx?txFileBytes:rxFileBytes).Text=bytes<1024*1024?$"{bytes:N0} B":$"{bytes/1048576.0:N2} MiB";
        (tx?txFileProgress:rxFileProgress).Text=percent.HasValue?$"{percent}%":state;
    }
    readonly Label decodedMode=new(){AccessibleName="Decoded picture mode",TextAlign=ContentAlignment.MiddleRight};
    readonly PeakMeter meter=new(){Dock=DockStyle.Fill};
    readonly TxFader output=new();
    readonly Label outputLabel;
    public event Action<int> OutputChanged;
    public int OutputLevel {get=>output.Value;set{output.Value=Math.Clamp(value,0,100);ShowOutput();}}
    void ShowOutput(){outputLabel.Text=output.Value==0?"TX Level   −∞ dB":$"TX Level   {20*Math.Log10(output.Value/100.0):F1} dB";}
    public SignalPanel(Control txType,Control txMode,Control listening,Control quality){
        Dock=DockStyle.Top;Height=512;Padding=new Padding(10,10,10,7);BackColor=ConsoleStyle.Panel;ForeColor=Color.WhiteSmoke;
        var table=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=17};Controls.Add(table);
        foreach(var width in new[]{37,32,31})table.ColumnStyles.Add(new(SizeType.Percent,width));
        foreach(var height in new[]{30,30,40,26,46,25,22,42,21,21,26,25,25,26,35,26,29})table.RowStyles.Add(new(SizeType.Absolute,height));
        void Cell(Control item,int col,int row,int span=1){
            item.Dock=DockStyle.Fill;table.Controls.Add(item,col,row);if(span>1)table.SetColumnSpan(item,span);
            if(item is Label l)l.AutoEllipsis=true;
        }
        Label L(string text)=>new(){Text=text};
        var headingFont=new Font("Segoe UI",12,FontStyle.Bold);
        Disposed+=(s,e)=>headingFont.Dispose();
        Label Heading(string text)=>new(){Text=text,ForeColor=ConsoleStyle.Accent,Font=headingFont};
        Cell(Heading("RX Mode"),0,0);Cell(listening,1,0,2);
        Cell(Heading("TX Type"),0,1);Cell(txType,1,1,2);
        Cell(Heading("DataC3"),0,2);Cell(txMode,1,2,2);
        Cell(Heading("Picture Quality"),0,3,3);Cell(quality,0,4,3);
        Cell(Heading("RX Monitor"),0,5);Cell(decodedMode,1,5,2);
        Cell(level,0,6,3);
        Cell(meter,0,7,3);meter.Margin=new Padding(2,0,2,10);
        Cell(L("TX status"),0,8);Cell(txState,1,8,2);
        Cell(L("RX status"),0,9);Cell(rxState,1,9,2);
        
        Cell(Heading("Transmit"),1,10);Cell(Heading("Receive"),2,10);
        Cell(Heading("Payload"),0,11);Cell(txSize,1,11);Cell(rxSize,2,11);
        Cell(Heading("Progress"),0,12);Cell(txProgress,1,12);Cell(rxProgress,2,12);
        Cell(Heading("File Size"),0,13);Cell(txFileBytes,1,13);Cell(rxFileBytes,2,13);
        Cell(Heading("Upload Status"),0,14);Cell(txFileProgress,1,14);Cell(rxFileProgress,2,14);
        outputLabel=Heading("");Cell(outputLabel,0,15,3);outputLabel.TextAlign=ContentAlignment.MiddleLeft;
        Cell(output,0,16,3);output.Margin=new Padding(meter.Margin.Left,3,meter.Margin.Right,6);ShowOutput();
        output.ValueChanged+=(s,e)=>{ShowOutput();OutputChanged?.Invoke(output.Value);};
        Tx("Idle","—","—");ResetRx();
    }
    public void ShowDecodedMode(int frameBytes){
        decodedMode.Text=frameBytes switch {
            PictureBench.FrameBytes=>"DataC1",
            PictureBench.WeakFrameBytes=>"Weak Signal DataC3",
            _=>""
        };
    }
    public void ReceiveFrame(int bytes,int got,int total,int frameBytes){
        ShowDecodedMode(frameBytes);
        Rx("Frames",$"{bytes:N0} B",$"{got*100/total}%");
    }
    public void ResetRx(){decodedMode.Text="";level.Text="RX peak   — dBFS";meter.PeakDbfs=null;Rx("Stopped","—","—");}
    public void Audio(int peak){level.Text=$"RX peak   {peak} dBFS";meter.PeakDbfs=peak;}
    public void Tx(string state,string bytes,string progress){txState.Text=state;txSize.Text=bytes;txProgress.Text=progress;}
    public void Rx(string state,string bytes,string progress){rxState.Text=state;rxSize.Text=bytes;rxProgress.Text=progress;}
}



