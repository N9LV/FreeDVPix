using System.Diagnostics;
using System.Text.Json;
using NAudio.CoreAudioApi;
using NAudio.Wave;

static class Program
{
    static void LoadModem(){
        var assembly=typeof(Program).Assembly;
        var location=Path.Combine(Path.GetTempPath(),"FreeDVPix-Modem");
        foreach(var name in new[]{"libwinpthread-1.dll","libgcc_s_seh-1.dll","libcodec2.dll","FtpTransfer.exe","PdfPreview.exe"}){
            using var resource=assembly.GetManifestResourceStream(name)??throw new IOException("Missing "+name);
            using var bytes=new MemoryStream();resource.CopyTo(bytes);var data=bytes.ToArray();
            string digest=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));
            var dir=Path.Combine(location,digest);Directory.CreateDirectory(dir);
            var target=Path.Combine(dir,name);
            bool Matches()=>File.Exists(target) && System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(target)).SequenceEqual(Convert.FromHexString(digest));
            if(!Matches()){
                var temp=Path.Combine(dir,Guid.NewGuid().ToString("N"));
                try{File.WriteAllBytes(temp,data);try{File.Move(temp,target,true);}catch(IOException)when(Matches()){}}
                finally{if(File.Exists(temp))File.Delete(temp);}
            }
            if(name=="libcodec2.dll")PictureBench.Load(target);
            else if(name=="PdfPreview.exe")AttachmentPreview.RendererPath=target;
            else if(name=="FtpTransfer.exe")ServerFiles.ClientPath=target;
            else System.Runtime.InteropServices.NativeLibrary.Load(target);
        }
    }
    [STAThread] static int Main(string[] args){
        try{
            LoadModem();
            ApplicationConfiguration.Initialize();
            if(args.Length==2 && args[0]=="--bench-test"){Bench.Run(args[1]);return 0;}
            Application.Run(new Desk());return 0;
        }catch(Exception ex){
            if(args.Length>0)File.WriteAllText(args.Last()+".error",ex.ToString());
            else MessageBox.Show(ex.Message,"FreeDVPix");
            return 1;
        }
    }
}
sealed class Desk:Form
{
    readonly string DataDir;
    readonly StationStorage storage;
    string Gallery=>Path.Combine(DataDir,"Pictures");
    string TxFolder=>string.IsNullOrWhiteSpace(station.TxArchive)?DefaultTxFolder:station.TxArchive;
    string DefaultTxFolder=>Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"TXPixs");
    string RxFolder=>string.IsNullOrWhiteSpace(station.RxArchive)?DefaultRxFolder:station.RxArchive;
    string DefaultRxFolder=>Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"RXPixs");
    string DefaultAppsFolder=>Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"RXApps");
    string AppsFolder=>string.IsNullOrWhiteSpace(station.RxApps)?DefaultAppsFolder:station.RxApps;
    string AppHistoryFolder=>Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"ApplicationHistory");
    string TextHistoryFolder=>Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"TextHistory");
    CancellationTokenSource pdfPreview;
    string attachmentInfo="";
    string applicationPath,discoveredDetails="";
    bool cleaningFtp,refreshingPorts;
    sealed class PttChoice : ComboBox{
        public PttChoice(){DropDownStyle=ComboBoxStyle.DropDownList;}
        protected override void OnMouseWheel(MouseEventArgs e){
            if(DroppedDown){base.OnMouseWheel(e);return;}
            if(e is HandledMouseEventArgs wheel)wheel.Handled=true;
        }
    }
    string displayedRxPath;
    ComboBox tx=Choice(),rx=Choice();
    readonly CheckBox serialPtt=new(){Text="Use COM-port PTT",AutoSize=true};
    readonly CheckBox flexPtt=new(){Text="Use FlexRadio network PTT and DAX",AutoSize=true};
    readonly Label radioInfo=new(){AutoSize=true,MaximumSize=new Size(190,0),UseMnemonic=false,ForeColor=ConsoleStyle.Muted};
    readonly TextBox customTx=new(){Width=300},customRx=new(){Width=300};
    readonly ComboBox catProfile=new PttChoice(),comPort=new PttChoice(),baud=new PttChoice(),bits=new PttChoice(),stopBits=new PttChoice(),parity=new PttChoice(),handshake=new PttChoice(),dtr=new PttChoice(),rts=new PttChoice();
    readonly FlowLayoutPanel mode=new(){WrapContents=false,Margin=Padding.Empty,AccessibleName="TX Type"};
    readonly FlowLayoutPanel lowPowerOptions=new(){WrapContents=false,Margin=Padding.Empty,AccessibleName="DataC3"};
    readonly RadioButton weakSignal=new ConsoleOption(){Text="On",AutoSize=true,AccessibleName="DataC3 on"};
    readonly RadioButton lowPowerOff=new ConsoleOption(){Text="Off",AutoSize=true,Checked=true,AccessibleName="DataC3 off"};
    readonly RadioButton normal=new ConsoleOption(){Text="Normal",AutoSize=true,Checked=true};
    readonly RadioButton hybridFtp=new ConsoleOption(){Text="Hybrid FTP",AutoSize=true};
    TextBox host=new(),upload=new(),download=new(),user=new(),password=new(){UseSystemPasswordChar=true},caption=new(){MaxLength=100};
    TextBox digiHost=new(),digiUser=new(),digiPass=new(){UseSystemPasswordChar=true},digiFolder=new(),digiUrl=new();
    CheckBox rememberTx=new(){Text="Remember password",AutoSize=true},rememberDigi=new(){Text="Remember password",AutoSize=true};
    CheckBox digiOn=new(){Text="Publish received pictures",AutoSize=true},digiTls=new(){Text="Use explicit FTPS",AutoSize=true};
    CheckBox tls=new(){Text="Use explicit FTPS",AutoSize=true};
    PictureBox preview=Picture(),received=Picture();
    readonly RadioButton lowerSidebandId=new ConsoleOption(){Text="LSB",AutoSize=true};
    readonly RadioButton upperSidebandId=new ConsoleOption(){Text="USB",AutoSize=true};
    readonly CheckBox idAfterPicture=new(){Text="Send CW and waterfall ID after each picture",AutoSize=true};
    readonly TextBox stationCall=new(){MaxLength=24};
    readonly Label receivedInfo=InfoLine();
    static Label InfoLine()=>new(){Dock=DockStyle.Bottom,Height=32,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Padding=new Padding(6,0,6,0),BackColor=ConsoleStyle.Surface,ForeColor=Color.WhiteSmoke};
    Label status=new(){AutoSize=true},details=InfoLine();
    ListBox rxHistory=new(),txHistory=new();
    TabControl tabs=new ConsoleTabs(){Dock=DockStyle.Fill};
    readonly AudioScope scope=new();
    readonly HeardStations heard=new();
    readonly SignalPanel monitor;
    readonly FlowLayoutPanel pictureSize=new(){WrapContents=false,Margin=Padding.Empty,AccessibleName="Picture Quality"};
    TxAudioLevel liveOutput;
    Button send,cancel,choose,selectFile,idLsb,idUsb;
    readonly FlowLayoutPanel listening=new(){WrapContents=false,Margin=Padding.Empty,AccessibleName="RX Mode"};
    readonly RadioButton listenOn=new ConsoleOption(){Text="On",AutoSize=true,AccessibleName="RX Mode on"};
    readonly RadioButton listenOff=new ConsoleOption(){Text="Off",AutoSize=true,Checked=true,AccessibleName="RX Mode off"};

    TabPage settings=new("Station Settings"), transmit=new("TX"){Padding=new Padding(8)};
    readonly TabPage textPage=new("Text"){Padding=new Padding(16)};
    readonly TextBox draft=new(){Multiline=true,AcceptsReturn=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
        AccessibleName="Outgoing text",MaxLength=RadioText.MaxCharacters,PlaceholderText="Write a message to transmit over RF…"};
    readonly TextBox textRx=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,
        AccessibleName="Received messages"};
    readonly Queue<string> receivedMessages=new();
    Button sendText;
    readonly TextBox txArchive=new(),rxArchive=new(),rxApps=new();
    MMDeviceEnumerator devices=new();
    Listener listener; CancellationTokenSource sending;
    bool testingAudio,stoppingTest;
    readonly TextBox serialTestResult=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Width=335,Height=62,AccessibleName="COM test result",Text="Test results appear here."};
    readonly TextBox flexTestResult=new(){Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Width=335,Height=62,AccessibleName="FlexRadio test result",Text="Test results appear here."};
    CancellationTokenSource lifetime=new();
    Station station=new();Image original;byte[] prepared;
    static ComboBox Choice()=>new(){DropDownStyle=ComboBoxStyle.DropDownList,Width=360};
    static PictureBox Picture()=>new(){Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=ConsoleStyle.Well};
    static Button Btn(string label,EventHandler action){
        var b=new ConsoleButton{Text=label};b.FlatAppearance.BorderColor=Color.FromArgb(99,103,91);b.FlatAppearance.MouseOverBackColor=Color.FromArgb(79,83,72);b.Click+=action;return b;
    }
    static FlowLayoutPanel Bar()=>new(){AutoSize=true,Dock=DockStyle.Top,WrapContents=false,Padding=new Padding(2)};
    static GroupBox Group(string title,Control c){var g=new GroupBox{Text=title,Dock=DockStyle.Fill,Padding=new Padding(8)};g.Controls.Add(c);return g;}
    public Desk(string dataDir=null){
        monitor=new SignalPanel(mode,lowPowerOptions,listening,pictureSize);
        DataDir=dataDir??Path.Combine(AppContext.BaseDirectory,"Station");storage=new StationStorage(DataDir,dataDir==null?null:Path.Combine(dataDir,"test-user"));
        Directory.CreateDirectory(DefaultRxFolder);
        Directory.CreateDirectory(DefaultTxFolder);
        Directory.CreateDirectory(DefaultAppsFolder);
        station=storage.Read();
        Text="FreeDVPix "+Application.ProductVersion;ClientSize=new Size(1200,760);MinimumSize=new Size(930,640);
        Font=new Font("Segoe UI",10);Padding=new Padding(8);BackColor=ConsoleStyle.Base;ForeColor=ConsoleStyle.Ink;
        var air=new TabPage("RX"){Padding=new Padding(8)};
        var archive=transmit;
        var rail=new Panel{Dock=DockStyle.Left,Width=350,Padding=new Padding(0,0,10,0),AutoScroll=true};
        var actions=new TableLayoutPanel{Dock=DockStyle.Top,Height=104,ColumnCount=2,RowCount=3,
            GrowStyle=TableLayoutPanelGrowStyle.FixedSize,BackColor=ConsoleStyle.Panel,Padding=new Padding(6,6,6,2)};
        for(int column=0;column<2;column++)actions.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,156));
        for(int row=0;row<3;row++)actions.RowStyles.Add(new RowStyle(SizeType.Absolute,32));
        details.Visible=details.Text.Length>0;
        details.TextChanged+=(s,e)=>details.Visible=details.Text.Length>0;
        scope.Dock=DockStyle.Top;scope.Height=180;
        var gainBar=new Panel{Dock=DockStyle.Top,Height=36,Padding=new Padding(8,2,8,3),BackColor=ConsoleStyle.Panel};
        var gainLabel=new Label{Dock=DockStyle.Left,Width=150,TextAlign=ContentAlignment.MiddleLeft,ForeColor=ConsoleStyle.Accent};
        var gain=new TxFader{Dock=DockStyle.Fill,AccessibleName="PAN Gain",Value=Math.Clamp(station.DisplayGain,0,100)};
        gainBar.Controls.Add(gain);gainBar.Controls.Add(gainLabel);
        void DisplayGain(){
            scope.SetGain(gain.Value);
            gainLabel.Text=$"PAN Gain:   {scope.GainFactor:0.##}×";
        }
        DisplayGain();
        gain.ValueChanged+=(s,e)=>{
            DisplayGain();station=station with{DisplayGain=gain.Value};
            try{storage.Update(current=>current with{DisplayGain=gain.Value});}
            catch(Exception ex){status.Text="Display gain active. Could not save setting: "+ex.Message;}
        };
        rail.Controls.Add(heard);rail.Controls.Add(gainBar);rail.Controls.Add(scope);rail.Controls.Add(monitor);rail.Controls.Add(actions);
        Controls.Add(tabs);Controls.Add(rail);
        var footer=new TableLayoutPanel{Dock=DockStyle.Bottom,Height=Font.Height+9,ColumnCount=3,RowCount=1,ForeColor=ConsoleStyle.Muted};
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,0));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,0));
        status.AutoSize=false;status.AutoEllipsis=true;status.Dock=DockStyle.Fill;status.TextAlign=ContentAlignment.MiddleLeft;status.UseMnemonic=false;
        footer.Controls.Add(status,0,0);
        void AudioReadout(string title,ComboBox selection,int column){
            var label=new Label{AccessibleName=title,AutoEllipsis=true,Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false};
            footer.Controls.Add(label,column,0);
            void Fit()=>footer.ColumnStyles[column].Width=Math.Min(footer.ClientSize.Width/3,TextRenderer.MeasureText(label.Text,label.Font).Width+label.Margin.Horizontal+6);
            void Update(){label.Text=title+" · "+(selection.SelectedItem?.ToString()??"None selected");Fit();}
            footer.SizeChanged+=(s,e)=>Fit();selection.SelectedIndexChanged+=(s,e)=>Update();Update();
        }
        AudioReadout("RX Input",rx,1);AudioReadout("TX Output",tx,2);Controls.Add(footer);
        var heading=new Label{Dock=DockStyle.Top,Height=42,Text=this.Text,TextAlign=ContentAlignment.MiddleLeft,Padding=new Padding(8,0,0,0),Font=new Font("Segoe UI Semibold",16),ForeColor=ConsoleStyle.Accent};Controls.Add(heading);
        tabs.TabPages.AddRange(new[]{air,archive,textPage,HistoryPage("RX History",rxHistory),HistoryPage("TX History",txHistory),settings,OperatorHelp.Create()});
        tabs.SelectedIndexChanged+=(s,e)=>{if(send!=null)Ready();};
        var textActions=Bar();
        sendText=Btn("Send Text",async(s,e)=>await Send(text:draft.Text));
        var count=new Label{AutoSize=true,Margin=new Padding(12,8,2,2),ForeColor=ConsoleStyle.Muted};
        void UpdateDraft(){count.Text=$"{draft.TextLength:N0} / {RadioText.MaxCharacters:N0}";if(send!=null)Ready();}
        draft.TextChanged+=(s,e)=>UpdateDraft();UpdateDraft();
        textActions.Controls.Add(sendText);textActions.Controls.Add(count);
        var panes=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2};
        panes.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        panes.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        panes.RowStyles.Add(new RowStyle(SizeType.Percent,50));
        var composer=Group("Text TX",draft);composer.Controls.Add(textActions);
        panes.Controls.Add(composer,0,0);panes.Controls.Add(Group("Text RX",textRx),0,1);
        textPage.Controls.Add(panes);
        air.Controls.Add(Group("Received Picture",received));air.Controls.Add(receivedInfo);archive.Controls.Add(Group("Transmit Preview",preview));archive.Controls.Add(details);
        var rxMenu=new ContextMenuStrip();
        var forwardPicture=rxMenu.Items.Add("Send to TX Screen",null,(s,e)=>{
            if(sending==null && received.Image is Image image)SetPicture(image);
        });
        var clearPicture=rxMenu.Items.Add("Remove from screen",null,(s,e)=>ClearReceivedPicture());
        var deletePicture=rxMenu.Items.Add("Delete picture from RX folder…",null,(s,e)=>{
            var path=displayedRxPath;
            if(path!=null && MessageBox.Show(this,$"Delete {Path.GetFileName(path)} from the RX folder?",
                "Delete received picture",MessageBoxButtons.YesNo,MessageBoxIcon.Question,MessageBoxDefaultButton.Button2)==DialogResult.Yes)
                DeleteReceivedPicture(path);
        });
        rxMenu.Opening+=(s,e)=>{forwardPicture.Enabled=received.Image!=null && sending==null;clearPicture.Enabled=received.Image!=null;deletePicture.Enabled=displayedRxPath!=null;};
        received.ContextMenuStrip=rxMenu;
        received.Disposed+=(s,e)=>rxMenu.Dispose();
        var fileBar=Bar();
        selectFile=Btn("Select File",(s,e)=>OpenPicture(attachments:true));
        fileBar.Controls.Add(selectFile);archive.Controls.Add(fileBar);
        preview.Disposed+=(s,e)=>{pdfPreview?.Cancel();preview.Image?.Dispose();};
        choose=Btn("Select Pix",(s,e)=>OpenPicture());
        const string loadHint="Click here or choose Select Pix to open a picture.\nPress Ctrl+V to paste a copied picture.\n\nClick Select File to browse for an attachment, or drag a file here.";
        preview.AccessibleDescription=loadHint;
        preview.Paint+=(s,e)=>{
            if(preview.Image!=null)return;
            var area=Rectangle.Inflate(preview.ClientRectangle,-12,-8);
            if(applicationPath!=null){
                AttachmentPreview.Draw(e.Graphics,area,preview.Font,applicationPath,attachmentInfo);
                return;
            }
            if(area.Width>0 && area.Height>0)
                TextRenderer.DrawText(e.Graphics,loadHint,preview.Font,area,ConsoleStyle.Ink,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        };
        preview.Cursor=Cursors.Hand;
        preview.Click+=(s,e)=>{if(sending==null)OpenPicture();};
        var tools=new ContextMenuStrip();
        tools.Items.Add("Paste picture",null,(s,e)=>PastePicture());
        tools.Items.Add("Export picture as WAV…",null,async(s,e)=>await SaveRecording());
        tools.Items.Add("Decode WAV…",null,async(s,e)=>await LoadRecording());
        tools.Items.Add("Clean up FTP server…",null,async(s,e)=>await CleanFtp());
        var more=Btn("Pix Tools",(s,e)=>tools.Show((Control)s,new Point(0,((Control)s).Height)));
        tools.Opening+=(s,e)=>e.Cancel=sending!=null || cleaningFtp;
        preview.AllowDrop=true;
        preview.ContextMenuStrip=tools;
        tools.Items.Insert(0,new ToolStripMenuItem("Copy TX picture",null,(s,e)=>{if(preview.Image!=null)Clipboard.SetImage(preview.Image);}));
        KeyPreview=true;
        KeyDown+=(s,e)=>{
            if(tabs.SelectedTab!=transmit || sending!=null)return;
            if(e.KeyData==(Keys.Control|Keys.V)){e.SuppressKeyPress=true;PastePicture();}
            if(e.KeyData==(Keys.Control|Keys.C) && preview.Image!=null){e.SuppressKeyPress=true;Clipboard.SetImage(preview.Image);}
        };
        preview.DragEnter+=(s,e)=>e.Effect=sending==null && (e.Data.GetDataPresent(DataFormats.FileDrop) || e.Data.GetDataPresent(DataFormats.Bitmap))?DragDropEffects.Copy:DragDropEffects.None;
        preview.DragDrop+=(s,e)=>{try{if(e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length>0){SelectDroppedFile(paths[0]);}else if(e.Data.GetData(DataFormats.Bitmap) is Image bitmap)SetPicture(bitmap);}catch(Exception ex){status.Text=ex.Message;}};
        mode.AccessibleName="TX Type";
        mode.Controls.AddRange(new Control[]{normal,hybridFtp});

        send=Btn("TX Send",async(s,e)=>await Send(text:tabs.SelectedTab==textPage?draft.Text:null));cancel=Btn("TX Cancel",(s,e)=>{
            if(testingAudio){status.Text="Stopping test · requesting receive…";if(serialPtt.Checked)LogPttTest(status.Text);}
            sending?.Cancel();
        });
        idLsb=Btn("ID on LSB",async(s,e)=>await Send(manualIdLsb:true));
        idUsb=Btn("ID on USB",async(s,e)=>await Send(manualIdLsb:false));
        lowPowerOptions.Controls.AddRange(new Control[]{weakSignal,lowPowerOff});
        listening.Controls.AddRange(new Control[]{listenOn,listenOff});
        foreach(var group in new[]{mode,lowPowerOptions,listening}){
            for(int i=0;i<group.Controls.Count;i++){
                var option=group.Controls[i];
                option.AutoSize=false;
                option.Size=new Size(i==0?59:79,24);
            }
        }
        listenOn.Click+=(s,e)=>SetListening(true);listenOff.Click+=(s,e)=>SetListening(false);
        foreach(var control in new Control[]{choose,send,cancel,more,idLsb,idUsb}){control.AutoSize=false;control.Size=new Size(150,28);control.Margin=new Padding(3,2,3,2);}
        actions.Controls.Add(send,0,0);actions.Controls.Add(cancel,1,0);

        choose.Margin=more.Margin=new Padding(3,0,3,2);
        actions.Controls.Add(choose,0,1);actions.Controls.Add(more,1,1);
        actions.Controls.Add(idLsb,0,2);actions.Controls.Add(idUsb,1,2);
        var table=new TableLayoutPanel{Anchor=AnchorStyles.Top|AnchorStyles.Left,AutoSize=true,
            AutoSizeMode=AutoSizeMode.GrowAndShrink,ColumnCount=3,Padding=new Padding(6)};
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,122));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,304));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,426));
        settings.AutoScroll=true;settings.Controls.Add(table);
        void Row(string label,Control c){int i=table.RowCount++;table.Controls.Add(new Label{AutoSize=true,Text=label,Margin=new Padding(3,7,12,3)},0,i);table.Controls.Add(c,1,i);c.Width=295;}
        TableLayoutPanel Section(string title,int rightRow=-1){
            var group=new GroupBox{Text=title,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Fill,Padding=new Padding(10),Margin=new Padding(3,3,3,7)};
            var fields=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,
                Location=group.DisplayRectangle.Location,ColumnCount=2};
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            group.Controls.Add(fields);
            if(rightRow>=0)table.Controls.Add(group,2,rightRow);
            else{table.Controls.Add(group,0,table.RowCount++);table.SetColumnSpan(group,2);}
            return fields;
        }
        void AddField(TableLayoutPanel fields,string name,Control control){
            int row=fields.RowCount++;
            fields.Controls.Add(new Label{AutoSize=true,Text=name,Margin=new Padding(3,6,10,3)},0,row);
            fields.Controls.Add(control,1,row);
        }
        Button SaveButton()=>Btn("Save Settings",(s,e)=>Save());
        var topSave=SaveButton();
        topSave.Margin=new Padding(3,3,3,16);
        table.Controls.Add(topSave,0,table.RowCount++);table.SetColumnSpan(topSave,2);
        stationCall.PlaceholderText="Enter Call Sign";
        Row("Station Call Sign",stationCall);
        TableLayoutPanel Selector(string title,ComboBox choice,int width){
            var row=new TableLayoutPanel{Width=width,Height=34,ColumnCount=2,RowCount=1,Margin=new Padding(3),Padding=Padding.Empty};
            row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var open=Btn("Choose…",(s,e)=>{choice.Focus();choice.DroppedDown=true;});
            choice.AccessibleName=title;open.AccessibleName="Choose "+title;
            choice.Anchor=AnchorStyles.Left|AnchorStyles.Right;choice.Margin=new Padding(0,0,6,0);
            open.Anchor=AnchorStyles.Right;open.Margin=Padding.Empty;
            row.Controls.Add(choice,0,0);row.Controls.Add(open,1,0);return row;
        }
        foreach(var (title,choice) in new[]{("TX Output",tx),("RX Input",rx)}){
            var selector=Selector(title,choice,295);Row(title,selector);
            var label=table.GetControlFromPosition(0,table.RowCount-1);
            label.Anchor=AnchorStyles.Left;label.Margin=new Padding(3,0,6,choice==rx?12:0);
            if(choice==rx)selector.Margin=new Padding(3,3,3,15);
        }
        int pttRow=table.RowCount;
        var flex=Section("Flex Radio Setup");
        flex.Controls.Add(flexPtt,0,flex.RowCount++);flex.SetColumnSpan(flexPtt,2);host.Width=205;AddField(flex,"IP or hostname",host);
        var addressRow=Bar();
        var flexAudio=Btn("Test TX Audio",async(s,e)=>await TestTxAudio());flexAudio.AccessibleName="Test FlexRadio TX audio";
        var findRadio=Btn("Find Radio",async(s,e)=>{
            flexAudio.Enabled=false;
            try{await FindRadio((Button)s);}finally{if(!flexAudio.IsDisposed)flexAudio.Enabled=true;}
        });
        addressRow.Controls.Add(findRadio);addressRow.Controls.Add(flexAudio);
        AddField(flex,"",addressRow);
        AddField(flex,"Radio information",radioInfo);
        flex.Controls.Add(flexTestResult,0,flex.RowCount++);flex.SetColumnSpan(flexTestResult,2);
        host.TextChanged+=(s,e)=>{discoveredDetails="";radioInfo.Text="Use Find Radio to load details.";};
        radioInfo.Text="Use Find Radio to load details.";
        var serial=Section("PTT Method",pttRow);
        foreach(var control in new Control[]{comPort,catProfile,customTx,customRx,baud,bits,parity,stopBits,handshake,dtr,rts})control.Width=162;
        catProfile.DropDownWidth=320;
        serial.Controls.Add(serialPtt,0,serial.RowCount++);serial.SetColumnSpan(serialPtt,2);
        AddField(serial,"COM port",Selector("COM port",comPort,235));AddField(serial,"CAT commands",Selector("CAT commands",catProfile,235));catProfile.Items.AddRange(SerialPtt.Profiles);
        AddField(serial,"Custom TX command",customTx);AddField(serial,"Custom RX command",customRx);
        void UpdateCustom(){
            foreach(var field in new[]{customTx,customRx}){
                field.PlaceholderText="Exact ASCII or hex: 54 58 3B";
                field.Enabled=serialPtt.Checked && catProfile.Text==SerialPtt.Custom;
                serial.GetControlFromPosition(0,serial.GetRow(field)).Enabled=field.Enabled;
            }
        }
        catProfile.SelectedIndexChanged+=(s,e)=>UpdateCustom();
        AddField(serial,"Baud rate",Selector("Baud rate",baud,235));AddField(serial,"Data bits",Selector("Data bits",bits,235));
        AddField(serial,"Parity",Selector("Parity",parity,235));AddField(serial,"Stop bits",Selector("Stop bits",stopBits,235));AddField(serial,"Handshake",Selector("Handshake",handshake,235));
        dtr.Items.AddRange(["Low","High"]);rts.Items.AddRange(["Low","High"]);
        AddField(serial,"DTR",Selector("DTR",dtr,235));
        var rtsSelector=Selector("RTS",rts,235);var rtsRow=new Panel{Width=235,Height=rtsSelector.Height};
        rtsSelector.Dock=DockStyle.Fill;
        
        var automaticRts=new Label{Text="Automatic (RTS/CTS)",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft};
        rtsRow.Controls.Add(rtsSelector);rtsRow.Controls.Add(automaticRts);
        AddField(serial,"RTS",rtsRow);
        void UpdateRts(){
            bool automatic=handshake.Text.Contains("RTS/CTS");
            rtsSelector.Visible=!automatic;rts.Enabled=!automatic;automaticRts.Visible=automatic;
        }
        handshake.SelectedIndexChanged+=(s,e)=>UpdateRts();
        foreach(var rate in SerialPtt.Rates)baud.Items.Add(rate);
        bits.Items.AddRange([5,6,7,8]);stopBits.Items.AddRange(["1","1.5","2"]);
        handshake.Items.AddRange(SerialPtt.Handshakes);parity.Items.AddRange(SerialPtt.Parities);
        comPort.DropDown+=(s,e)=>RefreshPorts(comPort.Text);
        var testButtons=Bar();
        testButtons.Controls.Add(Btn("Test TX Audio",async(s,e)=>await TestTxAudio()));
        testButtons.Controls.Add(Btn("Test CAT",async(s,e)=>await TestCat()));
        testButtons.Controls.Add(Btn("Stop Test",async(s,e)=>await StopSerialTest()));
        serial.Controls.Add(testButtons,0,serial.RowCount++);serial.SetColumnSpan(testButtons,2);
        serial.Controls.Add(serialTestResult,0,serial.RowCount++);serial.SetColumnSpan(serialTestResult,2);
        void SelectPtt(bool useFlex){
            flexPtt.Checked=useFlex;
            serialPtt.Checked=!useFlex;
            foreach(Control field in flex.Controls)if(flex.GetRow(field)>0)field.Enabled=useFlex;
            foreach(Control field in serial.Controls)if(serial.GetRow(field)>0)field.Enabled=!useFlex;
            UpdateCustom();
        }
        flexPtt.CheckedChanged+=(s,e)=>SelectPtt(flexPtt.Checked);
        serialPtt.CheckedChanged+=(s,e)=>SelectPtt(!serialPtt.Checked);
        int serverRow=table.RowCount;
        void ServerGroup(string title,bool digi){
            var fields=Section(title,digi?serverRow:-1);
            void Field(string name,Control control)=>AddField(fields,name,control);
            var addr=digi?digiHost:upload;var account=digi?digiUser:user;var secret=digi?digiPass:password;
            account.PlaceholderText="Call Sign";secret.PlaceholderText="Password";
            addr.Width=account.Width=220;secret.Width=155;Field("FTP address",addr);Field("User name",account);
            var passRow=Bar();passRow.Controls.Add(secret);var show=new CheckBox{Text="Show",AutoSize=true};show.CheckedChanged+=(s,e)=>secret.UseSystemPasswordChar=!show.Checked;show.Checked=string.IsNullOrEmpty(digi?station.DigiPasswordBlob:station.TxPasswordBlob);passRow.Controls.Add(show);Field("Password",passRow);Field("",digi?rememberDigi:rememberTx);
            var path=digi?digiFolder:download;path.Width=220;Field(digi?"Folder":"URL",path);
            if(digi){digiUrl.Width=220;Field("URL",digiUrl);}
            Field("Connection",digi?digiTls:tls);
            if(digi)Field("Latest RX",digiOn);
            var test=Btn("Test connection",async(s,e)=>{
                var button=(Button)s;button.Enabled=false;
                try{using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(30));
                    var profile=Snapshot();
                    await ServerFiles.List(ServerFiles.FtpFolder(addr.Text,digi?path.Text:""),account.Text,secret.Text,(digi?digiTls:tls).Checked,timeout.Token);
                    if(!digi || digiUrl.Text.Trim().Length>0)await ServerFiles.CheckPublic(Transfer.DownloadRoot(digi?profile with{Download=profile.DigiUrl,User=profile.DigiUser}:profile),timeout.Token);
                    status.Text=digi?"Digi-Sites login and folder listing passed.":"TX server login, directory listing and public URL passed.";
                }catch(Exception ex){status.Text=title+" · "+ex.Message;}finally{button.Enabled=true;}
            });Field("",test);
        }
        ServerGroup("TX Image Server",false);ServerGroup("Upload to Digi-Sites",true);
        var pictures=Section("Picture Options");
        table.SetColumnSpan(pictures.Parent,3);pictures.ColumnCount=3;
        pictures.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var orientation=Bar();orientation.Controls.AddRange(new Control[]{lowerSidebandId,upperSidebandId});
        AddField(pictures,"Picture Caption",caption);caption.Width=195;
        AddField(pictures,"Automatic ID",idAfterPicture);AddField(pictures,"Automatic ID orientation",orientation);
        void FolderPicker(string label,TextBox field,string defaultPath){
            var actions=Bar();
            actions.Controls.Add(Btn("Browse…",(s,e)=>{
                using var picker=new FolderBrowserDialog{Description=label,SelectedPath=field.Text};
                if(picker.ShowDialog(this)==DialogResult.OK)field.Text=picker.SelectedPath;
            }));
            var reset=Btn("Use Default",(s,e)=>field.Text=defaultPath);
            reset.AccessibleName="Use default "+label;
            actions.Controls.Add(reset);
            field.AccessibleName=label;field.Width=370;
            AddField(pictures,label,field);
            pictures.Controls.Add(actions,2,pictures.GetRow(field));
        }
        FolderPicker("TX sent picture folder",txArchive,DefaultTxFolder);
        FolderPicker("RX received picture folder",rxArchive,DefaultRxFolder);
        FolderPicker("RX Application Folder",rxApps,DefaultAppsFolder);
        txArchive.Text=TxFolder;rxArchive.Text=RxFolder;rxApps.Text=AppsFolder;
        var buttons=Bar();buttons.Padding=Padding.Empty;buttons.Margin=new Padding(3,13,3,3);
        buttons.Controls.Add(SaveButton());buttons.Controls.Add(Btn("Refresh Devices",(s,e)=>RefreshDevices(Snapshot())));
        table.Controls.Add(buttons,0,table.RowCount++);table.SetColumnSpan(buttons,3);
        ConsoleStyle.StyleInputs(this);send.FlatAppearance.BorderColor=ConsoleStyle.Accent;send.ForeColor=ConsoleStyle.Accent;if(station.UseHybrid)hybridFtp.Checked=true;
        var com=station.Com??new ComSettings();
        SelectPtt(station.UseFlexPtt);
        baud.SelectedItem=com.Baud;bits.SelectedItem=com.DataBits;
        catProfile.SelectedItem=com.CatProfile;customTx.Text=com.TxCommand;customRx.Text=com.RxCommand;
        parity.SelectedItem=com.Parity;stopBits.SelectedItem=com.StopBits;handshake.SelectedItem=com.Handshake;
        dtr.SelectedIndex=com.DtrHigh?1:0;rts.SelectedIndex=com.RtsHigh?1:0;UpdateRts();
        weakSignal.Checked=station.WeakSignal;
        weakSignal.CheckedChanged+=(s,e)=>{
            station=station with{WeakSignal=weakSignal.Checked};
            Prepare();
            try{storage.Update(current=>current with{WeakSignal=station.WeakSignal});}catch(Exception ex){status.Text="Could not save DataC3: "+ex.Message;}
        };
        hybridFtp.CheckedChanged+=(s,e)=>{
            if(applicationPath!=null)return;
            station=station with{UseHybrid=hybridFtp.Checked};
            Prepare();
            try{storage.Update(current=>current with{UseHybrid=station.UseHybrid});}catch(Exception ex){status.Text="Could not save TX Type: "+ex.Message;}
        };
        digiUrl.Text=station.DigiUrl;rememberTx.Checked=station.RememberTx;rememberDigi.Checked=station.RememberDigi;
        digiHost.Text=station.DigiAddress;digiUser.Text=station.DigiUser;digiFolder.Text=station.DigiFolder;digiOn.Checked=station.DigiOn;digiTls.Checked=station.DigiTls;
        idAfterPicture.Checked=station.IdAfterPicture;(station.LowerSidebandId?lowerSidebandId:upperSidebandId).Checked=true;
        stationCall.Text=station.Callsign;host.Text=station.Host;if(!string.IsNullOrEmpty(station.FlexDetails)){discoveredDetails=station.FlexDetails;radioInfo.Text=discoveredDetails;}caption.Text=station.Caption;upload.Text=station.Upload;user.Text=station.User;download.Text=station.Download;tls.Checked=station.Tls;
        var passwordErrors=new List<string>();
        void RestorePassword(CheckBox remember,TextBox field,TextBox address,TextBox account,string blob,string section){
            if(string.IsNullOrEmpty(blob))return;
            try{field.Text=SavedPassword.Open(blob,section,address.Text,account.Text);remember.Checked=true;}
            catch(Exception ex)when(ex is System.Security.Cryptography.CryptographicException || ex is FormatException){passwordErrors.Add(section);return;}
            EventHandler changed=null;
            changed=(s,e)=>{field.Clear();address.TextChanged-=changed;account.TextChanged-=changed;};
            address.TextChanged+=changed;account.TextChanged+=changed;
        }
        RestorePassword(rememberTx,password,upload,user,station.TxPasswordBlob,"TX image server");
        RestorePassword(rememberDigi,digiPass,digiHost,digiUser,station.DigiPasswordBlob,"Digi-Sites");
        foreach(int edge in new[]{0,1280,1024,800,600}){
            var option=new ConsoleOption{Text=edge==0?"Original":edge+"px",AutoSize=true,Tag=edge};
            pictureSize.Controls.Add(option);
            option.Checked=edge==(station.PictureEdge is 1280 or 1024 or 800 or 600?station.PictureEdge:0);
            option.CheckedChanged+=(s,e)=>{
                if(!option.Checked)return;
                station=station with{PictureEdge=edge};
                Prepare();
                try{storage.Update(current=>current with{PictureEdge=station.PictureEdge});}catch(Exception ex){status.Text="Could not save TX picture size: "+ex.Message;}
            };
        }
        monitor.OutputLevel=station.TxLevel;
        monitor.OutputChanged+=percent=>{
            liveOutput?.Set(percent);station=station with {TxLevel=percent};
            try{storage.Update(current=>current with{TxLevel=station.TxLevel});}catch(Exception ex){status.Text="TX level active; settings save failed: "+ex.Message;}
        };
        RefreshDevices(station);RefreshHistory();heard.Restore(Gallery);heard.Restore(RxFolder);Ready();
        foreach(var choice in new[]{comPort,catProfile,baud,bits,parity,stopBits,handshake,dtr,rts})
            choice.SelectedIndexChanged+=(s,e)=>SavePttSelection();
        flexPtt.CheckedChanged+=(s,e)=>SavePttSelection();
        foreach(var field in new[]{customTx,customRx,host})field.TextChanged+=(s,e)=>SavePttSelection();
        Shown+=(s,e)=>{if(rx.SelectedItem is Device{Available:true})SetListening(true);else status.Text=rx.SelectedItem is Device?"Saved RX Input is unavailable. Reconnect it and click Refresh Devices.":"Choose your audio devices in Station settings.";if(passwordErrors.Count>0)status.Text="Re-enter the saved password for "+string.Join(", ",passwordErrors)+".";};
        var placement=storage.ReadWindow();
        bool lastMaximized=false;
        if(placement is {Width:>0,Height:>0}){
            StartPosition=FormStartPosition.Manual;
            var saved=new Rectangle(placement.X,placement.Y,placement.Width,placement.Height);
            var area=Screen.FromRectangle(saved).WorkingArea;
            int width=Math.Max(MinimumSize.Width,Math.Min(area.Width,saved.Width));
            int height=Math.Max(MinimumSize.Height,Math.Min(area.Height,saved.Height));
            Bounds=new Rectangle(Math.Clamp(saved.X,area.Left,Math.Max(area.Left,area.Right-width)),
                Math.Clamp(saved.Y,area.Top,Math.Max(area.Top,area.Bottom-height)),width,height);
            if(placement.Maximized){WindowState=FormWindowState.Maximized;lastMaximized=true;}
        }
        Resize+=(s,e)=>{if(WindowState!=FormWindowState.Minimized)lastMaximized=WindowState==FormWindowState.Maximized;};
        FormClosed+=(s,e)=>{
            var bounds=WindowState==FormWindowState.Normal?Bounds:RestoreBounds;
            if(bounds.Width<=0 || bounds.Height<=0)return;
            try{storage.SaveWindow(new WindowPlacement(bounds.X,bounds.Y,bounds.Width,bounds.Height,lastMaximized));}
            catch(Exception ex)when(ex is IOException or UnauthorizedAccessException){
                MessageBox.Show("Could not save the window position. "+ex.Message,"FreeDVPix");
            }
        };
        FormClosing+=(s,e)=>{if(sending!=null){sending.Cancel();e.Cancel=true;status.Text="Stopping transmission. Close again after return to receive.";return;}lifetime.Cancel();listener?.Dispose();listener=null;};
    }
    internal sealed record Device(string Name,string Id,bool Available=true){
        public override string ToString()=>Available?Name:(string.IsNullOrWhiteSpace(Name)?Id:Name)+" (unavailable)";
    }
    internal static Device ResolveDevice(IEnumerable<Device> active,string id,string name){
        if(string.IsNullOrEmpty(id))return null;
        var exact=active.FirstOrDefault(d=>string.Equals(d.Id,id,StringComparison.OrdinalIgnoreCase));
        if(exact!=null)return exact;
        var matches=active.Where(d=>!string.IsNullOrWhiteSpace(name) && string.Equals(d.Name,name,StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
        return matches.Length==1?matches[0]:new Device(name,id,false);
    }
    void RefreshDevices(Station selection){
        Device Fill(ComboBox combo,DataFlow flow,string id,string name,string savedId,string savedName){
            var active=new List<Device>();
            foreach(var d in devices.EnumerateAudioEndPoints(flow,DeviceState.Active)){
                using(d)active.Add(new Device(d.FriendlyName,d.ID));
            }
            var selected=ResolveDevice(active,id,name);
            combo.Items.Clear();
            combo.Items.AddRange(active.ToArray());
            if(selected is {Available:false})combo.Items.Add(selected);
            combo.SelectedItem=selected;
            return ResolveDevice(active,savedId,savedName);
        }
        RefreshPorts(selection.Com?.Port);
        var output=Fill(tx,DataFlow.Render,selection.Tx,selection.TxDeviceName,station.Tx,station.TxDeviceName);
        var input=Fill(rx,DataFlow.Capture,selection.Rx,selection.RxDeviceName,station.Rx,station.RxDeviceName);
        station=station with{Tx=output?.Id??"",TxDeviceName=output?.Name??"",Rx=input?.Id??"",RxDeviceName=input?.Name??""};
    }
    void RefreshPorts(string savedPort){
        refreshingPorts=true;
        try{
        comPort.Items.Clear();comPort.Items.AddRange(SerialPtt.Ports());
        if(SerialPtt.ValidPort(savedPort)){
            if(!comPort.Items.Contains(savedPort))comPort.Items.Add(savedPort);
            comPort.SelectedItem=savedPort;
        }
        }finally{refreshingPorts=false;}
    }
    ComSettings ComSelection()=>new(comPort.Text,baud.SelectedItem is int rate?rate:0,bits.SelectedItem is int width?width:0,stopBits.Text,handshake.Text,parity.Text,catProfile.Text,customTx.Text,customRx.Text,dtr.SelectedIndex==1,rts.SelectedIndex==1);
    static string ArchiveOverride(TextBox field,string defaultPath){
        var path=field.Text.Trim();
        return string.Equals(path,defaultPath,StringComparison.OrdinalIgnoreCase)?"":path;
    }
    Station Snapshot()=>new((tx.SelectedItem as Device)?.Id??"",(rx.SelectedItem as Device)?.Id??"",host.Text.Trim(),upload.Text.Trim(),download.Text.Trim(),user.Text,tls.Checked,caption.Text.Trim(),digiHost.Text.Trim(),digiUser.Text.Trim(),digiFolder.Text.Trim(),digiOn.Checked,digiTls.Checked,monitor.OutputLevel,ReceiveFolders:station.ReceiveFolders,Callsign:stationCall.Text.Trim().ToUpperInvariant(),PictureEdge:station.PictureEdge,UseHybrid:applicationPath!=null?station.UseHybrid:hybridFtp.Checked,WeakSignal:weakSignal.Checked,IdAfterPicture:idAfterPicture.Checked,LowerSidebandId:lowerSidebandId.Checked,UseFlexPtt:flexPtt.Checked,Com:ComSelection(),TxArchive:ArchiveOverride(txArchive,DefaultTxFolder),RxArchive:ArchiveOverride(rxArchive,DefaultRxFolder),RxApps:ArchiveOverride(rxApps,DefaultAppsFolder),FlexDetails:discoveredDetails,DisplayGain:station.DisplayGain,RememberTx:rememberTx.Checked,RememberDigi:rememberDigi.Checked,DigiUrl:digiUrl.Text.Trim(),TxDeviceName:(tx.SelectedItem as Device)?.Name??"",RxDeviceName:(rx.SelectedItem as Device)?.Name??"");
    void SavePttSelection(){
        if(refreshingPorts || applyingDiscovery)return;
        var com=ComSelection();
        Station ApplyPtt(Station current)=>current with{UseFlexPtt=flexPtt.Checked,Com=com,Host=host.Text.Trim(),FlexDetails=discoveredDetails};
        var updated=ApplyPtt(station);
        if(updated==station)return;
        try{storage.Update(ApplyPtt);station=updated;}
        catch(Exception ex){status.Text="Could not save PTT settings: "+ex.Message;}
    }
    void WriteSettings(Station updated){storage.Save(updated);}
    void Save(){
        try{
            var updated=Snapshot();
            if(!updated.UseFlexPtt)SerialPtt.Configure(updated.Com,default);
            if(updated.IdAfterPicture && updated.Callsign=="")throw new IOException("Enter a station callsign to enable automatic ID.");
            if(updated.Callsign!="" && PictureInfo.Callsign(updated.Callsign)=="")throw new IOException("Enter a station callsign using letters, numbers and optional slashes.");bool restart=listener!=null && updated.Rx!=station.Rx;bool firstInput=station.Rx=="" && updated.Rx!="";
            updated=updated with {
                TxPasswordBlob=SavedPassword.Protect(password.Text,rememberTx.Checked,"TX image server",updated.Upload,updated.User),
                DigiPasswordBlob=SavedPassword.Protect(digiPass.Text,rememberDigi.Checked,"Digi-Sites",updated.DigiAddress,updated.DigiUser)
            };
            foreach(var folder in new[]{updated.TxArchive,updated.RxArchive,updated.RxApps}){
                if(string.IsNullOrWhiteSpace(folder))continue;
                if(!Path.IsPathFullyQualified(folder))throw new IOException("Choose a full path for the picture folder.");
                Directory.CreateDirectory(folder);
            }
            WriteSettings(updated);
            if(restart)SetListening(false);
            station=updated;txArchive.Text=TxFolder;rxArchive.Text=RxFolder;rxApps.Text=AppsFolder;RefreshHistory();Prepare();
            if((restart || firstInput) && station.Rx!="")SetListening(true);
            status.Text="Settings saved to "+storage.ConfigPath+(listener==null?"":" · Listening");
        }catch(Exception ex){status.Text=ex.Message;}
    }
    static void View(PictureBox box,byte[] jpeg){
        using var stream=new MemoryStream(jpeg);using var im=Image.FromStream(stream);
        if((long)im.Width*im.Height>50000000)throw new IOException("Picture dimensions too large.");
        var old=box.Image;box.Image=new Bitmap(im);old?.Dispose();
    }
    void PastePicture(){
        try{
            if(Clipboard.ContainsFileDropList() && Clipboard.GetFileDropList() is {Count:>0} files){SelectDroppedFile(files[0]);return;}
            if(!Clipboard.ContainsImage()){status.Text="Clipboard contains no picture.";return;}
            using var image=Clipboard.GetImage();SetPicture(image);
        }catch(Exception ex){status.Text=ex.Message;}
    }
    void SelectDroppedFile(string path){
        var file=new FileInfo(path);
        if(!file.Exists)throw new IOException("Selected file is missing.");
        Image nextPreview;
        if(file.Extension.Equals(".gif",StringComparison.OrdinalIgnoreCase)){
            var gif=Image.FromFile(file.FullName);
            if(!ImageAnimator.CanAnimate(gif)){
                using(gif)SetPicture(gif);
                return;
            }
            nextPreview=gif;
        }else if(AppPackage.Supported(path)){
            nextPreview=null;
        }else{
            using var picture=Image.FromFile(path);
            SetPicture(picture);return;
        }
        pdfPreview?.Cancel();original?.Dispose();original=null;prepared=null;applicationPath=file.FullName;hybridFtp.Checked=true;
        var previous=preview.Image;preview.Image=nextPreview;previous?.Dispose();
        attachmentInfo=$"{file.Length:N0} bytes · Hybrid FTP";
        details.Text=$"{file.Name} · {attachmentInfo}";
        preview.AccessibleDescription=$"{AttachmentPreview.Kind(path)} · {details.Text}";
        preview.Invalidate();
        if(file.Extension.Equals(".pdf",StringComparison.OrdinalIgnoreCase))_ = ShowPdf(file.FullName);
        tabs.SelectedTab=transmit;status.Text="File selected · TX Send uploads the file and transmits its reference.";
        Ready();
    }
    async Task ShowPdf(string path){
        using var request=new CancellationTokenSource();
        pdfPreview=request;
        try{
            var bitmap=await AttachmentPreview.ReadPdf(path,request.Token);
            if(request.IsCancellationRequested || IsDisposed || applicationPath!=path){bitmap.Dispose();return;}
            preview.Image=bitmap;
            details.Text+=" · Page 1";
        }catch(Exception) when(request.IsCancellationRequested){}
        catch(Exception){
            if(!IsDisposed && applicationPath==path){
                attachmentInfo+=" · Page preview unavailable";
                preview.Invalidate();
            }
        }finally{if(pdfPreview==request)pdfPreview=null;}
    }
    async Task CleanFtp(){
        if(cleaningFtp || sending!=null)return;
        cleaningFtp=true;Ready();
        int removed=0;
        try{
            var profile=station;string secret=password.Text;var folder=ServerFiles.FtpFolder(profile.Upload);
            status.Text="Checking uploaded pictures…";
            var names=await ServerFiles.UploadedPictures(folder,profile.User,secret,profile.Tls,lifetime.Token);
            if(names.Length==0){status.Text="No uploaded pictures found.";return;}
            if(MessageBox.Show(this,$"Delete {names.Length} FreeDVPix picture(s) from {folder}? Previously sent links to those pictures will stop working.",
                "Clean up FTP server",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes){status.Text="FTP cleanup canceled.";return;}
            foreach(string name in names){
                await ServerFiles.DeletePicture(folder,profile.User,secret,profile.Tls,name,lifetime.Token);removed++;
            }
            status.Text=$"FTP cleanup complete · {removed} picture(s) deleted.";
        }catch(Exception ex){if(!IsDisposed)status.Text=$"FTP cleanup stopped after {removed} deletion(s): {ex.Message}";}
        finally{cleaningFtp=false;if(!IsDisposed)Ready();}
    }
    void SetPicture(Image img){pdfPreview?.Cancel();if(applicationPath!=null){(station.UseHybrid?hybridFtp:normal).Checked=true;applicationPath=null;}tabs.SelectedTab=transmit;var copy=new Bitmap(img);original?.Dispose();original=copy;Prepare();}
    async Task LoadRecording(){
        using var d=new OpenFileDialog{Filter="8 kHz mono PCM recordings|*.wav"};if(d.ShowDialog()!=DialogResult.OK)return;
        try{
            status.Text="Decoding recording…";
            var frames=await Task.Run(()=>PictureBench.Decode(d.FileName));
            var payload=PictureBench.Unpack(frames,out var hybrid);monitor.ShowDecodedMode(frames[0].Length);await Receive(payload,hybrid,fromRadio:false);
        }catch(Exception ex){status.Text=ex.Message;}
    }
    async Task SaveRecording(){
        if(prepared==null){status.Text="Open a picture first.";return;}
        if(hybridFtp.Checked){status.Text="Select Normal to export picture audio offline.";return;}
        using var d=new SaveFileDialog{Filter="FreeDV picture audio|*.wav",FileName="picture.wav"};
        if(d.ShowDialog()!=DialogResult.OK)return;
        string temp=Path.Combine(Path.GetDirectoryName(d.FileName),Guid.NewGuid()+".wav");
        try{var data=prepared;bool weak=weakSignal.Checked;await Task.Run(()=>PictureBench.Encode(PictureBench.Pack(data,false,weak),temp));File.Move(temp,d.FileName,true);status.Text="Saved FreeDV picture audio.";}
        catch(Exception ex){status.Text=ex.Message;}finally{if(File.Exists(temp))File.Delete(temp);}
    }
    void ExportGallery(){
        if(!Directory.Exists(Gallery) && !Directory.Exists(RxFolder) && !Directory.Exists(TxFolder)){status.Text="The gallery is empty.";return;}
        using var d=new FolderBrowserDialog{Description="Select a folder for the web gallery"};if(d.ShowDialog()!=DialogResult.OK)return;
        try{
            string folder=Path.Combine(d.SelectedPath,"FreeDVPix-"+Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(folder);
            var html=new System.Text.StringBuilder("<!doctype html><meta charset=utf-8><title>FreeDVPix gallery</title><style>body{font:1em system-ui;margin:2em}main{display:flex;flex-wrap:wrap;gap:1em}figure{margin:0}img{width:240px;height:180px;object-fit:contain}figcaption{font-size:.85em}</style><h1>Station pictures</h1><main>");
            foreach(var file in PictureFiles("*.jpg",true)){
                string name=Path.GetFileName(file);File.Copy(file,Path.Combine(folder,name));
                string url=Uri.EscapeDataString(name),label=System.Net.WebUtility.HtmlEncode(string.Join(" ",name.Split('-').Take(4)));
                html.Append($"<figure><a href='{url}'><img loading='lazy' alt='Station picture' src='{url}'></a><figcaption>{label}</figcaption></figure>");
            }
            File.WriteAllText(Path.Combine(folder,"index.html"),html.Append("</main>").ToString());status.Text="Gallery exported to "+folder;
        }catch(Exception ex){status.Text=ex.Message;}
    }
    void OpenPicture(bool attachments=false){
        using var dialog=new OpenFileDialog{Title=attachments?"Select File":"Select Pix",RestoreDirectory=true,Filter=attachments?"All files (*.*)|*.*":"Pictures|*.jpg;*.jpeg;*.png;*.bmp;*.gif|Video clips|*.mov"};
        if(dialog.ShowDialog(this)!=DialogResult.OK)return;
        try{
            string extension=Path.GetExtension(dialog.FileName).ToLowerInvariant();
            if(attachments && !AppPackage.Supported(dialog.FileName) && extension is not (".jpg" or ".jpeg" or ".png" or ".bmp")){
                status.Text="This file type cannot be transmitted. To send it as an attachment, put it in a ZIP file.";return;
            }
            SelectDroppedFile(dialog.FileName);
        }
        catch(Exception ex){status.Text=ex.Message;}
    }
    void Prepare(){
        if(original==null)return;
        bool hybrid=hybridFtp.Checked;
        prepared=null;
        try{prepared=Transfer.Prepare(original,station.Caption,hybrid,stationCall.Text,station.PictureEdge);View(preview,prepared);}
        catch(Exception ex){prepared=null;preview.Image?.Dispose();preview.Image=null;details.Text=ex.Message;monitor.Tx("Unavailable","—","—");Ready();return;}
        monitor.Tx("Ready",$"{prepared.Length:N0} B","—");
        string dimensions=$"{preview.Image.Width} × {preview.Image.Height} px";
        if(prepared.Length>Transfer.PayloadLimit(hybrid)){
            details.Text=$"{dimensions} exceeds the {(hybrid?"4 MB Hybrid FTP":"32 KiB Full RF")} limit. Select a smaller picture"+(hybrid?".":" or Hybrid FTP.");
            monitor.Tx("Too large",$"{prepared.Length:N0} B","—");prepared=null;Ready();return;
        }
        int payloadBytes=PictureBench.PayloadSize(weakSignal.Checked?PictureBench.WeakFrameBytes:PictureBench.FrameBytes);
        int frames=(prepared.Length+32+payloadBytes-1)/payloadBytes;
        details.Text=dimensions+" · "+(!hybridFtp.Checked?$"{prepared.Length:N0} bytes · {frames} frames · approx. {frames*(weakSignal.Checked?3.6:4.6)/60:F1} min on air":$"{prepared.Length:N0} image bytes · Download reference sent over HF");
        Ready();
    }
    void Ready(){bool idle=sending==null && !cleaningFtp && !stoppingTest;cancel.Text=testingAudio?"Stop Test":"TX Cancel";idLsb.Enabled=idUsb.Enabled=idle;sendText.Enabled=idle && !string.IsNullOrWhiteSpace(draft.Text);draft.ReadOnly=!idle;
        send.Enabled=tabs.SelectedTab==textPage?sendText.Enabled:idle && (prepared!=null || applicationPath!=null);cancel.Enabled=sending!=null;choose.Enabled=selectFile.Enabled=lowPowerOptions.Enabled=listening.Enabled=idle;
        settings.Enabled=idle || testingAudio || stoppingTest;
        flexPtt.Enabled=serialPtt.Enabled=!testingAudio && !stoppingTest;pictureSize.Enabled=mode.Enabled=idle && applicationPath==null;}
    void Notify(Action action){if(!IsDisposed && IsHandleCreated && !lifetime.IsCancellationRequested)BeginInvoke(action);}
    void TxFileProgress(long size,int? percent,string state){if(!IsDisposed)monitor.FileTransfer(true,size,percent,state);}
    void RxFileProgress(long size,int? percent,string state){if(!IsDisposed)monitor.FileTransfer(false,size,percent,state);}
    void SetListening(bool enabled){
        try{
            if(enabled==(listener!=null))return;
            if(!enabled){listener.Dispose();listener=null;scope.Reset();monitor.ResetRx();status.Text="Receiver stopped.";return;}
            if(station.Rx=="")throw new IOException("Select a receive device and save settings.");
            using var dev=devices.GetDevice(station.Rx);listener=new Listener(dev);
            var current=listener;monitor.ResetRx();monitor.Rx("Listening","—","—");
            listener.Spectrum+=(bins,peak,snr)=>Notify(()=>{if(listener==current){scope.UpdateFrame(bins);monitor.Audio(peak);}});
            listener.Progress+=(bytes,got,total,frameBytes)=>Notify(()=>{if(listener==current)monitor.ReceiveFrame(bytes,got,total,frameBytes);});
            listener.Status+=text=>Notify(()=>{if(listener==current)status.Text=text;});
            listener.Failed+=text=>Notify(()=>{if(listener==current){SetListening(false);status.Text=text;}});
            listener.Complete+=(data,hybrid,snr)=>{var report=new Reception(DateTimeOffset.Now,snr);Notify(async()=>await Receive(data,hybrid,report));};
            listener.Start();status.Text="Listening";
        }catch(Exception ex){listener?.Dispose();listener=null;scope.Reset();monitor.ResetRx();status.Text=ex.Message;}
        finally{(listener!=null?listenOn:listenOff).Checked=true;}
    }
    internal async Task Receive(byte[] payload,bool hybrid,Reception report=null,bool fromRadio=true){
        report??=new Reception(DateTimeOffset.Now,null);
        try{
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token);timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var app=hybrid?AppPackage.Decode(payload):null;
            if(app!=null){
                monitor.Rx("Downloading",app.Name,"—");status.Text="Downloading application · "+app.Name;
                string saved=await app.Download(station,AppsFolder,timeout.Token,RxFileProgress);
                monitor.Rx("Received",app.Name,"100%");status.Text="Application saved · "+saved;
                try{StoreApp("RX",saved,app.Bytes);}catch(Exception ex){status.Text=$"Application saved to {saved}. History: {ex.Message}";}
                try{if(!PlayReceivedMedia(saved))OpenContainingFolder(saved);}
                catch(Exception ex){status.Text=$"Application saved to {saved}. Could not open the saved file or folder: {ex.Message}";}
                return;
            }
            var message=hybrid?null:RadioText.Decode(payload);
            if(message!=null){
                if(fromRadio && message.Sender.Length>0)heard.Record(report with{HeardCall=message.Sender});
                ShowReceivedText(message,report);
                monitor.Rx("Text received",$"{payload.Length:N0} B","100%");status.Text="Text message received.";
                try{StoreText("RX",payload);}catch(Exception ex){status.Text="Text received, but history could not be saved: "+ex.Message;}
                return;
            }
            if(hybrid){monitor.Rx("Link decoded","—","100%");status.Text="Hybrid link decoded · Downloading picture…";}
            var data=hybrid?await Transfer.Download(payload,station,timeout.Token,RxFileProgress):payload;
            received.ContextMenuStrip.Close();
            View(received,data);
            displayedRxPath=null;
            if(fromRadio){report=report with{HeardCall=PictureInfo.Sender(data)};heard.Record(report);}
            receivedInfo.Text=PictureInfo.Line(data,received.Image,report);monitor.Rx("Received",$"{data.Length:N0} B","100%");tabs.SelectedIndex=0;
            displayedRxPath=Store("RX",data,report);status.Text="Picture received · "+(hybrid?"Hybrid FTP":"Full RF");
            if(station.DigiOn){
                try{await ServerFiles.Put(new Uri(ServerFiles.FtpFolder(station.DigiAddress,station.DigiFolder),"image1"),station.DigiUser,digiPass.Text,station.DigiTls,data,timeout.Token,RxFileProgress);}
                catch(Exception ex){status.Text="Picture received · Digi-Sites upload failed: "+ex.Message;}
            }
        }catch(Exception ex){monitor.Rx(hybrid?"Link decoded":"RX error","—","—");status.Text="Receive: "+ex.Message;}
    }
    void ShowReceivedText(RadioText message,Reception report){
        string sender=message.Sender.Length>0?message.Sender:"unknown station";
        string contents=message.Message.ReplaceLineEndings(Environment.NewLine);
        receivedMessages.Enqueue($"{report.Time.ToLocalTime():g}   ·   From {sender}{Environment.NewLine}{contents}");
        if(receivedMessages.Count>100)receivedMessages.Dequeue();
        textRx.Text=string.Join(Environment.NewLine+Environment.NewLine,receivedMessages);
        textRx.Select(textRx.TextLength,0);textRx.ScrollToCaret();
        var window=new Form{Text="FreeDVPix · Received text",Font=Font,BackColor=ConsoleStyle.Base,ForeColor=ConsoleStyle.Ink,
            StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(520,300),MinimumSize=new Size(340,200),Padding=new Padding(16)};
        var header=new Label{Dock=DockStyle.Top,Height=34,Text=message.Sender.Length>0?"From "+message.Sender:"From unknown station",
            UseMnemonic=false,Font=new Font(Font.FontFamily,14,FontStyle.Bold),ForeColor=ConsoleStyle.Accent};
        var stamp=new Label{Dock=DockStyle.Top,Height=26,ForeColor=ConsoleStyle.Muted,Text=report.Time.ToLocalTime().ToString("g")+
            (report.Snr.HasValue?$"   ·   S/N {report.Snr:F0} dB":"")};
        var body=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,AccessibleName="Received text",
            Text=contents};
        var footer=Bar();footer.Dock=DockStyle.Bottom;footer.FlowDirection=FlowDirection.RightToLeft;
        footer.Controls.Add(Btn("Reply",(s,e)=>{
            window.Close();
            if(WindowState==FormWindowState.Minimized)WindowState=FormWindowState.Normal;
            tabs.SelectedTab=textPage;Activate();
            BeginInvoke((Action)(()=>{
                if(IsDisposed || tabs.SelectedTab!=textPage)return;
                draft.Select();draft.Focus();draft.Select(draft.TextLength,0);draft.ScrollToCaret();
            }));
        }));
        window.Controls.Add(body);window.Controls.Add(footer);window.Controls.Add(stamp);window.Controls.Add(header);ConsoleStyle.StyleInputs(window);
        window.Show(this);body.Select(0,0);
    }
    void ClearReceivedPicture(){
        var image=received.Image;
        received.Image=null;
        image?.Dispose();
        receivedInfo.Text="";
        displayedRxPath=null;
    }
    internal void DeleteReceivedPicture(string path){
        try{
            File.Delete(path);
            if(displayedRxPath==path)ClearReceivedPicture();
            RefreshHistory();
            File.Delete(Path.ChangeExtension(path,".json"));
            status.Text="Picture deleted from the RX folder.";
        }catch(Exception ex){status.Text="RX folder: "+ex.Message;}
    }
    IEnumerable<string> PictureFiles(string pattern,bool includeRx){
        var folders=includeRx?new[]{Gallery,RxFolder,TxFolder,DefaultRxFolder,DefaultTxFolder}:new[]{Gallery,TxFolder,DefaultTxFolder};
        return folders.Select(Path.GetFullPath).Select(Path.TrimEndingDirectorySeparator).Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists).SelectMany(folder=>Directory.EnumerateFiles(folder,pattern))
            .OrderByDescending(path=>Path.GetFileName(path),StringComparer.OrdinalIgnoreCase);
    }
    string Store(string direction,byte[] data,Reception report=null){
        var folder=direction=="RX"?RxFolder:TxFolder;
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,$"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{direction}-{Guid.NewGuid():N}.jpg");
        File.WriteAllBytes(path,data);
        if(report!=null)File.WriteAllText(Path.ChangeExtension(path,".json"),JsonSerializer.Serialize(report));
        RefreshHistory();
        return path;
    }
    bool PlayReceivedMedia(string path){
        switch(Path.GetExtension(path).ToLowerInvariant()){
            case ".mov":
                using(var player=Process.Start(new ProcessStartInfo(path){UseShellExecute=true})){}
                return true;
            case ".gif":
                var image=Image.FromFile(path);
                var window=new Form{Text="FreeDVPix · "+Path.GetFileName(path),ClientSize=new Size(640,480),
                    StartPosition=FormStartPosition.CenterParent,BackColor=ConsoleStyle.Well};
                var picture=Picture();picture.Image=image;window.Controls.Add(picture);
                window.Disposed+=(s,e)=>image.Dispose();
                try{window.Show(this);}catch{window.Dispose();throw;}
                return true;
            default:return false;
        }
    }
    sealed record ApplicationEntry(string FilePath,long Bytes);
    static void OpenContainingFolder(string file){
        var directory=Path.GetDirectoryName(file);
        if(!Directory.Exists(directory))throw new DirectoryNotFoundException($"Folder unavailable: {directory}");
        using var explorer=Process.Start(new ProcessStartInfo(directory){UseShellExecute=true});
    }
    void StoreApp(string direction,string filePath,long bytes)=>
        StoreHistory(AppHistoryFolder,"fdapp",direction,JsonSerializer.SerializeToUtf8Bytes(new ApplicationEntry(filePath,bytes)));
    void StoreText(string direction,byte[] payload)=>StoreHistory(TextHistoryFolder,"fdtext",direction,payload);
    void StoreHistory(string folder,string extension,string direction,byte[] payload){
        Directory.CreateDirectory(folder);
        var path=Path.Combine(folder,$"{DateTime.UtcNow:yyyyMMdd-HHmmss-fff}-{direction}-{Guid.NewGuid():N}.{extension}");
        var temp=path+".tmp";
        try{File.WriteAllBytes(temp,payload);File.Move(temp,path);}
        finally{if(File.Exists(temp))File.Delete(temp);}
        RefreshHistory();
    }
    sealed record GalleryItem(string Path,string Title,ApplicationEntry Application=null){public override string ToString()=>Title;}
    Button ArchiveFolderButton(bool receive){
        var button=Btn(receive?"Open RXPixs Folder":"Open TXPixs Folder",(s,e)=>{
            string folder=receive?RxFolder:TxFolder;
            try{
                Directory.CreateDirectory(folder);
                using var explorer=Process.Start(new ProcessStartInfo(folder){UseShellExecute=true});
            }catch(Exception ex){status.Text=$"Could not open {folder}: {ex.Message}";}
        });

        return button;
    }
    TabPage HistoryPage(string title,ListBox list){
        var page=new TabPage(title){Padding=new Padding(8)};
        var viewer=Picture();page.Controls.Add(viewer);var line=InfoLine();if(list==rxHistory)page.Controls.Add(line);
        var textViewer=new TextBox{Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,Dock=DockStyle.Fill,Visible=false,AccessibleName=title+" message"};
        page.Controls.Add(textViewer);
        list.Dock=DockStyle.Bottom;list.Height=112;page.Controls.Add(list);
        var bar=Bar();
        bar.Controls.Add(ArchiveFolderButton(list==rxHistory));
        var openFolder=Btn("Open containing folder",(s,e)=>{
            if(list.SelectedItem is not GalleryItem { Application: { } app })return;
            try{OpenContainingFolder(app.FilePath);}catch(Exception ex){status.Text=ex.Message;}
        });
        openFolder.Enabled=false;
        if(list==rxHistory){
            bar.Controls.Add(openFolder);
            list.DoubleClick+=(s,e)=>{
                if(list.SelectedItem is not GalleryItem{Application:{} entry})return;
                try{PlayReceivedMedia(entry.FilePath);}catch(Exception ex){status.Text=ex.Message;}
            };
        }else openFolder.Dispose();
        bar.Controls.Add(Btn("Export web gallery…",(s,e)=>ExportGallery()));page.Controls.Add(bar);
        list.SelectedIndexChanged+=(s,e)=>{
            if(list==rxHistory)openFolder.Enabled=list.SelectedItem is GalleryItem { Application: not null };
            textViewer.Clear();textViewer.Visible=false;viewer.Visible=true;line.Text="";
            if(list.SelectedItem is not GalleryItem item){var old=viewer.Image;viewer.Image=null;old?.Dispose();line.Text="";return;}
            try{
                if(item.Application is {} app){
                    textViewer.Text=$"{Path.GetFileName(app.FilePath)}   ·   {app.Bytes:N0} bytes{Environment.NewLine}{Environment.NewLine}{app.FilePath}";
                    viewer.Visible=false;textViewer.Visible=true;return;
                }
                var bytes=File.ReadAllBytes(item.Path);
                if(Path.GetExtension(item.Path)==".fdtext"){
                    var message=RadioText.Decode(bytes)??throw new InvalidDataException("Invalid archived text.");
                    string sender=message.Sender.Length>0?message.Sender:"unknown station";
                    textViewer.Text=$"From {sender}   ·   {File.GetLastWriteTime(item.Path):g}{Environment.NewLine}{Environment.NewLine}"+
                        message.Message.ReplaceLineEndings(Environment.NewLine);
                    viewer.Visible=false;textViewer.Visible=true;return;
                }
                View(viewer,bytes);
                if(list==rxHistory){
                    var path=Path.ChangeExtension(item.Path,".json");
                    var report=File.Exists(path)?JsonSerializer.Deserialize<Reception>(File.ReadAllText(path)):null;
                    line.Text=PictureInfo.Line(bytes,viewer.Image,report??new Reception(File.GetLastWriteTime(item.Path),null));
                }
            }catch(Exception ex){status.Text=ex.Message;}
        };
        if(list==rxHistory){
            var menu=new ContextMenuStrip();
            GalleryItem SelectedPicture()=>list.SelectedItem is GalleryItem item &&
                Path.GetExtension(item.Path).Equals(".jpg",StringComparison.OrdinalIgnoreCase)?item:null;
            menu.Items.Add("Send to TX Screen",null,(s,e)=>{
                if(sending!=null || SelectedPicture() is not GalleryItem picture)return;
                try{
                    using var image=Image.FromFile(picture.Path);
                    SetPicture(image);
                }catch(Exception ex){status.Text="Could not load the archived picture: "+ex.Message;}
            });
            list.MouseDown+=(s,e)=>{
                if(e.Button==MouseButtons.Right)list.SelectedIndex=list.IndexFromPoint(e.Location);
            };
            menu.Opening+=(s,e)=>e.Cancel=sending!=null || SelectedPicture()==null;
            viewer.ContextMenuStrip=list.ContextMenuStrip=menu;
            page.Disposed+=(s,e)=>menu.Dispose();
        }
        page.Enter+=(s,e)=>{if(list.SelectedIndex<0 && list.Items.Count>0)list.SelectedIndex=0;};
        return page;
    }
    void RefreshHistory(){
        foreach(var pair in new[]{(rxHistory,"RX"),(txHistory,"TX")}){
            var (list,direction)=pair;var selected=list.SelectedItem as GalleryItem;
            list.BeginUpdate();
            try{
                list.Items.Clear();
                var messages=Directory.Exists(TextHistoryFolder)?Directory.EnumerateFiles(TextHistoryFolder,"*-"+direction+"-*.fdtext"):Enumerable.Empty<string>();
                var apps=Directory.Exists(AppHistoryFolder)?Directory.EnumerateFiles(AppHistoryFolder,"*-"+direction+"-*.fdapp"):Enumerable.Empty<string>();
                var files=PictureFiles("*-"+direction+"-*.jpg",direction=="RX").Concat(messages).Concat(apps).OrderByDescending(File.GetLastWriteTimeUtc);
                foreach(var path in files){
                    var stamp=File.GetLastWriteTime(path);
                    string label;
                    ApplicationEntry app=null;
                    if(Path.GetExtension(path)==".fdapp"){
                        try{app=JsonSerializer.Deserialize<ApplicationEntry>(File.ReadAllBytes(path));}
                        catch(Exception ex)when(ex is JsonException or IOException){continue;}
                        if(app==null || !Path.IsPathFullyQualified(app.FilePath??"") || app.Bytes<0)continue;
                        label=$"application     {Path.GetFileName(app.FilePath)}     {app.Bytes:N0} bytes";
                    }else{
                        string kind=Path.GetExtension(path)==".fdtext"?"text":"picture";
                        label=$"{kind}     {new FileInfo(path).Length:N0} bytes";
                    }
                    var item=new GalleryItem(path,$"{stamp:yyyy-MM-dd   HH:mm:ss}     {direction} {label}",app);
                    list.Items.Add(item);if(item.Path==selected?.Path)list.SelectedItem=item;
                }
                if(list.SelectedIndex<0 && list.Visible && list.Items.Count>0)list.SelectedIndex=0;
            }finally{list.EndUpdate();}
        }
    }
    async Task FindRadio(Button button){
        button.Enabled=false;
        try{
            status.Text="Listening for FlexRadios on the local network…";
            var radios=await RadioDiscovery.Find(lifetime.Token);
            if(IsDisposed || lifetime.IsCancellationRequested || !flexPtt.Checked)return;
            if(radios.Length==0){status.Text="No FlexRadio heard. Check the local network and UDP port 4992, or enter the address manually.";return;}
            var selected=radios[0];
            if(radios.Length>1){
                using var dialog=new Form{Text="Choose a FlexRadio",StartPosition=FormStartPosition.CenterParent,ClientSize=new Size(430,180),MinimizeBox=false,MaximizeBox=false};
                var list=new ListBox{Dock=DockStyle.Fill};list.Items.AddRange(radios);list.SelectedIndex=0;
                var use=new Button{Text="Use selected radio",Dock=DockStyle.Bottom,DialogResult=DialogResult.OK};
                dialog.Controls.Add(list);dialog.Controls.Add(use);dialog.AcceptButton=use;
                list.DoubleClick+=(s,e)=>dialog.DialogResult=DialogResult.OK;
                if(dialog.ShowDialog(this)!=DialogResult.OK){status.Text="Radio selection canceled.";return;}
                selected=(DiscoveredRadio)list.SelectedItem;
            }
            SaveDiscoveredRadio(selected);
        }catch(OperationCanceledException)when(lifetime.IsCancellationRequested){}
        catch(Exception ex){if(!IsDisposed)status.Text="Radio discovery: "+ex.Message;}
        finally{if(!button.IsDisposed)button.Enabled=true;}
    }
    bool applyingDiscovery;
    internal void SaveDiscoveredRadio(DiscoveredRadio selected){
        string address=selected.Address.ToString(),details=selected.Details;
        Station Apply(Station current)=>current with{Host=address,FlexDetails=details,UseFlexPtt=true};
        storage.Update(Apply);
        station=Apply(station);
        applyingDiscovery=true;
        try{
            host.Text=address;
            radioInfo.Text=discoveredDetails=details;
        }finally{applyingDiscovery=false;}
        status.Text="Found and saved "+selected;
    }
    void LogPttTest(string message){
        try{
            string path=Path.Combine(Path.GetDirectoryName(storage.ConfigPath),"PTT-Test.log");
            File.AppendAllText(path,$"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz}  {message}{Environment.NewLine}");
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
    static string SerialTestInfo(ComSettings com)=>$"{com.Port} · {com.CatProfile} · {com.Baud} baud · {com.Handshake} · DTR {(com.DtrHigh?"High":"Low")} · RTS {(com.Handshake.Contains("RTS/CTS")?"Auto":com.RtsHigh?"High":"Low")}";
    async Task TestCat(){
        if(sending!=null || stoppingTest || !serialPtt.Checked)return;
        var com=ComSelection();
        stoppingTest=true;Ready();
        var timer=System.Diagnostics.Stopwatch.StartNew();
        serialTestResult.Text=status.Text="Checking CAT identification on "+com.Port;
        LogPttTest($"Test CAT · {com.Port} · {com.Baud} baud · {com.DataBits}/{com.Parity}/{com.StopBits} · hardware flow off · DTR/RTS Low · checking Enhanced port before ID;");
        string reply;
        try{reply=await Task.Run(()=>SerialPtt.TestCat(com));}
        catch(Exception ex){reply=ex.Message;}
        finally{stoppingTest=false;Ready();}
        serialTestResult.Text=status.Text=$"Test CAT · {com.Port} · {reply} · {timer.ElapsedMilliseconds} ms";
        LogPttTest(status.Text);
    }
    async Task StopSerialTest(){
        if(testingAudio){sending?.Cancel();return;}
        if(sending!=null || stoppingTest || !serialPtt.Checked)return;
        var com=ComSelection();
        stoppingTest=true;Ready();serialTestResult.Text=status.Text="Requesting receive on "+com.Port;
        LogPttTest("Stop Test · "+SerialTestInfo(com));
        try{status.Text=await Task.Run(()=>SerialPtt.StopTest(com));}
        catch(Exception ex){status.Text="Stop Test: "+ex.Message;}
        finally{serialTestResult.Text=status.Text;LogPttTest(status.Text);stoppingTest=false;Ready();}
    }
    async Task TestTxAudio(bool outputOnly=false){
        if(sending!=null || stoppingTest)return;
        bool useFlex=flexPtt.Checked;
        var resultBox=useFlex?flexTestResult:serialTestResult;
        string radioHost=host.Text.Trim();
        if(!outputOnly && useFlex && radioHost.Length==0){resultBox.Text=status.Text="Find a FlexRadio or enter its address before testing TX audio.";return;}
        if(tx.SelectedItem is not Device{Available:true} output){resultBox.Text=status.Text="Select a TX Output before testing audio.";return;}
        var com=ComSelection();
        if(outputOnly)LogPttTest("Test Output (no PTT) · "+output.Name);
        else if(!useFlex)LogPttTest("Test TX Audio · "+SerialTestInfo(com));
        resultBox.Text="Testing TX audio…";testingAudio=true;sending=new();Ready();
        string wav=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".wav");
        try{
            if(!outputOnly && !useFlex)SerialPtt.Configure(com,default);
            TxAudioLevel.WriteTestTone(wav);
            string report=await TransmitWav(wav,"1 kHz tone",output.Id,useFlex,radioHost,com,sending.Token,outputOnly);
            monitor.Tx(outputOnly?"Output test ended":!useFlex && SerialPtt.IsYaesu(com.CatProfile)?"Tone ended · RX confirmed":"Tone ended · release sent","—","—");
            status.Text=outputOnly?report:$"Test TX Audio · {report} · {(!useFlex && SerialPtt.IsYaesu(com.CatProfile)?"RX confirmed on":"PTT release sent to")} {(useFlex?radioHost:com.Port)}";
        }catch(OperationCanceledException){monitor.Tx("Tone test stopped","—","—");status.Text="Test stopped. Check the radio TX indicator.";}
        catch(Exception ex){monitor.Tx("Tone test failed","—","—");status.Text="TX audio test: "+ex.Message;}
        finally{resultBox.Text=status.Text;if(outputOnly || !useFlex)LogPttTest(status.Text);liveOutput=null;sending.Dispose();sending=null;testingAudio=false;Ready();if(File.Exists(wav))File.Delete(wav);}
    }
    async Task<string> TransmitWav(string wav,string payload,string outputId,bool useFlex,string radioHost,ComSettings com,CancellationToken token,bool outputOnly=false){
        token.ThrowIfCancellationRequested();
        using var device=devices.GetDevice(outputId);
        if(monitor.OutputLevel==0)throw new IOException("Raise TX Level above mute before transmitting.");
        if(device.AudioEndpointVolume.Mute || device.AudioEndpointVolume.MasterVolumeLevelScalar==0)
            throw new IOException("Unmute the Windows TX output: "+device.FriendlyName);
        using var player=new WasapiOut(device,AudioClientShareMode.Shared,true,100);
        using var file=new WaveFileReader(wav);liveOutput=new TxAudioLevel(file.ToSampleProvider(),monitor.OutputLevel);var render=liveOutput.ForEndpoint(device.AudioClient.MixFormat);
        player.Init(render.ToWaveProvider());
        var done=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        player.PlaybackStopped+=(s,e)=>{if(e.Exception!=null)done.TrySetException(e.Exception);else done.TrySetResult();};
        async Task Play(CancellationToken playbackToken){
            bool logTone=testingAudio && !useFlex;
            if(logTone)LogPttTest($"Tone playback requested · {device.FriendlyName} · Windows output level {device.AudioEndpointVolume.MasterVolumeLevelScalar:P0}");
            status.Text=(outputOnly?"Testing output · ":"Transmitting · ")+device.FriendlyName;
            using var progress=new System.Windows.Forms.Timer{Interval=250};
            progress.Tick+=(s,e)=>monitor.Tx(testingAudio?"Sending test tone":"On air",payload,$"{Math.Min(99,(int)(file.CurrentTime.TotalSeconds*100/file.TotalTime.TotalSeconds))}%");
            monitor.Tx(testingAudio?"Sending test tone":"On air",payload,"0%");progress.Start();
            try{
                player.Play();
                await done.Task.WaitAsync(file.TotalTime+TimeSpan.FromSeconds(5),playbackToken);
                if(logTone)LogPttTest("Windows playback finished · "+device.FriendlyName+" · app peak "+(liveOutput.Peak>0?$"{20*Math.Log10(liveOutput.Peak):F1} dBFS":"silence"));
                await Task.Delay(180,playbackToken);
            }catch(Exception ex){
                if(logTone)LogPttTest("Tone playback interrupted · "+ex.Message);
                throw;
            }finally{player.Stop();}
        }
        if(outputOnly){
            using var probe=new ToneProbe(device);
            await Play(token);
            return $"{device.FriendlyName} · {probe.Result}";
        }
        if(useFlex){
            status.Text="Connecting to FlexRadio…";
            using var rig=new Radio();await rig.Connect(radioHost);
            status.Text="Requesting DAX transmit and PTT…";await rig.Transmit(Play,token);
        }else{
            status.Text="Requesting PTT on "+com.Port;await SerialPtt.Transmit(com,Play,token);
        }
        if(liveOutput.Peak==0)throw new IOException("Playback completed without nonzero audio samples.");
        return $"{device.FriendlyName} · app peak {20*Math.Log10(liveOutput.Peak):F1} dBFS";
    }
    async Task Send(bool? manualIdLsb=null,string text=null){
        bool idOnly=manualIdLsb.HasValue;
        string appPath=!idOnly && text==null?applicationPath:null;
        bool picture=!idOnly && appPath==null && text==null;
        if(sending!=null || stoppingTest)return;
        string call=PictureInfo.Callsign(station.Callsign);
        bool appendId=picture && station.IdAfterPicture,lowerSideband=manualIdLsb??station.LowerSidebandId;
        if((idOnly || appendId) && call.Length==0){tabs.SelectedTab=settings;status.Text="Enter and save your station callsign to send an ID.";return;}
        if((appPath!=null || picture && hybridFtp.Checked) && !Transfer.HybridConfigured(station)){tabs.SelectedTab=settings;status.Text="Hybrid FTP requires an FTP address and download URL in TX image server.";return;}
        if(station.Tx==""){tabs.SelectedTab=settings;status.Text="Select TX Output and save settings.";return;}
        if(station.UseFlexPtt && station.Host==""){tabs.SelectedTab=settings;status.Text="Enter the FlexRadio address and save settings.";return;}
        var source=prepared;
        if(text!=null){
            try{source=new RadioText(call,text).Encode();}catch(Exception ex){status.Text=ex.Message;return;}
        }
        bool hybrid=appPath!=null || picture && hybridFtp.Checked,weak=weakSignal.Checked;
        sending=new();var token=sending.Token;Ready();
        string wav=Path.Combine(Path.GetTempPath(),Guid.NewGuid()+".wav");
        try{
            string payload;
            AppPackage uploaded=null;
            if(idOnly){
                status.Text="Preparing station ID · "+call;
                await Task.Run(()=>StationId.Write(wav,call,token,lowerSideband),token);
                payload=call;
            }else{
                status.Text=appPath!=null?"Uploading application…":text!=null?"Encoding text…":hybrid?"Uploading picture…":"Encoding picture…";
                byte[] data;
                using(var timeout=CancellationTokenSource.CreateLinkedTokenSource(token)){
                    timeout.CancelAfter(TimeSpan.FromMinutes(3));data=appPath!=null?await AppPackage.Upload(appPath,station,password.Text,timeout.Token,TxFileProgress):hybrid?await Transfer.Upload(source,station,password.Text,timeout.Token,TxFileProgress):source;
                }
                if(appPath!=null)uploaded=AppPackage.Decode(data);
                await Task.Run(()=>PictureBench.Encode(PictureBench.Pack(data,hybrid,weak),wav,token,idCallsign:appendId?call:null,lowerSidebandId:lowerSideband),token);
                payload=$"{data.Length:N0} B";
            }
            string report=await TransmitWav(wav,payload,station.Tx,station.UseFlexPtt,station.Host,station.Com??new ComSettings(),token);
            monitor.Tx("Sent",payload,"100%");if(picture){
                try{Store("TX",source);}catch(Exception ex){status.Text="Picture sent, but saving to TXPixs failed: "+ex.Message;return;}
            }
            if(uploaded!=null){
                try{StoreApp("TX",appPath,uploaded.Bytes);}catch(Exception ex){status.Text="Application sent, but history could not be saved: "+ex.Message;return;}
            }
            if(text!=null){
                try{StoreText("TX",source);}catch(Exception ex){status.Text="Text sent, but history could not be saved: "+ex.Message;return;}
            }
            status.Text=idOnly?$"ID {call} · {report}":text!=null?"Text sent · Returned to receive":"Sent · Returned to receive";
        }catch(OperationCanceledException){monitor.Tx("Stopped",idOnly?call:appPath!=null?Path.GetFileName(appPath):$"{source.Length:N0} B","—");status.Text="Send stopped or timed out. Check the radio transmit state.";}
        catch(Exception ex){monitor.Tx("Failed",idOnly?call:appPath!=null?Path.GetFileName(appPath):$"{source.Length:N0} B","—");status.Text="Send: "+ex.Message;}
        finally{liveOutput=null;sending.Dispose();sending=null;testingAudio=false;Ready();if(File.Exists(wav))File.Delete(wav);}
    }
}










