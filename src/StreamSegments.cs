using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

internal sealed class R2Files
{
    public readonly string Speech, Projector, Id, Revision;
    internal bool Standalone=true;
    internal R2Files(string speech,string projector,string id,string revision)
    {
        Speech=speech;Projector=projector;Id=id;Revision=revision;
    }
    public static R2Files Find()
    {
        string id;
        return ModelSources.Resolve(out id);
    }
}

internal sealed class SpeechStep
{
    internal int Segment, Epoch, Part;
    internal long Start,LastVoice,Captured,AsrDone,Translated;
    internal bool Final,Continuous,PhraseEnd;
    internal short[] Samples;
    internal bool Complete {get{return Final || PhraseEnd;}}
    internal SpeechStep ForPart(int part,bool end)
    {
        var step=(SpeechStep)MemberwiseClone();
        step.Part=part;
        step.PhraseEnd=end;
        // Timing probes count only the last part as the audio final.
        step.Final=Final && !end;
        return step;
    }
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
    int filled, quiet, active, count, sequence, due, weak;
    long firstVoice, lastVoice, arrival=-1;
    readonly bool balanced, flexible, streaming, shared, automatic;
    double reference=160,previousLevel=1;
    bool continuous, beforeCut;
    public volatile int Meter;
    internal StreamSegments(Action<SpeechStep> output,SpeechGate detector,string mode="sentence",bool allowExtension=false,
        bool sharedStream=false,bool automaticSource=false)
    {
        send=output;gate=detector;balanced=mode=="balanced";flexible=balanced && gate!=null && allowExtension;
        shared=sharedStream;streaming=mode=="stream";
        automatic=automaticSource;
    }
    public void Append(short[] pcm)
    {
        Append(pcm,Now);
    }
    internal void Append(short[] pcm,long time)
    {
        lock(audio)
        {
            // The inference thread may be busy for the entire gap between
            // two plays. Finish the old window before accepting new audio.
            FlushGap(time);
            arrival=time;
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
        lock(audio)FlushGap(Now);
    }
    void FlushGap(long time)
    {
        if(arrival<0 || time-arrival<220)return;
        if(count>0){
            // Chrome can stop between VAD frames. Keep this last fraction
            // of real sound in the final, never in the next utterance.
            for(int i=0;i<filled;i++)audio.Add(block[i]);
            Finish(false);
        }
        if(gate!=null)gate.Reset();
        audio.Clear();filled=quiet=Meter=0;arrival=-1;beforeCut=false;reference=160;
    }
    // A short pause may straddle two 32 ms frames, neither of which is
    // quiet on average. Split only at their common edge, without moving
    // samples which the decoder has already seen into a different window.
    bool QuietEdge()
    {
        const int pause=24*16;
        int limit=(int)(reference*.03);
        int n=0;
        while(n<pause && Math.Abs((int)audio[audio.Count-1-n])<=limit)n++;
        if(n==0)return false;
        for(int i=0;n<pause && Math.Abs((int)block[i])<=limit;i++)n++;
        return n>=pause;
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
        float score=gate==null?0:gate.Score(block);
        bool voice=gate==null ? level>Math.Min(360,Math.Max(35,reference*.16)) :
            score>=(count==0 ? .50f : .30f);
        // Silero can bridge a short dip even across the end of a loop.
        // After 2.56 s, split between two soft frames if one is nearly
        // silent. Carry the second frame into the next window intact.
        double relative=level/reference;
        // With no committed prefix, a language change can replace the
        // entire MCP window. Wait for speech to resume after a VAD gap.
        // Low energy alone can split off a Japanese question ending.
        if(shared && automatic && streaming && count>=40 && quiet>=3 && voice)Finish(false);
        else if((balanced || streaming) && count>=80 && voice &&
            ((relative<.10 && previousLevel<.10 && Math.Min(relative,previousLevel)<.04) ||
             (streaming && count>=94 && QuietEdge())))Finish(true);
        // Keep the dip as pre-roll. Lingering VAD confidence alone should
        // not start an empty continuation at the very end of playback.
        if((balanced || streaming) && count==0 && beforeCut && relative<.10)voice=false;
        previousLevel=relative;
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
            // The batch recognizer needs a little more context for the
            // first verb and its object. Subsequent calls are 512 ms apart.
            due=shared?20:8;
            continuous=beforeCut;
        }
        count++;
        if(voice){active++;quiet=0;lastVoice=time;}else quiet++;
        // In balanced mode take short breaks in sustained commentary. Keep
        // the longer wait at the onset so a brief stop doesn't split a name.
        int pause=count>=112 ? (balanced?3:4) : count>=56 ? (balanced?4:6) : 8;
        // Crowd and engine noise may keep the VAD open. Prefer a sustained
        // dip to cutting through a word at a fixed wall-clock boundary.
        weak=score<.70f?weak+1:0;
        bool cut=flexible ? count>=275 || (count>=160 && weak>=3 && score<.40f) : count>=Max;
        if(quiet>=pause || cut)
        {
            Finish(cut && quiet<pause);
            return;
        }
        if(count>=due && active>=3)
        {
            // MCP re-decodes the whole window on every request. Avoid a
            // speculative call during a pause just before a likely final.
            if(!shared || quiet==0)Emit(false);
            // 128 ms cadence for the onset. Later words can use longer blocks.
            due=count+(shared ? 16 : count<32 ? 4 : count<80 ? 8 : 10);
        }
    }
    void Emit(bool final)
    {
        // R2T2 may still be waiting for the last word at a brief dip or
        // forced cut. Pad only the decoder's copy, without waiting for or
        // borrowing samples from the following phrase.
        int padding=(balanced || streaming) && final ? Math.Max(0,6-quiet)*N : 0;
        var samples=new short[audio.Count+padding];
        audio.CopyTo(samples);
        send(new SpeechStep{Segment=sequence,Start=firstVoice,LastVoice=lastVoice,Captured=Now,
             Final=final,Continuous=continuous,Samples=samples});
    }
    void Finish(bool cut)
    {
        if(active>=3)Emit(true);
        // A hard limit can land inside the first syllable of the next
        // word. Keep 64 ms of real sound as context only at that limit.
        // The pre-roll is not counted as new speech or a second onset.
        bool overlap=(balanced || streaming) && cut && count>=(flexible?275:Max);
        beforeCut=cut;active=quiet=count=filled=weak=0;
        if(overlap)audio.RemoveRange(0,audio.Count-2*N);
        else audio.Clear();
    }
}
