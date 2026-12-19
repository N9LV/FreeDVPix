using System.Numerics;

// Linear-phase bandpass at the modem's 8 kHz sample rate. Keep the
// transition regions inside the 600-2400 Hz transmit window.
sealed class PictureBandpass
{
    const int Length=513;
    readonly float[] history=new float[Length-1];
    const int Delay=(Length-1)/2;
    readonly float[] taps=new float[Length];

    public PictureBandpass()
    {
        for(int i=0;i<Length;i++){
            int n=i-Delay;
            double ideal=n==0?2.0*(2360-640)/8000:
                (Math.Sin(2*Math.PI*2360*n/8000)-Math.Sin(2*Math.PI*640*n/8000))/(Math.PI*n);
            double phase=2*Math.PI*i/(Length-1);
            taps[i]=(float)(ideal*(0.42-0.5*Math.Cos(phase)+0.08*Math.Cos(2*phase)));
        }
    }

    // Carry FIR history across frame boundaries so the modem audio stays continuous.
    public void WriteBurst(BinaryWriter writer,List<short> burst,bool final)
    {
        var input=new float[burst.Count+history.Length+(final?history.Length:0)];
        history.CopyTo(input,0);
        for(int i=0;i<burst.Count;i++)input[i+Length-1]=burst[i];
        var filtered=new float[input.Length-history.Length];
        float peak=0;
        for(int i=0;i<filtered.Length;i++){
            var sum=Vector<float>.Zero;
            int k=0;
            for(;k<=Length-Vector<float>.Count;k+=Vector<float>.Count)
                sum+=new Vector<float>(input,i+k)*new Vector<float>(taps,k);
            float sample=Vector.Sum(sum);
            for(;k<Length;k++)sample+=input[i+k]*taps[k];
            filtered[i]=sample;
            peak=Math.Max(peak,Math.Abs(sample));
        }
        float gain=peak>32767?32767/peak:1;
        foreach(float sample in filtered)writer.Write((short)Math.Clamp(MathF.Round(sample*gain),-32767,32767));
        Array.Copy(input,burst.Count,history,0,history.Length);
    }
}
