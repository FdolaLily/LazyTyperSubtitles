using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal static class EnglishLexiconSource
{
    const string Raw="https://raw.githubusercontent.com/";
    const string Api="https://api.github.com/repos/";
    const string F1Api=Api+"f1db/f1db/releases/";
    const int MiB=1024*1024;
    static readonly Encoding Utf8=new UTF8Encoding(false,true);
    static readonly Regex CmuLine=new Regex(@"\A(\S+?)(?:\(\d+\))? ([A-Z]+[012]?(?: [A-Z]+[012]?)*)(?: #.*)?\z");
    static readonly Regex Accent=new Regex(@"\p{Mn}");

    internal static void Fetch(string id,LexiconDownload source,Action<string,string,string,string> emit)
    {
        string url,api,name;
        int limit;
        switch(id){
            case "cmudict":
                url=Raw+"cmusphinx/cmudict/master/cmudict.dict";
                api=Api+"cmusphinx/cmudict/contents/cmudict.dict?ref=master";
                name="cmudict.dict";
                limit=12*MiB;
                break;
            case "pronounce":
                url=Raw+"anzy-renlab-ai/pronounce/main/data/pronunciations.tsv";
                api=Api+"anzy-renlab-ai/pronounce/contents/data/pronunciations.tsv?ref=main";
                name="pronunciations.tsv";
                limit=4*MiB;
                break;
            case "f1db":
                url="https://github.com/f1db/f1db/releases/latest/download/f1db-csv.zip";
                api=null;
                name="f1db-csv.zip";
                limit=20*MiB;
                break;
            default: throw new ArgumentException("未知的英文词库。","id");
        }
        source.Check();
        string path;
        try{path=source.Get(url,name,limit);}
        catch(Exception ex){
            if(!(ex is WebException || ex is IOException))throw;
            source.Check();
            source.Report("正在通过 GitHub 官方接口重试…");
            path=source.Get(api ?? F1Asset(source),"api-"+name,limit);
        }
        source.Report("正在整理词条…");
        // A download truncated at a record boundary can still parse cleanly.
        // Reject it before the caller commits the temporary database.
        int count=0;
        using(var input=File.OpenRead(path))
            Read(id,input,source.Check,(key,word,zh,reading)=>{
                emit(key,word,zh,reading);
                count++;
            });
        int minimum=id=="cmudict"?100000:id=="pronounce"?2000:1500;
        if(count<minimum)throw new InvalidDataException("下载的英文词库数据不完整。");
    }

    sealed class Release {public Asset[] assets {get;set;}}
    sealed class Asset {public long id {get;set;} public string name {get;set;}}
    static string F1Asset(LexiconDownload source)
    {
        var path=source.Get(F1Api+"latest","f1db-release.json",MiB);
        var release=new JavaScriptSerializer().Deserialize<Release>(File.ReadAllText(path,Utf8));
        // Never follow an arbitrary URL embedded in the release metadata.
        if(release!=null && release.assets!=null)
            foreach(var asset in release.assets)
                if(asset!=null && asset.name=="f1db-csv.zip" && asset.id>0)
                    return F1Api+"assets/"+asset.id.ToString(CultureInfo.InvariantCulture);
        throw new InvalidDataException("未找到 F1DB 最新版的 CSV 数据包。");
    }

    internal static void Read(string id,Stream input,Action check,Action<string,string,string,string> emit)
    {
        check();
        if(id=="f1db"){
            using(var zip=new ZipArchive(input,ZipArchiveMode.Read,true))ReadF1(zip,check,emit);
        }else{
            using(var reader=new StreamReader(input,Utf8,false,4096,true)){
                if(id=="cmudict")ReadCmu(reader,check,emit);
                else if(id=="pronounce")ReadPronounce(reader,check,emit);
                else throw new ArgumentException("未知的英文词库。","id");
            }
        }
        check();
    }

    static void ReadCmu(TextReader reader,Action check,Action<string,string,string,string> emit)
    {
        int count=0;
        string line;
        while((line=reader.ReadLine())!=null){
            if((count++ & 255)==0)check();
            var match=line.Length<=1024?CmuLine.Match(line):Match.Empty;
            if(!match.Success)throw new InvalidDataException("CMUdict 第 "+count+" 行格式有误。");
            string word=match.Groups[1].Value;
            emit(word,word,"",match.Groups[2].Value);
        }
        if(count==0)throw new InvalidDataException("CMUdict 数据为空。");
    }

    static void ReadPronounce(TextReader reader,Action check,Action<string,string,string,string> emit)
    {
        var words=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var aliases=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
        string line;
        while((line=reader.ReadLine())!=null){
            check();
            if(line.Length==0 || line[0]=='#' || line.StartsWith("word\t",StringComparison.Ordinal))continue;
            var fields=line.Split('\t');
            if(fields.Length!=10 || String.IsNullOrWhiteSpace(fields[0]) || String.IsNullOrWhiteSpace(fields[1]))
                throw new InvalidDataException("Pronounce 词条格式有误。");
            string word=fields[0].Trim();
            words.Add(word);
            emit(word,word,"",fields[1]);
            string[] forms=(fields[2]+"|"+fields[4]).Split('|'),ipa=(fields[1]+"|"+fields[3]).Split('|');
            if(forms.Length!=ipa.Length)throw new InvalidDataException("Pronounce 的读音与音标数量不一致。");
            for(int i=0;i<forms.Length;i++){
                string form=forms[i].Trim();
                // CMUdict is optional. Do not use single-word respellings such
                // as "sequel" as aliases, or let two terms claim one alias.
                if(form.Length<4 || !form.Contains(" "))continue;
                string[] old;
                if(!aliases.TryGetValue(form,out old))aliases.Add(form,new[]{word,ipa[i]});
                else if(old!=null && (old[0]!=word || old[1]!=ipa[i]))aliases[form]=null;
            }
        }
        if(words.Count==0)throw new InvalidDataException("Pronounce 数据为空。");
        foreach(var pair in aliases)
            if(pair.Value!=null && !words.Contains(pair.Key))emit(pair.Key,pair.Value[0],"",pair.Value[1]);
    }

    // F1DB uses one record per line, quoted strings, and doubled quotes.
    static readonly Regex CsvField=new Regex("\\G(?:\"((?:[^\"]|\"\")*)\"|([^,\"]*))(?:,|\\z)");
    static string[] Fields(string line)
    {
        if(String.IsNullOrEmpty(line) || line.Length>8192)throw new InvalidDataException("F1DB 记录长度有误。");
        var fields=new List<string>();
        int pos=0;
        while(pos<line.Length){
            var match=CsvField.Match(line,pos);
            if(!match.Success)throw new InvalidDataException("F1DB 的 CSV 格式有误。");
            fields.Add(match.Groups[1].Success?match.Groups[1].Value.Replace("\"\"","\""):match.Groups[2].Value);
            pos+=match.Length;
        }
        if(line[line.Length-1]==',')fields.Add("");
        return fields.ToArray();
    }

    static void ReadF1(ZipArchive zip,Action check,Action<string,string,string,string> emit)
    {
        var seen=new HashSet<string>(StringComparer.Ordinal);
        foreach(string section in new[]{"drivers","constructors","circuits"}){
            check();
            var entry=zip.GetEntry("f1db-"+section+".csv");
            if(entry==null || entry.Length<1 || entry.Length>2*MiB)throw new InvalidDataException("F1DB 数据包不完整或过大。");
            // Bound the actual decompressed length as well as the declared size.
            byte[] bytes;
            using(var stream=entry.Open())
            using(var binary=new BinaryReader(stream)){
                bytes=binary.ReadBytes((int)entry.Length);
                if(bytes.Length!=entry.Length || stream.ReadByte()!=-1)throw new InvalidDataException("F1DB 文件长度有误。");
            }
            using(var reader=new StringReader(Utf8.GetString(bytes))){
                string[] header=Fields(reader.ReadLine());
                int name=Array.IndexOf(header,"name"),full=Array.IndexOf(header,"fullName"),previous=Array.IndexOf(header,"previousNames");
                if(name<0 || full<0 || (section=="circuits" && previous<0))throw new InvalidDataException("F1DB 缺少名称列。");
                int count=0;
                string line;
                while((line=reader.ReadLine())!=null){
                    check();
                    var row=Fields(line);
                    if(row.Length!=header.Length || String.IsNullOrWhiteSpace(row[name]))throw new InvalidDataException("F1DB 名称格式有误。");
                    count++;
                    AddName(row[name],seen,emit);
                    AddName(row[full],seen,emit);
                    if(previous>=0)foreach(string old in row[previous].Split(';'))AddName(old,seen,emit);
                }
                if(count==0)throw new InvalidDataException("F1DB 数据为空。");
            }
        }
    }

    static void AddName(string name,HashSet<string> seen,Action<string,string,string,string> emit)
    {
        name=name.Trim();
        if(name.Length==0 || !seen.Add(name))return;
        emit(name,name,"","");
        string plain=Accent.Replace(name.Normalize(NormalizationForm.FormD),"").Replace('-',' ');
        if(plain!=name)emit(plain,name,"","");
    }
}
