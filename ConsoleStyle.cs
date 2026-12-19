static class ConsoleStyle
{
    public static readonly Color Base = Color.FromArgb(27,28,26);
    public static readonly Color Panel = Color.FromArgb(46,48,44);
    public static readonly Color Surface = Color.FromArgb(61,63,58);
    public static readonly Color Well = Color.FromArgb(20,21,19);
    public static readonly Color Ink = Color.FromArgb(238,239,233);
    public static readonly Color Muted = Color.FromArgb(191,195,182);
    public static readonly Color Accent = Color.FromArgb(195,226,75);

    public static void StyleInputs(Control root)
    {
        foreach (Control c in root.Controls)
        {
            if (c is TabPage page) { page.UseVisualStyleBackColor=false; page.BackColor=Panel; }
            if (c is GroupBox) c.ForeColor=Ink;
            if (c is TextBox box) { box.BorderStyle=BorderStyle.FixedSingle; box.BackColor=Well; box.ForeColor=Ink; }
            if (c is ComboBox combo) { combo.FlatStyle=FlatStyle.Standard; combo.BackColor=SystemColors.Window; combo.ForeColor=SystemColors.WindowText; }
            if (c is ListBox list) { list.BorderStyle=BorderStyle.FixedSingle; list.BackColor=Well; list.ForeColor=Ink; }
            StyleInputs(c);
        }
    }
}
sealed class ConsoleTabs : TabControl
{
    public ConsoleTabs()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
        SizeMode=TabSizeMode.Normal; Padding=new Point(18,6); ItemSize=new Size(0,34);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics; g.Clear(ConsoleStyle.Base);
        using var active=new SolidBrush(ConsoleStyle.Surface);
        using var inactive=new SolidBrush(ConsoleStyle.Panel);
        using var accent=new SolidBrush(ConsoleStyle.Accent);
        for(int i=0;i<TabCount;i++)
        {
            var r=GetTabRect(i); r.Width-=2;
            bool selected=i==SelectedIndex;
            g.FillRectangle(selected?active:inactive,r);
            if(selected)g.FillRectangle(accent,r.Left,r.Bottom-3,r.Width,3);
            TextRenderer.DrawText(g,TabPages[i].Text,Font,r,selected?ConsoleStyle.Accent:ConsoleStyle.Ink,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            if(selected && Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(r,-4,-4),ConsoleStyle.Ink,ConsoleStyle.Surface);
        }
    }
}
sealed class PeakMeter : Control
{
    int? peak;
    public int? PeakDbfs {set {peak=value.HasValue?Math.Clamp(value.Value,-100,0):null;Invalidate();}}
    public PeakMeter(){DoubleBuffered=true;AccessibleName="Receive input peak";}

    internal static Color RangeColor(int dbfs)=>dbfs switch{
        < -40 => Color.LightBlue,
        <= -10 => Color.LimeGreen,
        _ => Color.Red
    };

    protected override void OnPaint(PaintEventArgs e)
    {
        if(Width<2)return;
        int X(int dbfs)=>(int)Math.Round((dbfs+100)*(Width-1)/100.0);
        int barHeight=LogicalToDeviceUnits(8);
        var g=e.Graphics;
        using var background=new SolidBrush(ConsoleStyle.Well);
        g.FillRectangle(background,0,0,Width,barHeight);
        for(int db=-100;db<=0;db++){
            int x=X(db),next=db==0?Width:X(db+1);
            using var brush=new SolidBrush(RangeColor(db));
            if(peak.HasValue && db<=peak.Value)g.FillRectangle(brush,x,0,next-x,barHeight);
            g.FillRectangle(brush,x,barHeight+1,next-x,LogicalToDeviceUnits(2));
        }
        for(int db=-100;db<=0;db+=10){
            int x=X(db);
            g.DrawLine(Pens.Gray,x,barHeight+3,x,barHeight+6);
            if(db is -100 or -40 or -20 or -10 or 0){
                string label=db.ToString();
                var size=TextRenderer.MeasureText(label,SystemFonts.MessageBoxFont,Size.Empty,TextFormatFlags.NoPadding);
                var pos=new Point(Math.Clamp(x-size.Width/2,0,Math.Max(0,Width-size.Width)),barHeight+6);
                TextRenderer.DrawText(g,label,SystemFonts.MessageBoxFont,pos,ConsoleStyle.Muted,TextFormatFlags.NoPadding);
            }
        }
        if(peak.HasValue)g.DrawLine(Pens.White,X(peak.Value),0,X(peak.Value),barHeight-1);
    }
}
sealed class ConsoleButton : Button
{
    bool hover,pressed;
    public ConsoleButton()
    {
        SetStyle(ControlStyles.UserPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
        FlatStyle=FlatStyle.Flat;
        UseVisualStyleBackColor=false;
        ForeColor=ConsoleStyle.Ink;
        Padding=new Padding(7,1,7,1);
        Height=28;
        AutoSize=true;
    }
    protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
    protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=e.Button==MouseButtons.Left;Invalidate();}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
    protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture)pressed=false;Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        if(Width<13||Height<13)return;
        g.Clear(Parent?.BackColor??ConsoleStyle.Panel);
        g.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        var bounds=new Rectangle(1,1,Width-3,Height-3);
        using var edge=new System.Drawing.Drawing2D.GraphicsPath();
        const int d=12;
        edge.AddArc(bounds.Left,bounds.Top,d,d,180,90);
        edge.AddArc(bounds.Right-d,bounds.Top,d,d,270,90);
        edge.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
        edge.AddArc(bounds.Left,bounds.Bottom-d,d,d,90,90);
        edge.CloseFigure();
        var top=Enabled&&hover?Color.FromArgb(99,104,92):Color.FromArgb(77,81,73);
        using var fill=new System.Drawing.Drawing2D.LinearGradientBrush(bounds,pressed?ConsoleStyle.Well:top,pressed?ConsoleStyle.Surface:ConsoleStyle.Well,90f);
        using var outline=new Pen(Enabled?FlatAppearance.BorderColor:ConsoleStyle.Surface);
        g.FillPath(fill,edge);g.DrawPath(outline,edge);
        TextRenderer.DrawText(g,Text,Font,bounds,Enabled?ForeColor:Color.FromArgb(162,164,156),TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
        if(Focused&&ShowFocusCues)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(bounds,-5,-4),ConsoleStyle.Ink,ConsoleStyle.Panel);
    }
}

sealed class ConsoleOption : RadioButton
{
    public ConsoleOption()
    {
        Appearance=Appearance.Button;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=1;
        FlatAppearance.CheckedBackColor=ConsoleStyle.Well;
        FlatAppearance.MouseOverBackColor=ConsoleStyle.Surface;
        BackColor=ConsoleStyle.Surface;
        UseVisualStyleBackColor=false;
        TextAlign=ContentAlignment.MiddleCenter;
        Margin=new Padding(2,1,3,1);
        Font=SystemFonts.MessageBoxFont;
        Padding=Padding.Empty;
        SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw,true);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var fill=Checked
            ? (Enabled?Color.FromArgb(164,184,99):Color.FromArgb(147,157,118))
            : (Enabled?ConsoleStyle.Surface:Color.FromArgb(51,52,49));
        var ink=Checked?Color.FromArgb(20,25,14):(Enabled?Color.White:Color.FromArgb(203,206,197));
        var bounds=ClientRectangle;
        e.Graphics.Clear(fill);
        ControlPaint.DrawBorder(e.Graphics,bounds,Checked?fill:Color.FromArgb(126,130,119),ButtonBorderStyle.Solid);
        using var selectedFont=Checked?new Font(Font,Font.Style | FontStyle.Bold):null;
        TextRenderer.DrawText(e.Graphics,Text,selectedFont??Font,bounds,ink,TextFormatFlags.HorizontalCenter |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
        if(Focused && ShowFocusCues)
            ControlPaint.DrawFocusRectangle(e.Graphics,Rectangle.Inflate(bounds,-3,-3),ink,fill);
    }

    protected override void OnCheckedChanged(EventArgs e)
    {
        base.OnCheckedChanged(e);
        Invalidate();
    }

    protected override void OnEnabledChanged(EventArgs e)
    {
        base.OnEnabledChanged(e);
        Invalidate();
    }
}

sealed class TxFader : Control
{
    int level=100;
    public event EventHandler ValueChanged;
    public int Value{
        get=>level;
        set{
            int next=Math.Clamp(value,0,100);
            if(next==level)return;
            level=next;Invalidate();ValueChanged?.Invoke(this,EventArgs.Empty);
            AccessibilityNotifyClients(AccessibleEvents.ValueChange,-1);
        }
    }
    public TxFader(){
        DoubleBuffered=true;TabStop=true;AccessibleRole=AccessibleRole.Slider;
        AccessibleName="TX Level";Cursor=Cursors.Hand;
        SetStyle(ControlStyles.Selectable|ControlStyles.ResizeRedraw,true);
    }
    protected override AccessibleObject CreateAccessibilityInstance()=>new FaderAccess(this);
    sealed class FaderAccess(TxFader owner):ControlAccessibleObject(owner){
        public override string Value{get=>owner.Value+"%";set{if(int.TryParse(value?.TrimEnd('%'),out int n))owner.Value=n;}}
    }
    int Inset=>LogicalToDeviceUnits(7);
    internal int LevelAt(int x)=>(int)Math.Round(100.0*(x-2)/Math.Max(1,Width-5));
    protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){Focus();Capture=true;Value=LevelAt(e.X);}}
    protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(Capture && e.Button==MouseButtons.Left)Value=LevelAt(e.X);}
    protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(e.Button==MouseButtons.Left)Capture=false;}
    protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);Value+=Math.Sign(e.Delta);}
    protected override bool IsInputKey(Keys key)=>key is Keys.Up or Keys.Down or Keys.Left or Keys.Right || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e){
        base.OnKeyDown(e);
        switch(e.KeyCode){
            case Keys.Up:case Keys.Right:Value++;break;
            case Keys.Down:case Keys.Left:Value--;break;
            case Keys.PageUp:Value+=10;break;
            case Keys.PageDown:Value-=10;break;
            case Keys.Home:Value=0;break;
            case Keys.End:Value=100;break;
            default:return;
        }
        e.Handled=true;
    }
    protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e){
        base.OnPaint(e);
        int left=0,right=Width-1,y=Height/2;
        if(Width<5)return;
        int x=2+(int)Math.Round((Width-5)*Value/100.0);
        using var track=new Pen(ConsoleStyle.Well,LogicalToDeviceUnits(3));
        e.Graphics.DrawLine(track,left,y,right,y);
        for(int tick=0;tick<=4;tick++){
            int mark=left+(right-left)*tick/4;
            e.Graphics.DrawLine(Pens.DimGray,mark,y+4,mark,y+7);
        }
        e.Graphics.FillRectangle(Brushes.WhiteSmoke,x-2,y-Inset,5,2*Inset+1);
        if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(e.Graphics,ClientRectangle,ConsoleStyle.Ink,BackColor);
    }
}
