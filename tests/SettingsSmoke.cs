using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Web.Script.Serialization;

public sealed partial class CaptionService
{
    // Exercise the real worker without a microphone, Chrome, or a model.
    // Use an unavailable explicit folder so model discovery never falls back.
    internal static void CheckIdle(string missing)
    {
        string saved=ModelSources.AsrFolder;
        ModelSources.AsrFolder=missing;
        var service=new CaptionService(null,delegate{},delegate{});
        try{
            long now=StreamSegments.Now;
            service.SetHidden(true);
            long deadline=service.sleepAt;
            if(deadline<now+60000 || deadline>StreamSegments.Now+60000 || !service.Current(0))
                throw new Exception("Incorrect grace period");
            service.SetPaused(true);
            service.SetHidden(false);
            if(service.sleepAt!=deadline || service.Current(0))throw new Exception("Pause reset inactivity");
            service.Configure(new Preferences{AutoSleep=false});
            if(service.sleepAt!=Int64.MaxValue)throw new Exception("Disabled sleep still scheduled");
            service.Configure(new Preferences());
            service.SetPaused(false);
            if(service.sleepAt!=Int64.MaxValue)throw new Exception("Resume did not cancel sleep");
            service.SetHidden(true);
            Interlocked.Exchange(ref service.sleepAt,StreamSegments.Now);
            service.Start();
            if(!SpinWait.SpinUntil(()=>service.Sleeping,3000))throw new Exception("Hidden service did not sleep");
            service.SetPaused(true);
            service.SetHidden(false);
            service.RefreshModels();
            if(SpinWait.SpinUntil(()=>!service.Sleeping,80))throw new Exception("Manual pause lost on restore");
            service.SetPaused(false);
            if(!SpinWait.SpinUntil(()=>!service.Sleeping,3000))throw new Exception("Start did not wake");
            service.SetHidden(true);
            Interlocked.Exchange(ref service.sleepAt,StreamSegments.Now);
            service.wake.Set();
            if(!SpinWait.SpinUntil(()=>service.Sleeping,3000))throw new Exception("Second sleep failed");
            service.SetHidden(false);
            if(!SpinWait.SpinUntil(()=>!service.Sleeping,3000))throw new Exception("Show did not wake");
            Console.WriteLine("OK  Background sleep, pause, rescan and automatic wake");
        }
        finally{
            service.Stop();
            ModelSources.AsrFolder=saved;
        }
    }
}

class SettingsSmoke
{
    static void Check(bool pass,string name) {
        if(!pass) throw new InvalidOperationException(name);
        Console.WriteLine("OK  "+name);
    }
    static string Stub(string path){
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using(var s=File.Create(path)){
            byte[] magic={71,71,85,70};
            s.Write(magic,0,4);s.SetLength(2048);
        }
        return path;
    }
    static bool Defaults(Preferences p,string source="en") {
        return p.Mode=="balanced" && p.Filter=="normal" && p.HoldMs==0 &&
            p.Source==source && p.Target=="zh" && p.AlwaysOnTop && p.KeepLast && !p.CloseToTray &&
            p.AutoSleep && p.AutoHideBackground && !p.ShareAsr;
    }
    static void CheckBackground(string root) {
        string path=Path.Combine(root,"background.json");
        var json=new JavaScriptSerializer();
        string legacy=json.Serialize(new { BackgroundTransparency=67 });
        File.WriteAllText(path,legacy);
        var original=Preferences.Load(path);
        Check(original.AutoHideBackground && original.BackgroundTransparency==67 && File.ReadAllText(path)==legacy,
            "Enable auto-hide on upgrade without changing the saved transparency or file");
        var edit=original.Copy();
        edit.AutoHideBackground=false;
        Check(original.AutoHideBackground && edit.BackgroundTransparency==67 && File.ReadAllText(path)==legacy,
            "Editing background visibility on a copy leaves live settings unchanged");
        Check(edit.Save(path),"Save disabled background auto-hide");
        var saved=Preferences.Load(path);
        Check(!saved.AutoHideBackground && saved.BackgroundTransparency==67,"Restore fixed background transparency");
        saved.AutoHideBackground=true;
        Check(saved.Save(path) && Preferences.Load(path).AutoHideBackground,"Re-enable background auto-hide");
        foreach(object invalid in new object[]{"false",0,null,new[]{false}}){
            File.WriteAllText(path,json.Serialize(new { AutoHideBackground=invalid, BackgroundTransparency=0 }));
            var p=Preferences.Load(path);
            Check(p.AutoHideBackground && p.BackgroundTransparency==0,"Ignore malformed auto-hide, preserve zero transparency");
        }
        File.WriteAllText(path,json.Serialize(new { AutoHideBackground=false, BackgroundTransparency="bad" }));
        var partial=Preferences.Load(path);
        Check(!partial.AutoHideBackground && partial.BackgroundTransparency==4,"Malformed transparency preserves disabled auto-hide");
    }
    static void CheckAsrSharing(string root) {
        string path=Path.Combine(root,"share-settings.json");
        var json=new JavaScriptSerializer();
        var fresh=Preferences.Load(path);
        Check(Defaults(new Preferences(),"auto") && Defaults(fresh,"auto"),
            "Automatic language and no ASR sharing for a new profile");
        File.WriteAllText(path,json.Serialize(new { Source="ja" }));
        var old=Preferences.Load(path);
        Check(!old.ShareAsr && old.Source=="ja","A legacy language choice does not enable ASR sharing");
        var copy=old.Copy();
        copy.ShareAsr=true;
        Check(!old.ShareAsr && copy.Save(path),"Enable ASR sharing only on the edited copy");
        var saved=Preferences.Load(path);
        Check(saved.ShareAsr && saved.Source=="ja","Round-trip explicit ASR sharing");
        saved.ShareAsr=false;
        Check(saved.Save(path) && !Preferences.Load(path).ShareAsr,"Disable previously enabled ASR sharing");
        foreach(object invalid in new object[]{"true",1,null,new[]{true}}){
            File.WriteAllText(path,json.Serialize(new { ShareAsr=invalid, Source="auto", KeepLast=false }));
            var p=Preferences.Load(path);
            Check(!p.ShareAsr && p.Source=="auto" && !p.KeepLast,"Ignore malformed ASR sharing without losing other fields");
        }
        File.WriteAllText(path,json.Serialize(new { ShareAsr=true, Source=2 }));
        var partial=Preferences.Load(path);
        Check(partial.ShareAsr && partial.Source=="en","Invalid legacy source falls back to English independently");
    }
    static void CheckLogin(string root) {
        const string exe=@"D:\我的工具\字幕 测试\LazyTyper中文字幕.exe";
        string command=LoginStartup.Command(exe);
        Check(command=="\""+exe+"\" --startup" && LoginStartup.IsLogin(new[]{"--startup"}) &&
            !LoginStartup.IsLogin(new string[0]) && !LoginStartup.IsLogin(new[]{"--measure","10","log.csv"}),
            "Only the explicit login argument requests silent tray startup");
        Check(LoginStartup.Matches(command,exe.ToUpperInvariant()) && !LoginStartup.Matches(null,exe) &&
            !LoginStartup.Matches(command+" extra",exe),"Quoted startup path and exact argument");
        string old=LoginStartup.Command(@"D:\旧版\LazyTyper中文字幕.exe");
        Check(!LoginStartup.Matches(old,exe) && LoginStartup.CanReplace(old,exe) &&
            LoginStartup.CanReplace(null,exe) && !LoginStartup.CanReplace(1,exe) &&
            !LoginStartup.CanReplace(LoginStartup.Command(@"C:\Elsewhere\Other.exe"),exe) &&
            !LoginStartup.CanReplace(command+" extra",exe),"Only retarget a recognized prior copy");
        string cfg=Path.Combine(root,"login.json");
        foreach(var flag in new object[]{true,"yes",null}){
            File.WriteAllText(cfg,new JavaScriptSerializer().Serialize(new { StartAtLogin=flag, KeepLast=false }));
            var p=Preferences.Load(cfg);
            Check(!p.KeepLast && p.Save(cfg) && !File.ReadAllText(cfg).Contains("StartAtLogin"),
                "Portable settings cannot enable Windows startup");
        }
    }
    static void CheckPreferences(string root,string model) {
        string dir=Path.Combine(root,"test-settings");
        string path=Path.Combine(dir,"settings.json");
        var json=new JavaScriptSerializer();
        var p=Preferences.Load(path);
        Check(Defaults(p,"auto") && p.Bilingual && p.ModelPath==null,"Defaults for missing settings directory");
        Check(p.Save(path) && File.Exists(path),"Create an isolated settings file");
        Check(p.NeedsTranslationSetup,"Offer a translator on first run");
        p.SpeechOnlySetup=true;
        Check(p.Save(path) && !Preferences.Load(path).NeedsTranslationSetup && Preferences.Load(path).Target=="zh",
            "ASR-only setup skips repeated prompts and retains target for future translation");

        string legacy=json.Serialize(new { Bilingual=false, ModelPath=model });
        File.WriteAllText(path,legacy);
        p=Preferences.Load(path);
        Check(Defaults(p) && !p.Bilingual && p.ModelPath==model && File.ReadAllText(path)==legacy,
            "Load legacy settings without rewriting the original");
        var copy=p.Copy();
        copy.Mode=" STREAM "; copy.Filter="Strong"; copy.HoldMs=8000;
        copy.Source="JA"; copy.Target="zh-hant"; copy.AlwaysOnTop=false; copy.KeepLast=false;
        copy.Bilingual=true; copy.ModelPath=null; copy.CloseToTray=true; copy.AutoSleep=false;
        Check(Defaults(p) && !p.Bilingual && p.ModelPath==model,"Independent settings copy");
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(!copy.Save(path),"Report a locked settings file");
        Check(File.ReadAllText(path)==legacy && Directory.GetFiles(dir).Length==1,
            "A failed replacement preserves existing settings and removes temporary files");
        Check(copy.Save(path),"Replace existing settings");
        p=Preferences.Load(path);
        Check(p.Mode=="stream" && p.Filter=="strong" && p.HoldMs==8000 &&
            p.Source=="ja" && p.Target=="zh-Hant" && !p.AlwaysOnTop && !p.KeepLast &&
            p.Bilingual && p.ModelPath==null,"Round-trip settings and canonical language tags");
        Check(p.CloseToTray && !p.AutoSleep,"Round-trip close action and automatic sleep");

        p.Mode="sentence"; p.Filter="off"; p.Source="auto"; p.Target="original"; p.HoldMs=100;
        Check(p.Save(path),"Persist source detection and original captions");
        p=Preferences.Load(path);
        Check(p.Mode=="sentence" && p.Filter=="off" && p.HoldMs==100 &&
            p.Source=="auto" && p.Target=="original","Read special language choices");
        p.Filter="light"; p.Source="zh_HANT_tw"; p.Target="es-419";
        Check(p.Filter=="light" && p.Source=="zh-Hant-TW" && p.Target=="es-419",
            "Accept script and region subtags");
        foreach(int n in new[]{-1,0,99,8001,Int32.MaxValue}) {
            p.HoldMs=n;
            if(p.HoldMs!=0) throw new InvalidOperationException("Invalid hold duration");
        }
        Check(p.HoldMs==0,"Use automatic timing outside the duration bounds");

        File.WriteAllText(path,json.Serialize(new { Bilingual=false, ModelPath=model, Mode="bad",
            Filter=new[]{1}, HoldMs="wrong", Source="original", Target="auto",
            AlwaysOnTop=1, KeepLast="no", CloseToTray="true", AutoSleep=0, Unknown=true }));
        p=Preferences.Load(path);
        Check(Defaults(p) && !p.Bilingual && p.ModelPath==model,
            "Discard malformed fields independently");
        File.WriteAllText(path,json.Serialize(new { CloseToTray=true, AutoSleep="false" }));
        var partial=Preferences.Load(path);
        Check(partial.CloseToTray && partial.AutoSleep,"Keep a valid close action with malformed automatic sleep");
        p.Source=null; p.Target="en\ninvalid"; p.Mode=null; p.Filter="";
        Check(Defaults(p),"Reject invalid or missing choices");
        foreach(string text in new[]{"{","null","[]",""}) {
            File.WriteAllText(path,text);
            p=Preferences.Load(path);
            if(!Defaults(p) || !p.Bilingual || p.ModelPath!=null)
                throw new InvalidOperationException("Invalid config fallback");
        }
        Check(Directory.GetFiles(dir).Length==1,"Recover from damaged settings without temp files");
    }
    static void Main(){
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixtures-"+Guid.NewGuid().ToString("N"));
        try{
            string a=Stub(Path.Combine(root,@"polish-qwen3-4b\qwen3-4b-q4_k_m.gguf"));
            string b=Stub(Path.Combine(root,@"polish-qwen35-4b\qwen3.5-4b-q4_k_m.gguf"));
            CheckPreferences(root,b);
            CheckBackground(root);
            CheckLogin(root);
            CheckAsrSharing(root);
            CaptionService.CheckIdle(Path.Combine(root,"missing-asr"));
            Stub(Path.Combine(root,@"polish-qwen35-4b\mmproj-Qwen3.5-4B.gguf"));
            Stub(Path.Combine(root,@"qwen3-asr-1.7b\qwen3_asr_llm.q5_k.gguf"));
            Stub(Path.Combine(root,@"polish-qwen35-9b\qwen3.5-9b-q4_k_m.part"));
            var list=TranslationModel.Installed(root,a,b,null);
            Check(list.Count==2,"Exclude incomplete, ASR, projector and duplicate files");
            Check(list.First().Name=="Qwen3.5-4B","Preferred Qwen3.5-4B");
            Check(TranslationModel.Preferred(a).PathName==a,"Honor an explicit valid preference");
            File.Delete(a);
            Check(TranslationModel.Installed(root,a).Single().PathName==b,"Remove obsolete model after refresh");
            Check(!CaptionService.IsSpeech("Hot words list: [example]"),"Filter recognizer metadata");
            Check(CaptionService.IsSpeech("Which hot words do you use?"),"Preserve normal speech");
        }finally{Directory.Delete(root,true);}
    }
}
