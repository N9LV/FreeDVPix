using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

public static class PictureBench
{
    internal const int WeakFrameBytes = 128; // DATAC3 including CRC
    internal const int FrameBytes = 512;
    const int HeaderBytes = 12;
    internal static int PayloadSize(int frameBytes) => frameBytes - HeaderBytes - 2;
    const int MaxBytes = 32768;
    const int SampleRate = 8000;
    const uint Magic = 0x31505846; // FXP1, little endian
    static IntPtr library;

    static PictureBench()
    {
        NativeLibrary.SetDllImportResolver(typeof(PictureBench).Assembly, (name, assembly, paths) =>
            name == "codec2" ? library : IntPtr.Zero);
    }

    public static void Load(string absolutePath)
    {
        library = NativeLibrary.Load(absolutePath);
    }

    public static byte[][] Pack(byte[] data, bool hybrid, bool weakSignal=false)
    {
        if (data.Length == 0 || data.Length > MaxBytes)
            throw new ArgumentException("Payload must contain 1 to 32768 bytes.");
        byte[] body = new byte[32 + data.Length];
        SHA256.HashData(data).CopyTo(body, 0);
        data.CopyTo(body, 32);
        int frameBytes=weakSignal ? WeakFrameBytes : FrameBytes;
        int payloadBytes=PayloadSize(frameBytes);
        var frames = new byte[(body.Length + payloadBytes - 1) / payloadBytes][];
        uint transfer = BinaryPrimitives.ReadUInt32LittleEndian(RandomNumberGenerator.GetBytes(4));
        for (int index = 0; index < frames.Length; index++)
        {
            var frame = new byte[frameBytes];
            BinaryPrimitives.WriteUInt32LittleEndian(frame, Magic);
            BinaryPrimitives.WriteUInt32LittleEndian(frame.AsSpan(4), transfer);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(8), (ushort)index);
            BinaryPrimitives.WriteUInt16LittleEndian(frame.AsSpan(10), (ushort)((data.Length & 0x7fff) | (hybrid ? 0x8000 : 0)));
            // A zero length field represents 32768 bytes for this bench format.
            int offset = index * payloadBytes;
            Array.Copy(body, offset, frame, HeaderBytes, Math.Min(payloadBytes, body.Length - offset));
            frames[index] = frame;
        }
        return frames;
    }

    public static byte[] Unpack(byte[][] frames, out bool hybrid)
    {
        hybrid = false;
        if (frames.Length == 0) throw new InvalidDataException("No picture frames decoded.");
        var first = frames[0];
        int frameBytes=first.Length;
        if(frameBytes is not (FrameBytes or WeakFrameBytes))throw new InvalidDataException("Unknown modem frame size.");
        int payloadBytes=PayloadSize(frameBytes);
        uint transfer = BinaryPrimitives.ReadUInt32LittleEndian(first.AsSpan(4));
        ushort flags = BinaryPrimitives.ReadUInt16LittleEndian(first.AsSpan(10));
        hybrid = (flags & 0x8000) != 0;
        int length = flags & 0x7fff;
        if (length == 0) length = MaxBytes;
        byte[] body = new byte[32 + length];
        var received = new bool[(body.Length + payloadBytes - 1) / payloadBytes];
        foreach (var frame in frames)
        {
            if (frame.Length != frameBytes || BinaryPrimitives.ReadUInt32LittleEndian(frame) != Magic ||
                BinaryPrimitives.ReadUInt32LittleEndian(frame.AsSpan(4)) != transfer ||
                BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(10)) != flags) continue;
            int index = BinaryPrimitives.ReadUInt16LittleEndian(frame.AsSpan(8));
            if (index >= received.Length || received[index]) continue;
            int offset = index * payloadBytes;
            Array.Copy(frame, HeaderBytes, body, offset, Math.Min(payloadBytes, body.Length - offset));
            received[index] = true;
        }
        int missing = Array.FindAll(received, present => !present).Length;
        if (missing != 0) throw new InvalidDataException($"{missing} picture frames are missing.");
        byte[] payload = body.AsSpan(32).ToArray();
        if (!CryptographicOperations.FixedTimeEquals(SHA256.HashData(payload), body.AsSpan(0, 32)))
            throw new InvalidDataException("Picture payload failed its SHA-256 check.");
        return payload;
    }

    public static void Encode(byte[][] frames, string path,CancellationToken cancellation=default,string idCallsign=null,bool lowerSidebandId=true)
    {
        int frameBytes=frames[0].Length;
        if(frames.Any(frame=>frame.Length!=frameBytes))throw new InvalidDataException("Mixed modem frames.");
        IntPtr modem = Open(frameBytes);
        try
        {
            int count = freedv_get_n_tx_modem_samples(modem);
            var samples = new short[count];
            var padding = new byte[SampleRate / 5 * 2];
            using var stream = new FileStream(path, FileMode.CreateNew);
            using var writer = new BinaryWriter(stream);
            writer.Write(Encoding.ASCII.GetBytes("RIFF"));
            writer.Write(0);
            writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
            writer.Write(16);
            writer.Write((short)1);
            writer.Write((short)1);
            writer.Write(SampleRate);
            writer.Write(SampleRate * 2);
            writer.Write((short)2);
            writer.Write((short)16);
            writer.Write(Encoding.ASCII.GetBytes("data"));
            writer.Write(0);
            writer.Write(padding);
            var bandpass=new PictureBandpass();
            for(int index=0;index<frames.Length;index++)
            {
                var frame=frames[index];
                cancellation.ThrowIfCancellationRequested();
                ushort crc = freedv_gen_crc16(frame, frameBytes - 2);
                BinaryPrimitives.WriteUInt16BigEndian(frame.AsSpan(frameBytes - 2), crc);
                var burst=new List<short>(count*2);
                int preamble=freedv_rawdatapreambletx(modem,samples);
                burst.AddRange(new ArraySegment<short>(samples,0,preamble));
                freedv_rawdatatx(modem,samples,frame);
                burst.AddRange(new ArraySegment<short>(samples,0,count));
                int postamble=freedv_rawdatapostambletx(modem,samples);
                burst.AddRange(new ArraySegment<short>(samples,0,postamble));
                bandpass.WriteBurst(writer,burst,index==frames.Length-1);
            }
            writer.Write(padding);
            if(idCallsign!=null)StationId.WritePcm(stream,idCallsign,cancellation,lowerSidebandId);
            int fileLength = checked((int)stream.Length);
            stream.Position = 4;
            writer.Write(fileLength - 8);
            stream.Position = 40;
            writer.Write(fileLength - 44);
        }
        finally { freedv_close(modem); }
    }

    public static byte[][] Decode(string path)
    {
        using var reader = new BinaryReader(File.OpenRead(path));
        if (Tag(reader) != "RIFF") throw new InvalidDataException("Expected a RIFF WAV file.");
        reader.ReadUInt32();
        if (Tag(reader) != "WAVE") throw new InvalidDataException("Expected a WAV file.");
        bool formatOk = false;
        while (reader.BaseStream.Position + 8 <= reader.BaseStream.Length)
        {
            string tag = Tag(reader);
            uint size = reader.ReadUInt32();
            long end = reader.BaseStream.Position + size;
            if (end > reader.BaseStream.Length) throw new InvalidDataException("Truncated WAV chunk.");
            if (tag == "fmt " && size >= 16)
            {
                formatOk = reader.ReadInt16() == 1 && reader.ReadInt16() == 1 && reader.ReadInt32() == SampleRate;
                reader.BaseStream.Position = end - size + 14;
                formatOk = formatOk && reader.ReadInt16() == 16;
            }
            if (tag == "data")
            {
                if (!formatOk) throw new InvalidDataException("Expected mono 8000 Hz 16-bit PCM.");
                long start=reader.BaseStream.Position;
                var frames=DecodeSamples(reader,end,FrameBytes);
                if(frames.Length!=0)return frames;
                reader.BaseStream.Position=start;
                return DecodeSamples(reader,end,WeakFrameBytes);
            }
            reader.BaseStream.Position = end + (size & 1);
        }
        throw new InvalidDataException("WAV contains no audio data.");
    }

    static byte[][] DecodeSamples(BinaryReader reader, long end,int frameBytes)
    {
        IntPtr modem = Open(frameBytes);
        try
        {
            var frames = new List<byte[]>();
            var frame = new byte[frameBytes];
            var samples = new short[freedv_get_n_max_modem_samples(modem)];
            while (true)
            {
                int needed = NextInputSize(modem, samples);
                if (reader.BaseStream.Position + 2L * needed > end) break;
                for (int index = 0; index < needed; index++) samples[index] = reader.ReadInt16();
                if (freedv_rawdatarx(modem, frame, samples) == frameBytes &&
                    BinaryPrimitives.ReadUInt32LittleEndian(frame) == Magic) frames.Add((byte[])frame.Clone());
            }
            return frames.ToArray();
        }
        finally { freedv_close(modem); }
    }

    internal static int NextInputSize(IntPtr modem, short[] buffer)
    {
        // Zero asks the decoder to process buffered audio after postamble acquisition.
        int needed = freedv_nin(modem);
        if (needed < 0 || needed > buffer.Length)
            throw new InvalidDataException($"Modem requested {needed} input samples (maximum {buffer.Length}).");
        return needed;
    }

    static string Tag(BinaryReader reader) => Encoding.ASCII.GetString(reader.ReadBytes(4));

    [DllImport("codec2", CallingConvention=CallingConvention.Cdecl)] internal static extern void freedv_get_modem_stats(IntPtr modem,out int sync,out float snr);
    internal static IntPtr Open(int frameBytes)
    {
        int mode=frameBytes switch {FrameBytes=>10, WeakFrameBytes=>12, _=>throw new ArgumentOutOfRangeException(nameof(frameBytes))};
        IntPtr modem = freedv_open(mode);
        if (modem == IntPtr.Zero) throw new InvalidOperationException("Codec 2 DLL does not support the selected data mode.");
        if (freedv_get_bits_per_modem_frame(modem) != frameBytes * 8)
        {
            freedv_close(modem);
            throw new InvalidOperationException("Unexpected modem frame size.");
        }
        freedv_set_frames_per_burst(modem, 1);
        return modem;
    }

    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern IntPtr freedv_open(int mode);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] internal static extern void freedv_close(IntPtr modem);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern void freedv_set_frames_per_burst(IntPtr modem, int count);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern int freedv_get_bits_per_modem_frame(IntPtr modem);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern int freedv_get_n_tx_modem_samples(IntPtr modem);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] internal static extern int freedv_get_n_max_modem_samples(IntPtr modem);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] internal static extern int freedv_nin(IntPtr modem);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern ushort freedv_gen_crc16(byte[] frame, int length);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern int freedv_rawdatapreambletx(IntPtr modem, [Out] short[] samples);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern int freedv_rawdatapostambletx(IntPtr modem, [Out] short[] samples);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] static extern void freedv_rawdatatx(IntPtr modem, [Out] short[] samples, byte[] frame);
    [DllImport("codec2", CallingConvention = CallingConvention.Cdecl)] internal static extern int freedv_rawdatarx(IntPtr modem, [Out] byte[] frame, short[] samples);
}


