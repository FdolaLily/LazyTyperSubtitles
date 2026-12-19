using System;
using System.IO;
using System.Linq;

// Header-only fixtures. Never open a native model, read a user's settings or
// start the audio service in this test.
internal static class ModelSourcesSmoke
{
    static void Check(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("OK  "+label);
    }
    static string Stub(string folder,string file)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,file);
        File.WriteAllText(path,"GGUF"+new string(' ',2048));
        return path;
    }
    static void Pair(string folder,string quant)
    {
        Stub(folder,"Confucius4-R2T2-"+quant+".gguf");
        Stub(folder,"mmproj-Confucius4-R2T2-Q8_0.gguf");
    }
    static void Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"caption-models-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string adjacent=Path.Combine(root,"models","asr");
            string manual=Path.Combine(root,"manual");
            string profile=Path.Combine(root,"compat");
            string legacy=Path.Combine(profile,"local-models");
            string text=Path.Combine(root,"models","translation");
            string id;
            R2Files found;
            Check(!ModelSources.TryFolder(null,out found) && !ModelSources.TryFolder("relative",out found)
                && !ModelSources.TryFolder(@"\\example\share",out found),"Reject non-local or relative folders");
            Check(ModelSources.Resolve("",adjacent,legacy,out id)==null && id=="","No models or profile required");
            Stub(adjacent,"Confucius4-R2T2-Q4_K_M.gguf");
            Check(!ModelSources.TryFolder(adjacent,out found),"Missing projector");
            string invalid=Stub(adjacent,"mmproj-Confucius4-R2T2-Q8_0.gguf");
            File.WriteAllText(invalid,new string('x',2048));
            Check(!ModelSources.TryFolder(adjacent,out found),"Reject invalid GGUF header");
            File.WriteAllText(invalid,"GGUF");
            Check(!ModelSources.TryFolder(adjacent,out found),"Reject truncated GGUF");
            Pair(adjacent,"Q4_K_M");
            found=ModelSources.Resolve("",adjacent,legacy,out id);
            Check(found!=null && found.Standalone && id=="r2t2-q4","Portable Q4 with Q8 projector without LazyTyper");

            Pair(Path.Combine(legacy,"r2t2-q8"),"Q8_0");
            File.WriteAllText(Path.Combine(profile,"current_provider.txt"),"local");
            File.WriteAllText(Path.Combine(profile,"api_provider.txt"),"local");
            File.WriteAllText(Path.Combine(profile,"local_model.txt"),"r2t2-q8");
            Check(ModelSources.MatchesLocalAsr("r2t2-q8",legacy,true) &&
                !ModelSources.MatchesLocalAsr("r2t2-q4",legacy,true) &&
                !ModelSources.MatchesLocalAsr("r2t2-q8",legacy,false) &&
                !ModelSources.MatchesLocalAsr("r2t2-q8",null,true),
                "Only a running local host with the same model can share recognition");
            File.WriteAllText(Path.Combine(profile,"api_provider.txt"),"cloud");
            Check(!ModelSources.MatchesLocalAsr("r2t2-q8",legacy,true),"Do not share when the API provider is remote");
            File.WriteAllText(Path.Combine(profile,"api_provider.txt"),"local");
            File.WriteAllText(Path.Combine(profile,"local_model.txt"),"../foreign");
            Check(ModelSources.LazyAsrId(legacy)=="","Reject an invalid model ID");
            File.WriteAllText(Path.Combine(profile,"local_model.txt"),"r2t2-q8");
            Check(ModelSources.Resolve("",adjacent,legacy,out id).Standalone && id=="r2t2-q4",
                "Portable directory precedes the optional profile");
            Pair(manual,"Q4_K_M");
            ModelSources.AsrFolder=manual;
            var chosen=R2Files.Find();
            Check(chosen!=null && chosen.Id==found.Id && chosen.Revision!=found.Revision &&
                Path.GetDirectoryName(chosen.Speech)==manual && ModelSources.Standalone &&
                CaptionLanguages.CurrentAsrId()=="r2t2-q4","Manual switch with the same model ID");
            File.SetLastWriteTimeUtc(chosen.Projector,File.GetLastWriteTimeUtc(chosen.Projector).AddMinutes(-5));
            Check(chosen.Revision!=R2Files.Find().Revision,"Detect a replaced projector in the same directory");
            File.Delete(chosen.Speech);
            Check(R2Files.Find()==null && CaptionLanguages.CurrentAsrId()=="" && !ModelSources.Standalone,
                "Do not silently redirect an unavailable manual choice");

            found=ModelSources.Resolve("",manual,legacy,out id);
            Check(found!=null && !found.Standalone && id=="r2t2-q8","Optional LazyTyper compatibility");
            File.WriteAllText(Path.Combine(profile,"local_model.txt"),"sensevoice");
            Check(ModelSources.Resolve("",manual,legacy,out id)==null && id=="sensevoice",
                "Keep locally configured segmented transcription");
            File.WriteAllText(Path.Combine(profile,"current_provider.txt"),"cloud");
            Check(ModelSources.Resolve("",manual,legacy,out id)==null && id=="","No cloud fallback");

            var local=Stub(text,"qwen3-4b-q4_k_m.gguf");
            var compatibility=Stub(Path.Combine(legacy,"polish-qwen35-4b"),"qwen3.5-4b-q4_k_m.gguf");
            var explicitFile=Stub(manual,"qwen2.5-3b-instruct.gguf");
            Stub(text,"qwen3-asr-1.7b.gguf");
            var models=TranslationModel.Discover(text,legacy,explicitFile,local);
            Check(models.Count==3 && models[0].PathName==local && models.Any(m=>m.PathName==compatibility),
                "Unify translation models and prefer portable files");
            Check(TranslationModel.Preferred(explicitFile).PathName==explicitFile,"Explicit translation file wins");
            File.AppendAllText(local," ");
            Check(!models[0].IsCurrent && TranslationModel.FromFile(local).IsCurrent,"Detect translation file changes");
            Check(CaptionService.ForModels(new Preferences(),null,"r2t2-q4").Target=="original",
                "Use original captions when no translation model is available");
        }
        finally
        {
            ModelSources.AsrFolder="";
            Directory.Delete(root,true);
        }
    }
}
