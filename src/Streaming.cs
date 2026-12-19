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
            string dir=Path.GetDirectoryName(LazySpeech.FindMcp());
            return new SpeechGate(Path.Combine(dir,"onnxruntime.dll"),
                Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","silero_vad.onnx"));
        }
        catch(Exception){LatencyProbe.Note("gate_unavailable",null,0);return null;}
    }

    void StreamSession(int pid,int epoch,R2Decoder recognizer,LocalQwen translator,string model)
    {
        using(var gate=OpenGate())
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var steps=new BlockingCollection<SpeechStep>(16))
        {
            var detector=new StreamSegments(step=>{
                if(!Active(epoch))return;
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
            update("R2T2 正在听取 Chrome 的英语…","",false);
            LatencyProbe.Note("ready",null,0);
            capture.Start();
            try{
                var check=Stopwatch.StartNew();
                var idle=Stopwatch.StartNew();
                bool empty=false;
                int segment=-1;
                string previous="",zh="";
                long lastUpdate=0;
                while(Active(epoch) && capture.IsAlive)
                {
                    if(check.ElapsedMilliseconds>=1800){
                        check.Restart();
                        var files=R2Files.Find();
                        if(files==null || files.Id!=model)return;
                    }
                    if(!empty && idle.ElapsedMilliseconds>8000){
                        empty=true;update("等待 Chrome 播放语音…","",false);
                    }
                    detector.Flush();
                    SpeechStep step;
                    if(!steps.TryTake(out step,40))continue;
                    // Drop stale previews, never a final that is still current.
                    if(!step.Final && steps.Count>0 && StreamSegments.Now-step.Captured>225)continue;
                    if(segment!=step.Segment){
                        recognizer.Reset();segment=step.Segment;previous="";zh="";lastUpdate=0;
                    }
                    string stable=recognizer.Update(step.Samples,step.Final);
                    step.Samples=null;
                    step.AsrDone=StreamSegments.Now;
                    if(!Active(epoch))break;
                    // Preview includes the provisional token. Later updates can
                    // afford to wait for the stable prefix before retranslation.
                    string raw=TrimRecognition(step.Final || previous.Length!=0 ? stable : recognizer.Preview);
                    if(raw.Length>0)LatencyProbe.Note("words",step,raw.Length);
                    string text=SpeechCleanup.English(raw,step.Final);
                    if(text.Length==0){
                        if(raw.Length!=0)LatencyProbe.Note("filtered",step,raw.Length);
                        if(step.Final && Present!=null)Present("","",step);
                        continue;
                    }
                    if(text!=raw)LatencyProbe.Note("cleaned",step,text.Length);
                    // Don't put a late revision in front of a likely final.
                    if(!step.Final && previous.Length!=0 && step.Captured-step.LastVoice>=96)continue;
                    if(!step.Final)text=PhrasePacer.Preview(text);
                    if(!step.Final && !PhrasePacer.Ready(text,previous,step.AsrDone-step.Start,
                        step.AsrDone-lastUpdate))continue;
                    if(text!=previous || zh.Length==0){
                        try{
                            string result=translator.Translate(text);
                            zh=SpeechCleanup.Chinese(result);
                            if(zh.Length==0){
                                LatencyProbe.Note("filtered",step,0);
                                if(step.Final && Present!=null)Present("","",step);
                                continue;
                            }
                            if(zh!=result)LatencyProbe.Note("zh_cleaned",step,zh.Length);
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
                    empty=false;idle.Restart();
                    if(Present!=null)Present(zh,text,step);else update(zh,text,true);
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
