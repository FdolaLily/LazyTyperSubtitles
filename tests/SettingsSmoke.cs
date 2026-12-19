using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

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
    static bool NewDefaults(Preferences p) {
        return p.Mode=="balanced" && p.Filter=="normal" && p.HoldMs==0 &&
            p.Source=="en" && p.Target=="zh" && p.AlwaysOnTop && p.KeepLast;
    }
    static void CheckPreferences(string root,string model) {
        string dir=Path.Combine(root,"test-settings");
        string path=Path.Combine(dir,"settings.json");
        var json=new JavaScriptSerializer();
        var p=Preferences.Load(path);
        Check(NewDefaults(p) && p.Bilingual && p.ModelPath==null,"Defaults for missing settings");
        Check(p.Save(path) && File.Exists(path),"Create an isolated settings file");
        Check(p.NeedsTranslationSetup,"Offer a translator on first run");
        p.SpeechOnlySetup=true;
        Check(p.Save(path) && !Preferences.Load(path).NeedsTranslationSetup && Preferences.Load(path).Target=="zh",
            "ASR-only setup skips repeated prompts and retains target for future translation");

        string legacy=json.Serialize(new { Bilingual=false, ModelPath=model });
        File.WriteAllText(path,legacy);
        p=Preferences.Load(path);
        Check(NewDefaults(p) && !p.Bilingual && p.ModelPath==model && File.ReadAllText(path)==legacy,
            "Load legacy settings without rewriting the original");
        var copy=p.Copy();
        copy.Mode=" STREAM "; copy.Filter="Strong"; copy.HoldMs=8000;
        copy.Source="JA"; copy.Target="zh-hant"; copy.AlwaysOnTop=false; copy.KeepLast=false;
        copy.Bilingual=true; copy.ModelPath=null;
        Check(NewDefaults(p) && !p.Bilingual && p.ModelPath==model,"Independent settings copy");
        using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.None))
            Check(!copy.Save(path),"Report a locked settings file");
        Check(File.ReadAllText(path)==legacy && Directory.GetFiles(dir).Length==1,
            "A failed replacement preserves existing settings and removes temporary files");
        Check(copy.Save(path),"Replace existing settings");
        p=Preferences.Load(path);
        Check(p.Mode=="stream" && p.Filter=="strong" && p.HoldMs==8000 &&
            p.Source=="ja" && p.Target=="zh-Hant" && !p.AlwaysOnTop && !p.KeepLast &&
            p.Bilingual && p.ModelPath==null,"Round-trip settings and canonical language tags");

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
            AlwaysOnTop=1, KeepLast="no", Unknown=true }));
        p=Preferences.Load(path);
        Check(NewDefaults(p) && !p.Bilingual && p.ModelPath==model,
            "Discard malformed fields independently");
        p.Source=null; p.Target="en\ninvalid"; p.Mode=null; p.Filter="";
        Check(NewDefaults(p),"Reject invalid or missing choices");
        foreach(string text in new[]{"{","null","[]",""}) {
            File.WriteAllText(path,text);
            p=Preferences.Load(path);
            if(!NewDefaults(p) || !p.Bilingual || p.ModelPath!=null)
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
