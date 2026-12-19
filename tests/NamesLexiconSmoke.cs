using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

internal static class NamesLexiconSmoke
{
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    static void Reject(Action action)
    {
        try{action();}catch(InvalidDataException){return;}
        throw new Exception("Rejected malformed name source expected");
    }
    static int Words(string json,Action check,List<string> rows)
    {
        using(var data=new MemoryStream()){
            using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true))
            using(var writer=new StreamWriter(zip.CreateEntry("sample.json").Open(),new UTF8Encoding(false)))
                writer.Write(json);
            data.Position=0;
            return NamesLexiconSource.ReadJapaneseNames(data,check,delegate{},
                (key,original,zh,kana)=>rows.Add(key+"|"+original+"|"+zh+"|"+kana));
        }
    }
    internal static void Check()
    {
        const string tag="1.2.3+20000101000000";
        string sha=new string('c',64),digest;
        string manifest="{\"tag_name\":\""+tag+"\",\"assets\":[{\"name\":\"jmnedict-all-"+tag+
            ".json.zip\",\"browser_download_url\":\"https://example.invalid/bad\",\"digest\":\"sha256:"+sha+"\"}]}";
        string url=NamesLexiconSource.ReleaseUrl(manifest,out digest);
        Require(url=="https://github.com/scriptin/jmdict-simplified/releases/download/1.2.3%2B20000101000000/"+
            "jmnedict-all-1.2.3%2B20000101000000.json.zip" && digest==sha,"trusted asset from tag");
        Reject(()=>NamesLexiconSource.ReleaseUrl(manifest.Replace(tag,"../bad"),out digest));
        Reject(()=>NamesLexiconSource.ReleaseUrl(manifest.Replace(sha,"ffff"),out digest));

        const string word="{\n\"words\": [\n"+
            "{\"id\":\"1\",\"kanji\":[{\"text\":\"仮甲\"},{\"text\":\"仮乙\"}],"+
            "\"kana\":[{\"text\":\"かなあ\",\"appliesToKanji\":[\"仮乙\"]}]},"+
            "\n{\"id\":\"2\",\"kanji\":[],\"kana\":[{\"text\":\"かなう\",\"appliesToKanji\":[\"*\"]}]}]\n}";
        var rows=new List<string>();
        Require(Words(word,delegate{},rows)==2 && rows[0]=="仮乙|仮乙||かなあ" && rows[1]=="かなう|かなう||かなう",
            "apply reading to matching spelling only");
        Reject(()=>Words(word.Replace("}]\n}","}\n}"),delegate{},rows));
        Reject(()=>Words(new string(' ',70000),delegate{},rows));
        bool cancelled=false;
        try{Words(word,()=>{throw new OperationCanceledException();},rows);}catch(OperationCanceledException){cancelled=true;}
        Require(cancelled,"cancel Japanese import");

        const string json="{\"entities\":{"+
            "\"Q1\":{\"id\":\"Q1\",\"labels\":{\"en\":{\"value\":\"MockName\"},\"zh-hans\":{\"value\":\"甲乙\"},"+
            "\"ja\":{\"value\":\"カリカナ\"}},\"aliases\":{\"en\":[{\"value\":\"Mock Name\"},{\"value\":\"Ordinary\"}]}},"+
            "\"Q2\":{\"id\":\"Q2\",\"labels\":{\"mul\":{\"value\":\"Mock Name\"}}}}}";
        var names=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        NamesLexiconSource.AddEntities(json,new[]{"Q1"},names);
        Require(names["mock name"][0]=="MockName" && names["カリカナ"][0]=="カリカナ" &&
            names["カリカナ"][1]=="甲乙" && !names.ContainsKey("Ordinary"),"filter aliases and preserve Japanese");
        NamesLexiconSource.AddEntities(json,new[]{"Q2"},names);
        Require(names["Mock Name"]==null,"reject competing aliases");
        Reject(()=>NamesLexiconSource.AddEntities(json,new[]{"Q3"},names));
    }
}
