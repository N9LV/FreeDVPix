using System.Diagnostics;

static class AttachmentPreview
{
    public static string RendererPath {get;set;}

    public static async Task<Bitmap> ReadPdf(string path,CancellationToken token){
        var start=new ProcessStartInfo(RendererPath){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true};
        start.ArgumentList.Add(path);
        using var process=Process.Start(start)??throw new IOException("Could not start the PDF renderer.");
        using var timeout=CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try{
            using var buffer=new MemoryStream();
            await process.StandardOutput.BaseStream.CopyToAsync(buffer,timeout.Token).ConfigureAwait(false);
            await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            if(process.ExitCode!=0 || buffer.Length==0)throw new IOException("Page preview unavailable");
            buffer.Position=0;
            using var page=Image.FromStream(buffer);
            return new Bitmap(page);
        }finally{
            if(!process.HasExited)process.Kill();
        }
    }

    public static string Kind(string path)=>Path.GetExtension(path).ToLowerInvariant() switch{
        ".zip"=>"ZIP archive", ".exe"=>"Windows executable", ".msi"=>"Windows installer",
        ".msix"=>"Windows app package", ".msixbundle"=>"Windows app bundle", ".mov"=>"MOV video",
        ".pdf"=>"PDF document", _=>"File attachment"
    };

    public static void Draw(Graphics graphics,Rectangle area,Font font,string path,string info){
        int width=Math.Min(460,area.Width-20),height=Math.Min(158,area.Height-12);
        if(width<40 || height<45)return;
        var card=new Rectangle(area.Left+(area.Width-width)/2,area.Top+(area.Height-height)/2,width,height);
        using var background=new SolidBrush(ConsoleStyle.Panel);
        graphics.FillRectangle(background,card);
        using var border=new Pen(ConsoleStyle.Muted);
        graphics.DrawRectangle(border,card);
        using var title=new Font(font,FontStyle.Bold);
        var text=Rectangle.Inflate(card,-14,-8);
        var flags=TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
        void Line(string value,int row,Font face,Color color){
            int h=text.Height/3;
            TextRenderer.DrawText(graphics,value,face,new Rectangle(text.X,text.Y+row*h,text.Width,h),color,flags);
        }
        Line(Kind(path),0,title,ConsoleStyle.Accent);
        Line(Path.GetFileName(path),1,title,ConsoleStyle.Ink);
        Line(info,2,font,ConsoleStyle.Muted);
    }
}
