using NAudio.Wave;

static class StationId
{
    const int Rate=8000;
    const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789/";
    static readonly string[] Morse=(".- -... -.-. -.. . ..-. --. .... .. .--- -.- .-.. -- -. --- .--. --.- .-. ... - ..- ...- .-- -..- -.-- --.. "+
        "----- .---- ..--- ...-- ....- ..... -.... --... ---.. ----. -..-.").Split(' ');
    // Each glyph has five columns. Bit zero is the top pixel.
    static readonly string[] Glyphs=(
        "7E1111117E 7F49494936 3E41414122 7F4141221C 7F49494941 7F09090901 3E4149497A 7F0808087F "+
        "00417F4100 2040413F01 7F08142241 7F40404040 7F020C027F 7F0408107F 3E4141413E 7F09090906 "+
        "3E4151215E 7F09192946 4649494931 01017F0101 3F4040403F 1F2040201F 3F4038403F 6314081463 "+
        "0708700807 6151494543 3E5149453E 00427F4000 4261514946 2141454B31 1814127F10 2745454539 "+
        "3C4A494930 0171090503 3649494936 064949291E 2010080402").Split(' ');

    public static void Write(string path,string callsign,CancellationToken token,bool lowerSideband=true){
        using var wav=new WaveFileWriter(path,new WaveFormat(Rate,16,1));
        WritePcm(wav,callsign,token,lowerSideband);
    }

    internal static void WritePcm(Stream audio,string callsign,CancellationToken token,bool lowerSideband){
        string call=PictureInfo.Callsign(callsign);
        if(call.Length==0)throw new ArgumentException("Enter and save your station callsign.");
        void Segment(int sampleCount,List<double> tones){
            token.ThrowIfCancellationRequested();
            var samples=new short[sampleCount];
            if(tones.Count>0){
                var mixed=new double[sampleCount];
                for(int t=0;t<tones.Count;t++){
                    double phase=Math.PI*t*(t-1)/tones.Count;
                    double step=2*Math.PI*tones[t]/Rate;
                    for(int i=0;i<sampleCount;i++)mixed[i]+=Math.Sin(phase+step*i);
                }
                double scale=18000/Math.Max(1,mixed.Max(sample=>Math.Abs(sample)));
                for(int i=0;i<sampleCount;i++){
                    double ramp=Math.Min(1,Math.Min(i,sampleCount-1-i)/40.0);
                    samples[i]=(short)Math.Round(mixed[i]*scale*(0.5-0.5*Math.Cos(Math.PI*ramp)));
                }
            }
            audio.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(samples.AsSpan()));
        }
        const int unit=533; // 18 WPM
        Segment(Rate/5,[]);
        for(int c=0;c<call.Length;c++){
            if(c>0)Segment(3*unit,[]);
            string letter=Morse[Alphabet.IndexOf(call[c])];
            for(int i=0;i<letter.Length;i++){
                if(i>0)Segment(unit,[]);
                Segment(letter[i]=='.'?unit:3*unit,[800]);
            }
        }
        // Time scrolls down in the RX waterfall. Emit the bottom row first.
        for(int start=0;start<call.Length;start+=6){
            Segment(Rate/2,[]);
            var glyphs=call.Skip(start).Take(6).Select(c=>Convert.FromHexString(Glyphs[Alphabet.IndexOf(c)])).ToArray();
            const double spacing=46.875;
            // Lower sideband maps increasing audio frequency to decreasing RF frequency.
            double step=lowerSideband?-spacing:spacing;
            double left=1500-(glyphs.Length*6-2)*step/2;
            for(int row=6;row>=0;row--){
                var tones=new List<double>();
                for(int c=0;c<glyphs.Length;c++)
                    for(int x=0;x<5;x++)
                        if((glyphs[c][x]&(1<<row))!=0)tones.Add(left+(6*c+x)*step);
                Segment(Rate*2/5,tones);
            }
        }
        Segment(Rate/5,[]);
    }
}
