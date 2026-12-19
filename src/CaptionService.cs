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
        if(old.Mode==value.Mode && old.Source==value.Source && old.Target==value.Target && old.Filter==value.Filter)return;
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
    static string Translate(LocalQwen translator, string text, Preferences p){
        if(p.Target=="original" || p.Target==p.Source)return text;
        return SpeechCleanup.Result(translator.Translate(text,p.Source,p.Target,p.Filter),p.Target,p.Filter);
    }
    void SendCaption(string main,string source,Preferences p,SpeechStep step){
        if(!Active(step.Epoch))return;
        string second=p.Target=="original" || p.Target==p.Source || main==source?"":source;
        if(Present!=null)Present(main,second,step);else if(main.Length>0)update(main,second,true);
    }
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    int generation, refreshVersion;
    volatile bool paused;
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
    public void SetPaused(bool value){ paused=value;Interlocked.Increment(ref generation);wake.Set(); }
    bool Active(int epoch){return !exit.IsCancellationRequested && !paused && epoch==Volatile.Read(ref generation);}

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
    bool ModelsChanged(string asr,string revision){
        string nextId;
        var files=ModelSources.Resolve(out nextId);
        var model=Volatile.Read(ref requested);
        return asr!=nextId || revision!=(files==null?null:files.Revision) || (model!=null && !model.IsCurrent);
    }
    void Ready(){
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
                    int epoch=Volatile.Read(ref generation);
                    int refresh=Volatile.Read(ref refreshVersion);
                    bool force=refresh!=handledRefresh;
                    handledRefresh=refresh;
                    string asr;
                    var files=ModelSources.Resolve(out asr);
                    string key=files==null?null:files.Revision;
                    if(stream!=null && (force || loadedKey!=key)){
                        stream.Dispose();stream=null;loadedKey=null;
                    }
                    if(force || failedKey!=key)failedKey=null;
                    TranslationModel target=Volatile.Read(ref requested);
                    if(target!=null && !target.IsCurrent){
                        var replacement=TranslationModel.FromFile(target.PathName);
                        if(Interlocked.CompareExchange(ref requested,replacement,target)!=target)continue;
                        target=replacement;
                        if(target==null)selected(null,"翻译文件不可用，已切换为仅原文。请在“模型”中重新选择");
                    }
                    var config=options;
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
                        }
                        catch(Exception){
                            var fallback=previous!=null && previous.IsCurrent ? previous : null;
                            if(Interlocked.CompareExchange(ref requested,fallback,target)!=target)continue;
                            selected(fallback,"未能加载 "+target.Name+"，请检查文件、显存和引擎");
                            wake.WaitOne(2000);
                            continue;
                        }
                    }
                    if(!Active(epoch)){if(paused)wake.WaitOne(600);continue;}
                    try{
                        if(original)p.Target="original";
                        if(files!=null && key!=failedKey && stream==null){
                            try{
                                update("正在准备 R2T2 流式听写…","",false);
                                stream=new R2Decoder(files.Speech,files.Projector);
                                loadedKey=key;
                                stream.Update(new short[6400],false);
                                stream.Reset();
                                try{if(translator!=null)translator.Translate("Hello.");}
                                catch(Exception){LatencyProbe.Note("translation_warmup_error",null,0);}
                            }catch(Exception){
                                if(stream!=null)stream.Dispose();
                                stream=null;failedKey=key;
                                LatencyProbe.Note("load_error",null,0);
                                continue;
                            }
                        }
                        if(stream==null && (String.IsNullOrEmpty(asr) || (files!=null && files.Standalone) || !LazyRunning())){
                            Recognition="听写模型不可用";
                            Status(files==null ? "点击“模型”选择听写目录，需同时包含 R2T2 和 mmproj 两个 GGUF 文件"
                                               : "R2T2 加载失败。请在“模型”中重新选择听写目录或重新扫描");
                            continue;
                        }
                        Recognition=stream==null?"LazyTyper 分段听写":asr.ToUpperInvariant()+" 流式听写";
                        IntPtr hwnd;int pid=Chrome(out hwnd);
                        if(pid==0){Status("请打开 Chrome 并播放视频");continue;}
                        if(!Active(epoch))continue;
                        if(stream!=null){
                            try{ StreamSession(pid,epoch,stream,translator,files,p); }
                            catch(Exception){
                                failedKey=loadedKey;
                                stream.Dispose();stream=null;
                                LatencyProbe.Note("stream_error",null,0);
                            }
                        }else CaptureSession(pid,epoch,translator,failedKey,p,asr);
                    }
                    catch(Exception){ if(Active(epoch)) Status("未能连接 Chrome 音频，正在重试…"); }
                }
        }finally{if(stream!=null)stream.Dispose();if(translator!=null)translator.Dispose();}
    }
    void Status(string text){
        if(!paused && !exit.IsCancellationRequested)update(text,"",false);
        wake.WaitOne(1800);
    }
    // Ignore recognizer metadata occasionally echoed during quiet passages.
    internal static bool IsSpeech(string text){
        return !String.IsNullOrWhiteSpace(text) && text.Length<=550 &&
            Regex.IsMatch(text,@"[\p{L}\p{N}]") &&
            !Regex.IsMatch(text,@"(?:hot\s*words?\s*(?:list)?|热词(?:列表)?)\s*[:：]\s*[\[【]",RegexOptions.IgnoreCase);
    }
    void CaptureSession(int pid,int epoch,LocalQwen translator,string failedKey,Preferences p,string asr){
        using(var speech=new LazySpeech())
        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var queue=new BlockingCollection<short[]>(2)){
            var detector=new Utterances(samples=>{
                if(!Active(epoch))return;
                if(!queue.TryAdd(samples)){short[] old; queue.TryTake(out old);queue.TryAdd(samples);}
            });
            current=detector;
            var t=new Thread(new ThreadStart(delegate{
                try {ChromeAudio.Capture(pid,detector.Append,cancel.Token);}
                catch(Exception){}
            })){IsBackground=true,Name="Chrome playback"};
            t.SetApartmentState(ApartmentState.MTA); t.Start();
            try{
                Ready();
                var last=Stopwatch.StartNew();var watch=Stopwatch.StartNew();
                string previous=null;
                while(Active(epoch) && t.IsAlive){
                    if(watch.ElapsedMilliseconds>=1800){
                        watch.Restart();
                        if(ModelsChanged(asr,failedKey))return;
                    }
                    detector.FlushSilence();
                    short[] clip;
                    if(!queue.TryTake(out clip,100))continue;
                    if(!Active(epoch))break;
                    string english;
                    try {english=Regex.Replace(speech.Transcribe(clip,p.Source),@"\s+"," ").Trim();}
                    catch(Exception){
                        if(Active(epoch)) Status("听写连接中断，请确认 LazyTyper 已开启本地听写");
                        break;
                    }
                    if(!Active(epoch))break;
                    if(!IsSpeech(english))continue;
                    english=SpeechCleanup.Source(english,true,p.Source,p.Filter);
                    if(english.Length==0)continue;
                    if(english==previous && last.ElapsedMilliseconds<3700)continue;
                    string chinese;
                    try{chinese=Translate(translator,english,p);}
                    catch(Exception){ if(Active(epoch)) Status("本地翻译暂时不可用，正在重试…");continue;}
                    if(!Active(epoch))break;
                    if(String.IsNullOrWhiteSpace(chinese))continue;
                    chinese=Regex.Replace(chinese,@"\s+"," ").Trim();
                    if(chinese.Length>165)chinese=chinese.Substring(0,164)+"…";
                    SendCaption(chinese,english,p,new SpeechStep{Segment=StreamSegments.NewId(),Final=true,Epoch=epoch});
                    previous=english;last.Restart();
                }
            }finally{
                current=null;
                cancel.Cancel(); t.Join(1200);
            }
        }
        if(Active(epoch))Status("正在重新连接 Chrome 音频…");
    }
}
