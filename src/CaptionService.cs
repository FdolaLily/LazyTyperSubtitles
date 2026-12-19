using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO;
using System.Text.RegularExpressions;
using System.Threading;

public sealed partial class CaptionService {
    readonly Action<string,string,bool> update;
    readonly CancellationTokenSource exit = new CancellationTokenSource();
    readonly Action<TranslationModel,string> selected;
    volatile TranslationModel requested;
    readonly AutoResetEvent wake = new AutoResetEvent(false);
    int generation;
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
        requested=next;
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
    void Run(){
        LocalQwen translator=null;
        R2Decoder stream=null;
        string loadedId=null, failedId=null;
        Recognition="本地听写";
        TranslationModel loaded=null;
        try{
            using(var speech=new LazySpeech()){
                while(!exit.IsCancellationRequested){
                    int epoch=Volatile.Read(ref generation);
                    TranslationModel target=requested;
                    if(target==null){
                        Status("点击左侧“模型”，选择本地 Qwen 翻译模型");
                        continue;
                    }
                    if(translator==null || !target.SameAs(loaded)){
                        if(!paused)update("正在加载 "+target.Name+"…","",false);
                        // Release VRAM before opening the next model. On failure restore
                        // the previous file rather than leaving a broken choice saved.
                        var previous=loaded;
                        if(translator!=null){translator.Dispose();translator=null;}
                        loaded=null;
                        try{
                            translator=new LocalQwen(target.PathName);
                            loaded=target;
                            if(target.SameAs(requested)) selected(loaded,null);
                        }
                        catch(Exception){
                            if(!target.SameAs(requested))continue;
                            requested=previous!=null && File.Exists(previous.PathName) ? previous : null;
                            selected(requested,"未能加载 "+target.Name+"，请检查文件、显存和引擎");
                            wake.WaitOne(2000);
                            continue;
                        }
                    }
                    if(!Active(epoch)){if(paused)wake.WaitOne(600);continue;}
                    try{
                        R2Files files=R2Files.Find();
                        if(stream!=null && (files==null || loadedId!=files.Id)){
                            stream.Dispose();stream=null;loadedId=null;
                        }
                        if(files==null)failedId=null;
                        if(files!=null && files.Id!=failedId){
                            if(stream==null){
                                try{
                                    update("正在准备 R2T2 流式听写…","",false);
                                    stream=new R2Decoder(files.Speech,files.Projector);
                                    loadedId=files.Id;
                                    stream.Update(new short[6400],false);
                                    stream.Reset();
                                    try{translator.Translate("Hello.");}
                                    catch(Exception){LatencyProbe.Note("translation_warmup_error",null,0);}
                                }catch(Exception){
                                    if(stream!=null)stream.Dispose();
                                    stream=null;failedId=files.Id;
                                    LatencyProbe.Note("load_error",null,0);
                                    Status("R2T2 初始化失败，已改用分段听写");
                                    continue;
                                }
                            }
                        }
                        Recognition=stream==null?"LazyTyper 分段听写":loadedId.ToUpperInvariant()+" 流式听写";
                        if(stream==null && !LazyRunning()){Status("请先打开 LazyTyper，并选用本地听写模型");continue;}
                        IntPtr hwnd;int pid=Chrome(out hwnd);
                        if(pid==0){Status("请打开 Chrome 并播放英文视频");continue;}
                        if(!Active(epoch))continue;
                        if(stream!=null){
                            try{ StreamSession(pid,epoch,stream,translator,loadedId); }
                            catch(Exception){
                                failedId=loadedId;
                                stream.Dispose();stream=null;
                                LatencyProbe.Note("stream_error",null,0);
                                Status("流式识别中断，已改用分段听写");
                            }
                        }else CaptureSession(pid,epoch,speech,translator,failedId);
                    }
                    catch(Exception){ if(Active(epoch)) Status("未能连接 Chrome 音频，正在重试…"); }
                }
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
            Regex.IsMatch(text,"[a-zA-Z]") &&
            !Regex.IsMatch(text,@"(?:hot\s*words?\s*(?:list)?|热词(?:列表)?)\s*[:：]\s*[\[【]",RegexOptions.IgnoreCase);
    }
    void CaptureSession(int pid,int epoch,LazySpeech speech,LocalQwen translator,string failedId){
        using(var cancel=CancellationTokenSource.CreateLinkedTokenSource(exit.Token))
        using(var queue=new BlockingCollection<short[]>(2)){
            var detector=new Utterances(pcm=>{
                if(!Active(epoch))return;
                if(!queue.TryAdd(pcm)){short[] old; queue.TryTake(out old);queue.TryAdd(pcm);}
            });
            current=detector;
            var t=new Thread(new ThreadStart(delegate{
                try {ChromeAudio.Capture(pid,detector.Append,cancel.Token);}
                catch(Exception){}
            })){IsBackground=true,Name="Chrome playback"};
            t.SetApartmentState(ApartmentState.MTA); t.Start();
            try{
                update("正在听取 Chrome 播放的英语…","",false);
                var last=Stopwatch.StartNew();var watch=Stopwatch.StartNew();
                string previous=null;
                bool idle=false;
                while(Active(epoch) && t.IsAlive){
                    if(watch.ElapsedMilliseconds>=1800){
                        watch.Restart(); var change=R2Files.Find();
                        if(change!=null && change.Id!=failedId)return;
                    }
                    detector.FlushSilence();
                    short[] clip;
                    if(last.ElapsedMilliseconds>10500 && !idle){
                        idle=true; previous=null;update("等待 Chrome 播放语音…","",false);
                    }
                    if(!queue.TryTake(out clip,100))continue;
                    if(!Active(epoch))break;
                    string english;
                    try {english=Regex.Replace(speech.Transcribe(clip),@"\s+"," ").Trim();}
                    catch(Exception){
                        if(Active(epoch)) Status("听写连接中断，请确认 LazyTyper 已开启本地听写");
                        break;
                    }
                    if(!Active(epoch))break;
                    if(!IsSpeech(english))continue;
                    english=SpeechCleanup.English(english,true);
                    if(english.Length==0)continue;
                    if(english==previous && last.ElapsedMilliseconds<3700)continue;
                    string chinese;
                    try{chinese=SpeechCleanup.Chinese(translator.Translate(english));}
                    catch(Exception){ if(Active(epoch)) Status("本地翻译暂时不可用，正在重试…");continue;}
                    if(!Active(epoch))break;
                    if(String.IsNullOrWhiteSpace(chinese))continue;
                    chinese=Regex.Replace(chinese,@"\s+"," ").Trim();
                    if(chinese.Length>165)chinese=chinese.Substring(0,164)+"…";
                    update(chinese,english,true);
                    previous=english;last.Restart();idle=false;
                }
            }finally{
                current=null;
                cancel.Cancel(); t.Join(1200);
            }
        }
        if(Active(epoch))Status("正在重新连接 Chrome 音频…");
    }
}
