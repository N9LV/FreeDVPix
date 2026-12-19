using NAudio.CoreAudioApi;
using NAudio.Wave;

// Measure the shared Windows render mix on the same endpoint used for playback.
sealed class ToneProbe : IDisposable
{
    WasapiLoopbackCapture capture;
    volatile string error;
    ToneDetector detector;

    public ToneProbe(MMDevice device){
        try{
            capture=new WasapiLoopbackCapture(device);
            var format=capture.WaveFormat;
            capture.WaveFormat=WaveFormat.CreateIeeeFloatWaveFormat(format.SampleRate,format.Channels);
            detector=new ToneDetector(format.SampleRate,format.Channels);
            capture.DataAvailable+=(_,e)=>detector.Add(e.Buffer,e.BytesRecorded);
            capture.RecordingStopped+=(_,e)=>{if(e.Exception!=null)error=e.Exception.Message;};
            capture.StartRecording();
        }catch(Exception ex){error=ex.Message;}
    }
    public string Result=>error!=null?"Windows mix measurement unavailable · "+error:detector.Result;
    public void Dispose()=>capture?.Dispose();
}

sealed class ToneDetector(int rate,int channels)
{
    readonly int block=rate/20;
    readonly double coefficient=2*Math.Cos(2*Math.PI*1000/rate);
    readonly double[] first=new double[channels],second=new double[channels],energy=new double[channels];
    int frames,blocks,consecutive;
    double detected;
    public void Add(byte[] bytes,int length){
        lock(first){
            for(int offset=0;offset+4*channels<=length;offset+=4*channels){
                for(int c=0;c<channels;c++){
                    double sample=BitConverter.ToSingle(bytes,offset+4*c);
                    double next=sample+coefficient*first[c]-second[c];
                    second[c]=first[c];first[c]=next;energy[c]+=sample*sample;
                }
                if(++frames!=block)continue;
                double peak=0;
                for(int c=0;c<channels;c++){
                    double power=first[c]*first[c]+second[c]*second[c]-coefficient*first[c]*second[c];
                    if(energy[c]>0 && 2*power>0.75*block*energy[c])
                        peak=Math.Max(peak,2*Math.Sqrt(power)/block);
                    first[c]=second[c]=energy[c]=0;
                }
                consecutive=peak>0.0001?consecutive+1:0;
                if(consecutive>=3)detected=Math.Max(detected,peak);
                frames=0;blocks++;
            }
        }
    }
    public string Result{get{lock(first){
        if(detected>0)return $"Windows mix: 1 kHz detected at {20*Math.Log10(detected):F1} dBFS";
        return blocks==0?"Windows mix: no usable loopback samples":"Windows mix: 1 kHz not detected";
    }}}
}
