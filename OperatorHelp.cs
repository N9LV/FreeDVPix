// Update these operator instructions alongside every user-facing feature change.
static class OperatorHelp
{
    public static TabPage Create(){
        var page=new TabPage("Help"){Padding=new Padding(14)};
        var topic=new ComboBox{Dock=DockStyle.Top,DropDownStyle=ComboBoxStyle.DropDownList,AccessibleName="Help topic"};
        var label=new Label{Text="Choose a help topic",Dock=DockStyle.Top,Height=26,ForeColor=ConsoleStyle.Ink};
        var scroll=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(2,10,10,0)};
        var guide=new TableLayoutPanel{Dock=DockStyle.Top,ColumnCount=1,AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,AccessibleName="Feature list"};
        guide.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));scroll.Controls.Add(guide);
        page.Controls.Add(scroll);page.Controls.Add(topic);page.Controls.Add(label);
        var sections=new (string Title,(string Feature,string Instructions)[] Steps)[]{
            ("Station Settings and saved configuration", [
                ("Station Call Sign", "Enter your call sign in Station Settings.\nIt identifies your pictures, messages and station IDs."),
                ("TX Output", "Click Choose beside TX Output.\nSelect the playback device connected to your transmitter."),
                ("RX Input", "Click Choose beside RX Input.\nSelect the recording device carrying receiver audio."),
                ("Refresh Devices", "Connect the device, then click Refresh Devices to update the lists."),
                ("Save Settings", "Find Radio saves a successful selection automatically.\nAfter editing station settings, click Save Settings at the top or bottom.\nLook for “Settings saved to” in the status line.\nSave before leaving the tab, restarting, or testing a picture transmission."),
                ("Find your configuration", "In File Explorer, open your Windows Documents folder, then FreeDVPix.\nYour station configuration is settings.json.\nWindows may redirect Documents to OneDrive.\nThe save confirmation shows the actual path for the current user.\nAn upgraded executable reads that same configuration.\nThe app also remembers its desktop window position."),
                ("Picture Caption", "Enter the caption you want to add to outgoing pictures."),
                ("Picture and application folders", "Use Browse to choose where to save sent pictures, received pictures, or received applications."),
                ("Use Default", "Restore TXPixs, RXPixs or RXApps under Documents\\FreeDVPix.\nClick Save Settings.\nFreeDVPix creates its default folders at startup.")
            ]),
            ("FlexRadio discovery and audio tests", [
                ("Find Radio", "1. Turn on the FlexRadio and connect the PC to the same local network.\nIn Station Settings, select Use FlexRadio network PTT and DAX.\n2. Click Find Radio.\nFreeDVPix listens for radio announcements for about five seconds.\nOne radio fills in the address automatically.\nIf several appear, choose yours and click Use selected radio.\n3. Check the address and reported details.\nFind Radio saves the selected radio automatically.\nThe status line confirms the save.\nIf no radio appears, check the local network and UDP port 4992, or enter the radio’s IP address manually."),
                ("Test TX Audio in Flex Radio Setup", "Choose the DAX TX playback device under TX Output.\nClick Test TX Audio in Flex Radio Setup.\nThis keys the selected radio over the network and plays a short 1 kHz tone using the picture transmission audio path.\nWatch MOX and the DAX TX meter during the tone.\nThe app requests receive afterward and restores DAX if it enabled DAX for the test.")
            ]),
            ("COM-port PTT, Test CAT and Test TX Audio", [
                ("Choose a COM port and CAT profile", "Select Use COM-port PTT to enable this section.\nEach Choose button opens the adjacent selector, just as it does for TX Output and RX Input.\nChoose the radio’s port and CAT commands profile.\nProfiles include Kenwood TS-2000 / SmartSDR CAT, Kenwood TS-590S/SG DATA SEND, Yaesu FT-991A, Yaesu FT-891, Icom IC-7300 and Custom.\nFreeDVPix releases the COM port after each transmission or test so another program can use it.\nClose other programs holding the port before you begin.\nMatch baud rate, data bits, parity, stop bits, handshake, DTR and RTS to your station.\nWith RTS/CTS handshake, the driver controls RTS automatically.\nClick Save Settings."),
                ("Use Custom commands", "Select Custom under CAT commands.\nEnter the exact TX and RX commands your radio expects, including any required terminator.\nUse ASCII text or the indicated hex format.\nClick Save Settings."),
                ("Test CAT", "Use Test CAT to check the Yaesu identification reply on the selected port.\nThe test sends an identification query without issuing a transmit command or playing audio.\nIt checks the Enhanced CAT port where identifiable, temporarily disables hardware flow control, and holds DTR and RTS low for the probe.\nOn recognized models it also reads audio settings.\nThis is a Yaesu diagnostic even when another transmit profile is selected."),
                ("Test TX Audio in PTT Method", "Choose the radio’s audio device under TX Output, then click Test TX Audio in PTT Method.\nFreeDVPix opens the COM port, keys the radio using the selected profile, plays a short 1 kHz tone through TX Output, requests receive, and closes the port.\nWatch the radio’s TX indicator and power meter.\nCOM carries the keying commands.\nTX Output carries the audio."),
                ("Stop Test and read the result", "Click Stop Test to cancel an active COM audio test or request receive.\nCheck the radio’s TX indicator.\nRead the result in the test panel.\nCOM tests write diagnostics to PTT-Test.log beside settings.json in Documents\\FreeDVPix.")
            ]),
            ("Load and send a picture", [
                ("Click to open", "Open TX.\nClick anywhere in Transmit Preview or click Select Pix.\nDouble-click a JPG, PNG, BMP, or GIF in the file picker to load it.\nLoading prepares the picture for review."),
                ("Drag and drop", "Drag a picture file from File Explorer onto Transmit Preview and release it.\nThe preview updates to the selected picture size."),
                ("Paste into TX", "Copy an image or picture file and open TX.\nPress Ctrl+V or choose Pix Tools → Paste picture."),
                ("Copy from TX", "Press Ctrl+C on TX or choose Pix Tools → Copy TX picture to copy the preview."),
                ("Picture Quality", "Choose Original, 1280px, 1024px, 800px, or 600px.\nA pixel setting limits the longest edge and keeps the proportions.\nOriginal keeps the dimensions.\nCheck the prepared preview before sending.\nNew stations start at 1280px."),
                ("Normal", "Send the entire picture over RF.\nFreeDVPix limits picture transmission audio bandwidth to about 1.8 kHz."),
                ("Hybrid FTP", "Upload the picture and send its download reference over RF.\nNew stations start in Hybrid FTP."),
                ("DataC3", "Select On for weak-signal transmission or Off for DataC1. New stations start with DataC3 On.\nYour choices are remembered."),
                ("TX Send", "Check the preview and TX Type, then click TX Send.\nWatch the counters until the radio returns to receive.\nIf a Normal picture is too large, choose a smaller size or Hybrid FTP."),
                ("TX Cancel", "Click to stop the current transmission.")
            ]),
            ("Pix Tools and FTP cleanup", [
                ("Open Pix Tools", "Click Pix Tools or right-click the TX preview to open the same menu."),
                ("Copy TX picture", "Copy the prepared TX preview to the Windows clipboard."),
                ("Paste picture", "Load a copied image or picture file into TX."),
                ("Export picture as WAV…", "Load a picture, select Normal and choose Export picture as WAV…. Choose a filename to save the encoded FreeDV audio for offline use."),
                ("Decode WAV…", "Choose Decode WAV… and open a compatible 8 kHz mono PCM recording.\nFreeDVPix decodes the transfer and displays the result.\nA hybrid reference also needs access to its download site."),
                ("Clean up FTP server…", "Save the intended TX Image Server settings first.\nChoose Clean up FTP server…. Review the server folder and number of matching FreeDVPix pictures before confirming.\nYes deletes those remote picture files.\nPreviously sent hybrid links to them will stop working.\nNo cancels.\nYour local RX and TX archives stay available.")
            ]),
            ("FTP accounts and Digi-Sites", [
                ("TX Image Server", "Enter the FTP upload address, your user name and password, and the public URL from which another station can download the file.\nThe default QSL.net URL substitutes your FTP user name for {username}. For another provider, enter the full public folder URL.\nClick Test connection and Save Settings."),
                ("Show", "Reveal the password in this account’s field."),
                ("Remember password", "Check the box to save an encrypted credential for the current Windows user.\nTo forget it, clear the box and click Save Settings."),
                ("Use explicit FTPS", "Request an encrypted FTP connection.\nSet this separately for each account."),
                ("Upload to Digi-Sites", "Configure its separate account, FTP folder and public URL.\nClick Test connection.\nSelect Publish received pictures and click Save Settings to upload the latest received picture to that site.")
            ]),
            ("Receive, monitor and resend pictures", [
                ("RX Mode", "Set RX Mode to On to listen on the selected RX Input.\nOn startup the app listens when its saved input is available.\nThe receiver automatically tries DataC1 and DataC3. A decoded picture opens the RX tab."),
                ("RX Monitor", "Read the peak input level in dBFS and the decoded mode.\nBelow −40 is light blue, −40 through −10 is green, and above −10 is red."),
                ("Spectrum and waterfall", "The spectrum shows signals across 0–3 kHz on RX Input.\nThe waterfall shows how they change over time."),
                ("PAN Gain", "Move the slider below the waterfall to the right to bring out faint signals, or left if the display looks washed out.\nIt adjusts the spectrum trace and waterfall colors together.\nThe midpoint (1×) restores the original view.\nThis display adjustment is saved automatically and leaves the RX meter, decoder input and TX Level unchanged."),
                ("TX Level", "Adjust the program’s outgoing audio gain.\nNew stations start halfway, about −6 dB."),
                ("Status line", "Read the current activity and the names of your selected RX Input and TX Output."),
                ("Payload and Progress", "Follow the transmit or receive progress of the radio transfer."),
                ("File Size and Upload Status", "Follow the separate file transfer during hybrid operation."),
                ("Recently Heard", "One row represents one call sign decoded from a received picture or text in the past 60 minutes.\nS/N shows the latest available signal-to-noise reading.\nLast heard is local time.\nAnother reception refreshes that station and moves it to the top.\nThe count shows distinct stations still within the hour."),
                ("Send the current RX picture to TX", "On RX, right-click the Received Picture and choose Send to TX Screen.\nFreeDVPix switches to TX with a copy ready to send.\nReview it and click TX Send when ready."),
                ("Remove from screen", "Right-click the RX picture to clear the display and keep the saved file."),
                ("Delete picture from RX folder…", "Right-click the RX picture and choose this option.\nConfirm to remove the archived picture."),
                ("Received picture details", "Read the sender, S/N when available, reception time, dimensions and file size below the picture.")
            ]),
            ("RX History, TX History and web gallery", [
                ("Review a transfer", "Open RX History or TX History and select an entry to see its picture, text, or application details.\nApplication entries include the filename and size."),
                ("Send an older RX History picture to TX", "Open RX History.\nRight-click the picture’s list entry, or select it and right-click its preview.\nChoose Send to TX Screen.\nThe TX tab opens with that picture ready.\nClick TX Send to transmit it.\nThe archived original stays in RX History."),
                ("Open saved files", "Use Open RXPixs Folder or Open TXPixs Folder on its history tab.\nSelect a received application and click Open containing folder to locate that file."),
                ("Export web gallery…", "Choose Export web gallery… on a history tab, then select a destination folder.\nFreeDVPix writes a local gallery with an index.html file you can open in a browser.")
            ]),
            ("Text, application files and station ID", [
                ("Send Text", "Open Text, type in Text TX and click Send Text.\nThe message travels over RF."),
                ("Received text window", "Read the message, sender, local time and S/N when available.\nClose the window to continue.\nThe message also appears in Text RX and RX History."),
                ("Reply", "Click Reply in the received-text window.\nThe Text tab opens with the cursor ready in Text TX.\nSent messages appear in TX History."),
                ("Select File", "Save your TX Image Server settings.\nOn TX, click Select File to browse all files, or drag one onto the TX preview."),
                ("Supported attachments", "Use ZIP, EXE, PDF, MSI, MSIX or MSIXBUNDLE.\nFor other file types, put the file in a ZIP first.\nThe maximum attachment size is 512 MiB."),
                ("PDF preview", "See the actual first page in Transmit Preview.\nTX Send uploads the complete original PDF.\nUse version 1.102 or later at both stations to transfer PDFs."),
                ("File card", "For an archive, executable or installer, check the type, filename and byte size on the card before sending."),
                ("Send an attachment", "TX Type switches to Hybrid FTP.\nClick TX Send to upload the file and transmit its download reference over RF.\nBoth stations need access to the server."),
                ("Play a GIF or MOV", "Use Select File on TX, or drop an animated GIF or MOV onto the preview, to send the original file over Hybrid FTP.\nThe TX preview plays the animated GIF while you review it.\nClick TX Send when ready.\nA single-frame GIF loads as a regular picture.\nUse version 1.102 or later at both ends for animated GIFs and MOVs.\nAfter download, an animated GIF plays in a FreeDVPix window.\nA MOV opens in the Windows app assigned to .mov files.\nThe player must support the video codec used by that clip.\nDouble-click a saved media entry in RX History to play it again."),
                ("What opens when a file arrives", "After decoding the reference, FreeDVPix downloads and verifies the file, saves it to the RX Application Folder and records its name and size in RX History.\nFor a ZIP, installer, or PDF, a Windows File Explorer window opens at the containing folder.\nThe file stays closed until you open it yourself.\nIf you close Explorer, select the entry in RX History and click Open containing folder."),
                ("Manual CW and waterfall ID", "Save your Station Call Sign.\nChoose ID on LSB or ID on USB to match the operating sideband.\nEach button sends your call sign in CW and as a readable waterfall pattern using audio tones."),
                ("Automatic ID", "Under Station Settings → Picture Options, select Send CW and waterfall ID after each picture.\nChoose LSB or USB for Automatic ID orientation and click Save Settings.")
            ])
        };
        var heading=new Font("Segoe UI",12,FontStyle.Bold);
        page.Disposed+=(s,e)=>heading.Dispose();
        topic.Items.AddRange(sections.Select(section=>section.Title).ToArray());
        topic.SelectedIndexChanged+=(s,e)=>{
            guide.SuspendLayout();
            while(guide.Controls.Count>0)guide.Controls[0].Dispose();
            guide.RowCount=0;
            foreach(var (feature,instructions) in sections[topic.SelectedIndex].Steps){
                void AddLine(string text,bool isTitle){
                    var line=new Label{Text=text,AutoSize=true,Dock=DockStyle.Fill,UseMnemonic=false,
                        ForeColor=isTitle?ConsoleStyle.Accent:ConsoleStyle.Ink,Font=isTitle?heading:page.Font,
                        Margin=isTitle?new Padding(4,13,4,4):new Padding(10,0,6,2)};
                    guide.Controls.Add(line,0,guide.RowCount++);
                }
                AddLine(feature,true);
                foreach(var instruction in instructions.Split('\n'))AddLine(instruction,false);
            }
            guide.ResumeLayout(true);scroll.AutoScrollPosition=Point.Empty;
        };
        topic.SelectedIndex=0;
        return page;
    }
}
