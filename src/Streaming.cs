using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Text.RegularExpressions;

public sealed partial class CaptionService
{
    static string TrimRecognition(string text)
    {
        text=Regex.Replace(text??"",@"\s+"," ").Trim();
        if(!IsSpeech(text) || Regex.IsMatch(text,@"(?i)(\b[a-z]+[\s,.!?]+)\1{6,}|<\|"))return "";
        return text;
    }

    static SpeechGate OpenGate()
    {
        try{
            string engine=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine");
            string runtime=Path.Combine(engine,"onnxruntime.dll");
            if(!File.Exists(runtime) && !ModelSources.Portable)runtime=Path.Combine(Path.GetDirectoryName(LazySpeech.FindMcp()),"onnxruntime.dll");
            return new SpeechGate(runtime,Path.Combine(engine,"silero_vad.onnx"));
        }
        catch(Exception){LatencyProbe.Note("gate_unavailable",null,0);return null;}
    }

    void StreamSession(int pid,int epoch,R2Decoder recognizer,LocalQwen translator,R2Files model,Preferences p)
    {
        using(var gate=OpenGate())
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var steps=new BlockingCollection<SpeechStep>(16))
        {
            var detector=new StreamSegments(step=>{
                if(!Active(epoch))return;
                step.Epoch=epoch;
                LatencyProbe.Note("step",step,0);
                if(!step.Final && steps.Count>=8){
                    LatencyProbe.Note("preview_dropped",step,0);
                    return;
                }
                if(!steps.TryAdd(step)){
                    // An extreme backlog of completed segments. Limit memory,
                    // resume at the live edge and count the missed final.
                    SpeechStep old;
                    if(steps.TryTake(out old))LatencyProbe.Note("overrun",old,0);
                    steps.TryAdd(step);
                }
            },gate);
            streamMeter=detector;
            var capture=new Thread(new ThreadStart(delegate{
                try{ChromeAudio.Capture(pid,block=>{
                    detector.Append(block);LatencyProbe.Observe(block);
                },stop.Token);}
                catch(Exception){}
            })){Name="Chrome stream",IsBackground=true};
            capture.SetApartmentState(ApartmentState.MTA);
            Ready();
            LatencyProbe.Note("ready",null,0);
            capture.Start();
            try{
                var check=Stopwatch.StartNew();
                int segment=-1;
                string previous="",zh="";
                long lastUpdate=0;
                while(Active(epoch) && capture.IsAlive)
                {
                    if(check.ElapsedMilliseconds>=1800){
                        check.Restart();
                        if(ModelsChanged(model.Id,model.Revision))return;
                    }
                    detector.Flush();
                    SpeechStep step;
                    if(!steps.TryTake(out step,40))continue;
                    // Drop stale previews, never a final that is still current.
                    if(!step.Final && steps.Count>0 && StreamSegments.Now-step.Captured>225)continue;
                    if(segment!=step.Segment){
                        recognizer.Reset(p.Source);segment=step.Segment;previous="";zh="";lastUpdate=0;
                    }
                    string stable=recognizer.Update(step.Samples,step.Final);
                    step.Samples=null;
                    step.AsrDone=StreamSegments.Now;
                    if(!Active(epoch))break;
                    if(!step.Final && p.Mode=="sentence")continue;
                    // Preview includes the provisional token. Later updates can
                    // afford to wait for the stable prefix before retranslation.
                    string raw=TrimRecognition(step.Final || (p.Mode!="stream" && previous.Length!=0 && stable.Length!=0) ? stable : recognizer.Preview);
                    if(raw.Length>0)LatencyProbe.Note("words",step,raw.Length);
                    string text=SpeechCleanup.Source(raw,step.Final,p.Source,p.Filter);
                    if(text.Length==0){
                        if(raw.Length!=0)LatencyProbe.Note("filtered",step,raw.Length);
                        if(step.Final)SendCaption("","",p,step);
                        continue;
                    }
                    if(text!=raw)LatencyProbe.Note("cleaned",step,text.Length);
                    // Don't put a late revision in front of a likely final.
                    if(!step.Final && previous.Length!=0 && step.Captured-step.LastVoice>=96)continue;
                    if(!step.Final){
                        text=PhrasePacer.Draft(text,previous,step.AsrDone-step.Start,step.AsrDone-lastUpdate,
                            p.Mode,p.Source,options.HoldMs);
                        if(String.IsNullOrEmpty(text))continue;
                    }
                    if(text!=previous || zh.Length==0){
                        try{
                            zh=Translate(translator,text,p);
                            if(zh.Length==0){
                                LatencyProbe.Note("filtered",step,0);
                                if(step.Final)SendCaption("","",p,step);
                                continue;
                            }
                        }
                        catch(Exception){
                            LatencyProbe.Note("translation_error",step,0);
                            zh="";
                            if(step.Final && Active(epoch))update("本段翻译失败，正在继续听写…","",false);
                            continue;
                        }
                        if(zh.Length>165)zh=zh.Substring(0,164)+"…";
                    }
                    if(!Active(epoch))break;
                    previous=text;step.Translated=lastUpdate=StreamSegments.Now;
                    SendCaption(zh,text,p,step);
                }
            }
            finally{
                streamMeter=null;stop.Cancel();capture.Join(1500);
                recognizer.Reset();
            }
        }
        if(Active(epoch))Status("正在重新连接 Chrome 音频…");
    }
}
