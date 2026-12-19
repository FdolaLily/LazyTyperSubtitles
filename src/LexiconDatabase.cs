using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Windows 11 includes WinSQLite. Each worker owns a read-only connection.
internal sealed class LexiconDatabase : IDisposable
{
    internal sealed class Entry
    {
        internal string Source,Original,Chinese,Reading;
    }
    const string Library="winsqlite3.dll";
    const CallingConvention C=CallingConvention.Cdecl;
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_open_v2(byte[] name,out IntPtr db,int flags,IntPtr vfs);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_close(IntPtr db);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_prepare16_v2(IntPtr db,
        [MarshalAs(UnmanagedType.LPWStr)] string sql,int bytes,out IntPtr stmt,IntPtr tail);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_bind_text16(IntPtr stmt,int index,
        [MarshalAs(UnmanagedType.LPWStr)] string value,int bytes,IntPtr lifetime);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_step(IntPtr stmt);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_reset(IntPtr stmt);
    [DllImport(Library,CallingConvention=C)] static extern int sqlite3_finalize(IntPtr stmt);
    [DllImport(Library,CallingConvention=C)] static extern IntPtr sqlite3_column_text16(IntPtr stmt,int index);
    [DllImport(Library,CallingConvention=C)] static extern IntPtr sqlite3_errmsg16(IntPtr db);

    internal static string Location {get{return Path.Combine(LexiconStore.DirectoryPath,"lexicons.sqlite3");}}
    internal static bool Available {get{return LexiconStore.Any;}}
    internal static string SoundKey(string left,string right){return ("#"+left+"/"+right).ToLowerInvariant();}
    IntPtr db,statement;
    string prepared;
    internal LexiconDatabase(string path,bool create=false)
    {
        try{
            int rc=sqlite3_open_v2(Encoding.UTF8.GetBytes(path+"\0"),out db,create?6:1,IntPtr.Zero);
            Check(rc);
        }catch{Dispose();throw;}
    }
    void Check(int rc)
    {
        if(rc!=0)throw new IOException(db==IntPtr.Zero?"无法打开本地词库":Marshal.PtrToStringUni(sqlite3_errmsg16(db)));
    }
    internal void Prepare(string sql)
    {
        if(prepared==sql)return;
        if(statement!=IntPtr.Zero)sqlite3_finalize(statement);
        prepared=null;
        Check(sqlite3_prepare16_v2(db,sql,-1,out statement,IntPtr.Zero));
        prepared=sql;
    }
    internal void Bind(int index,string value)
    {
        Check(sqlite3_bind_text16(statement,index,value,value.Length*2,new IntPtr(-1)));
    }
    internal bool Next()
    {
        int rc=sqlite3_step(statement);
        if(rc==100)return true;
        if(rc!=101)Check(rc);
        Check(sqlite3_reset(statement));
        return false;
    }
    string Column(int index){return Marshal.PtrToStringUni(sqlite3_column_text16(statement,index))??"";}
    internal string Scalar(string sql)
    {
        Prepare(sql);
        string result="";
        while(Next())result=Column(0);
        return result;
    }
    internal Entry[] Lookup(string key)
    {
        Prepare("SELECT source,original,zh,reading FROM terms WHERE term=? LIMIT 32");
        Bind(1,key.Trim().ToLowerInvariant());
        var rows=new List<Entry>();
        while(Next())rows.Add(new Entry{Source=Column(0),Original=Column(1),Chinese=Column(2),Reading=Column(3)});
        return rows.ToArray();
    }
    internal static LexiconDatabase Open()
    {
        try{return File.Exists(Location)?new LexiconDatabase(Location):null;}
        catch(IOException){return null;}
        catch(DllNotFoundException){return null;}
        catch(EntryPointNotFoundException){return null;}
    }
    internal static string Describe(string query)
    {
        using(var reader=Open()){
            if(reader==null)return "本地词库不可用";
            var result=new StringBuilder();
            try{
                foreach(var row in reader.Lookup(query)){
                    string name=row.Source=="wikidata"?"Wikidata":row.Source=="f1db"?"F1DB":
                        row.Source=="pronounce"?"Pronounce":row.Source=="jmnedict"?"JMnedict":"CMUdict";
                    result.Append(name).Append("　").Append(row.Original);
                    if(row.Chinese.Length!=0)result.Append("　").Append(row.Chinese);
                    if(row.Reading.Length!=0)result.Append("　").Append(row.Reading);
                    result.AppendLine();
                }
            }catch(IOException){return "无法读取本地词库";}
            return result.ToString().TrimEnd();
        }
    }
    internal static string Notices()
    {
        var result=new StringBuilder();
        foreach(string id in new[]{"english-notices.txt","names-notices.txt"}){
            using(var stream=typeof(LexiconDatabase).Assembly.GetManifestResourceStream(id)){
                if(stream!=null)using(var text=new StreamReader(stream))result.AppendLine(text.ReadToEnd());
            }
        }
        return result.ToString();
    }
    public void Dispose()
    {
        if(statement!=IntPtr.Zero){sqlite3_finalize(statement);statement=IntPtr.Zero;}
        if(db!=IntPtr.Zero){sqlite3_close(db);db=IntPtr.Zero;}
        prepared=null;
    }
}
