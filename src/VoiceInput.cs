using System;
using System.Threading.Tasks;
using System.Windows.Forms;

// Lives on the WinForms thread and is independent of the Chrome session.
// Only the current take may update the indicator, history or input target.
internal sealed class VoiceInput : IDisposable
{
    readonly Preferences options;
    readonly VoiceKeys keys;
    readonly VoiceNotice notice;
    readonly VoiceWorker worker;
    readonly Timer clock=new Timer{Interval=25};
    readonly Func<bool> suspended;
    VoiceRecording active;
    VoiceOutput target;
    bool moved,recording,disposed;
    long hideAt;
    string previous;

    internal VoiceInput(Preferences p,float scale,Func<bool> suspended)
    {
        this.suspended=suspended;
        options=p.Copy();
        notice=new VoiceNotice(scale);
        keys=new VoiceKeys(options,Start);
        worker=new VoiceWorker(keys.Holding,options);
        clock.Tick+=delegate{Tick();};
        clock.Start();
        if(keys.Conflict!=null)Report(keys.Conflict);
    }
    internal bool Matches(Preferences p)
    {
        return options.VoiceDevice==p.VoiceDevice && options.AsrPath==p.AsrPath &&
            options.VoiceHotkey==p.VoiceHotkey && options.VoiceReplay==p.VoiceReplay &&
            options.VoiceMethod==p.VoiceMethod && options.VoiceKeepReady==p.VoiceKeepReady && keys.Conflict==null;
    }
    void Report(string message,bool error=true)
    {
        if(disposed)return;
        notice.Display(message,0,error);
        hideAt=StreamSegments.Now+(error?4200:950);
    }
    void Tick()
    {
        long now=StreamSegments.Now;
        if(hideAt!=0 && now>=hideAt){notice.Dismiss();hideAt=0;}
        keys.Poll(now,active!=null || suspended());
        if(active==null || active.Stop.IsCancellationRequested || target.Submitted)return;
        if(VoiceKeys.Escape || target.Password || suspended() || (recording && keys.OtherChord())){
            Cancel();
            return;
        }
        if(!moved && !target.SameFocus())moved=true;
        if(!recording)return;
        if(!keys.Holding())active.Release();
        if(active.Released){
            recording=false;
            notice.Display("正在本机识别  ·  Esc 取消");
        }else if(active.Count!=0){
            int seconds=active.Count/16000;
            notice.Display(String.Format("正在录音   {0}:{1:00}   ·   松开输入，Esc 取消",seconds/60,seconds%60),active.Peak);
        }
    }
    void Cancel()
    {
        if(active==null || active.Stop.IsCancellationRequested || target.Submitted)return;
        active.Cancel();
        keys.OnCancel(null);
        Report(target.Password?"密码框不支持语音输入":"已取消语音输入",target.Password);
    }
    static bool LegacyRunning()
    {
        bool running=false;
        using(var self=System.Diagnostics.Process.GetCurrentProcess())
        foreach(var process in System.Diagnostics.Process.GetProcessesByName("LazyTyper"))
        using(process){
            try{if(process.SessionId==self.SessionId)running=true;}
            catch(System.ComponentModel.Win32Exception){}
            catch(InvalidOperationException){}
        }
        return running;
    }
    async void Start(bool replay)
    {
        if(disposed || active!=null || suspended() || VoiceKeys.Escape)return;
        try{
            if((replay?options.VoiceReplay=="ctrl-alt-v":options.VoiceHotkey=="ctrl-win") && LegacyRunning()){
                Report("LazyTyper 正在运行，请先退出它或更换语音输入快捷键");
                return;
            }
            if(replay && String.IsNullOrEmpty(previous)){Report("还没有可重输的文字");return;}
            target=VoiceOutput.Capture();
            if(target==null){Report("请将光标放在可编辑的文本框内");return;}
            moved=false;
            hideAt=0;
            active=new VoiceRecording(options);
            keys.OnCancel(Cancel);
            recording=!replay;
            string text=previous;
            if(recording){
                notice.Display("正在打开麦克风  ·  Esc 取消");
                text=VoiceOutput.PlainText(await worker.Start(active));
                recording=false;
                active.Stop.ThrowIfCancellationRequested();
                if(text.Length==0){Report("没有识别到人声，请再试一次");return;}
            }
            if(!keys.Released(replay)){
                notice.Display("请松开快捷键  ·  Esc 取消");
                long until=StreamSegments.Now+5000;
                while(!keys.Released(replay) && StreamSegments.Now<until)
                    await Task.Delay(20,active.Stop);
            }
            active.Stop.ThrowIfCancellationRequested();
            bool paste=options.VoiceMethod=="paste" || (options.VoiceMethod=="auto" && target.IsWeChat);
            string error=moved?"焦点已变化":!keys.Released(replay)?"未松开快捷键":
                await target.TryTypeAsync(text,paste,active.Stop);
            if(active.Stop.IsCancellationRequested)return;
            if(target.Password){Report("密码框不支持语音输入");return;}
            if(keys.ReplayLabel!=null)previous=text;
            if(error==null)notice.Dismiss();
            else Report(error+(keys.ReplayLabel==null?"":"，可按 "+keys.ReplayLabel+" 重输"));
        }
        catch(OperationCanceledException){
            if(active!=null && !active.Stop.IsCancellationRequested)Report("已取消语音输入",false);
        }
        catch(InvalidOperationException e){
            if(active==null || !active.Stop.IsCancellationRequested)
                Report(System.Text.RegularExpressions.Regex.IsMatch(e.Message,@"[\u4e00-\u9fff]")?
                    e.Message:"无法完成语音输入，请检查麦克风和本地模型");
        }
        catch(Exception){Report("语音输入失败，请检查麦克风、模型和输入窗口");}
        finally{
            recording=false;
            if(!disposed)keys.OnCancel(null);
            if(active!=null){active.Dispose();active=null;}
            target=null;
        }
    }
    public void Dispose()
    {
        disposed=true;
        clock.Dispose();
        if(active!=null)active.Cancel();
        worker.Dispose();
        keys.Dispose();
        notice.Dispose();
        previous=null;
    }
}

sealed partial class Subtitles
{
    VoiceInput voice;
    bool voiceReady;

    void ConfigureVoice(bool rescan=false)
    {
        if(!voiceReady || exiting)return;
        if(voice!=null && (rescan || !preferences.VoiceEnabled || !voice.Matches(preferences))){
            voice.Dispose();
            voice=null;
        }
        if(voice==null && preferences.VoiceEnabled)
            voice=new VoiceInput(preferences,scale,()=>editor!=null || setup!=null || shortcuts.Visible ||
                (popup!=null && popup.Visible));
    }
}
