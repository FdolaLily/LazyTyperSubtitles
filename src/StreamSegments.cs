using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

internal sealed class R2Files
{
    public string Speech, Projector, Id;
    public static R2Files Find()
    {
        string root=Path.GetDirectoryName(TranslationModel.Folder);
        try
        {
            foreach (string file in new[]{"current_provider.txt","api_provider.txt"})
                if(File.ReadAllText(Path.Combine(root,file)).Trim()!="local")return null;
            string id=File.ReadAllText(Path.Combine(root,"local_model.txt")).Trim();
            if(id!="r2t2-q8" && id!="r2t2-q4")return null;
            string dir=Path.Combine(TranslationModel.Folder,id);
            var files=Directory.GetFiles(dir,"*.gguf");
            string decoder=files.FirstOrDefault(f=>Path.GetFileName(f).StartsWith("Confucius4-R2T2-",StringComparison.OrdinalIgnoreCase));
            string encoder=files.FirstOrDefault(f=>Path.GetFileName(f).StartsWith("mmproj-Confucius4-R2T2-",StringComparison.OrdinalIgnoreCase));
            return decoder==null || encoder==null ? null : new R2Files{Speech=decoder,Projector=encoder,Id=id};
        }
        catch(IOException){return null;}
        catch(UnauthorizedAccessException){return null;}
    }
}

internal sealed class SpeechStep
{
    internal int Segment, Epoch;
    internal long Start,LastVoice,Captured,AsrDone,Translated;
    internal bool Final,Continuous;
    internal short[] Samples;
}

// Keep speech boundaries separate from stream updates. Each partial step sees
// the full active window, plus the prefix retained by R2Decoder from past steps.
internal sealed class StreamSegments
{
    const int N=512, FrameMs=32, PreRoll=6, Max=175;
    static readonly Stopwatch clock=Stopwatch.StartNew();
    internal static long Now {get{return clock.ElapsedMilliseconds;}}
    readonly List<short> audio=new List<short>(N*185);
    readonly Action<SpeechStep> send;
    readonly SpeechGate gate;
    readonly short[] block=new short[N];
    static int nextSegment;
    internal static int NewId(){return System.Threading.Interlocked.Increment(ref nextSegment);}
    int filled, quiet, active, count, sequence, due;
    long firstVoice, lastVoice, arrival;
    double reference=160;
    bool continuous, beforeCut;
    public volatile int Meter;
    internal StreamSegments(Action<SpeechStep> output,SpeechGate detector)
    {send=output;gate=detector;}
    public void Append(short[] pcm)
    {
        lock(audio)
        {
            arrival=Now;
            for(int pos=0;pos<pcm.Length;)
            {
                int n=Math.Min(N-filled,pcm.Length-pos);
                Array.Copy(pcm,pos,block,filled,n);
                filled+=n;pos+=n;
                if(filled==N){filled=0;Push(arrival-(pcm.Length-pos)/16);}
            }
        }
    }
    public void Flush()
    {
        lock(audio)
        {
            if(Now-arrival<220)return;
            if(count>0)Finish(false);
            if(arrival!=0){
                if(gate!=null)gate.Reset();
                audio.Clear();filled=0;arrival=0;beforeCut=false;
            }
            Meter=0;
        }
    }
    void Push(long time)
    {
        long sum=0;
        foreach(int value in block)sum+=value*value;
        double level=Math.Sqrt(sum/(double)N);
        reference=Math.Max(level,reference*.968);
        Meter=(int)Math.Max(Meter*.80,level);
        // Hysteresis: a higher threshold to start a new utterance than to
        // keep following the same speaker. Retain 192 ms before an onset.
        bool voice=gate==null ? level>Math.Min(360,Math.Max(35,reference*.16)) :
            gate.Score(block)>=(count==0 ? .50f : .30f);
        audio.AddRange(block);
        if(count==0)
        {
            if(!voice){
                if(audio.Count>PreRoll*N)audio.RemoveRange(0,N);
                if(++quiet>=6)beforeCut=false;
                return;
            }
            sequence=NewId();
            // Timestamp the start of the detected frame, not when Score()
            // returned. Include up to 96 ms lookback for VAD reaction time.
            firstVoice=time-Math.Min(audio.Count/16,FrameMs+96);
            due=8;
            continuous=beforeCut;
        }
        count++;
        if(voice){active++;quiet=0;lastVoice=time;}else quiet++;
        if(quiet>=8 || (count>=56 && quiet>=6) || (count>=112 && quiet>=4) || count>=Max)
        {
            Finish(count>=Max && quiet<4);
            return;
        }
        if(count>=due && active>=3)
        {
            Emit(false);
            // 128 ms cadence for the onset. Later words can use longer blocks.
            due=count+(count<32 ? 4 : count<80 ? 8 : 10);
        }
    }
    void Emit(bool final)
    {
        send(new SpeechStep{Segment=sequence,Start=firstVoice,LastVoice=lastVoice,Captured=Now,
             Final=final,Continuous=continuous,Samples=audio.ToArray()});
    }
    void Finish(bool cut)
    {
        if(active>=3)Emit(true);
        beforeCut=cut;active=quiet=count=filled=0;
        audio.Clear();
    }
}
