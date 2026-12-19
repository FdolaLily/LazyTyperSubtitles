using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

// Releasing the chord stops capture and permits recognition. Cancellation
// stops both and also vetoes an already queued result on the UI thread.
internal sealed class VoiceRecording : IDisposable
{
    internal const int LimitSeconds=90;
    const int Limit=LimitSeconds*16000;
    readonly CancellationTokenSource release=new CancellationTokenSource();
    readonly CancellationTokenSource abort=new CancellationTokenSource();
    readonly List<short> samples=new List<short>();
    Task audio;
    internal readonly Preferences Options;
    internal readonly TaskCompletionSource<string> Result=new TaskCompletionSource<string>();
    internal volatile int Peak,Count;
    internal CancellationToken Stop {get{return abort.Token;}}
    internal bool Released {get{return release.IsCancellationRequested;}}
    internal VoiceRecording(Preferences options){Options=options;}
    internal void Release(){release.Cancel();}
    internal void Cancel(){abort.Cancel();Release();}

    internal void Accept(short[] pcm)
    {
        if(Released)return;
        int peak=0;
        foreach(short x in pcm){
            peak=Math.Max(peak,Math.Abs((int)x));
            samples.Add(x);
            if(samples.Count==Limit){Release();break;}
        }
        Count=samples.Count;
        Peak=Math.Max(peak,Peak*9/10);
    }

    internal void Begin(Action<string,Action<short[]>,CancellationToken> capture,Func<bool> held)
    {
        Stop.ThrowIfCancellationRequested();
        if(Released || !held())throw new OperationCanceledException();
        release.CancelAfter(LimitSeconds*1000);
        // The first press can require loading several GB. Start recording
        // immediately on another MTA thread and release the device on key-up
        // even while the model is loading or the WinForms queue is busy.
        audio=Task.Factory.StartNew(delegate{
            if(Released || !held())throw new OperationCanceledException();
            capture(Options.VoiceDevice,block=>{
                if(!held()){Release();return;}
                Accept(block);
            },release.Token);
        },CancellationToken.None,TaskCreationOptions.LongRunning,TaskScheduler.Default);
    }
    internal string Finish(Action<Preferences> prepare,Func<Preferences,short[],CancellationToken,string> recognize)
    {
        try{
            Stop.ThrowIfCancellationRequested();
            prepare(Options);
        }
        catch{
            Release();
            try{audio.GetAwaiter().GetResult();}catch(Exception){}
            throw;
        }
        audio.GetAwaiter().GetResult();
        Stop.ThrowIfCancellationRequested();
        if(Count==0)throw new InvalidOperationException("未收到麦克风声音，请按住快捷键，等开始录音后再说话");
        var text=recognize(Options,samples.ToArray(),Stop);
        Stop.ThrowIfCancellationRequested();
        return text;
    }
    public void Dispose(){samples.Clear();release.Dispose();abort.Dispose();}
}

// One worker owns native model creation, decode and idle disposal. The UI
// permits one outstanding recording, never a backlog of delayed keystrokes.
internal sealed class VoiceWorker : IDisposable
{
    readonly BlockingCollection<VoiceRecording> jobs=new BlockingCollection<VoiceRecording>();
    readonly Func<bool> held;
    readonly Preferences options;
    internal VoiceWorker(Func<bool> held,Preferences options)
    {
        this.held=held;
        this.options=options;
        var worker=new Thread(Run){Name="Local dictation",IsBackground=true};
        worker.SetApartmentState(ApartmentState.MTA);
        worker.Start();
    }
    internal Task<string> Start(VoiceRecording item)
    {
        item.Begin(MicrophoneAudio.Capture,held);
        jobs.Add(item);
        return item.Result.Task;
    }
    void Run()
    {
        using(jobs)
        using(var model=new VoiceRecognizer()){
            if(options.VoiceKeepReady){
                // Preload only the model. A missing file can be imported later,
                // and the next actual request retries and reports any error.
                try{model.Prepare(options);}
                catch(InvalidOperationException){}
            }
            int timeout=Timeout.Infinite;
            while(!jobs.IsCompleted){
                VoiceRecording item;
                if(!jobs.TryTake(out item,timeout)){
                    model.Dispose();
                    timeout=Timeout.Infinite;
                    continue;
                }
                try{item.Result.TrySetResult(item.Finish(model.Prepare,model.Recognize));}
                catch(OperationCanceledException){item.Result.TrySetCanceled();}
                catch(Exception e){item.Result.TrySetException(e);}
                timeout=options.VoiceKeepReady?Timeout.Infinite:60000;
            }
        }
    }
    public void Dispose(){jobs.CompleteAdding();}
}
