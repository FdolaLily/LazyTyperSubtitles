using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

internal sealed class PersonalEntry
{
    internal const int MaxLength=128;
    internal readonly string Alias,Original,Chinese;
    internal PersonalEntry(string alias,string original,string chinese)
    {
        Original=Clean(original);
        if(Original.Length==0)throw new FormatException("请填写标准原文。");
        Alias=Clean(alias);
        if(Alias.Length==0)Alias=Original;
        Chinese=Clean(chinese);
    }
    static string Clean(string s)
    {
        s=s??"";
        if(s.Any(Char.IsControl) || s.Trim().Length>MaxLength || s.Contains("<|") ||
            s.IndexOf("<asr_text>",StringComparison.OrdinalIgnoreCase)>=0)
            throw new FormatException("每格限 128 个字符，不能含制表符、换行或模型标记。");
        return Regex.Replace(s.Trim(),@"\s+"," ");
    }
}

// Keep the draft private to the dialog. Inference takes one immutable snapshot
// at a time, and only sees a replacement after the new file is on disk.
internal sealed class PersonalLexicon
{
    internal const int Limit=2000;
    const int MaxBytes=8*1024*1024;
    const string Header="误识别或别名\t标准原文\t简体中文译名";
    static readonly string FileName=Path.Combine(Path.GetDirectoryName(Preferences.Config),"lexicon.json");
    static readonly object Sync=new object();
    static volatile PersonalLexicon current;
    readonly HashSet<string> disabled;
    internal readonly IEnumerable<PersonalEntry> Entries;
    internal bool ReadError {get;private set;}

    internal static PersonalLexicon Current
    {
        get{
            var value=current;
            if(value!=null)return value;
            lock(Sync){
                if(current==null)current=Load(FileName);
                return current;
            }
        }
    }
    internal bool Enabled(string id){return !disabled.Contains(id);}

    internal PersonalLexicon(IEnumerable<PersonalEntry> entries,IEnumerable<string> disabledIds)
    {
        disabled=new HashSet<string>(disabledIds??new string[0],StringComparer.OrdinalIgnoreCase);
        var keys=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var rows=new List<PersonalEntry>();
        foreach(var item in entries){
            if(rows.Count>=Limit)throw new FormatException("个人词库最多可保存 "+Limit+" 条。");
            if(!keys.Add(item.Alias))throw new FormatException("别名重复，请合并或修改「"+item.Alias+"」。");
            rows.Add(item);
        }
        Entries=rows.AsReadOnly();
    }

    sealed class Document
    {
        public string[] Disabled {get;set;}
        public string[][] Entries {get;set;}
    }
    static JavaScriptSerializer Serializer(){return new JavaScriptSerializer{MaxJsonLength=MaxBytes};}
    static string ReadText(string path)
    {
        using(var input=File.OpenRead(path)){
            if(input.Length>MaxBytes)throw new InvalidDataException("词库文件超过 8 MB。");
            using(var text=new StreamReader(input,new UTF8Encoding(false,true),true))
                return text.ReadToEnd();
        }
    }
    internal static PersonalLexicon Load(string path)
    {
        if(!File.Exists(path))return new PersonalLexicon(new PersonalEntry[0],null);
        try{
            var file=Serializer().Deserialize<Document>(ReadText(path));
            if(file==null || file.Entries==null || file.Entries.Any(a=>a==null || a.Length!=3))
                throw new FormatException();
            return new PersonalLexicon(file.Entries.Select(a=>new PersonalEntry(a[0],a[1],a[2])),file.Disabled);
        }
        catch(Exception){
            // The overlay must still start. Never overwrite an unreadable file on load.
            return new PersonalLexicon(new PersonalEntry[0],null){ReadError=true};
        }
    }
    internal void Save()
    {
        lock(Sync){
            Save(FileName);
            current=this;
        }
    }
    internal void Save(string path)
    {
        var file=new Document{Disabled=disabled.ToArray(),
            Entries=Entries.Select(e=>new[]{e.Alias,e.Original,e.Chinese}).ToArray()};
        var json=Serializer().Serialize(file);
        if(Encoding.UTF8.GetByteCount(json)>MaxBytes)throw new InvalidDataException("词库文件超过 8 MB。");
        var dir=Path.GetDirectoryName(Path.GetFullPath(path));
        Directory.CreateDirectory(dir);
        var temp=Path.Combine(dir,Path.GetRandomFileName());
        try{
            File.WriteAllText(temp,json,new UTF8Encoding(false));
            if(File.Exists(path))File.Replace(temp,path,null);
            else File.Move(temp,path);
        }
        finally{if(File.Exists(temp))File.Delete(temp);}
    }

    // Spreadsheets can interpret names pasted or opened from TSV as formulas.
    // Also escape a literal initial apostrophe, so our own exports round-trip.
    const string EscapePrefixes="=+-@＝＋－＠'\"\uFEFF";
    internal static string TsvField(string value)
    {
        value=Regex.Replace(value,@"[\x00-\x1f]+"," ").Trim();
        return value.Length!=0 && EscapePrefixes.IndexOf(value[0])>=0?"'"+value:value;
    }
    static string Unescape(string value)
    {
        return value.Length>1 && value[0]=='\'' && EscapePrefixes.IndexOf(value[1])>=0?value.Substring(1):value;
    }
    internal void Export(string path)
    {
        string full=Path.GetFullPath(path);
        if(!String.Equals(Path.GetExtension(full),".tsv",StringComparison.OrdinalIgnoreCase))
            throw new FormatException("导出文件请使用 .tsv 扩展名。");
        using(var output=new StreamWriter(full,false,new UTF8Encoding(true))){
            output.WriteLine(Header);
            foreach(var e in Entries)output.WriteLine(TsvField(e.Alias)+"\t"+TsvField(e.Original)+"\t"+TsvField(e.Chinese));
        }
    }
    internal static IEnumerable<PersonalEntry> Import(string path)
    {
        var rows=new List<PersonalEntry>();
        bool plain=String.Equals(Path.GetExtension(path),".txt",StringComparison.OrdinalIgnoreCase);
        using(var input=new StringReader(ReadText(path))){
            int line=0;
            string row;
            bool escaped=false;
            while((row=input.ReadLine())!=null){
                line++;
                if(String.IsNullOrWhiteSpace(row))continue;
                if(line==1 && row==Header){escaped=true;continue;}
                if(line==1 && (row=="误识别或别名\t标准原文" ||
                    row=="Alias\tOriginal\tChinese" || row=="Alias\tOriginal"))continue;
                string[] fields=row.Split('\t');
                // LazyTyper's plain-text replacements are user-selected,
                // never read automatically from another application's profile.
                if(plain && fields.Length==1){
                    fields=row.Split(new[]{" -> "},2,StringSplitOptions.None);
                    if(fields.Length!=2 || String.IsNullOrWhiteSpace(fields[0]))
                        throw new FormatException("第 "+line+" 行请使用“别名 -> 标准原文”或制表符分隔。");
                }
                if(fields.Length<2 || fields.Length>3)
                    throw new FormatException("第 "+line+" 行需要两列或三列，请用制表符分隔。");
                if(rows.Count>=Limit)throw new FormatException("个人词库最多可保存 "+Limit+" 条。");
                if(escaped)for(int i=0;i<fields.Length;i++)fields[i]=Unescape(fields[i]);
                try{rows.Add(new PersonalEntry(fields[0],fields[1],fields.Length==3?fields[2]:""));}
                catch(FormatException e){throw new FormatException("第 "+line+" 行有误。"+e.Message);}
            }
        }
        if(rows.Count==0)throw new FormatException("没有找到可导入的词条。");
        return rows;
    }
}
