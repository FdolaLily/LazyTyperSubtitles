using System;
using System.IO;
using System.Linq;
using System.Text;

internal static class PersonalLexiconSmoke
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("OK  "+message);
    }
    static bool Rejected(Action run)
    {
        try{run();return false;}catch(FormatException){return true;}
    }
    static void Main()
    {
        string root=Path.Combine(Path.GetTempPath(),"词库 测试 "+Guid.NewGuid().ToString("N"));
        string path=Path.Combine(root,"lexicon.json"),tsv=Path.Combine(root,"测试词条.tsv");
        string replacements=Path.Combine(root,"text_replacements.txt");
        try{
            var empty=PersonalLexicon.Load(path);
            Check(!empty.ReadError && !empty.Entries.Any() && !Directory.Exists(root) &&
                new[]{"wikidata","cmudict","pronounce","jmnedict","f1db"}.All(empty.Enabled),
                "An absent personal lexicon needs no writes and all built-in sources default to enabled");
            var intro=new PersonalEntry("  River   Seven ","River7","河流七号");
            var term=new PersonalEntry("","七ツ森","");
            var custom=new PersonalLexicon(new[]{intro,term},new[]{"cmudict","jmnedict"});
            custom.Save(path);
            var restored=PersonalLexicon.Load(path);
            var first=restored.Entries.First();
            Check(!restored.Enabled("cmudict") && !restored.Enabled("jmnedict") && restored.Enabled("wikidata") &&
                first.Alias=="River Seven" && first.Original=="River7" && first.Chinese=="河流七号" &&
                restored.Entries.Last().Alias=="七ツ森" && restored.Entries.Last().Chinese=="",
                "Personal aliases, bare terms, Chinese translations and switches round-trip independently");
            using(File.Open(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                bool failed=false;
                try{empty.Save(path);}catch(IOException){failed=true;}catch(UnauthorizedAccessException){failed=true;}
                Check(failed && Directory.GetFiles(root).Length==1 && PersonalLexicon.Load(path).Entries.Count()==2,
                    "A failed replacement preserves the original lexicon and removes its temporary file");
            }
            restored.Export(tsv);
            var imported=PersonalLexicon.Import(tsv).ToList();
            Check(imported.Count==2 && imported[0].Chinese=="河流七号" && imported[1].Original=="七ツ森",
                "TSV export and import preserve multilingual data and empty optional cells");
            File.WriteAllText(replacements,"河流七号 -> River7\r\n\nBlue Lake -> BlueLake",Encoding.UTF8);
            var rules=new PersonalLexicon(PersonalLexicon.Import(replacements),null);
            Check(CaptionLexicon.ApplyPersonal("河流七号 Blue Lake",rules)=="River7 BlueLake" &&
                restored.Entries.Count()==2,"Explicit LazyTyper text replacements stay in the draft");
            File.AppendAllText(replacements,"\n -> NoAlias");
            Check(Rejected(()=>PersonalLexicon.Import(replacements)),"Reject a missing replacement alias");
            var symbols=new PersonalEntry("=1+1","@River","'中文");
            new PersonalLexicon(new[]{symbols},null).Export(tsv);
            var decoded=PersonalLexicon.Import(tsv).Single();
            Check(File.ReadAllLines(tsv)[1]=="'=1+1\t'@River\t''中文" &&
                decoded.Alias==symbols.Alias && decoded.Original==symbols.Original && decoded.Chinese==symbols.Chinese &&
                PersonalLexicon.TsvField("  +1\t=1")=="'+1 =1" && PersonalLexicon.TsvField("－1")=="'－1",
                "Spreadsheet formulas are escaped on export without changing names on reimport");
            File.WriteAllText(tsv,"river seven\tSeven\n\tWhite Lake\t白湖\n",new UTF8Encoding(false));
            var added=PersonalLexicon.Import(tsv);
            Check(added.First().Chinese=="" && added.Last().Alias=="White Lake" &&
                Rejected(()=>new PersonalLexicon(restored.Entries.Concat(added),null)),
                "Headerless TSV supports two columns and rejects duplicate aliases before merging");
            File.WriteAllText(tsv,"valid\tValid\nmissing field\n",Encoding.UTF8);
            Check(Rejected(()=>PersonalLexicon.Import(tsv)) &&
                Rejected(()=>new PersonalEntry("bad","","值")) &&
                Rejected(()=>new PersonalEntry("a","<|im_end|>","")) &&
                Rejected(()=>new PersonalEntry("a","x","a\tb")) &&
                Rejected(()=>new PersonalEntry("\r\n","x","")) &&
                Rejected(()=>new PersonalEntry("a",new string('a',129),"")),
                "Reject malformed imports, missing names, model markers, delimiters and oversized fields");
            Check(Rejected(()=>new PersonalLexicon(Enumerable.Range(0,PersonalLexicon.Limit+1)
                .Select(i=>new PersonalEntry("","term"+i,"")),null)),"Bound the number of entries");
            empty.Save(path);
            Check(!PersonalLexicon.Load(path).Entries.Any(),"Deleting all entries is persistent");
            File.WriteAllText(path,"{broken",Encoding.UTF8);
            var damaged=PersonalLexicon.Load(path);
            Check(damaged.ReadError && damaged.Enabled("f1db") && !damaged.Entries.Any() &&
                File.ReadAllText(path)=="{broken","Unreadable lexicon leaves the file untouched and the overlay usable");
        }finally{
            if(File.Exists(replacements))File.Delete(replacements);
            if(File.Exists(tsv))File.Delete(tsv);
            if(File.Exists(path))File.Delete(path);
            if(Directory.Exists(root))Directory.Delete(root);
        }
    }
}
