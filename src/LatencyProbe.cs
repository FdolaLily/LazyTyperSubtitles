using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Optional, bounded, timing-only trace. Never writes PCM or transcript text.
internal static class LatencyProbe
{
    static readonly object sync=new object();
    static StreamWriter output;
    static long start,until;
    static Utterances baseline;
    internal static void Begin()
    {
        var args=Environment.GetCommandLineArgs();
        int seconds;
        if(args.Length!=4 || args[1]!="--measure" || !Int32.TryParse(args[2],out seconds) ||
            seconds<10 || seconds>600 || !args[3].EndsWith(".csv",StringComparison.OrdinalIgnoreCase))return;
        try{
            output=new StreamWriter(new FileStream(args[3],FileMode.CreateNew,FileAccess.Write,FileShare.Read),Encoding.ASCII);
            output.AutoFlush=true;
            output.WriteLine("event,t,segment,onset,voiceEnd,captured,asr,translated,chars,final,continuation");
            start=StreamSegments.Now;until=start+seconds*1000;
            baseline=new Utterances(p=>Note("old_audio",null,p.Length/16));
            Note("start",null,0);
        }catch(Exception){output=null;}
    }
    internal static void Observe(short[] block){
        var old=baseline;
        if(old!=null)old.Append(block);
    }
    internal static void Tick(){
        var old=baseline;
        if(old!=null)old.FlushSilence();
        if(output!=null && StreamSegments.Now>=until)End();
    }
    internal static void End(){
        lock(sync){
            if(output==null)return;
            try{output.WriteLine("end,"+(StreamSegments.Now-start)+",0,0,0,0,0,0,0,0,0");output.Dispose();}
            catch(IOException){}
            output=null;baseline=null;
        }
    }
    internal static void Paint(SpeechStep p,string caption){
        if(output==null||p==null)return;
        Note("change",p,caption.Length);
        Note("paint",p,Regex.Matches(caption,@"[\u3400-\u9fff]").Count);
    }
    internal static void Confirm(SpeechStep p,string visible){
        if(output!=null)Note("confirmed",p,Regex.Matches(visible,@"[\u3400-\u9fff]").Count);
    }
    static long Rel(long t){return t==0?0:t-start;}
    internal static void Note(string kind,SpeechStep p,int n){
        if(output==null)return;
        lock(sync){
            if(output==null)return;
            if(p==null)p=new SpeechStep();
            try{
                output.WriteLine(String.Join(",",new object[]{kind,StreamSegments.Now-start,p.Segment,Rel(p.Start),
                    Rel(p.LastVoice),Rel(p.Captured),Rel(p.AsrDone),Rel(p.Translated),n,p.Final?1:0,p.Continuous?1:0}));
            }catch(IOException){End();}
        }
    }
}
