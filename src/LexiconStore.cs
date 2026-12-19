using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Threading;

// No database is created at startup. Only the management dialog writes.
// Publish a revision after COMMIT so listeners can forget cached rows at
// their next utterance boundary without stopping audio capture.
internal static class LexiconStore
{
    static readonly string[] Ids={"cmudict","pronounce","f1db","wikidata","jmnedict"};
    static readonly object Writer=new object();
    internal static string DirectoryPath=Path.GetDirectoryName(Preferences.Config);
    static volatile Dictionary<string,string> catalog;
    static int revision;
    internal static int Revision {get{return Volatile.Read(ref revision);}}
    internal static bool Any {get{return Catalog.Count!=0;}}
    internal static bool Installed(string id){return Catalog.ContainsKey(id);}
    internal static string Status(string id){
        string label;
        return Catalog.TryGetValue(id,out label)?label:"未安装";
    }
    static Dictionary<string,string> Catalog {
        get{
            var current=catalog;
            if(current!=null)return current;
            current=new Dictionary<string,string>();
            using(var db=LexiconDatabase.Open()){
                if(db!=null)try{
                    foreach(string id in Ids){
                        string label=db.Scalar("SELECT label FROM sources WHERE id='"+id+"'");
                        if(label.Length>0)current[id]=label;
                    }
                }catch(IOException){return current;}
            }
            return catalog=current;
        }
    }

    internal static void Sync(string id,Action<string> progress,CancellationToken cancel)
    {
        Validate(id);
        using(var source=new LexiconDownload(progress,cancel)){
            Replace(id,delegate(Action<string,string,string,string> emit){
                if(id=="wikidata" || id=="jmnedict")NamesLexiconSource.Fetch(id,source,emit);
                else EnglishLexiconSource.Fetch(id,source,emit);
                source.Check();
                source.Report("正在更新本地索引…");
            },cancel);
        }
    }
    internal static void Delete(string id){
        Validate(id);
        if(Installed(id))Replace(id,null,CancellationToken.None);
    }
    static void Validate(string id){
        if(Array.IndexOf(Ids,id)<0)throw new ArgumentException("未知的词库来源。");
    }
    static void IndexNames(LexiconDatabase db)
    {
        // Both spellings must have a single pronunciation. Build after
        // every dependent change, including when CMUdict is installed last.
        db.Scalar("DELETE FROM terms WHERE term>= '#' AND term<'$' AND source IN ('f1db','wikidata')");
        if(db.Scalar("SELECT 1 FROM sources WHERE id='cmudict'")!="1")return;
        db.Scalar("CREATE TEMP TABLE sounds(term TEXT PRIMARY KEY, phones TEXT) WITHOUT ROWID");
        db.Scalar("INSERT INTO sounds SELECT term,lower(min(reading)) FROM terms WHERE source='cmudict' "+
                  "GROUP BY term HAVING count(*)=1");
        db.Scalar("INSERT OR IGNORE INTO terms SELECT '#'||a.phones||'/'||b.phones,t.source,t.original,t.zh,t.reading "+
                  "FROM terms t JOIN sounds a ON a.term=substr(t.term,1,instr(t.term,' ')-1) "+
                  "JOIN sounds b ON b.term=substr(t.term,instr(t.term,' ')+1) "+
                  "WHERE t.source IN ('f1db','wikidata') AND instr(t.term,' ')>0");
    }

    internal static void Replace(string id,Action<Action<string,string,string,string>> populate,CancellationToken cancel)
    {
        Validate(id);
        cancel.ThrowIfCancellationRequested();
        lock(Writer){
            var next=new Dictionary<string,string>(Catalog);
            Directory.CreateDirectory(DirectoryPath);
            using(var db=new LexiconDatabase(LexiconDatabase.Location,true)){
                db.Scalar("PRAGMA auto_vacuum=FULL");
                db.Scalar("PRAGMA journal_mode=WAL");
                db.Scalar("PRAGMA secure_delete=ON");
                db.Scalar("PRAGMA cache_size=-24576");
                db.Scalar("BEGIN IMMEDIATE");
                // Closing a connection with an unfinished transaction rolls
                // back even on malformed input, disk errors or cancellation.
                db.Scalar("CREATE TABLE IF NOT EXISTS terms(term TEXT,source TEXT,original TEXT,zh TEXT,reading TEXT,"+
                          "PRIMARY KEY(term,source,original,reading)) WITHOUT ROWID");
                db.Scalar("CREATE TABLE IF NOT EXISTS sources(id TEXT PRIMARY KEY,label TEXT)");
                db.Scalar("DELETE FROM sources WHERE id='"+id+"'");
                db.Scalar("DELETE FROM terms WHERE source='"+id+"'");
                next.Remove(id);
                if(populate!=null){
                    int count=0;
                    db.Prepare("INSERT OR IGNORE INTO terms VALUES(?,?,?,?,?)");
                    populate(delegate(string key,string name,string chinese,string reading){
                        cancel.ThrowIfCancellationRequested();
                        if(++count>2000000 || String.IsNullOrWhiteSpace(key) || String.IsNullOrWhiteSpace(name) ||
                            key.Length>512 || name.Length>512 || chinese.Length>512 || reading.Length>1024 ||
                            key.IndexOf('\0')>=0 || name.IndexOf('\0')>=0 || chinese.IndexOf('\0')>=0 || reading.IndexOf('\0')>=0)
                            throw new InvalidDataException("词库含有无效记录。");
                        db.Bind(1,key.Trim().ToLowerInvariant());db.Bind(2,id);db.Bind(3,name);
                        db.Bind(4,chinese);db.Bind(5,reading);db.Next();
                    });
                    if(count==0)throw new InvalidDataException("下载的词库为空。");
                    count=Int32.Parse(db.Scalar("SELECT count(*) FROM terms WHERE source='"+id+"'"),CultureInfo.InvariantCulture);
                    next[id]=count.ToString("N0",CultureInfo.InvariantCulture)+" 条 · "+DateTime.Now.ToString("yyyy-MM-dd");
                    db.Prepare("INSERT INTO sources VALUES(?,?)");
                    db.Bind(1,id);db.Bind(2,next[id]);db.Next();
                }
                cancel.ThrowIfCancellationRequested();
                if(id=="cmudict" || id=="f1db" || id=="wikidata")IndexNames(db);
                cancel.ThrowIfCancellationRequested();
                db.Scalar("COMMIT");
                catalog=next;
                Interlocked.Increment(ref revision);
            }
        }
    }
}
