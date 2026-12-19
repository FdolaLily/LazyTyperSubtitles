using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

internal static class VoiceSmoke
{
    static void Require(bool condition,string detail)
    {
        if(!condition)throw new InvalidOperationException(detail);
    }
    static void CheckSettings()
    {
        string path=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"voice-"+Guid.NewGuid().ToString("N")+".json");
        try{
            var fresh=Preferences.Load(path);
            Require(!fresh.VoiceEnabled && !fresh.VoiceKeepReady && fresh.VoiceDevice=="" && fresh.VoiceHotkey=="ctrl-win" &&
                fresh.VoiceReplay=="ctrl-alt-v" && fresh.VoiceMethod=="auto","Unexpected voice defaults");
            File.WriteAllText(path,"{\"ShareAsr\":true,\"Source\":\"ja\"}");
            var old=Preferences.Load(path);
            var edit=old.Copy();
            edit.VoiceEnabled=edit.VoiceKeepReady=true;edit.VoiceDevice="测试输入 1";
            edit.VoiceHotkey="ctrl-alt-space";edit.VoiceReplay="ctrl-shift-f9";edit.VoiceMethod="paste";
            Require(!old.VoiceEnabled && old.VoiceDevice=="" && edit.Save(path),"Opt-in must be explicit");
            var saved=Preferences.Load(path);
            Require(saved.VoiceEnabled && saved.VoiceKeepReady && saved.VoiceDevice==edit.VoiceDevice && saved.VoiceMethod=="paste" &&
                saved.VoiceHotkey==edit.VoiceHotkey && saved.VoiceReplay==edit.VoiceReplay && saved.ShareAsr &&
                saved.Source=="ja","Voice settings round trip");
            File.WriteAllText(path,new JavaScriptSerializer().Serialize(new {
                VoiceEnabled="true",VoiceMethod="?",VoiceDevice="bad\nname",VoiceHotkey=1,
                VoiceReplay=new string[0],KeepLast=false}));
            saved=Preferences.Load(path);
            Require(!saved.VoiceEnabled && saved.VoiceMethod=="auto" && saved.VoiceHotkey=="ctrl-win" &&
                saved.VoiceReplay=="ctrl-alt-v" && saved.VoiceDevice=="" && !saved.KeepLast,"Invalid settings");
            Console.WriteLine("OK  Voice input opt-in, migration and independent settings");
        }finally{if(File.Exists(path))File.Delete(path);}
    }
    static void CheckKeys()
    {
        long since=-1;
        bool latch=false;
        Func<long,bool,bool,bool> press=(now,held,blocked)=>VoiceKeys.Trigger(ref since,ref latch,held,blocked,now);
        Require(!press(0,true,false) && !press(40,false,false),"Short accidental chord");
        Require(!press(100,true,false) && !press(150,true,true) && !press(300,true,false),"Overlapping system key");
        Require(!press(350,false,false) && !press(400,true,false) && press(510,true,false) &&
            !press(520,true,false) && !press(3000,true,false),"At most one capture per press");
        Require(!press(3100,false,false) && !press(3200,true,true) && !press(3400,true,false),
            "Held while busy must not arm after completion");
        Console.WriteLine("OK  Short taps, modifier combinations, repeat and busy guard");
    }
    static void CheckRecording()
    {
        var prefs=new Preferences{VoiceDevice="测试设备"};
        var pcm=new short[]{0,-32768,12,42};
        MicrophoneAudio.Capture("missing",block=>{throw new Exception();},new CancellationToken(true));
        using(var take=new VoiceRecording(prefs)){
            bool skipped=false;
            try{
                take.Begin((name,accept,stop)=>{throw new Exception();},()=>false);
            }catch(OperationCanceledException){skipped=true;}
            Require(skipped,"Stale press must not open the device");
        }
        using(var take=new VoiceRecording(prefs))
        using(var arrived=new ManualResetEventSlim()){
            take.Begin(
                (name,accept,stop)=>{
                    Require(name==prefs.VoiceDevice,"Wrong microphone");
                    accept(pcm);arrived.Set();
                    Require(stop.WaitHandle.WaitOne(3000),"Microphone not released");
                    accept(pcm);
                },()=>true);
            var result=take.Finish(
                p=>{Require(arrived.Wait(2000),"Audio must start during model load");take.Release();},
                (p,a,t)=>{Require(take.Released && !t.IsCancellationRequested && a.SequenceEqual(pcm),"Release lost PCM");return "完成";});
            Require(result=="完成" && take.Peak==32768 && take.Count==pcm.Length,"Capture and meter");
        }
        using(var take=new VoiceRecording(prefs)){
            bool vetoed=false;
            try{
                take.Begin((name,accept,stop)=>{
                    accept(pcm);take.Release();
                },()=>true);
                take.Finish(p=>{},(p,a,t)=>{take.Cancel();return "过期";});
            }catch(OperationCanceledException){vetoed=true;}
            Require(vetoed,"Cancelled result must not be published");
        }
        using(var take=new VoiceRecording(prefs)){
            take.Accept(new short[16000*VoiceRecording.LimitSeconds+100]);
            Require(take.Released && take.Count==16000*VoiceRecording.LimitSeconds,"Recording time limit");
        }
        Console.WriteLine("OK  Capture during startup, key release, cancellation and recording limit");
    }
    [STAThread] static void Main()
    {
        CheckSettings();
        CheckKeys();
        CheckRecording();
        VoiceOutputSmoke.Check();
    }
}
