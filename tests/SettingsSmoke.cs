using System;
using System.IO;
using System.Linq;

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
    static void Main(){
        string root=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"fixtures-"+Guid.NewGuid().ToString("N"));
        try{
            string a=Stub(Path.Combine(root,@"polish-qwen3-4b\qwen3-4b-q4_k_m.gguf"));
            string b=Stub(Path.Combine(root,@"polish-qwen35-4b\qwen3.5-4b-q4_k_m.gguf"));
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
