using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Text.RegularExpressions;

public sealed partial class CaptionService
{
    // Always start a new clip in auto. Keep only a short-lived language
    // code for one retry of an empty final, never the words or a forced result.
    internal sealed class AutoRetry
    {
        string code;
        long end;
        internal void Observe(SpeechStep step,string label,string text)
        {
            if(!step.Final || text.Length==0 || step.LastVoice<=0)return;
            string detected=CaptionLanguages.PhraseSource("auto",label,text);
            if(CaptionLanguages.ClearJapanese(text))detected="ja";
            if(detected=="auto" || CaptionLanguages.MixedJapanese(text) ||
                Regex.Matches(text,@"\p{L}").Count<3 ||
                Array.IndexOf(CaptionLanguages.R2Languages(),detected)<0){
                code=null;
                return;
            }
            code=detected;
            end=step.LastVoice;
        }
        internal string Hint(SpeechStep step)
        {
            if(code==null || !step.Final || step.Samples.Length<24000 ||
                step.Start<end-256 || step.Start-end>5000 || step.LastVoice-end>12000)return null;
            return code;
        }
        internal static bool Plausible(string text,string hint)
        {
            if(!IsSpeech(text) || CaptionLanguages.MixedJapanese(text) ||
                Regex.Matches(text,@"\p{L}").Count<4 ||
                Regex.IsMatch(text,@"(?i)(?:<\||<asr_text>|^[^\p{L}]*(?:music|bgm|音楽|音乐|伴奏|拍手|applause)[^\p{L}]*$)"))return false;
            string letters=Regex.Replace(text,@"[^\p{L}]","").ToLowerInvariant();
            if(Regex.IsMatch(letters,@"^(.{1,12})\1{2,}$|(.{2,16})\2{4,}"))return false;
            if(hint=="ja")return CaptionLanguages.ClearJapanese(text);
            if(hint=="en")return CaptionLanguages.EnglishOnset(text);
            return hint==null || CaptionLanguages.PhraseSource("auto",CaptionLanguages.AsrName(hint),text)==hint;
        }
    }

    // MCP re-decodes each cumulative clip. A same-clip preview takes
    // precedence over any nearby language evidence.
    internal sealed class SharedRecognition
    {
        readonly string source;
        readonly Func<short[],string,string> listen;
        readonly AutoRetry recent=new AutoRetry();
        string hint, fallback;
        bool hadDraft,heard;
        int segment=-1,emptyFinals,emptySamples;
        internal bool Stalled { get { return emptyFinals>=3 ||
            (source=="auto" && emptyFinals>=2 && emptySamples>=(heard?48000:36000)); } }
        internal bool CanReplay { get { return !hadDraft && source=="auto"; } }

        internal SharedRecognition(string source,Func<short[],string,string> listen)
        {
            this.source=source;
            this.listen=listen;
        }
        string Read(short[] samples,string language,out string detected)
        {
            return TrimRecognition(LocalQwen.ParseTranscript(listen(samples,language),out detected));
        }
        internal string Transcribe(SpeechStep step)
        {
            if(segment!=step.Segment){
                segment=step.Segment;
                hint=source=="en" ? "auto" : source;
                fallback=null;
                hadDraft=false;
            }
            string detected;
            string text=Read(step.Samples,hint,out detected);
            bool mixed=CaptionLanguages.MixedJapanese(text);
            string retry=null;
            if(mixed && (source=="ja" || source=="auto" || source=="en"))
                retry=hint=="ja"?"auto":"ja";
            else if(hint=="en" && CaptionLanguages.EastAsian(text))retry="auto";
            else if(step.Final && text.Length==0)
                retry=hint=="auto" ? fallback ?? (source=="en"?"en":null) : "auto";
            bool nearby=source=="auto" && step.Final && !hadDraft && text.Length==0 && retry==null;
            if(nearby)retry=recent.Hint(step);
            if(retry!=null && retry!=hint){
                LatencyProbe.Note("asr_retry",step,0);
                string label;
                string revised=Read(step.Samples,retry,out label);
                if(nearby ? AutoRetry.Plausible(revised,retry) :
                    mixed ? CaptionLanguages.ClearJapanese(revised) : revised.Length!=0 && !CaptionLanguages.MixedJapanese(revised)){
                    if(text.Length==0)LatencyProbe.Note("asr_recovered",step,revised.Length);
                    text=revised;
                    detected=label;
                }
            }
            if(step.Supplemental && !AutoRetry.Plausible(text,null))text="";
            if(text.Length>0)heard=true;
            if(!step.Final && text.Length!=0){
                hadDraft=true;
                string code=CaptionLanguages.PhraseSource("auto",detected,text);
                fallback=code=="auto"?null:code;
                // Keep a bilingual draft in auto. Several kana can still guide
                // a single retry if the final for this same clip is empty.
                if(source=="auto" && code=="auto" && CaptionLanguages.JapaneseCue(text,2))fallback="ja";
                if(source=="en")hint=CaptionLanguages.EnglishOnset(text)?"en":code=="ja"?"ja":"auto";
            }
            if(step.Final){
                // Count voiced time as well as empty clips. Before the first
                // words, a short onset followed by a longer miss is significant.
                // Ignore speculative weak windows and very brief interjections.
                if(source=="auto" && retry==null)recent.Observe(step,detected,text);
                if(text.Length!=0)emptyFinals=emptySamples=0;
                else if(!step.Supplemental && step.Samples.Length>=(source=="auto" && !heard?10240:16000)){
                    emptyFinals++;
                    emptySamples+=step.Samples.Length;
                }
            }
            if(text.Length==0)LatencyProbe.Note("asr_empty",step,0);
            return text;
        }
    }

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
        using(var lexicon=new CaptionLexicon())
        using(var gate=OpenGate())
        using(var stop=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var steps=new BlockingCollection<SpeechStep>(16))
        {
            bool english=p.Source=="en" || p.Source=="auto";
            bool streaming=p.Mode=="stream";
            var race=new RacingContext();
            var recent=new AutoRetry();
            var speech=shared==null?null:new SharedRecognition(p.Source,shared.Transcribe);
            var missed=recovery.TakeMiss(pid,epoch,StreamSegments.Now);
            if(recognizer!=null && missed!=null){
                LatencyProbe.Note("handoff_final",missed,missed.Samples.Length/16);
                steps.Add(missed);
            }
            var detector=new StreamSegments(step=>{
                if(!Active(epoch))return;
                step.Epoch=epoch;
                LatencyProbe.Note("step",step,0);
                if(step.Supplemental)LatencyProbe.Note("supplemental",step,step.Samples.Length/16);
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
            },gate,p.Mode,english,shared!=null,p.Source=="auto");
            streamMeter=detector;
            var capture=new Thread(new ThreadStart(delegate{
                try{ChromeAudio.Capture(pid,block=>{
                    ObservePlayback(block);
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
                        lexicon.Begin(step.Start,racing,PersonalLexicon.Current);
                        if(recognizer!=null)recognizer.Reset(p.Source,p.Mode,racing,lexicon);
                        segment=step.Segment;
                        phrases=new CaptionPhrases();last=new TranslationState();
                    }
                    if(shared!=null){
                        // MCP has no stable prefix. Keep the entire window
                        // revisable, including a name heard at its beginning.
                        string text;
                        try{text=speech.Transcribe(step);}
                        catch(Exception){SharedUnavailable(epoch);return;}
                        step.AsrDone=StreamSegments.Now;
                        if(!Active(epoch) || !CanShare(model.Id))return;
                        if(speech.Stalled){
                            if(speech.CanReplay)recovery.Remember(pid,step);
                            SharedUnavailable(epoch);
                            return;
                        }
                        step.Samples=null;
                        if(!step.Final && steps.Count>0 && (steps.Any(s=>s.Final) ||
                            (last.Text.Length!=0 && step.AsrDone-last.Updated<800)))continue;
                        if(english && SpeechCleanup.Language(text,CaptionLanguages.PhraseSource(p.Source,null,text))=="en"){
                            if(step.Final)race.End(step.LastVoice,text);
                            text=RacingContext.DriverName(text,racing);
                        }
                        if(text.Length>0)LatencyProbe.Note("words",step,text.Length);
                        RenderPhrase(new CaptionPhrases.Phrase{Step=step,Text=text},translator,p,last,null,lexicon);
                        continue;
                    }
                    string retry=p.Source=="auto" ? recent.Hint(step) : null;
                    bool retried;
                    string stable=recognizer.Update(step.Samples,step.Final,retry,step.Supplemental,out retried,step.Sustained);
                    if(recognizer.AcceptedJapanese)LatencyProbe.Note("asr_kana",step,recognizer.Preview.Length);
                    step.Samples=null;
                    step.AsrDone=StreamSegments.Now;
                    if(!Active(epoch))break;
                    if(!step.Final && (p.Mode=="sentence" || (!streaming && steps.Count>0 && step.AsrDone-step.Captured>225)))continue;
                    string preview=recognizer.Preview;
                    string detected=recognizer.Language;
                    if(step.Final){
                        if(retried){
                            LatencyProbe.Note("asr_retry",step,0);
                            if(!AutoRetry.Plausible(stable,step.Supplemental?null:retry))stable="";
                            if(stable.Length>0)LatencyProbe.Note("asr_recovered",step,stable.Length);
                        }
                        else if(p.Source=="auto")recent.Observe(step,detected,stable);
                        if(stable.Length==0)LatencyProbe.Note("asr_empty",step,0);
                    }
                    if(!step.Final && p.Mode=="balanced" && english && last.Text.Length==0 &&
                        step.Continuous && step.AsrDone-step.Start<1250 && Regex.Matches(preview,@"\S+").Count<4 &&
                        SpeechCleanup.Language(preview,CaptionLanguages.PhraseSource(p.Source,detected,preview))=="en")continue;
                    bool provisional=!step.Final && p.Mode=="balanced" && !phrases.HasParts &&
                        ((detected.Length==0 && stable.Length==0) ||
                         (last.Text.Length==0 && Regex.Matches(preview,@"\S+").Count<=6));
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
                        RenderPhrase(phrase,translator,p,last,detected,lexicon);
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

    void RenderPhrase(CaptionPhrases.Phrase phrase,LocalQwen translator,Preferences p,TranslationState last,string detected,
        CaptionLexicon lexicon)
    {
        var step=phrase.Step;
        if(!Active(step.Epoch))return;
        if(last.Part!=step.Part){
            last.Part=step.Part;
            last.Text=last.Translated="";
        }
        string source=CaptionLanguages.PhraseSource(p.Source,detected,phrase.Text);
        string input=phrase.Text;
        if(!step.Complete && (p.Source=="en" || p.Source=="ja") && CaptionLanguages.MixedJapanese(input))return;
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
        var line=lexicon.Apply(text,source,step.Complete);
        if(text!=line.Text)LatencyProbe.Note("lexicon_corrected",step,line.Text.Length);
        text=line.Text;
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
                last.Translated=Translate(translator,text,p,source,line);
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
