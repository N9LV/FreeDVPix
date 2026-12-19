using NAudio.Wave;

sealed class TxAudioLevel : ISampleProvider
{
    readonly ISampleProvider source;
    float gain,peak;
    internal static void WriteTestTone(string path){
        const int rate=8000,count=2*rate,ramp=rate/100;
        using var wav=new WaveFileWriter(path,new WaveFormat(rate,16,1));
        for(int i=0;i<count;i++){
            double envelope=Math.Min(1,Math.Min(i,count-1-i)/(double)ramp);
            wav.WriteSample((float)(0.5*envelope*Math.Sin(2*Math.PI*1000*i/rate)));
        }
    }
    public float Peak=>Volatile.Read(ref peak);
    public ISampleProvider ForEndpoint(WaveFormat mix){
        ISampleProvider samples=this;
        if(mix.SampleRate!=WaveFormat.SampleRate)
            samples=new NAudio.Wave.SampleProviders.WdlResamplingSampleProvider(samples,mix.SampleRate);
        if(samples.WaveFormat.Channels==1 && mix.Channels==2)
            samples=new NAudio.Wave.SampleProviders.MonoToStereoSampleProvider(samples);
        return samples;
    }
    public WaveFormat WaveFormat=>source.WaveFormat;
    public TxAudioLevel(ISampleProvider source,int percent){this.source=source;Set(percent);}
    public void Set(int percent)=>Volatile.Write(ref gain,Math.Clamp(percent,0,100)/100f);
    public int Read(float[] buffer,int offset,int count){
        int read=source.Read(buffer,offset,count);
        float scale=Volatile.Read(ref gain);
        float maximum=Peak;
        for(int i=offset;i<offset+read;i++){
            buffer[i]*=scale;
            maximum=Math.Max(maximum,Math.Abs(buffer[i]));
        }
        Volatile.Write(ref peak,maximum);
        return read;
    }
}
