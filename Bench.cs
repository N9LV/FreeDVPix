static class Bench{
    public static void Run(string folder){
        Directory.CreateDirectory(folder);
        var testRoot=Path.Combine(folder,"save-test-"+Guid.NewGuid().ToString("N"));
        var portable=Path.Combine(testRoot,"Station");
        var userRoot=Path.Combine(testRoot,"User");
        var storage=new StationStorage(portable,userRoot);
        var original=new Station(Host:"radio.example",TxLevel:75);
        Directory.CreateDirectory(portable);
        var legacy=Path.Combine(portable,"settings.json");
        File.WriteAllText(legacy,System.Text.Json.JsonSerializer.Serialize(original));
        if(storage.Read()!=original || !File.Exists(storage.ConfigPath))throw new IOException("Portable migration failed.");
        storage.Save(original with {TxLevel=31});
        var upgraded=new StationStorage(Path.Combine(testRoot,"NewVersion","Station"),userRoot);
        if(upgraded.Read()!=original with {TxLevel=31})throw new IOException("Upgrade lost the previous profile.");
        upgraded.Save(original with {TxLevel=55});
        if(storage.Read().TxLevel!=55)throw new IOException("Old and new locations must share one config.");
        var previousRoot=Path.Combine(testRoot,"FallbackTest");
        var previous=Path.Combine(previousRoot,"Stations","legacy-id");
        Directory.CreateDirectory(previous);File.Copy(legacy,Path.Combine(previous,"settings.json"));
        var fallbackUpgrade=new StationStorage(Path.Combine(testRoot,"AnotherVersion","Station"),previousRoot);
        if(fallbackUpgrade.Read()!=original || !File.Exists(fallbackUpgrade.ConfigPath))throw new IOException("Previous fallback migration failed.");
        Task.Run(async()=>{
            using(var udp=new System.Net.Sockets.UdpClient(new System.Net.IPEndPoint(System.Net.IPAddress.Loopback,0)))
            using(var sender=new System.Net.Sockets.UdpClient()){
                var listening=RadioDiscovery.Listen(udp,TimeSpan.FromMilliseconds(600),CancellationToken.None);
                var endpoint=(System.Net.IPEndPoint)udp.Client.LocalEndPoint;
                foreach(var ip in new[]{"192.0.2.10","192.0.2.10","192.0.2.20"}){
                    var payload=System.Text.Encoding.ASCII.GetBytes($"model=FLEX-6600 nickname=Test_Radio version=3.8.0 serial=DEMO-01 callsign=W0TTP ip={ip} port=4992");
                    byte[] packet=new byte[(28+payload.Length+3)/4*4];
                    Convert.FromHexString("385000000000080000001C2D534CFFFF").CopyTo(packet,0);
                    System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(packet.AsSpan(2),(ushort)(packet.Length/4));
                    payload.CopyTo(packet,28);await sender.SendAsync(packet,packet.Length,endpoint);
                }
                var radios=await listening;
                if(radios.Length!=2 || radios[0].Address.ToString()!="192.0.2.10" || radios[0].Name!="Test Radio" || !radios[0].Details.Contains("Serial: DEMO-01") || radios[0].Version!="3.8.0" || radios[0].Callsign!="W0TTP")throw new IOException("Flex discovery failed.");
            }
            string tonePath=Path.Combine(testRoot,"tx-test.wav");
            TxAudioLevel.WriteTestTone(tonePath);
            using(var tone=new NAudio.Wave.WaveFileReader(tonePath)){
                var gain=new TxAudioLevel(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(tone),50);
                float[] samples=new float[16000];
                if(gain.Read(samples,0,samples.Length)!=16000 || gain.Read(samples,0,1)!=0 ||
                    Math.Abs(gain.Peak-.25f)>.001 || samples[0]!=0 || samples[^1]!=0)
                    throw new IOException("Incorrect test tone duration, peak or ramp.");
                for(int i=80;i<15920;i++)
                    if(Math.Abs(samples[i]-.25*Math.Sin(Math.PI*i/4))>.001)throw new IOException("Incorrect test tone frequency.");
            }
            foreach(string handshakeMode in SerialPtt.Handshakes)
            foreach(bool dtrHigh in new[]{false,true})
            foreach(bool rtsHigh in new[]{false,true}){
                var state=SerialPtt.Configure(new ComSettings("COM1",Handshake:handshakeMode,DtrHigh:dtrHigh,RtsHigh:rtsHigh),default);
                uint expectedRts=handshakeMode.Contains("RTS/CTS")?2u:rtsHigh?1u:0u;
                if(((state.Flags>>4)&3)!=(dtrHigh?1u:0u) || ((state.Flags>>12)&3)!=expectedRts)
                    throw new IOException("Incorrect DTR or RTS control mode.");
            }
            foreach(var (chunks,expected) in new[]{(new[]{"ID0","650;"},"FT-891 responded"),(new[]{"ID;ID0","670;"},"FT-991A responded"),(new[]{"ID1234;"},"Different radio ID"),(new[]{"?;"},"Unexpected reply"),(new[]{"\u00ff;"},"Unexpected reply · ; · hex FF3B"),(Array.Empty<string>(),"No response")}){
                var queue=new Queue<string>(chunks);
                var sent=new List<string>();
                var result=await SerialPtt.IdentifyYaesu(b=>sent.Add(System.Text.Encoding.ASCII.GetString(b)),()=>queue.TryDequeue(out string chunk)?System.Text.Encoding.Latin1.GetBytes(chunk):Array.Empty<byte>());
                if(!sent.SequenceEqual(Enumerable.Repeat("ID;",expected is "Unexpected reply" or "No response" or "Unexpected reply · ; · hex FF3B"?2:1)) || !result.StartsWith(expected))throw new IOException("CAT identification test failed.");
            }
            var identification=SerialPtt.IdentificationSettings(new ComSettings("COM4",Handshake:"RTS/CTS",DtrHigh:true,RtsHigh:true));
            if(SerialPtt.Configure(identification,default).Flags!=1)throw new IOException("ID test enabled a serial control line.");
            if(SerialPtt.EnhancedCatDevice(@"USB\VID_10C4&PID_EA70","Standard COM Port (COM4)") ||
                SerialPtt.EnhancedCatDevice(@"ROOT\PORTS","FlexRadio Virtual Serial Port (COM4)") ||
                !SerialPtt.EnhancedCatDevice(@"USB\VID_10C4&PID_EA70","Silicon Labs Dual CP210x Enhanced COM Port (COM5)"))
                throw new IOException("Enhanced CAT port identification failed.");
            var pairedPorts=new[]{(@"USB\VID_10C4&PID_EA70","Silicon Labs Standard COM Port (COM4)"),(@"USB\VID_10C4&PID_EA70","Silicon Labs Enhanced COM Port (COM3)")};
            foreach(bool identificationOnly in new[]{true,false}){
                try{SerialPtt.CheckPortNames("COM4",pairedPorts,identificationOnly);throw new IOException("Standard port accepted.");}
                catch(IOException ex)when(ex.Message.Contains("port left closed") && ex.Message.Contains("(COM3)")){}
                if(!SerialPtt.CheckPortNames("COM3",pairedPorts,identificationOnly).Contains("Enhanced"))throw new IOException("Enhanced port missing.");
            }
            foreach(bool ft991a in new[]{true,false}){
                var queries=new List<string>();
                var chunks=new Queue<byte[]>();
                string routing=await SerialPtt.ReadAudioSettings(ft991a,bytes=>{
                    var q=System.Text.Encoding.ASCII.GetString(bytes);queries.Add(q);
                    chunks.Enqueue(bytes[..^1]);chunks.Enqueue(System.Text.Encoding.ASCII.GetBytes(q switch{"MD0;"=>"C;","EX072;"=>"2;",_=>"1;"}));
                },()=>chunks.TryDequeue(out var part)?part:Array.Empty<byte>());
                if(!queries.SequenceEqual(ft991a?new[]{"EX070;","EX072;","MD0;"}:new[]{"EX0809;"}) ||
                    !routing.Contains("REAR") || (ft991a && (!routing.Contains("DATA-USB") || !routing.Contains("(072) USB"))))
                    throw new IOException("Read-only audio routing test failed.");
            }
            foreach(var hz in new[]{0,800,1000}){
                var detector=new ToneDetector(48000,2);
                var samples=new float[4800];
                for(int i=0;i<2400;i++)samples[2*i+1]=(float)(0.25*Math.Sin(2*Math.PI*hz*i/48000));
                var bytes=new byte[samples.Length*4];Buffer.BlockCopy(samples,0,bytes,0,bytes.Length);
                for(int i=0;i<4;i++)detector.Add(bytes,bytes.Length);
                if(detector.Result.Contains("detected at")!=(hz==1000))throw new IOException("Windows mix tone detection failed.");
            }
            int releases=0;
            await SerialPtt.ReleaseYaesu(()=>releases++,()=>Task.FromResult(releases==1?1:0),"test");
            if(releases!=2)throw new IOException("Yaesu release retry failed.");
            foreach(int state in new[]{-1,1,2}){
                releases=0;
                try{await SerialPtt.ReleaseYaesu(()=>releases++,()=>Task.FromResult(state),"test");throw new IOException("Missing RX verification failure.");}
                catch(IOException ex)when(ex.Message.Contains("RX unconfirmed") && releases==2){}
            }
            int mixed=0;
            try{
                await SerialPtt.ReleaseYaesu(()=>{},()=>Task.FromResult(++mixed==1?2:-1),"COM3");
                throw new IOException("Missing release diagnostic.");
            }catch(IOException ex)when(ex.Message.Contains("TX2") && ex.Message.Contains("no CAT status reply")){}
            var stopSteps=new List<string>();
            int stopQueries=0;
            string stopReport=await SerialPtt.StopOnPort(new ComSettings("COM1",CatProfile:SerialPtt.Yaesu),()=>stopSteps.Add("low"),()=>stopSteps.Add("RX"),()=>Task.FromResult(++stopQueries==1?2:0));
            if(!stopReport.Contains("confirmed RX") || string.Join(",",stopSteps)!="low,RX,RX")throw new IOException("Incorrect forced RX sequence.");
            string lockFile=Path.Combine(testRoot,"serial-port.test");
            using(var stopToken=new CancellationTokenSource()){
                var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var audioCleanup=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var released=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                var operation=SerialPtt.WithPort(new ComSettings("COM123"),t=>{started.SetResult();return audioCleanup.Task;},stopToken.Token,
                    port=>File.OpenHandle(lockFile,FileMode.Create,FileAccess.ReadWrite),(_,_)=>{},(_,_,_)=>{},stop:(_,_)=>{released.SetResult();return Task.FromResult("stopped");});
                await started.Task.WaitAsync(TimeSpan.FromSeconds(4));stopToken.Cancel();
                try{await released.Task.WaitAsync(TimeSpan.FromSeconds(1));}finally{audioCleanup.SetResult();}
                try{await operation;throw new IOException("Stop did not cancel playback.");}catch(OperationCanceledException){}
            }
            foreach(var (profile,wire) in new[]{(SerialPtt.Custom,"5458313B52580D"),(SerialPtt.Kenwood,"54583B52583B"),(SerialPtt.KenwoodData,"5458313B52583B"),(SerialPtt.Yaesu,"5458313B5458303B"),(SerialPtt.Ft891,"5458313B5458303B"),(SerialPtt.Icom,"FEFE94E01C0001FDFEFE94E01C0000FD")})
            foreach(var outcome in new[]{"sent","cancel","audio error","release error","setup error"}){
                var steps=new List<string>();
                try{
                    await SerialPtt.WithPort(new ComSettings("COM123",CatProfile:profile,TxCommand:"TX1;",RxCommand:"hex:52 58 0D"),t=>{
                        steps.Add("audio");
                        if(outcome=="audio error")throw new IOException(outcome);
                        return outcome=="cancel"?Task.FromCanceled(new CancellationToken(true)):Task.CompletedTask;
                    },CancellationToken.None,
                    port=>File.OpenHandle(lockFile,FileMode.Create,FileAccess.ReadWrite,FileShare.None),
                    (handle,settings)=>{steps.Add("setup");if(outcome=="setup error")throw new IOException(outcome);},
                    (handle,settings,on)=>{SerialPtt.Key(handle,settings,on);steps.Add(on?"TX":"RX");if(!on && outcome=="release error")throw new IOException(outcome);});
                }catch(OperationCanceledException)when(outcome=="cancel"){}
                catch(IOException ex)when(ex.Message==outcome){}
                string expected=outcome=="setup error"?"setup":"setup,TX,audio,RX";
                if(string.Join(",",steps)!=expected)throw new IOException("Incorrect serial PTT sequence.");
                if(Convert.ToHexString(File.ReadAllBytes(lockFile))!=(outcome=="setup error"?"":wire))throw new IOException($"Incorrect CAT bytes for {profile}.");
                using var reopened=File.Open(lockFile,FileMode.Open,FileAccess.ReadWrite,FileShare.None);
            }
        }).GetAwaiter().GetResult();
        var deskRoot=Path.Combine(testRoot,"password-desk");
        var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
        T Field<T>(Desk form,string name)=>(T)typeof(Desk).GetField(name,flags).GetValue(form);
        void SaveForm(Desk form)=>typeof(Desk).GetMethod("Save",flags).Invoke(form,null);
        var savedAudio=new Station(Tx:"old-tx",Rx:"old-rx",TxDeviceName:"USB output",RxDeviceName:"USB input");
        var audioStore=new StationStorage(portable,Path.Combine(testRoot,"audio-profile"));audioStore.Save(savedAudio);
        var restoredAudio=audioStore.Read();
        var currentAudio=new Desk.Device("USB output","new-tx");
        if(Desk.ResolveDevice(new[]{currentAudio},restoredAudio.Tx,restoredAudio.TxDeviceName)!=currentAudio ||
           Desk.ResolveDevice(Array.Empty<Desk.Device>(),restoredAudio.Rx,restoredAudio.RxDeviceName)!=new Desk.Device("USB input","old-rx",false) ||
           Desk.ResolveDevice(new[]{currentAudio,new Desk.Device("USB output","another")},restoredAudio.Tx,restoredAudio.TxDeviceName).Available ||
           Desk.ResolveDevice(new[]{currentAudio},currentAudio.Id,"")!=currentAudio)
            throw new IOException("Saved audio device resolution failed.");
        var first=Guid.NewGuid().ToString("N");var second=Guid.NewGuid().ToString("N");
        using(var form=new Desk(deskRoot)){
            if(!Directory.Exists(Path.Combine(deskRoot,"test-user","RXPixs")))throw new IOException("RX folder missing on startup.");
            if(!Directory.Exists(Path.Combine(deskRoot,"test-user","RXApps")))throw new IOException("RXApps missing at startup.");
            Field<TextBox>(form,"rxApps").Text=Path.Combine(deskRoot,"Applications");
            if(form.Text!="FreeDVPix 1.104")throw new IOException("Unexpected desktop title.");
            var flex=Field<CheckBox>(form,"flexPtt");var ports=Field<ComboBox>(form,"comPort");
            if(!flex.Checked || ports.Enabled)throw new IOException("Existing Flex PTT default lost.");
            var serial=Field<CheckBox>(form,"serialPtt");
            foreach(var choice in new[]{flex,serial}){
                var fields=(TableLayoutPanel)choice.Parent;
                if(fields.GetColumn(choice)!=0 || fields.GetRow(choice)!=0 || fields.GetColumnSpan(choice)!=2)
                    throw new IOException("PTT selection must start at the left of its section.");
            }
            serial.Checked=true;
            if(flex.Checked || !ports.Enabled || Field<TextBox>(form,"host").Enabled)throw new IOException("COM PTT activation failed.");
            flex.Checked=true;
            if(serial.Checked || ports.Enabled || !Field<TextBox>(form,"host").Enabled)throw new IOException("Flex PTT activation failed.");
            serial.Checked=true;ports.Items.Add("COM12345");ports.SelectedItem="COM12345";
            if(Field<ComboBox>(form,"catProfile").Text!=SerialPtt.Kenwood)throw new IOException("Default CAT commands changed.");
            Field<ComboBox>(form,"catProfile").SelectedItem=SerialPtt.Custom;
            Field<TextBox>(form,"host").Text="192.0.2.20";
            typeof(Desk).GetField("discoveredDetails",flags).SetValue(form,"Model: FLEX-6600");
            Field<TextBox>(form,"customTx").Text="TX1;";Field<TextBox>(form,"customRx").Text="hex:52 58 0D";
            Field<ComboBox>(form,"parity").SelectedItem="Even";
            Field<ComboBox>(form,"baud").SelectedItem=38400;Field<ComboBox>(form,"bits").SelectedItem=7;
            Field<ComboBox>(form,"dtr").SelectedItem="High";Field<ComboBox>(form,"rts").SelectedItem="High";
            Field<ComboBox>(form,"stopBits").SelectedItem="2";Field<ComboBox>(form,"handshake").SelectedItem="RTS/CTS";
            using(var reopened=new Desk(deskRoot)){
                var remembered=Field<Station>(reopened,"station");
                if(remembered.UseFlexPtt || remembered.Com!=new ComSettings("COM12345",38400,7,"2","RTS/CTS","Even",SerialPtt.Custom,"TX1;","hex:52 58 0D",true,true))
                    throw new IOException("PTT edits lost before explicit Save Settings.");
                typeof(Desk).GetMethod("RefreshPorts",flags).Invoke(reopened,new object[]{"COM12345"});
                if(Field<ComboBox>(reopened,"comPort").Text!="COM12345")throw new IOException("Port refresh lost selection.");
            }
            Field<TextBox>(form,"txArchive").Text=Path.Combine(deskRoot,"Sent Pictures");
            Field<TextBox>(form,"rxArchive").Text=Path.Combine(deskRoot,"Received Pictures");
            Field<TextBox>(form,"password").Text=first;Field<TextBox>(form,"digiPass").Text=second;
            Field<CheckBox>(form,"rememberTx").Checked=true;Field<CheckBox>(form,"rememberDigi").Checked=true;
            SaveForm(form);
        }
        var stored=File.ReadAllText(Path.Combine(deskRoot,"test-user","settings.json"));
        if(stored.Contains(first)||stored.Contains(second))throw new IOException("Password stored as plaintext.");
        using(var form=new Desk(deskRoot)){
            var profile=Field<Station>(form,"station");
            if(Field<Label>(form,"radioInfo").Text!="Model: FLEX-6600")throw new IOException("Saved discovery information missing.");
            if(profile.UseFlexPtt || profile.Com!=new ComSettings("COM12345",38400,7,"2","RTS/CTS","Even",SerialPtt.Custom,"TX1;","hex:52 58 0D",true,true) || Field<ComboBox>(form,"catProfile").Text!=SerialPtt.Custom || Field<ComboBox>(form,"comPort").Text!="COM12345")
                throw new IOException("COM settings were not restored.");
            if(Field<ComboBox>(form,"rts").Enabled || Field<ComboBox>(form,"dtr").Text!="High")throw new IOException("RTS/CTS ownership or DTR selection lost.");
            Field<ComboBox>(form,"handshake").SelectedItem="None";
            if(!Field<ComboBox>(form,"rts").Enabled || Field<ComboBox>(form,"rts").Text!="High")throw new IOException("Manual RTS selection lost.");
            foreach(var (field,dir) in new[]{("txArchive","Sent Pictures"),("rxArchive","Received Pictures")}){
                string path=Path.Combine(deskRoot,dir);
                if(Field<TextBox>(form,field).Text!=path || !Directory.Exists(path))throw new IOException("Picture folder selection was not saved.");
                string saved=(string)typeof(Desk).GetMethod("Store",flags).Invoke(form,new object[]{field=="txArchive"?"TX":"RX",new byte[]{1,2,3},null});
                if(Path.GetDirectoryName(saved)!=path)throw new IOException("Incorrect selected archive.");
            }
            var dcb=SerialPtt.Configure(profile.Com,default);
            for(int index=0;index<SerialPtt.Parities.Length;index++){
                var check=SerialPtt.Configure(profile.Com with{Parity=SerialPtt.Parities[index]},default);
                if(check.Parity!=index || ((check.Flags&2)!=0)!=(index!=0))throw new IOException("Incorrect COM parity mapping.");
            }
            if(dcb.Baud!=38400 || dcb.ByteSize!=7 || dcb.StopBits!=2 || dcb.Parity!=2 || dcb.Flags!=(8199u | (1u<<4)))throw new IOException("COM parameters mismatch.");
            if(Field<TextBox>(form,"password").Text!=first || Field<TextBox>(form,"digiPass").Text!=second)throw new IOException("Separate credentials did not reload.");
            void ResetFolder(string name){
                var button=(Button)Buttons(form).Single(b=>b.AccessibleName=="Use default "+name);
                typeof(Button).GetMethod("OnClick",flags).Invoke(button,new object[]{EventArgs.Empty});
            }
            if(profile.RxApps!=Path.Combine(deskRoot,"Applications") || !Directory.Exists(profile.RxApps))throw new IOException("Custom RXApps path not saved.");
            ResetFolder("RX Application Folder");
            if(Field<TextBox>(form,"rxApps").Text!=Path.Combine(deskRoot,"test-user","RXApps"))throw new IOException("RXApps reset failed.");
            ResetFolder("RX received picture folder");
            if(Field<TextBox>(form,"rxArchive").Text!=Path.Combine(deskRoot,"test-user","RXPixs") ||
               Field<TextBox>(form,"txArchive").Text!=profile.TxArchive)throw new IOException("RX reset changed the wrong folder.");
            ResetFolder("TX sent picture folder");
            if(Field<TextBox>(form,"txArchive").Text!=Path.Combine(deskRoot,"test-user","TXPixs"))throw new IOException("TX reset failed.");
            Field<CheckBox>(form,"rememberTx").Checked=false;SaveForm(form);
        }
        using(var form=new Desk(deskRoot)){
            if(Field<TextBox>(form,"rxArchive").Text!=Path.Combine(deskRoot,"test-user","RXPixs") ||
               Field<TextBox>(form,"txArchive").Text!=Path.Combine(deskRoot,"test-user","TXPixs"))
                throw new IOException("Default folders did not persist.");
            if(Field<TextBox>(form,"password").Text!="" || Field<TextBox>(form,"digiPass").Text!=second)throw new IOException("Independent forget failed.");
            Field<CheckBox>(form,"rememberDigi").Checked=false;SaveForm(form);
        }
        using(var form=new Desk(deskRoot)){
            if(Field<TextBox>(form,"digiPass").Text!="")throw new IOException("Digi-Sites forget failed.");
        }
        var localRoot=Path.Combine(testRoot,"LocalAppData");
        var oldPath=Path.Combine(localRoot,"FreeDVSSTV","settings.json");
        Directory.CreateDirectory(Path.GetDirectoryName(oldPath));File.WriteAllText(oldPath,stored);
        var documentsStore=new StationStorage(portable,Path.Combine(testRoot,"Documents","FreeDVPix"),localRoot);
        var migrated=documentsStore.Read();
        if(SavedPassword.Open(migrated.TxPasswordBlob,"TX image server",migrated.Upload,migrated.User)!=first ||
           SavedPassword.Open(migrated.DigiPasswordBlob,"Digi-Sites",migrated.DigiAddress,migrated.DigiUser)!=second)
            throw new IOException("Remembered passwords did not survive Documents migration.");
        documentsStore.Save(migrated with{Caption="Documents copy"});
        if(documentsStore.Read().Caption!="Documents copy")throw new IOException("Existing Documents settings overwritten.");
        var discoveryRoot=Path.Combine(testRoot,"discovery-save");
        var found=new DiscoveredRadio("FLEX-6600","Test",System.Net.IPAddress.Parse("192.0.2.15"),"S1","1.0","TEST");
        using(var form=new Desk(discoveryRoot)){
            Field<TextBox>(form,"caption").Text="Unsaved caption";
            form.SaveDiscoveredRadio(found);
        }
        using(var form=new Desk(discoveryRoot)){
            var loaded=Field<Station>(form,"station");
            if(loaded.Host!=found.Address.ToString() || loaded.FlexDetails!=found.Details || loaded.Caption=="Unsaved caption")
                throw new IOException("Radio discovery did not independently save the selected station.");
        }
        var modeRoot=Path.Combine(testRoot,"mode-desk");
        using(var form=new Desk(modeRoot)){
            var hybridFtp=Field<RadioButton>(form,"hybridFtp");
            if(!hybridFtp.Checked || !Field<RadioButton>(form,"weakSignal").Checked || Field<Station>(form,"station").PictureEdge!=1280 || Field<Station>(form,"station").TxLevel!=50)throw new IOException("New station defaults incorrect.");
            Field<RadioButton>(form,"normal").Checked=true;
            if(!Field<RadioButton>(form,"lowerSidebandId").Checked)throw new IOException("Waterfall ID orientation default incorrect.");
            Field<RadioButton>(form,"upperSidebandId").Checked=true;
            var autoId=Field<CheckBox>(form,"idAfterPicture");
            if(autoId.Checked)throw new IOException("Auto ID must default to off.");
            Field<TextBox>(form,"stationCall").Text="W0TTP";
            autoId.Checked=true;
            Field<TextBox>(form,"digiHost").Text="ftp.example.org";SaveForm(form);
            if(hybridFtp.Checked)throw new IOException("Digi-Sites alone should default to Full RF.");
            Field<TextBox>(form,"upload").Text="ftp.example.org";SaveForm(form);
            if(hybridFtp.Checked)throw new IOException("Incomplete TX server should default to Full RF.");
            Field<TextBox>(form,"download").Text="https://example.org/images";SaveForm(form);
            if(hybridFtp.Checked)throw new IOException("FTP settings overrode Normal.");
            hybridFtp.Checked=true;SaveForm(form);
            if(!hybridFtp.Checked)throw new IOException("Manual Hybrid FTP selection was lost.");
        }
        using(var form=new Desk(modeRoot)){
            var hybridFtp=Field<RadioButton>(form,"hybridFtp");
            if(!Field<RadioButton>(form,"upperSidebandId").Checked || Field<RadioButton>(form,"lowerSidebandId").Checked)throw new IOException("Waterfall ID orientation setting was lost.");
            if(!Field<CheckBox>(form,"idAfterPicture").Checked || Field<Station>(form,"station").Callsign!="W0TTP")throw new IOException("Automatic ID settings were not restored.");
            if(!hybridFtp.Checked)throw new IOException("Hybrid FTP was not restored as the startup default.");
            Field<TextBox>(form,"download").Clear();SaveForm(form);
            if(!hybridFtp.Checked)throw new IOException("Removing FTP settings overrode Hybrid FTP.");
            Field<RadioButton>(form,"normal").Checked=true;
            Field<RadioButton>(form,"weakSignal").Checked=true;
        }
        using(var form=new Desk(modeRoot)){
            if(!Field<RadioButton>(form,"weakSignal").Checked || Field<RadioButton>(form,"lowPowerOff").Checked)throw new IOException("DataC3 On was not restored.");
            Field<RadioButton>(form,"lowPowerOff").Checked=true;
            if(!Field<RadioButton>(form,"normal").Checked)throw new IOException("Normal was not restored.");
            var size=Field<FlowLayoutPanel>(form,"pictureSize").Controls.OfType<RadioButton>().ToArray();
            using var source=new Bitmap(800,1600);
            size[1].Checked=true;
            typeof(Desk).GetMethod("SetPicture",flags).Invoke(form,new object[]{source});
            void CheckSize(int w,int h){
                var preview=Field<PictureBox>(form,"preview");
                using var stream=new MemoryStream(Field<byte[]>(form,"prepared"));
                using var image=Image.FromStream(stream);
                if(preview.Image.Size!=new Size(w,h) || image.Size!=preview.Image.Size)throw new IOException("TX dimensions differ.");
            }
            CheckSize(640,1280);size[0].Checked=true;CheckSize(800,1600);
            size[2].Checked=true;CheckSize(512,1024);size[3].Checked=true;CheckSize(400,800);size[4].Checked=true;CheckSize(300,600);
            Field<RadioButton>(form,"hybridFtp").Checked=true;if(!Field<RadioButton>(form,"hybridFtp").Checked)throw new IOException("Hybrid FTP selection failed.");CheckSize(300,600);
        }
        using(var form=new Desk(modeRoot)){
            if(!Field<RadioButton>(form,"lowPowerOff").Checked || Field<RadioButton>(form,"weakSignal").Checked)throw new IOException("DataC3 Off was not restored.");
            if(!Field<FlowLayoutPanel>(form,"pictureSize").Controls.OfType<RadioButton>().Single(r=>(int)r.Tag==600).Checked)throw new IOException("Picture size was not saved.");
        }
        using var picture=new Bitmap(110,80);
        using(var g=Graphics.FromImage(picture))g.Clear(Color.SteelBlue);
        foreach(bool weak in new[]{false,true})
        foreach(bool hybrid in new[]{false,true}){
            var data=hybrid?System.Text.Encoding.UTF8.GetBytes("https://example.org/images/test.jpg"):Transfer.Prepare(picture,"TEST",false);
            var path=Path.Combine(folder,Guid.NewGuid()+".wav");
            try{
                PictureBench.Encode(PictureBench.Pack(data,hybrid,weak),path);
                File.Copy(path,Path.Combine(folder,(weak?"weak-":"")+(hybrid?"hybrid.wav":"picture.wav")),true);byte[] capture=null;
                if(hybrid && !weak){
                    // Suppress the preamble to force acquisition from the postamble.
                    using var damaged=File.OpenWrite(path);
                    damaged.Position=44;
                    damaged.Write(new byte[2800*2]);
                    damaged.Position=damaged.Length;
                    damaged.Write(new byte[16000]);
                    using var header=new BinaryWriter(damaged);
                    damaged.Position=4;header.Write(checked((int)damaged.Length-8));
                    damaged.Position=40;header.Write(checked((int)damaged.Length-44));
                }
                using(var wav=new NAudio.Wave.WaveFileReader(path))
                using(var listener=new Listener(wav.WaveFormat)){
                    listener.Complete+=(d,h,snr)=>{if(h==hybrid){capture=d;File.AppendAllText(Path.Combine(folder,"rx-measurements.txt"),$"{h}: {snr} dB{Environment.NewLine}");}};
                    byte[] chunk=new byte[960];int n;
                    while((n=wav.Read(chunk,0,chunk.Length))>0)listener.Feed(chunk,n);
                }
                if(capture==null || !capture.SequenceEqual(data))throw new IOException("Streaming receive failed.");
                var recovered=PictureBench.Unpack(PictureBench.Decode(path),out bool mode);
                if(mode!=hybrid || !data.SequenceEqual(recovered))throw new IOException("Modem round trip failed.");
            }finally{File.Delete(path);}
        }
        using(var listener=new Listener(new NAudio.Wave.WaveFormat(8000,16,1))){
            var expected=System.Text.Encoding.UTF8.GetBytes("https://example.org/images/test.jpg");
            using var rxMonitor=new SignalPanel(new Panel(),new Panel(),new Panel(),new Panel());
            var modeLabel=rxMonitor.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<Label>().Single(label=>label.AccessibleName=="Decoded picture mode");
            listener.Progress+=rxMonitor.ReceiveFrame;
            int recovered=0;
            listener.Complete+=(data,hybrid,snr)=>{
                if(!hybrid || !data.SequenceEqual(expected))throw new IOException("Unexpected auto-mode payload.");
                recovered++;
            };
            foreach(var name in new[]{"hybrid.wav","weak-hybrid.wav","hybrid.wav"}){
                using var wav=new NAudio.Wave.WaveFileReader(Path.Combine(folder,name));
                var random=new Random(177);
                var chunk=new byte[960];
                int previousCount=recovered,n;
                while((n=wav.Read(chunk,0,chunk.Length))>0){
                    if(name=="weak-hybrid.wav"){
                        for(int i=0;i<n;i+=2){
                            double noise=4000*Math.Sqrt(-2*Math.Log(1-random.NextDouble()))*Math.Cos(2*Math.PI*random.NextDouble());
                            short noisy=(short)Math.Clamp(Math.Round((BitConverter.ToInt16(chunk,i)+noise)*0.5),short.MinValue,short.MaxValue);
                            BitConverter.TryWriteBytes(chunk.AsSpan(i,2),noisy);
                        }
                    }
                    listener.Feed(chunk,n);
                }
                listener.Feed(new byte[16000],16000);
                if(modeLabel.Text!=(name=="weak-hybrid.wav"?"Weak Signal DataC3":"DataC1"))throw new IOException("Incorrect decoded mode for "+name);
                if(recovered!=previousCount+1)throw new IOException("Continuous dual-mode reception failed for "+name);
            }
            rxMonitor.ResetRx();
            if(modeLabel.Text.Length!=0)throw new IOException("RX reset left a stale mode label.");
        }
        Task.Run(async()=>{
            foreach(var operation in new[]{"play","cancel","test PTT","DAX already on"}){
                bool cancel=operation=="cancel";
                using var sim=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);sim.Start();
                var commands=new List<string>();
                var server=Task.Run(async()=>{
                    using var peer=await sim.AcceptTcpClientAsync();using var net=peer.GetStream();
                    using var lines=new StreamReader(net);using var output=new StreamWriter(net){AutoFlush=true};
                    bool radioDax=operation=="DAX already on";
                    string request;
                    while((request=await lines.ReadLineAsync())!=null){
                        var pieces=request.Split('|');string command=pieces[1];commands.Add(command);
                        if(command=="sub radio all")await output.WriteLineAsync("S0|interlock state=READY");
                        if(command=="sub tx all")await output.WriteLineAsync("S0|transmit dax="+(radioDax?"1":"0"));
                        if(command.StartsWith("xmit "))await output.WriteLineAsync("S0|interlock state="+(command=="xmit 1"?"TRANSMITTING":"READY"));
                        await output.WriteLineAsync("R"+pieces[0][1..]+"|0|");

                    }
                });
                if(operation=="test PTT"){
                    await Radio.TestPtt("127.0.0.1",CancellationToken.None,((System.Net.IPEndPoint)sim.LocalEndpoint).Port);
                }else using(var rig=new Radio()){
                    await rig.Connect("127.0.0.1",((System.Net.IPEndPoint)sim.LocalEndpoint).Port);
                    try{await rig.Transmit(t=>cancel?Task.FromCanceled(new CancellationToken(true)):Task.CompletedTask,CancellationToken.None);}
                    catch(OperationCanceledException)when(cancel){}
                }
                await server;
                string expected="sub radio all;sub tx all;transmit set dax=1;xmit 1;xmit 0;transmit set dax=0";
                if(operation=="DAX already on")expected="sub radio all;sub tx all;xmit 1;xmit 0";
                if(string.Join(";",commands)!=expected)throw new IOException("Incorrect radio control sequence.");
            }
            if(int.TryParse(Environment.GetEnvironmentVariable("FLEXPICTURE_TEST_FTP_PORT"),out var port)){
                var address=$"ftp://127.0.0.1:{port}/pictures/";
                var profile=new Station(Upload:address,Download:address,User:"test",Tls:false);
                var data=Transfer.Prepare(picture,"HYBRID",true,"KT4JW");
                using var timeout=new CancellationTokenSource(20000);
                var uploadProgress=new List<(long,int?)>();
                var link=await Transfer.Upload(data,profile,"test",timeout.Token,(bytes,percent,state)=>uploadProgress.Add((bytes,percent)));
                if(uploadProgress.First()!=(data.LongLength,0) || uploadProgress.Last()!=(data.LongLength,100))throw new IOException("Upload counter mismatch.");
                var receiver=new Station(Download:"https://example.org/different-station/",ReceiveFolders:address);
                var wavPath=Path.Combine(folder,Guid.NewGuid()+".wav");
                byte[] decoded=null;
                try{
                    PictureBench.Encode(PictureBench.Pack(link,true),wavPath);
                    using var wave=new NAudio.Wave.WaveFileReader(wavPath);
                    var up=new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(wave),48000);
                    var stereo=new NAudio.Wave.SampleProviders.MonoToStereoSampleProvider(up);
                    using var rx=new Listener(stereo.WaveFormat);
                    rx.Complete+=(bytes,h,snr)=>{if(h)decoded=bytes;};
                    float[] samples=new float[960];byte[] block=new byte[3840];int read;
                    while((read=stereo.Read(samples,0,samples.Length))>0){
                        Buffer.BlockCopy(samples,0,block,0,read*4);rx.Feed(block,read*4);
                    }
                }finally{File.Delete(wavPath);}
                if(decoded==null || !link.SequenceEqual(decoded))throw new IOException("48 kHz stereo hybrid receive failed.");
                var qsl=System.Text.Encoding.UTF8.GetBytes("https://www.qsl.net/otherstation/"+new string('a',64)+".jpg");
                Transfer.PictureAddress(qsl,new Station());
                var downloadProgress=new List<(long,int?)>();
                var copy=await Transfer.Download(decoded,receiver,timeout.Token,(bytes,percent,state)=>downloadProgress.Add((bytes,percent)));
                if(downloadProgress.First()!=(0L,0) || downloadProgress.Last()!=(copy.LongLength,100))throw new IOException("Download counter mismatch.");
                if(PictureInfo.Sender(copy)!="KT4JW" || !copy.SequenceEqual(data))throw new IOException("FTP picture mismatch.");
                string appPath=Path.Combine(folder,"bench attachment.pdf");
                var content=new byte[5*1024*1024];new Random(42).NextBytes(content);
                File.WriteAllBytes(appPath,content);
                var appRef=await AppPackage.Upload(appPath,profile,"test",timeout.Token);
                PictureBench.Encode(PictureBench.Pack(appRef,true),wavPath);
                var app=AppPackage.Decode(PictureBench.Unpack(PictureBench.Decode(wavPath),out bool appHybrid));
                if(!appHybrid || app.Name!="bench attachment.pdf")throw new IOException("Application RF reference mismatch.");
                var rxApps=Path.Combine(folder,"received-apps");
                var saved=await app.Download(receiver,rxApps,timeout.Token);
                if(saved!=Path.Combine(rxApps,app.Name) || !File.ReadAllBytes(saved).SequenceEqual(content))throw new IOException("Application download mismatch.");
                if(await app.Download(receiver,rxApps,timeout.Token)==saved)throw new IOException("Application was overwritten.");
                var ftp=ServerFiles.FtpFolder(profile.Upload);
                var pictures=await ServerFiles.UploadedPictures(ftp,profile.User,"test",false,timeout.Token);
                if(pictures.Length!=1 || !pictures[0].EndsWith(".jpg"))throw new IOException("Cleanup did not isolate uploaded pictures.");
                await ServerFiles.DeletePicture(ftp,profile.User,"test",false,pictures[0],timeout.Token);
                if((await ServerFiles.UploadedPictures(ftp,profile.User,"test",false,timeout.Token)).Length!=0)throw new IOException("Cleanup failed.");
            }
        }).GetAwaiter().GetResult();
                var pcm=new byte[12];
        for(int i=0;i<6;i++)BitConverter.TryWriteBytes(pcm.AsSpan(2*i,2),(short)16384);
        using(var audio=new NAudio.Wave.RawSourceWaveStream(new MemoryStream(pcm),new NAudio.Wave.WaveFormat(8000,16,1))){
            var volume=new TxAudioLevel(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(audio),100);
            foreach(var percent in new[]{100,50,0}){
                volume.Set(percent);float[] values=new float[2];
                if(volume.Read(values,0,2)!=2 || Math.Abs(values[0]-0.5f*percent/100)>0.0001)throw new IOException("TX audio gain failed.");
            }
        }
        string placementRoot=Path.Combine(folder,"window-test");
        Rectangle expectedBounds;
        using(var firstWindow=new Desk(placementRoot)){
            firstWindow.Show();Application.DoEvents();
            var area=Screen.FromControl(firstWindow).WorkingArea;
            firstWindow.Bounds=new Rectangle(area.Left+12,area.Top+18,950,650);
            expectedBounds=firstWindow.Bounds;firstWindow.Close();
        }
        using(var nextWindow=new Desk(placementRoot)){
            nextWindow.Show();Application.DoEvents();
            if(nextWindow.Bounds!=expectedBounds)throw new IOException($"Window position was not restored: {nextWindow.Bounds}, expected {expectedBounds}.");
            nextWindow.WindowState=FormWindowState.Maximized;Application.DoEvents();nextWindow.Close();
        }
        using(var maximizedWindow=new Desk(placementRoot)){
            maximizedWindow.Show();Application.DoEvents();
            if(maximizedWindow.WindowState!=FormWindowState.Maximized)throw new IOException("Maximized state was not restored.");
            maximizedWindow.Close();
        }
        using var desk=new Desk(Path.Combine(folder,"test-station"));desk.CreateControl();desk.Show();Application.DoEvents();
        var tabs=desk.Controls.OfType<TabControl>().Single();
        var help=tabs.TabPages.Cast<TabPage>().Single(p=>p.Text=="Help");
        var topics=help.Controls.OfType<ComboBox>().Single();var reader=help.Controls.OfType<Panel>().Single().Controls.OfType<TableLayoutPanel>().Single();
        var helpText=new System.Text.StringBuilder();
        for(int i=0;i<topics.Items.Count;i++){topics.SelectedIndex=i;foreach(Control line in reader.Controls)helpText.AppendLine(line.Text);}
        foreach(ToolStripItem tool in Field<PictureBox>(desk,"preview").ContextMenuStrip.Items)
            if(!helpText.ToString().Contains(tool.Text))throw new IOException("Missing Pix Tools help for "+tool.Text);
        if(!AppPackage.Supported("example.PDF"))throw new IOException("PDF attachment is unavailable.");
        using(var mediaDesk=new Desk(Path.Combine(testRoot,"media"))){
            string gifFile=Path.Combine(testRoot,"animated.gif");
            const string header="47494638396101000100800000000000FFFFFF21FF0B4E45545343415045322E300301000000";
            const string frame="21F904000A0000002C0000000001000100000202";
            File.WriteAllBytes(gifFile,Convert.FromHexString(header+frame+"440100"+frame+"4C01003B"));
            var supplied=Environment.GetEnvironmentVariable("FREEDVPIX_TEST_GIF");
            if(!string.IsNullOrWhiteSpace(supplied))gifFile=supplied;
            using var expected=Image.FromFile(gifFile);
            var frameAxis=System.Drawing.Imaging.FrameDimension.Time;
            typeof(Desk).GetMethod("SelectDroppedFile",flags).Invoke(mediaDesk,new object[]{gifFile});
            var shown=Field<PictureBox>(mediaDesk,"preview").Image;
            if(!ImageAnimator.CanAnimate(shown) || shown.Size!=expected.Size ||
               shown.GetFrameCount(frameAxis)!=expected.GetFrameCount(frameAxis))
                throw new IOException("TX preview must retain all animated GIF frames.");
            if(Field<Button>(mediaDesk,"selectFile").FindForm()!=mediaDesk)throw new IOException("Missing Select File button.");
            if(Field<string>(mediaDesk,"applicationPath")!=gifFile)throw new IOException("Animated GIF was flattened.");
            typeof(Desk).GetMethod("PlayReceivedMedia",flags).Invoke(mediaDesk,new object[]{gifFile});
            var player=mediaDesk.OwnedForms.Single();
            if(!ImageAnimator.CanAnimate(player.Controls.OfType<PictureBox>().Single().Image))throw new IOException("Received GIF lost its animation.");
            player.Close();
            // One-page PDF with a solid red square.
            string pdf=Path.Combine(testRoot,"red page.pdf");
            File.WriteAllBytes(pdf,Convert.FromBase64String("JVBERi0xLjQKMSAwIG9iago8PCAvVHlwZSAvQ2F0YWxvZyAvUGFnZXMgMiAwIFIgPj4KZW5kb2JqCjIgMCBvYmoKPDwgL1R5cGUgL1BhZ2VzIC9LaWRzIFszIDAgUl0gL0NvdW50IDEgPj4KZW5kb2JqCjMgMCBvYmoKPDwgL1R5cGUgL1BhZ2UgL1BhcmVudCAyIDAgUiAvTWVkaWFCb3ggWzAgMCAxMDAgMTAwXSAvQ29udGVudHMgNCAwIFIgPj4KZW5kb2JqCjQgMCBvYmoKPDwgL0xlbmd0aCAyNSA+PgpzdHJlYW0KMSAwIDAgcmcgMCAwIDEwMCAxMDAgcmUgZgplbmRzdHJlYW0KZW5kb2JqCnhyZWYKMCA1CjAwMDAwMDAwMDAgNjU1MzUgZiAKMDAwMDAwMDAwOSAwMDAwMCBuIAowMDAwMDAwMDU4IDAwMDAwIG4gCjAwMDAwMDAxMTUgMDAwMDAgbiAKMDAwMDAwMDIwMiAwMDAwMCBuIAp0cmFpbGVyCjw8IC9TaXplIDUgL1Jvb3QgMSAwIFIgPj4Kc3RhcnR4cmVmCjI3NwolJUVPRgo="));
            void SelectAttachment(string path)=>typeof(Desk).GetMethod("SelectDroppedFile",flags).Invoke(mediaDesk,new object[]{path});
            SelectAttachment(pdf);
            var preview=Field<PictureBox>(mediaDesk,"preview");
            var timer=System.Diagnostics.Stopwatch.StartNew();
            while(preview.Image==null && timer.Elapsed<TimeSpan.FromSeconds(35)){
                Application.DoEvents();Thread.Sleep(15);
            }
            if(preview.Image is not Bitmap firstPage || firstPage.GetPixel(firstPage.Width/2,firstPage.Height/2).R<230 ||
               firstPage.GetPixel(firstPage.Width/2,firstPage.Height/2).G>30 || Field<string>(mediaDesk,"applicationPath")!=pdf)
                throw new IOException("PDF preview did not show the selected document.");
            string zip=Path.Combine(testRoot,"Archive.zip");
            using(System.IO.Compression.ZipFile.Open(zip,System.IO.Compression.ZipArchiveMode.Create)){}
            SelectAttachment(zip);
            if(preview.Image!=null || !preview.AccessibleDescription.Contains("ZIP archive") || !preview.AccessibleDescription.Contains("Archive.zip"))
                throw new IOException("ZIP file card unavailable.");
        }
        var footer=desk.Controls.OfType<TableLayoutPanel>().Single(t=>t.Dock==DockStyle.Bottom);
        if(footer.RowCount!=1 || footer.GetColumn(Field<Label>(desk,"status"))!=0)throw new IOException("Incorrect audio footer layout.");
        foreach(var (field,title) in new[]{("rx","RX Input"),("tx","TX Output")}){
            var combo=Field<ComboBox>(desk,field);var label=footer.Controls.OfType<Label>().Single(l=>l.AccessibleName==title);
            int previousIndex=combo.SelectedIndex;combo.Items.Add("Test audio "+field);combo.SelectedIndex=combo.Items.Count-1;
            if(footer.GetColumn(label)!=(field=="rx"?1:2) || label.Text!=title+" · Test audio "+field || label.Height<desk.Font.Height)throw new IOException("Footer audio selection failed.");
            combo.SelectedIndex=previousIndex;combo.Items.RemoveAt(combo.Items.Count-1);
        }
        if(Field<PictureBox>(desk,"received").Parent.Text!="Received Picture" || Field<PictureBox>(desk,"preview").Parent.Text!="Transmit Preview")throw new IOException("Incorrect picture pane titles.");
        var txBox=Field<PictureBox>(desk,"preview");
        var previousTab=tabs.SelectedTab;
        tabs.SelectedIndex=1;Application.DoEvents();
        using(var surface=new Bitmap(txBox.Width,txBox.Height))
        using(var plain=new Bitmap(2,2)){
            using(var fill=Graphics.FromImage(plain))fill.Clear(Color.Navy);
            var oldImage=txBox.Image;
            try{
                bool ShowsHint(){
                    txBox.DrawToBitmap(surface,txBox.ClientRectangle);
                    for(int y=0;y<surface.Height;y++)for(int x=0;x<surface.Width;x++)if(surface.GetPixel(x,y).R>160)return true;
                    return false;
                }
                txBox.Image=null;
                if(!ShowsHint())throw new IOException("Empty TX preview instructions missing.");
                txBox.Image=plain;
                if(ShowsHint())throw new IOException("Instructions cover loaded TX preview.");
            }finally{txBox.Image=oldImage;tabs.SelectedTab=previousTab;}
        }
        if(tabs.TabPages[2].Text!="Text")throw new IOException("Missing Text tab after TX.");
        var message=new RadioText("W0TTP","Radio check — café\nSecond line.");
        foreach(bool weak in new[]{false,true}){
            string path=Path.Combine(folder,weak?"text-datac3.wav":"text-datac1.wav");
            PictureBench.Encode(PictureBench.Pack(message.Encode(),false,weak),path);
            var bytes=PictureBench.Unpack(PictureBench.Decode(path),out bool hybrid);
            if(hybrid || RadioText.Decode(bytes)!=message)throw new IOException("Text audio round trip failed.");
            CheckTextReceipt(bytes);
        }
        void CheckTextReceipt(byte[] bytes){
            var draftBox=Field<TextBox>(desk,"draft");
            draftBox.Text="Unsent draft";
            desk.Receive(bytes,false,fromRadio:false).GetAwaiter().GetResult();
            var inbox=Field<TextBox>(desk,"textRx");
            if(!inbox.ReadOnly || !inbox.Text.Contains("W0TTP") || !inbox.Text.Contains(message.Message.ReplaceLineEndings(Environment.NewLine)) ||
                inbox.Parent.Text!="Text RX" || draftBox.Parent.Text!="Text TX" || draftBox.Text!="Unsent draft")
                throw new IOException("Text panes did not preserve the draft or display the reception.");
            using var popup=desk.OwnedForms.Single(f=>f.Text=="FreeDVPix · Received text");
            if(popup.Controls.OfType<TextBox>().Single().Text!=message.Message.ReplaceLineEndings(Environment.NewLine))
                throw new IOException("Incorrect received text.");
            Buttons(popup).OfType<Button>().Single(b=>b.Text=="Reply").PerformClick();
            Application.DoEvents();
            if(tabs.SelectedTab.Text!="Text" || !draftBox.Focused || draftBox.SelectionStart!=draftBox.TextLength || draftBox.Text!="Unsent draft" || !popup.IsDisposed)
                throw new IOException($"Reply result: tab={tabs.SelectedTab.Text}, focused={draftBox.Focused}, caret={draftBox.SelectionStart}, length={draftBox.TextLength}, popup disposed={popup.IsDisposed}, visible={desk.Visible}, active={Form.ActiveForm?.Text}.");
        }
        tabs.SelectedIndex=1;
        var rxTime=new Reception(new DateTimeOffset(2026,12,18,4,27,0,TimeSpan.Zero),33);
        var tagged=Transfer.Prepare(picture,"RX",false,"KT4JW");
        var txFolder=Path.Combine(folder,"test-station","test-user","TXPixs");
        if(!Directory.Exists(txFolder))throw new IOException("TXPixs missing on startup.");
        var oldGallery=Directory.CreateDirectory(Path.Combine(folder,"test-station","Pictures")).FullName;
        File.WriteAllBytes(Path.Combine(oldGallery,"older-TX-legacy.jpg"),tagged);
        var txPath=(string)typeof(Desk).GetMethod("Store",flags).Invoke(desk,new object[]{"TX",tagged,null});
        if(Path.GetDirectoryName(txPath)!=txFolder || !File.ReadAllBytes(txPath).SequenceEqual(tagged) || Field<ListBox>(desk,"txHistory").Items.Count!=2)
            throw new IOException("TX archive or legacy history failed.");
        typeof(Desk).GetMethod("StoreText",flags).Invoke(desk,new object[]{"TX",message.Encode()});
        var storeApp=typeof(Desk).GetMethod("StoreApp",flags);
        foreach(var direction in new[]{"RX","TX"})
            storeApp.Invoke(desk,new object[]{direction,Path.Combine(folder,"previous folder","Example (1).zip"),12345L});
        using(var reopened=new Desk(Path.Combine(folder,"test-station"))){
            foreach(var (field,n) in new[]{("rxHistory",2),("txHistory",1)}){
                var entries=Field<ListBox>(reopened,field);
                if(entries.Items.Cast<object>().Count(x=>x.ToString().Contains(" text "))!=n)throw new IOException("Text history missing after restart.");
                entries.SelectedIndex=Enumerable.Range(0,entries.Items.Count).First(i=>entries.Items[i].ToString().Contains(" text "));
                if(!entries.Parent.Controls.OfType<TextBox>().Single().Text.Contains("Radio check"))throw new IOException("Text history preview failed.");
                var appIndex=Enumerable.Range(0,entries.Items.Count).Single(i=>entries.Items[i].ToString().Contains("application     Example (1).zip"));
                entries.SelectedIndex=appIndex;
                var previewText=entries.Parent.Controls.OfType<TextBox>().Single().Text;
                if(!previewText.Contains(Path.Combine(folder,"previous folder","Example (1).zip")) || !previewText.Contains(12345L.ToString("N0")+" bytes"))
                    throw new IOException("Incorrect application history preview.");
                if(field=="rxHistory"){
                    var open=Buttons(entries.Parent).Single(b=>b.Text=="Open containing folder");
                    if(!open.Enabled)throw new IOException("RX application folder action missing.");
                }
            }
        }
        desk.Receive(tagged,false,rxTime).GetAwaiter().GetResult();
        var recent=Field<HeardStations>(desk,"heard");
        var now=DateTimeOffset.Now;
        desk.Receive(tagged,false,new Reception(now.AddMinutes(-10),5)).GetAwaiter().GetResult();
        var firstTime=recent.Controls.OfType<ListView>().Single().Items[0].SubItems[2].Text;
        if(firstTime!=now.AddMinutes(-10).LocalDateTime.ToString("HH:mm:ss"))throw new IOException("First heard time incorrect.");
        desk.Receive(tagged,false,new Reception(now,15)).GetAwaiter().GetResult();
        var heardRows=recent.Controls.OfType<ListView>().Single();
        if(heardRows.Items.Count!=1 || heardRows.Items[0].Text!="KT4JW" || heardRows.Items[0].SubItems[1].Text!="+15 dB" || heardRows.Items[0].SubItems[2].Text!=now.LocalDateTime.ToString("HH:mm:ss"))throw new IOException("Heard list did not merge receptions.");
        using(var restored=new HeardStations()){
            restored.Restore(Path.Combine(folder,"test-station","test-user","RXPixs"));
            if(restored.Controls.OfType<ListView>().Single().Items.Count!=1)throw new IOException("Recent station was lost on restart.");
        }
        recent.Expire(now.AddHours(1));
        if(heardRows.Items.Count!=0)throw new IOException("Station did not expire.");
        desk.Receive(tagged,false,rxTime,fromRadio:false).GetAwaiter().GetResult();
        var legacyLine=PictureInfo.Line(Transfer.Prepare(picture,"",false),picture,new Reception(DateTimeOffset.Now,null));if(!legacyLine.Contains("From unknown") || !legacyLine.Contains("S/N unavailable"))throw new IOException("Legacy picture metadata mismatch.");
        var info=Field<Label>(desk,"receivedInfo").Text;
        if(!info.Contains("KT4JW") || !info.Contains("+33 dB") || !info.Contains("110 × 80 pixels") || !info.Contains(rxTime.Time.LocalDateTime.ToString("dd/MM/yyyy HH:mm")))throw new IOException("Received picture metadata mismatch.");
        if(tabs.SelectedTab.Text!="RX")throw new IOException("Completed picture did not select RX.");
        var receivedBox=Field<PictureBox>(desk,"received");
        var rxFile=Field<string>(desk,"displayedRxPath");
        var archive=Path.Combine(folder,"test-station","test-user","RXPixs");
        if(Path.GetFullPath(Path.GetDirectoryName(rxFile))!=Path.GetFullPath(archive) || !File.ReadAllBytes(rxFile).SequenceEqual(tagged))
            throw new IOException("RX archive location or contents incorrect.");
        var receivedImage=receivedBox.Image;
        receivedBox.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(item=>item.Text=="Send to TX Screen").PerformClick();
        var txCopy=Field<Bitmap>(desk,"original");
        if(tabs.SelectedTab.Text!="TX" || receivedBox.Image!=receivedImage || ReferenceEquals(txCopy,receivedImage) ||
           txCopy.Size!=receivedImage.Size || Field<PictureBox>(desk,"preview").Image==null)
            throw new IOException("Received picture did not copy into the TX preview.");
        receivedBox.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(item=>item.Text=="Remove from screen").PerformClick();
        if(receivedBox.Image!=null || Field<Label>(desk,"receivedInfo").Text!="" || !File.Exists(rxFile))
            throw new IOException("Remove from screen failed.");
        desk.Receive(tagged,false,rxTime,fromRadio:false).GetAwaiter().GetResult();
        var nextFile=Field<string>(desk,"displayedRxPath");
        var history=Field<ListBox>(desk,"rxHistory");
        var historyPage=tabs.TabPages.Cast<TabPage>().Single(page=>page.Text=="RX History");
        tabs.SelectedTab=historyPage;
        history.SelectedIndex=0;
        int older=Enumerable.Range(0,history.Items.Count).Single(i=>
            (string)history.Items[i].GetType().GetProperty("Path").GetValue(history.Items[i])==rxFile);
        if(older==0)throw new IOException("Expected an older RX history picture.");
        var row=history.GetItemRectangle(older);
        typeof(ListBox).GetMethod("OnMouseDown",flags).Invoke(history,new object[]{
            new MouseEventArgs(MouseButtons.Right,1,row.Left+2,row.Top+2,0)});
        if(history.SelectedIndex!=older || history.ContextMenuStrip!=historyPage.Controls.OfType<PictureBox>().Single().ContextMenuStrip)
            throw new IOException("Right-click did not target the archived picture.");
        history.ContextMenuStrip.Items.Cast<ToolStripItem>().Single(item=>item.Text=="Send to TX Screen").PerformClick();
        if(tabs.SelectedTab.Text!="TX" || Field<PictureBox>(desk,"preview").Image==null || !File.Exists(rxFile))
            throw new IOException("RX History did not load the TX preview.");
        int before=history.Items.Count;
        desk.DeleteReceivedPicture(nextFile);
        if(receivedBox.Image!=null || File.Exists(nextFile) || File.Exists(Path.ChangeExtension(nextFile,".json")) || !File.Exists(rxFile) || history.Items.Count!=before-1)
            throw new IOException("RX delete affected the wrong picture or left stale history.");
        desk.Receive(tagged,false,rxTime,fromRadio:false).GetAwaiter().GetResult();
        var scope=desk.Controls.OfType<Panel>().SelectMany(p=>p.Controls.OfType<AudioScope>()).Single();
        var panel=(SignalPanel)scope.Parent.Controls.OfType<SignalPanel>().Single();
        using(var probe=new Listener(new NAudio.Wave.WaveFormat(8000,16,1))){
            bool measured=false;
            probe.Spectrum+=(bins,peak,snr)=>{
                int max=Array.IndexOf(bins,bins.Max());
                if(max!=64 || peak!= -46 || Math.Abs(bins[max]-172)>3)throw new IOException($"Test tone expected 1 kHz at -46 dBFS with boosted display; measured bin {max}, peak {peak}, display {bins[max]}.");
                measured=true;scope.UpdateFrame(bins);panel.Audio(peak);
            };
            var tone=new byte[8192];
            for(int i=0;i<tone.Length/2;i++)BitConverter.TryWriteBytes(tone.AsSpan(i*2,2),(short)(164*Math.Sin(i*Math.PI/4)));
            probe.Feed(tone,tone.Length);
            scope.SetGain(100);
            if(scope.GainFactor!=4)throw new IOException("Display gain maximum incorrect.");
            scope.SetGain(50);
            if(!measured)throw new IOException("No spectrum measurement.");
        }
        desk.Show();desk.PerformLayout();Application.DoEvents();
        var fader=panel.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<TxFader>().Single();
        foreach(var (x,percent) in new[]{(0,0),(fader.Width/2,50),(fader.Width,100)}){
            fader.Value=fader.LevelAt(x);
            if(Math.Abs(panel.OutputLevel-percent)>1)throw new IOException("Incorrect horizontal fader gain.");
        }
        foreach(var (value,db) in new[]{(0,"−∞"),(50,(-6.0).ToString("F1")),(100,0.0.ToString("F1"))}){
            fader.Value=value;
            if(!fader.Parent.Controls.OfType<Label>().Any(label=>label.Text=="TX Level   "+db+" dB"))
                throw new IOException("Incorrect TX Level readout.");
        }
        foreach(var (db,color) in new[]{(-41,Color.LightBlue),(-40,Color.LimeGreen),(-20,Color.LimeGreen),(-19,Color.LimeGreen),(-10,Color.LimeGreen),(-9,Color.Red),(0,Color.Red)})
            if(PeakMeter.RangeColor(db)!=color)throw new IOException("Incorrect RX meter range at "+db);
        var onChoice=Field<RadioButton>(desk,"listenOn");
        var offChoice=Field<RadioButton>(desk,"listenOff");
        onChoice.PerformClick();Application.DoEvents();
        if(!offChoice.Checked || onChoice.Checked || !Field<Label>(desk,"status").Text.Contains("receive device"))
            throw new IOException("Listening must return to Off when the RX device is missing.");
        var weakChoice=Field<RadioButton>(desk,"weakSignal");
        var powerOff=Field<RadioButton>(desk,"lowPowerOff");
        var modeTable=(TableLayoutPanel)weakChoice.Parent.Parent;
        if(modeTable.GetControlFromPosition(0,8).Text!="TX status" || modeTable.GetControlFromPosition(0,9).Text!="RX status"
            || modeTable.GetColumnSpan(modeTable.GetControlFromPosition(1,8))!=2 || modeTable.GetColumnSpan(modeTable.GetControlFromPosition(1,9))!=2)
            throw new IOException("TX and RX status rows are misaligned.");
        var txHeading=(Label)modeTable.GetControlFromPosition(0,2);
        var typeHeading=(Label)modeTable.GetControlFromPosition(0,1);
        if(modeTable.GetControlFromPosition(0,0).Text!="RX Mode" || modeTable.GetRow(onChoice.Parent)!=0 || typeHeading.Text!="TX Type")
            throw new IOException("RX Mode must appear above TX Type.");
        if(weakChoice.Text!="On" || powerOff.Text!="Off" || txHeading.Text!="DataC3" || !txHeading.Font.Equals(typeHeading.Font) || txHeading.ForeColor!=typeHeading.ForeColor)
            throw new IOException("TX Mode heading mismatch.");
        weakChoice.PerformClick();
        if(powerOff.Checked)throw new IOException("DataC3 choices are not exclusive.");
        if(!weakChoice.Parent.ClientRectangle.Contains(weakChoice.Bounds) || !Field<Station>(desk,"station").WeakSignal)throw new IOException("Weak Signal selection failed.");
        var hybridChoice=Field<RadioButton>(desk,"hybridFtp");
        var normalChoice=Field<RadioButton>(desk,"normal");
        int X(Control option)=>option.PointToScreen(Point.Empty).X;
        if(X(normalChoice)!=X(weakChoice) || X(weakChoice)!=X(onChoice) || X(hybridChoice)!=X(powerOff) || X(powerOff)!=X(offChoice))
            throw new IOException("Radio option columns are misaligned.");
        foreach(var (field,title,column) in new[]{("idLsb","ID on LSB",0),("idUsb","ID on USB",1)}){
            var button=Field<Button>(desk,field);var layout=(TableLayoutPanel)button.Parent;
            if(!button.Enabled || button.Text!=title || layout.GetRow(button)!=2 || layout.GetColumn(button)!=column)throw new IOException("ID button layout incorrect.");
        }
        var idPath=Path.Combine(folder,"station-id.wav");
        StationId.Write(idPath,"W0TTP",CancellationToken.None);
        StationId.Write(Path.Combine(folder,"usb-id.wav"),"W0TTP",CancellationToken.None,false);
        foreach(string path in new[]{idPath,Path.Combine(folder,"usb-id.wav")}){
            using var id=new NAudio.Wave.WaveFileReader(path);
            var gain=new TxAudioLevel(NAudio.Wave.WaveExtensionMethods.ToSampleProvider(id),50);
            var output=gain.ForEndpoint(new NAudio.Wave.WaveFormat(48000,16,2));
            var samples=new float[4096];int read;int frames=0;float peak=0;
            while((read=output.Read(samples,0,samples.Length))>0){
                for(int i=0;i<read;i+=2){
                    if(samples[i]!=samples[i+1])throw new IOException("Unequal TX channels.");
                    peak=Math.Max(peak,Math.Abs(samples[i]));
                }
                frames+=read/2;
            }
            if(frames<48000 || peak<0.2f || gain.Peak<0.2f)throw new IOException("Missing ID output audio.");
        }
        using(var manual=new NAudio.Wave.WaveFileReader(idPath)){
            var idPcm=new byte[checked((int)manual.Length)];
            manual.ReadExactly(idPcm);
            foreach(bool weak in new[]{false,true})
            foreach(bool hybrid in new[]{false,true}){
                byte[] data=hybrid?System.Text.Encoding.UTF8.GetBytes("https://example.org/picture.jpg"):tagged;
                var frames=PictureBench.Pack(data,hybrid,weak);
                var path=Path.Combine(folder,Guid.NewGuid()+".wav");
                try{
                    PictureBench.Encode(frames,path,idCallsign:"W0TTP");
                    if(!PictureBench.Unpack(PictureBench.Decode(path),out var decodedHybrid).SequenceEqual(data) || decodedHybrid!=hybrid)
                        throw new IOException("Picture with appended ID failed to decode.");
                    using var combined=new NAudio.Wave.WaveFileReader(path);
                    combined.Position=combined.Length-idPcm.Length;
                    var tail=new byte[idPcm.Length];combined.ReadExactly(tail);
                    if(!tail.SequenceEqual(idPcm))throw new IOException("Automatic ID audio differs from manual ID.");
                }finally{File.Delete(path);}
            }
        }
        foreach(var choice in new[]{hybridChoice,normalChoice}){
            choice.PerformClick();
            for(int step=0;step<8;step++){panel.Audio(-40+step);Application.DoEvents();}
            if(!choice.Checked || hybridChoice.Checked==normalChoice.Checked || !choice.Parent.ClientRectangle.Contains(choice.Bounds))
                throw new IOException("TX Type choice was clipped or lost during monitor updates.");
        }
        if(panel.Bottom!=scope.Top || panel.Left!=scope.Left || panel.Width!=scope.Width)throw new IOException("Receive monitor must sit directly above the spectrum.");
        if(tabs.Left<scope.Parent.Right || tabs.Width<=scope.Parent.Width)throw new IOException("Monitor panels overlap the picture area.");
        using(var shot=new Bitmap(desk.Width,desk.Height)){desk.DrawToBitmap(shot,desk.ClientRectangle);shot.Save(Path.Combine(folder,"layout.png"));}
        var originalSize=desk.Size;
        IEnumerable<Control> Buttons(Control root){
            foreach(Control child in root.Controls){
                if(child is Button)yield return child;
                foreach(var nested in Buttons(child))yield return nested;
            }
        }
        Rectangle[] Positions(){
            var controls=Buttons(tabs.SelectedTab).Concat(Buttons(scope.Parent).Where(button=>button.Visible));
            return Enumerable.Range(0,tabs.TabCount).Select(i=>tabs.GetTabRect(i))
                .Concat(controls.Select(button=>new Rectangle(desk.PointToClient(button.PointToScreen(Point.Empty)),button.Size))).ToArray();
        }
        foreach(TabPage page in tabs.TabPages){
            desk.Size=originalSize;tabs.SelectedTab=page;Application.DoEvents();
            if(page.Text=="Station Settings"){
                if(tabs.GetTabRect(tabs.SelectedIndex).Width<TextRenderer.MeasureText(page.Text,tabs.Font).Width+16)throw new IOException("Station Settings tab needs more padding.");
            }
            foreach(var archiveName in page.Text switch{"TX History"=>new[]{"TXPixs"},"RX History"=>new[]{"RXPixs"},_=>Array.Empty<string>()}){
                var shortcut=Buttons(page).Single(b=>b.Text=="Open "+archiveName+" Folder");

            }
            var positions=Positions();
            foreach(var size in new[]{desk.MinimumSize,new Size(1440,900),originalSize}){
                desk.Size=size;desk.PerformLayout();Application.DoEvents();
                if(page.Text=="Station Settings"){
                    var box=Field<TextBox>(desk,"txArchive");
                    if(size==desk.MinimumSize){
                        var section=box.Parent.Parent;
                        using var preview=new Bitmap(section.Width,section.Height);
                        section.DrawToBitmap(preview,section.ClientRectangle);
                        preview.Save(Path.Combine(folder,"picture-options.png"));
                    }
                    var grid=page.Controls.OfType<TableLayoutPanel>().Single();
                    var sections=grid.Controls.OfType<GroupBox>().ToDictionary(g=>g.Text);
                    foreach(string busy in new[]{"testingAudio","stoppingTest"}){
                        var field=typeof(Desk).GetField(busy,flags);
                        field.SetValue(desk,true);typeof(Desk).GetMethod("Ready",flags).Invoke(desk,null);
                        if(!page.Enabled || tabs.SelectedTab!=page)throw new IOException("Test disabled Station Settings.");
                        field.SetValue(desk,false);typeof(Desk).GetMethod("Ready",flags).Invoke(desk,null);
                    }
                    var ptt=sections["PTT Method"];var txServer=sections["TX Image Server"];var digi=sections["Upload to Digi-Sites"];
                    if(grid.GetColumn(ptt)!=2 || ptt.Top!=sections["Flex Radio Setup"].Top || ptt.Size!=sections["Flex Radio Setup"].Size || sections["Picture Options"].Top<digi.Bottom || ptt.Left<sections["Flex Radio Setup"].Right || ptt.Right>grid.Width || digi.Left<txServer.Right || digi.Top!=txServer.Top)
                        throw new IOException($"Station Settings layout: {size} PTT {ptt.Bounds}, Flex {sections["Flex Radio Setup"].Bounds}, page {page.ClientSize}, grid {grid.Bounds}, TX {txServer.Bounds}, Digi {digi.Bounds}.");
                    var bottom=Buttons(page).Single(b=>b.Text=="Refresh Devices").Parent;
                    if(bottom.Top-sections["Picture Options"].Bottom<18)throw new IOException("Missing space above bottom actions.");
                    if(grid.GetColumn(bottom)!=0 || bottom.Controls[0].Text!="Save Settings" || bottom.Controls[1].Text!="Refresh Devices")
                        throw new IOException("Incorrect bottom action order.");
                    if(!scope.Parent.Visible || tabs.Left<scope.Parent.Right)throw new IOException("Tab workspace moved on Station Settings.");
                    var topSave=grid.Controls.OfType<Button>().Single(b=>b.Text=="Save Settings");
                    var callLabel=grid.Controls.OfType<Label>().Single(l=>l.Text=="Station Call Sign");
                    int upperGap=callLabel.Top-topSave.Bottom;
                    int lowerGap=bottom.Top+bottom.Controls[0].Top-sections["Picture Options"].Bottom;
                    if(upperGap!=lowerGap)throw new IOException($"Save Settings gaps differ: top {upperGap}, bottom {lowerGap}.");
                    if(Field<TextBox>(desk,"stationCall").Top-topSave.Bottom<16)throw new IOException("Missing space below the top Save Settings button.");
                    if(Buttons(page).Count(b=>b.Text=="Save Settings")!=2)throw new IOException("Missing save buttons.");
                    foreach(var group in sections.Values){
                        if(group.Text=="PTT Method" && !Buttons(group).Where(b=>b.Text!="Choose…").Select(b=>b.Text).SequenceEqual(new[]{"Test TX Audio","Test CAT","Stop Test"}))
                            throw new IOException("Incorrect COM test buttons.");
                        if(group.Text=="Picture Options" && Buttons(group).Count(b=>b.Text=="Browse…")!=3)
                            throw new IOException("Expected three folder choosers.");
                        if(group.Text=="Flex Radio Setup"){
                            var labels=Buttons(group).Select(button=>button.Text).ToArray();
                            if(!labels.SequenceEqual(new[]{"Find Radio","Test TX Audio"}))throw new IOException("Incorrect Flex setup buttons.");
                            var input=Field<ComboBox>(desk,"rx");
                            if(group.Top-input.Bottom<12 || !group.Parent.Controls.OfType<Label>().Any(label=>label.Text=="RX Input"))
                                throw new IOException("Incorrect RX Input row layout.");
                        }
                        void CheckBounds(Control parent){
                            foreach(Control child in parent.Controls){
                                if(!parent.ClientRectangle.Contains(child.Bounds))
                                    throw new IOException($"Clipped {group.Text} control {child.Text} in {parent.GetType().Name} at {size}: {child.Bounds} vs {parent.ClientRectangle}.");
                                CheckBounds(child);
                            }
                        }
                        CheckBounds(group);
                    }
                }
                if(!positions.SequenceEqual(Positions()))throw new IOException($"Buttons moved on {page.Text} when resized to {size}.");
            }
        }
        desk.Hide();
        File.WriteAllText(Path.Combine(folder,"bench-result.txt"),"PASS: JPEG and hybrid reference recovered through real DATAC1 and DataC3 audio. Streaming receiver and simulated PTT/DAX send and cancellation passed. Windows form constructed and audio devices enumerated.");
    }
}











