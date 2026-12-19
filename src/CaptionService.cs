using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Threading;

public sealed partial class CaptionService {
    readonly Action<string,string,bool> update;
    readonly CancellationTokenSource exit = new CancellationTokenSource();
    readonly Action<TranslationModel,string> selected;
    TranslationModel requested;
    volatile Preferences options=new Preferences();
    internal bool Current(int epoch){return Active(epoch);}
    internal void Configure(Preferences value){
        var old=options;
        options=value.Copy();
        if(old.AutoSleep!=value.AutoSleep)UpdateSleepDeadline();
        if(old.Mode==value.Mode && old.Source==value.Source && old.Target==value.Target &&
            old.Filter==value.Filter && old.ShareAsr==value.ShareAsr)return;
        Interlocked.Increment(ref generation);
        wake.Set();
    }
    internal static Preferences ForModels(Preferences value,TranslationModel model,string asr){
        var p=value.Copy();
        var sources=CaptionLanguages.Sources(asr);
        var targets=CaptionLanguages.Targets(model);
        if(Array.IndexOf(sources,p.Source)<0)p.Source=sources[0];
        if(Array.IndexOf(targets,p.Target)<0)p.Target=Array.IndexOf(targets,"zh")>=0?"zh":"original";
        return p;
    }
    internal static string Translate(LocalQwen translator, string text, Preferences p,string source,CaptionLexicon.Line line=null){
        if(p.Target=="original")return text;
        bool named=line!=null && line.Terms.Count>0 && (p.Target=="zh" || p.Target=="zh-Hant");
        string title;
        if(named){
            if(line.Terms.TryGetValue(text,out title))return LocalQwen.ChineseScript(title,p.Target);
            string core=text.TrimEnd('。','！','？','.','!','?');
            if(line.Terms.TryGetValue(core,out title))return LocalQwen.ChineseScript(title,p.Target)+text.Substring(core.Length);
        }
        if(source==p.Target || (source=="zh" && p.Target=="zh-Hant") || (source=="zh-Hant" && p.Target=="zh"))
            return LocalQwen.ChineseScript(text,p.Target);
        string result=SpeechCleanup.Result(translator.Translate(text,source,p.Target,p.Filter,named?line.Glossary():""),p.Target,p.Filter);
        return named?line.Translated(result,p.Target):result;
    }
    void SendCaption(string main,string source,Preferences p,SpeechStep step){
        if(!Active(step.Epoch))return;
        string second=p.Target=="original" || p.Target==p.Source || main==source?"":source;
        // A failed re-listen must not turn a mixed hypothesis into a
        // purported original. Keep genuine code-switching in automatic mode.
        if((p.Source=="en" || p.Source=="ja") && CaptionLanguages.MixedJapanese(second))second="";
        if(Present!=null)Present(main,second,step);else if(main.Length>0)update(main,second,true);
    }
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    int generation, refreshVersion;
    volatile bool paused, sleeping;
    bool hidden;
    long sleepAt=Int64.MaxValue;
    internal bool Sleeping {get{return sleeping;}}
    volatile Utterances current;
    volatile StreamSegments streamMeter;
    public string Recognition { get;private set; }
    internal Action<string,string,SpeechStep> Present;
    public int Meter {get {var sm=streamMeter;if(sm!=null)return sm.Meter;var cur=current; return cur==null ? 0 : cur.Meter;}}
    public CaptionService(TranslationModel initial, Action<string,string,bool> publish, Action<TranslationModel,string> changed){
        requested=initial; update=publish; selected=changed;
    }
    public void Select(TranslationModel next){
        Volatile.Write(ref requested,next);
        Interlocked.Increment(ref generation);
        wake.Set();
    }
    // The worker owns all native objects, including during a manual rescan.
    public void RefreshModels(){
        Interlocked.Increment(ref refreshVersion);
        Interlocked.Increment(ref generation);
        wake.Set();
    }
    public void Start(){var t=new Thread(Run){IsBackground=true,Name="Offline subtitles"};t.SetApartmentState(ApartmentState.MTA);t.Start();}
    public void Stop(){exit.Cancel();wake.Set();}
    public void SetPaused(bool value){
        paused=value;
        Interlocked.Increment(ref generation);
        UpdateSleepDeadline();
    }
    internal void SetHidden(bool value){
        hidden=value;
        UpdateSleepDeadline();
    }
    // Only the UI changes the deadline. Moving between hidden and paused
    // must not extend one uninterrupted period of inactivity.
    void UpdateSleepDeadline(){
        if(options.AutoSleep && (paused || hidden))
            Interlocked.CompareExchange(ref sleepAt,StreamSegments.Now+60000,Int64.MaxValue);
        else Interlocked.Exchange(ref sleepAt,Int64.MaxValue);
        wake.Set();
    }
    bool SleepDue { get{return StreamSegments.Now>=Volatile.Read(ref sleepAt);} }
    bool Active(int epoch){return !exit.IsCancellationRequested && !paused && !SleepDue && epoch==Volatile.Read(ref generation);}

    public static int Chrome(out IntPtr hwnd){
        int choice=0; hwnd=IntPtr.Zero;
        foreach(Process proc in Process.GetProcessesByName("chrome"))using(proc){
            try{
                IntPtr win=proc.MainWindowHandle;
                if(win==IntPtr.Zero)continue;
                bool twitch=proc.MainWindowTitle.IndexOf("Twitch",StringComparison.OrdinalIgnoreCase)>=0;
                if(choice==0 || twitch){choice=proc.Id;hwnd=win;}
            }catch(InvalidOperationException){}
        }
        return choice;
    }
    static bool LazyRunning(){
        Process[] list=Process.GetProcessesByName("LazyTyper");
        foreach(var p in list)p.Dispose();
        return list.Length>0;
    }
    internal static bool CanShare(string asr){
        if(String.IsNullOrEmpty(asr))return false;
        try{
            return ModelSources.MatchesLocalAsr(asr,TranslationModel.Folder,LazySpeech.RunningMcp()!=null);
        }
        // A restricted desktop or inaccessible profile must not block standalone ASR.
        catch(System.ComponentModel.Win32Exception){return false;}
        catch(System.Security.SecurityException){return false;}
        catch(InvalidOperationException){return false;}
    }
    // A weak speech score is common during singing and must not be
    // mistaken for a playback gap. Check PCM on the capture thread.
    internal sealed class SharingRecovery {
        long retryAt,lastSound;
        int nextEpoch=-1;
        int browser;
        SpeechStep missed;
        string previousKey;
        bool wasShared;
        internal bool Handoff {get;private set;}
        // Carry only the unheard final through the immediate backend switch.
        // Never enqueue a delayed replay after a pause, edit or new browser.
        internal void Remember(int pid,SpeechStep final){
            browser=pid;
            missed=final;
        }
        internal SpeechStep TakeMiss(int pid,int epoch,long now){
            var clip=missed;
            missed=null;
            if(!Handoff || clip==null || pid!=browser || epoch!=clip.Epoch+1 ||
                now-clip.Captured>3500)return null;
            clip.Epoch=epoch;
            return clip;
        }
        internal void Defer(long now){
            Interlocked.Exchange(ref lastSound,now);
            Volatile.Write(ref retryAt,now+30000);
        }
        internal void Observe(short[] pcm,long now){
            if(Volatile.Read(ref retryAt)==0)return;
            foreach(short x in pcm){
                if(x>-32 && x<32)continue;
                Interlocked.Exchange(ref lastSound,now);
                return;
            }
        }
        internal bool CanRetry(long now){
            return retryAt==0 || (now>=retryAt && now-Volatile.Read(ref lastSound)>=8000);
        }
        internal void End(int epoch,string key,bool sharing){
            nextEpoch=epoch+1;
            previousKey=key;
            wasShared=sharing;
        }
        internal void Reset(){
            missed=null;
            nextEpoch=-1;
            Handoff=false;
            Volatile.Write(ref retryAt,0);
        }
        internal bool Begin(int epoch,string key,bool available,long now){
            // Only a worker-initiated return can preserve the previous
            // caption. A user edit, pause, rescan or model change starts anew.
            bool continuing=epoch==nextEpoch && key!=null && key==previousKey;
            if(!continuing)Reset();
            bool sharing=available && CanRetry(now);
            Handoff=continuing && wasShared!=sharing;
            if(sharing)Volatile.Write(ref retryAt,0);
            else if(Handoff && retryAt==0)Defer(now); // The host disappeared.
            return sharing;
        }
    }
    readonly SharingRecovery recovery=new SharingRecovery();
    void ObservePlayback(short[] block){
        recovery.Observe(block,StreamSegments.Now);
    }
    bool ModelsChanged(string asr,string revision,bool sharing=false){
        string nextId;
        var files=ModelSources.Resolve(out nextId);
        var model=Volatile.Read(ref requested);
        return asr!=nextId || revision!=(files==null?null:files.Revision) || (model!=null && !model.IsCurrent)
            || (files!=null && sharing!=(options.ShareAsr && recovery.CanRetry(StreamSegments.Now) && CanShare(asr)));
    }
    void Ready(){
        if(recovery.Handoff)return;
        update(Volatile.Read(ref requested)==null && options.NeedsTranslationSetup
            ? "当前仅显示原文。点击“模型”选择本地 Qwen 翻译模型" : "","",false);
    }
    void Run(){
        LocalQwen translator=null;
        R2Decoder stream=null;
        string loadedKey=null, failedKey=null;
        int handledRefresh=0;
        Recognition="本地听写";
        TranslationModel loaded=null;
        try{
                while(!exit.IsCancellationRequested){
                    // Capture has stopped and native inference has returned.
                    // Do not reload on a rescan, a settings edit or a spurious wake.
                    if(SleepDue){
                        recovery.Reset();
                        Interlocked.Increment(ref generation);
                        if(stream!=null){stream.Dispose();stream=null;}
                        if(translator!=null){translator.Dispose();translator=null;}
                        loadedKey=failedKey=null;
                        sleeping=true;
                        while(!exit.IsCancellationRequested && (SleepDue || paused))wake.WaitOne();
                        sleeping=false;
                        continue;
                    }
                    if(paused){
                        recovery.Reset();
                        long left=Volatile.Read(ref sleepAt)-StreamSegments.Now;
                        wake.WaitOne((int)Math.Max(0,Math.Min(Int32.MaxValue,left)));
                        continue;
                    }
                    int epoch=Volatile.Read(ref generation);
                    int refresh=Volatile.Read(ref refreshVersion);
                    bool force=refresh!=handledRefresh;
                    handledRefresh=refresh;
                    string asr;
                    var config=options;
                    var files=ModelSources.Resolve(out asr);
                    // Resolve and validate our own pair first, even when an
                    // optional host is present. Never lose the offline path.
                    string key=files==null?null:files.Revision;
                    if(force)recovery.Reset();
                    bool sharing=recovery.Begin(epoch,key,files!=null && config.ShareAsr && CanShare(asr),StreamSegments.Now);
                    if(recovery.Handoff)LatencyProbe.Note(sharing?"shared_resumed":"shared_fallback",null,0);
                    if(stream!=null && (sharing || force || loadedKey!=key)){
                        stream.Dispose();stream=null;loadedKey=null;
                    }
                    // A successful host connection doesn't repair a broken
                    // local decoder. Retry the pair on rescan or replacement.
                    if(force || failedKey!=key)failedKey=null;
                    TranslationModel target=Volatile.Read(ref requested);
                    if(target!=null && !target.IsCurrent){
                        var replacement=TranslationModel.FromFile(target.PathName);
                        if(Interlocked.CompareExchange(ref requested,replacement,target)!=target)continue;
                        target=replacement;
                        if(target==null)selected(null,"翻译文件不可用，已切换为仅原文。请在“模型”中重新选择");
                    }
                    var p=ForModels(config,target,asr);
                    bool original=p.Target=="original" || p.Source==p.Target;
                    if(original && translator!=null){
                        translator.Dispose();translator=null;loaded=null;
                    }
                    if(!original && (translator==null || loaded.Revision!=target.Revision)){
                        if(!paused)update("正在加载 "+target.Name+"…","",false);
                        // Release VRAM before opening the next model. On failure restore
                        // the previous file rather than leaving a broken choice saved.
                        var previous=loaded;
                        if(translator!=null){translator.Dispose();translator=null;}
                        loaded=null;
                        try{
                            translator=new LocalQwen(target.PathName);
                            loaded=target;
                            if(target==Volatile.Read(ref requested)) selected(loaded,null);
                            // Prepare Qwen before either capture path starts. Its first
                            // decode can otherwise block several shared-ASR clips.
                            try{if(Active(epoch))translator.Translate("We should be ready by the time the next train arrives.");}
                            catch(Exception){LatencyProbe.Note("translation_warmup_error",null,0);}
                        }
                        catch(Exception){
                            var fallback=previous!=null && previous.IsCurrent ? previous : null;
                            if(Interlocked.CompareExchange(ref requested,fallback,target)!=target)continue;
                            selected(fallback,"未能加载 "+target.Name+"，请检查文件、显存和引擎");
                            wake.WaitOne(2000);
                            continue;
                        }
                    }
                    if(!Active(epoch))continue;
                    try{
                        if(original)p.Target="original";
                        if(!sharing && files!=null && key!=failedKey && stream==null){
                            try{
                                if(!recovery.Handoff)update("正在准备 R2T2 流式听写…","",false);
                                LatencyProbe.Note("r2_load",null,0);
                                stream=new R2Decoder(files.Speech,files.Projector);
                                loadedKey=key;
                                stream.Update(new short[6400],false);
                                stream.Reset();
                            }catch(Exception){
                                if(stream!=null)stream.Dispose();
                                stream=null;failedKey=key;
                                recovery.Reset();
                                LatencyProbe.Note("load_error",null,0);
                                continue;
                            }
                        }
                        if(!sharing && stream==null && (String.IsNullOrEmpty(asr) || (files!=null && files.Standalone) || !LazyRunning())){
                            Recognition="听写模型不可用";
                            Status(files==null ? "点击“模型”选择听写目录，需同时包含 R2T2 和 mmproj 两个 GGUF 文件"
                                               : "R2T2 加载失败。请在“模型”中重新选择听写目录或重新扫描");
                            continue;
                        }
                        Recognition=sharing?"共用 LazyTyper · "+asr.ToUpperInvariant()+(p.Mode=="stream"?" 流式预览":" 分段听写"):
                            stream==null?"LazyTyper 分段听写":asr.ToUpperInvariant()+" 流式听写";
                        IntPtr hwnd;int pid=Chrome(out hwnd);
                        if(pid==0){Status("请打开 Chrome 并播放视频");continue;}
                        if(!Active(epoch))continue;
                        if(stream!=null){
                            try{ StreamSession(pid,epoch,stream,translator,files,p); }
                            catch(Exception){
                                failedKey=loadedKey;
                                stream.Dispose();stream=null;
                                recovery.Reset();
                                LatencyProbe.Note("stream_error",null,0);
                            }
                        }else if(sharing && p.Mode=="stream"){
                            using(var speech=new LazySpeech(asr))
                                StreamSession(pid,epoch,null,translator,files,p,speech);
                        }else CaptureSession(pid,epoch,translator,key,p,asr,sharing);
                        // Host availability can change without a settings edit.
                        // Reject queued callbacks from the previous capture.
                        if(Interlocked.CompareExchange(ref generation,epoch+1,epoch)==epoch)
                            recovery.End(epoch,key,sharing);
                    }
                    catch(Exception){ if(Active(epoch)) Status("未能连接 Chrome 音频，正在重试…"); }
                }
        }finally{if(stream!=null)stream.Dispose();if(translator!=null)translator.Dispose();}
    }
    void Status(string text){
        recovery.Reset();
        if(!paused && !exit.IsCancellationRequested)update(text,"",false);
        wake.WaitOne(1800);
    }
    // Ignore recognizer metadata occasionally echoed during quiet passages.
    internal static bool IsSpeech(string text){
        return !String.IsNullOrWhiteSpace(text) && text.Length<=550 &&
            Regex.IsMatch(text,@"[\p{L}\p{N}]") &&
            !Regex.IsMatch(text,@"(?:hot\s*words?\s*(?:list)?|热词(?:列表)?)\s*[:：]\s*[\[【]",RegexOptions.IgnoreCase);
    }
    void SharedUnavailable(int epoch){
        if(!Active(epoch))return;
        recovery.Defer(StreamSegments.Now);
    }
    void CaptureSession(int pid,int epoch,LocalQwen translator,string revision,Preferences p,string asr,bool sharing){
        using(var lexicon=new CaptionLexicon())
        using(var speech=new LazySpeech(sharing?asr:null))
        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var queue=new BlockingCollection<short[]>(p.Mode=="stream"?3:2)){
            var r2=asr!=null && asr.StartsWith("r2t2-",StringComparison.Ordinal)
                ? new SharedRecognition(p.Source,speech.Transcribe) : null;
            var detector=new Utterances(samples=>{
                if(!Active(epoch))return;
                if(!queue.TryAdd(samples)){short[] old; queue.TryTake(out old);queue.TryAdd(samples);}
            },p.Mode=="stream");
            current=detector;
            var t=new Thread(new ThreadStart(delegate{
                try {ChromeAudio.Capture(pid,block=>{
                    ObservePlayback(block);
                    detector.Append(block);
                },cancel.Token);}
                catch(Exception){}
            })){IsBackground=true,Name="Chrome playback"};
            t.SetApartmentState(ApartmentState.MTA); t.Start();
            try{
                Ready();
                var watch=Stopwatch.StartNew();
                while(Active(epoch) && t.IsAlive){
                    if(watch.ElapsedMilliseconds>=1800){
                        watch.Restart();
                        if(ModelsChanged(asr,revision,sharing))return;
                    }
                    detector.FlushSilence();
                    short[] clip;
                    if(!queue.TryTake(out clip,100))continue;
                    if(!Active(epoch))break;
                    var step=new SpeechStep{Segment=StreamSegments.NewId(),Final=true,Epoch=epoch,Samples=clip};
                    string text;
                    try {text=r2==null?TrimRecognition(speech.Transcribe(clip,p.Source)):r2.Transcribe(step);}
                    catch(Exception){
                        if(sharing)SharedUnavailable(epoch);
                        else if(Active(epoch))Status("听写连接中断，请确认 LazyTyper 已开启本地听写");
                        return;
                    }
                    step.Samples=null;
                    if(!Active(epoch))break;
                    if(sharing && !CanShare(asr))return;
                    if(sharing && r2!=null && r2.Stalled){SharedUnavailable(epoch);return;}
                    if(text.Length==0)continue;
                    lexicon.Begin(StreamSegments.Now,false,PersonalLexicon.Current);
                    var last=new TranslationState();
                    string source=CaptionLanguages.PhraseSource(p.Source,null,text);
                    foreach(var phrase in new CaptionPhrases().Read(step,text,source,p.Mode!="sentence"))
                        RenderPhrase(phrase,translator,p,last,null,lexicon);
                }
            }finally{
                current=null;
                cancel.Cancel(); t.Join(1200);
            }
        }
        if(Active(epoch))Status("正在重新连接 Chrome 音频…");
    }
}
