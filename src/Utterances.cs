using System;
using System.Collections.Generic;
using System.Diagnostics;

// Chrome's process loopback produces 16 kHz mono PCM. Split on a pause
// where possible, retaining a little leading audio for quiet consonants.
sealed class Utterances {
    const int N=160;
    readonly List<short[]> frames=new List<short[]>();
    readonly List<double> levels=new List<double>();
    readonly Action<short[]> output;
    readonly bool stream;
    int used, speaking, quiet;
    short[] part=new short[N];
    double reference=160;
    readonly Stopwatch last=Stopwatch.StartNew();
    public volatile int Meter;
    public Utterances(Action<short[]> send,bool streaming=false){output=send;stream=streaming;}
    public void Append(short[] pcm){
        lock(frames){
            last.Restart();
            for(int at=0;at<pcm.Length;){
                int take=Math.Min(N-used,pcm.Length-at);
                Array.Copy(pcm,at,part,used,take);
                at+=take;used+=take;
                if(used==N){ Push(part); used=0;part=new short[N]; }
            }
        }
    }
    public void FlushSilence(){
        lock(frames){
            if(last.ElapsedMilliseconds<(stream?240:380))return;
            if(speaking>=13) Emit(frames.Count);
            Reset(); Meter=0;
        }
    }
    void Reset(){frames.Clear();levels.Clear();speaking=quiet=used=0;}
    void Push(short[] frame){
        long sum=0;
        foreach(int x in frame)sum+=x*x;
        double level=Math.Sqrt(sum/(double)N);
        reference=Math.Max(level,reference*0.986);
        Meter=(int)Math.Max(Meter*.92,level);
        bool voice=level>Math.Min(230,Math.Max(26,reference*.10));
        frames.Add(frame);levels.Add(level);
        if(voice){speaking++;quiet=0;}else quiet++;
        int count=frames.Count;
        if(speaking==0){if(count>15){frames.RemoveAt(0);levels.RemoveAt(0);}return;}
        if(quiet>55 && speaking<13){Reset();return;}
        // The shared recognizer only returns finals. In stream mode submit
        // earlier at a natural break, keeping a longer pause for short replies.
        int pause=stream ? (count>=180?9:count>=140?14:24) :
            (count>=325?7:count>=245?14:count>=148?25:48);
        if(speaking>=13 && quiet>=pause){
            Emit(count);return;
        }
        if(count>=(stream?220:410)){
            // Continuous speech or background music. Cut at the softest
            // 50 ms span near the end, and carry the rest into the next clip.
            // With shorter streaming windows, leave at least 150 ms for
            // the next clip so a trailing syllable can pass the speech gate.
            int cut=count-(stream?15:3);
            double best=double.MaxValue;
            for(int i=cut;i>=count-72;--i){
                double v=levels[i-2]+levels[i-1]+levels[i]+levels[i+1]+levels[i+2];
                if(v<best){best=v;cut=i;}
            }
            Emit(cut);
        }
    }
    void Emit(int n){
        if(speaking>=13 && n>=20){
            short[] pcm=new short[n*N];
            for(int i=0;i<n;i++)Array.Copy(frames[i],0,pcm,i*N,N);
            output(pcm);
        }
        frames.RemoveRange(0,n);levels.RemoveRange(0,n);
        speaking=quiet=0;
        foreach(double v in levels)if(v>32){speaking++;quiet=0;}else quiet++;
    }
}
