using System;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Threading;

internal sealed class ModelAsset
{
    public readonly string Name, Url, Sha256;
    public readonly long Bytes;
    public readonly bool Translation;

    internal ModelAsset(string name,string url,long bytes,string sha256,bool translation)
    {
        Name=name; Url=url; Bytes=bytes; Sha256=sha256; Translation=translation;
    }
}

// No startup traffic. Download is invoked only for the user's selection.
internal static class ModelDownloads
{
    const string Speech="https://huggingface.co/netease-youdao/Confucius4-R2T2-GGUF/resolve/86ff0251cb9f456b63aeef5f80137f104e22869a/";
    const string Text="https://huggingface.co/unsloth/Qwen3.5-4B-GGUF/resolve/e87f176479d0855a907a41277aca2f8ee7a09523/";
    const string Decoder="Confucius4-R2T2-Q8_0.gguf";
    const string Projector="mmproj-Confucius4-R2T2-Q8_0.gguf";
    const string Translator="Qwen3.5-4B-Q4_K_M.gguf";
    const int BufferSize=256*1024;
    static readonly ModelAsset[] catalog={
        new ModelAsset(Decoder,Speech+Decoder,1834422208L,
            "151097e43957a19984ea7de66e8144ce69b95039eb31c93da4f58db367e455c3",false),
        new ModelAsset(Projector,Speech+Projector,348336544L,
            "8dc2c67e6a0484114928142d098db7ad94ae9f34c78948ef9d37a9678418cb65",false),
        new ModelAsset(Translator,Text+Translator,2740937888L,
            "00fe7986ff5f6b463e62455821146049db6f9313603938a70800d1fb69ef11a4",true)
    };
    internal static ModelAsset[] Recommended { get { return (ModelAsset[])catalog.Clone(); } }

    internal static void Download(ModelAsset item,string folder,Action<long> progress,CancellationToken stop)
    {
        if(Array.IndexOf(catalog,item)<0)throw new ArgumentException("请选择内置清单中的模型。");
        DownloadCore(item,folder,progress,stop,(offset,read)=>Fetch(item.Url,offset,stop,read));
    }

    // Tests supply an in-memory response while exercising the same resume,
    // cancellation, validation and atomic replacement code as HTTP downloads.
    internal delegate void ReadResponse(Stream body,int status,long length,string contentRange);
    internal delegate void Transport(long offset,ReadResponse read);

    internal static void DownloadCore(ModelAsset item,string folder,Action<long> progress,
                                      CancellationToken stop,Transport fetch)
    {
        stop.ThrowIfCancellationRequested();
        if(!ModelSources.LocalPath(folder) || Path.GetFileName(item.Name)!=item.Name)
            throw new ArgumentException("请指定本机的模型目录。");
        if(progress==null)progress=delegate{};
        try
        {
            string dir=Path.GetFullPath(folder);
            Directory.CreateDirectory(dir);
            string final=Path.Combine(dir,item.Name);
            string partial=final+".partial";
            if(File.Exists(final))
            {
                using(var existing=File.OpenRead(final))
                    if(Verified(existing,item,stop)){progress(item.Bytes);return;}
            }

            using(var file=new FileStream(partial,FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,BufferSize))
            {
                if(file.Length>item.Bytes || (file.Length==item.Bytes && !Verified(file,item,stop)))
                    file.SetLength(0);
                if(file.Length<item.Bytes)
                {
                    Transfer(file,item,progress,stop,fetch);
                    if(!Verified(file,item,stop))
                    {
                        file.SetLength(0);
                        throw new InvalidDataException("模型 SHA-256 校验失败，原文件未更改。请重新下载。");
                    }
                }
                file.Flush(true);
            }
            stop.ThrowIfCancellationRequested();
            // Both names are in the same directory. No unverified .gguf is visible.
            if(File.Exists(final))File.Replace(partial,final,null);
            else File.Move(partial,final);
            progress(item.Bytes);
        }
        catch(OperationCanceledException){throw;}
        catch(UnauthorizedAccessException ex){throw new IOException("没有模型目录的写入权限，请选择可写的本地目录。",ex);}
        catch(InvalidDataException){throw;}
        catch(IOException ex)
        {
            stop.ThrowIfCancellationRequested();
            throw new IOException("无法读写模型，请检查磁盘空间、目录权限或文件是否正被使用。",ex);
        }
    }

    static bool Verified(Stream file,ModelAsset item,CancellationToken stop)
    {
        if(file.Length!=item.Bytes)return false;
        file.Position=0;
        byte[] bytes=new byte[BufferSize];
        using(var hash=SHA256.Create())
        {
            for(;;)
            {
                stop.ThrowIfCancellationRequested();
                int count=file.Read(bytes,0,bytes.Length);
                if(count==0)break;
                hash.TransformBlock(bytes,0,count,null,0);
            }
            hash.TransformFinalBlock(bytes,0,0);
            return String.Equals(BitConverter.ToString(hash.Hash).Replace("-",""),item.Sha256,
                                 StringComparison.OrdinalIgnoreCase);
        }
    }

    static void CheckSpace(string file,long remaining)
    {
        if(new DriveInfo(Path.GetPathRoot(file)).AvailableFreeSpace<remaining)
            throw new InvalidDataException("模型目录磁盘空间不足，请释放空间后重试。");
    }
    static void Transfer(FileStream file,ModelAsset item,Action<long> progress,CancellationToken stop,Transport fetch)
    {
        byte[] buffer=new byte[BufferSize];
        for(int attempts=0;file.Length<item.Bytes;attempts++)
        {
            stop.ThrowIfCancellationRequested();
            long offset=file.Length;
            CheckSpace(file.Name,item.Bytes-offset);
            progress(offset);
            stop.ThrowIfCancellationRequested();
            try
            {
                fetch(offset,delegate(Stream input,int status,long length,string range)
                {
                    long start=status==200?0:offset;
                    string expected="bytes "+start+"-"+(item.Bytes-1)+"/"+item.Bytes;
                    if((status!=200 && status!=206) ||
                       (status==206 && !String.Equals(range,expected,StringComparison.OrdinalIgnoreCase)) ||
                       (length>=0 && length!=item.Bytes-start))
                        throw new InvalidDataException("下载响应与模型大小或续传位置不符，请检查代理后重试。");
                    // A server that ignores Range returns the entire file.
                    if(start!=offset){
                        CheckSpace(file.Name,item.Bytes-offset);
                        file.SetLength(0);
                        progress(0);
                    }
                    file.Position=start;
                    long reported=start;
                    while(file.Position<item.Bytes)
                    {
                        stop.ThrowIfCancellationRequested();
                        int count;
                        try { count=input.Read(buffer,0,(int)Math.Min(buffer.Length,item.Bytes-file.Position)); }
                        catch(IOException ex){throw new WebException("连接中断",ex);}
                        if(count==0)throw new WebException("下载提前结束");
                        file.Write(buffer,0,count);
                        if(file.Position-reported>=1024*1024 || file.Position==item.Bytes){
                            reported=file.Position;
                            progress(reported);
                        }
                    }
                });
                if(file.Length<item.Bytes)throw new WebException("下载提前结束");
            }
            catch(WebException ex)
            {
                int status=0;
                using(var response=ex.Response as HttpWebResponse)
                    if(response!=null)status=(int)response.StatusCode;
                stop.ThrowIfCancellationRequested();
                if(attempts>=2 || (status>=400 && status<500 && status!=408 && status!=429))
                    throw new InvalidDataException("模型下载失败"+(status>0?"（HTTP "+status+"）":"")+
                        "。请检查网络和系统代理，重试将从已下载位置继续。",ex);
                if(stop.WaitHandle.WaitOne(1000<<attempts))stop.ThrowIfCancellationRequested();
            }
        }
    }

    internal static void ConfigureHttps()
    {
        // Framework's inbox csc.exe can produce a process defaulting to TLS 1.0
        // even on current Windows. Keep OS defaults when already enabled.
        if(ServicePointManager.SecurityProtocol!=SecurityProtocolType.SystemDefault &&
           (ServicePointManager.SecurityProtocol & SecurityProtocolType.Tls12)==0)
            ServicePointManager.SecurityProtocol=SecurityProtocolType.Tls12;
    }
    static void Fetch(string url,long offset,CancellationToken stop,ReadResponse read)
    {
        ConfigureHttps();
        var uri=new Uri(url);
        // Follow HTTPS redirects explicitly so Range survives the signed CDN hop.
        for(int redirect=0;redirect<=5;redirect++)
        {
            stop.ThrowIfCancellationRequested();
            if(uri.Scheme!=Uri.UriSchemeHttps || uri.UserInfo.Length!=0)
                throw new InvalidDataException("模型下载地址无效，仅允许 HTTPS。");
            var request=(HttpWebRequest)WebRequest.Create(uri);
            request.Proxy=WebRequest.DefaultWebProxy;
            request.AllowAutoRedirect=false;
            request.Timeout=30000;
            request.ReadWriteTimeout=60000;
            request.UserAgent="LazyTyperSubtitles/1.0";
            if(offset>0)request.AddRange(offset);
            try
            {
                using(stop.Register(request.Abort))
                using(var response=(HttpWebResponse)request.GetResponse())
                {
                    int status=(int)response.StatusCode;
                    if(status==301 || status==302 || status==303 || status==307 || status==308){
                        Uri next;
                        if(!Uri.TryCreate(uri,response.Headers["Location"],out next))
                            throw new InvalidDataException("模型下载重定向地址无效。");
                        uri=next;
                        continue;
                    }
                    using(var body=response.GetResponseStream())
                        read(body,status,response.ContentLength,response.Headers["Content-Range"]);
                    return;
                }
            }
            catch(ObjectDisposedException){stop.ThrowIfCancellationRequested();throw;}
        }
        throw new InvalidDataException("模型下载重定向次数过多，请检查系统代理后重试。");
    }
}
