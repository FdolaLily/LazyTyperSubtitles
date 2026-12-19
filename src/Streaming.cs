using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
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

    // Each step contains all samples since the previous final. While the
    // worker was translating, newer steps may have covered this entire draft.
    static SpeechStep LatestStep(SpeechStep step,BlockingCollection<SpeechStep> steps)
    {
        SpeechStep next;
        while(!step.Final && steps.TryTake(out next)){
            LatencyProbe.Note("preview_dropped",step,0);
            step=next;
        }
        return step;
    }

    void StreamSession(int pid,int epoch,R2Decoder recognizer,LocalQwen translator,R2Files model,Preferences p,LazySpeech shared=null)
    {
        using(var gate=OpenGate())
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var steps=new BlockingCollection<SpeechStep>(16))
        {
            bool english=p.Source=="en" || p.Source=="auto";
            bool streaming=p.Mode=="stream";
            var race=new RacingContext();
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
            },gate,p.Mode,english,shared!=null);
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
                bool racing=false;
                var phrases=new CaptionPhrases();
                var last=new TranslationState();
                while(Active(epoch) && capture.IsAlive)
                {
                    if(check.ElapsedMilliseconds>=1800){
                        check.Restart();
                        if(ModelsChanged(model.Id,model.Revision,shared!=null))return;
                    }
                    detector.Flush();
                    SpeechStep step;
                    if(!steps.TryTake(out step,40))continue;
                    // Drop stale previews, never a final that is still current.
                    if(streaming)step=LatestStep(step,steps);
                    else if(!step.Final && steps.Count>0 && StreamSegments.Now-step.Captured>225)continue;
                    if(segment!=step.Segment){
                        racing=race.Begin(step.Start);
                        if(recognizer!=null)recognizer.Reset(p.Source,p.Mode,racing);
                        segment=step.Segment;
                        phrases=new CaptionPhrases();last=new TranslationState();
                    }
                    if(shared!=null){
                        // MCP has no stable prefix. Keep the entire window
                        // revisable, including a name heard at its beginning.
                        string text;
                        try{text=TrimRecognition(shared.Transcribe(step.Samples,p.Source));}
                        catch(Exception){SharedUnavailable(epoch);return;}
                        step.Samples=null;
                        step.AsrDone=StreamSegments.Now;
                        if(!Active(epoch) || !CanShare(model.Id))return;
                        if(!step.Final && steps.Count>0 && (steps.Any(s=>s.Final) ||
                            (last.Text.Length!=0 && step.AsrDone-last.Updated<800)))continue;
                        if(english && SpeechCleanup.Language(text,p.Source)=="en"){
                            if(step.Final)race.End(step.LastVoice,text);
                            text=RacingContext.DriverName(text,racing);
                        }
                        if(text.Length>0)LatencyProbe.Note("words",step,text.Length);
                        RenderPhrase(new CaptionPhrases.Phrase{Step=step,Text=text},translator,p,last,null);
                        continue;
                    }
                    string stable=recognizer.Update(step.Samples,step.Final);
                    step.Samples=null;
                    step.AsrDone=StreamSegments.Now;
                    if(!Active(epoch))break;
                    if(!step.Final && (p.Mode=="sentence" || (!streaming && steps.Count>0 && step.AsrDone-step.Captured>225)))continue;
                    string preview=recognizer.Preview;
                    string detected=recognizer.Language;
                    if(!step.Final && p.Mode=="balanced" && english && last.Text.Length==0 &&
                        step.Continuous && step.AsrDone-step.Start<1250 && Regex.Matches(preview,@"\S+").Count<4 &&
                        SpeechCleanup.Language(preview,CaptionLanguages.PhraseSource(p.Source,detected,preview))=="en")continue;
                    bool provisional=!step.Final && p.Mode=="balanced" &&
                        !phrases.HasParts && last.Text.Length==0 && Regex.Matches(preview,@"\S+").Count<=6;
                    string raw=TrimRecognition(provisional?preview:stable);
                    string draft=streaming && !step.Final?TrimRecognition(preview):null;
                    string source=CaptionLanguages.PhraseSource(p.Source,detected,raw);
                    if(step.Final && source=="en" && (streaming || p.Mode=="balanced"))race.End(step.LastVoice,raw);
                    int length=(draft??raw).Length;
                    if(length>0)LatencyProbe.Note("words",step,length);
                    foreach(var phrase in phrases.Read(step,raw,source,p.Mode!="sentence" && !provisional,draft)){
                        // A split can itself take time to translate. Prefer a
                        // waiting final, but don't starve previews on slower CPUs.
                        if(streaming && !phrase.Step.Complete && steps.Count>0){
                            long now=StreamSegments.Now;
                            if(steps.Any(s=>s.Final) ||
                                (now-step.Captured>225 && last.Text.Length!=0 && now-last.Updated<800))continue;
                        }
                        RenderPhrase(phrase,translator,p,last,detected);
                    }
                }
            }
            finally{
                streamMeter=null;stop.Cancel();capture.Join(1500);
                if(recognizer!=null)recognizer.Reset();
            }
        }
        if(Active(epoch))Status("正在重新连接 Chrome 音频…");
    }

    sealed class TranslationState
    {
        internal string Text="",Translated="",Source="";
        internal long Updated;
        internal int Part;
    }

    void RenderPhrase(CaptionPhrases.Phrase phrase,LocalQwen translator,Preferences p,TranslationState last,string detected)
    {
        var step=phrase.Step;
        if(!Active(step.Epoch))return;
        if(last.Part!=step.Part){
            last.Part=step.Part;
            last.Text=last.Translated="";
        }
        string source=CaptionLanguages.PhraseSource(p.Source,detected,phrase.Text);
        string input=phrase.Text;
        if(!step.Complete && p.Mode=="stream" && detected!=null){
            // The draft can already contain the next sentence. Don't show
            // that sentence twice while the stable prefix catches up.
            int cut=CaptionPhrases.Boundary(input,source);
            if(cut>0)input=input.Substring(0,cut).TrimEnd();
        }
        string text=SpeechCleanup.Source(input,step.Complete,source,p.Filter);
        if(text.Length==0){
            if(phrase.Text.Length!=0)LatencyProbe.Note("filtered",step,phrase.Text.Length);
            if(step.Complete)SendCaption("","",p,step);
            return;
        }
        if(text!=input)LatencyProbe.Note("cleaned",step,text.Length);
        if(!step.Complete){
            // Avoid translating the end of one phrase and the first words
            // of the next back-to-back, or racing an imminent audio final.
            if(last.Text.Length!=0 && step.Captured-step.LastVoice>=96)return;
            int hold=options.HoldMs;
            long elapsed=step.AsrDone-last.Updated;
            if(p.Mode=="balanced" && step.Part>0 && last.Text.Length==0 && elapsed<(hold==0?800:hold))return;
            text=PhrasePacer.Draft(text,last.Text,step.AsrDone-step.Start,elapsed,p.Mode,source,hold);
            if(String.IsNullOrEmpty(text))return;
        }
        if(text!=last.Text || source!=last.Source || last.Translated.Length==0){
            try{
                last.Translated=Translate(translator,text,p,source);
                if(last.Translated.Length==0){
                    LatencyProbe.Note("filtered",step,0);
                    if(step.Complete)SendCaption("","",p,step);
                    return;
                }
            }
            catch(Exception){
                LatencyProbe.Note("translation_error",step,0);
                last.Translated="";
                if(step.Final && Active(step.Epoch))update("本段翻译失败，正在继续听写…","",false);
                return;
            }
            // A shared stream can display a whole window in source-only
            // mode. A translation length guard must not cut its transcript.
            if(last.Translated!=text && last.Translated.Length>165)last.Translated=last.Translated.Substring(0,164)+"…";
        }
        last.Text=text;last.Source=source;step.Translated=last.Updated=StreamSegments.Now;
        SendCaption(last.Translated,text,p,step);
    }
}
