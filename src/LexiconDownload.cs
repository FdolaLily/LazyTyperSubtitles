using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Threading;

// Public, data-only upstreams. No credentials, browser state, personal
// vocabulary or captions are sent with these requests.
internal sealed class LexiconDownload : IDisposable
{
    readonly Action<string> report;
    readonly CancellationToken cancel;
    readonly string folder;
    readonly List<string> files=new List<string>();
    internal LexiconDownload(Action<string> report,CancellationToken cancel)
    {
        this.cancel=cancel;this.report=report;
        folder=Path.Combine(Path.GetTempPath(),"LazyTyper-lex-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
    }
    internal void Check(){cancel.ThrowIfCancellationRequested();}
    internal void Report(string text){Check();if(report!=null)report(text);}
    static void Validate(Uri url)
    {
        if(url.Scheme!=Uri.UriSchemeHttps || !url.IsDefaultPort || url.UserInfo.Length!=0)
            throw new InvalidDataException("无效的词库下载地址。");
        switch(url.Host){
        case "www.wikidata.org":case "api.github.com":case "github.com":
        case "raw.githubusercontent.com":case "objects.githubusercontent.com":
        case "release-assets.githubusercontent.com":return;
        default:throw new InvalidDataException("词库来源不受支持。");
        }
    }
    internal string Get(string httpsUrl,string fileName,long maxBytes)
    {
        Check();
        ModelDownloads.ConfigureHttps();
        Uri url=new Uri(httpsUrl);
        string path=Path.Combine(folder,files.Count.ToString()+".part");
        files.Add(path);
        for(int attempt=0;attempt<6;attempt++){
            Validate(url);
            Check();
            var request=(HttpWebRequest)WebRequest.Create(url);
            request.UserAgent="LazyTyperSubtitles/1.0 (https://github.com/FdolaLily/LazyTyperSubtitles)";
            request.AllowAutoRedirect=false;
            request.Timeout=request.ReadWriteTimeout=30000;
            request.AutomaticDecompression=DecompressionMethods.GZip|DecompressionMethods.Deflate;
            if(url.Host=="api.github.com"){
                if(url.AbsolutePath.Contains("/contents/"))request.Accept="application/vnd.github.raw+json";
                if(url.AbsolutePath.Contains("/releases/assets/"))request.Accept="application/octet-stream";
            }
            using(cancel.Register(request.Abort)){
                try{
                    using(var response=(HttpWebResponse)request.GetResponse()){
                        int code=(int)response.StatusCode;
                        if(code==301 || code==302 || code==303 || code==307 || code==308){
                            var location=response.Headers["Location"];
                            if(String.IsNullOrEmpty(location))throw new IOException("词库下载跳转失败。");
                            url=new Uri(url,location);
                            continue;
                        }
                        if(code!=200 || response.ContentLength>maxBytes)
                            throw new InvalidDataException("词库大小或响应异常。");
                        using(var stream=response.GetResponseStream())
                        using(var file=new FileStream(path,FileMode.Create,FileAccess.Write,FileShare.None)){
                            byte[] block=new byte[65536];
                            long received=0,next=1048576;
                            int read;
                            while((read=stream.Read(block,0,block.Length))>0){
                                Check();
                                received+=read;
                                if(received>maxBytes)throw new InvalidDataException("词库下载超出大小限制。");
                                file.Write(block,0,read);
                                if(received>=next){
                                    Report("已下载 "+(received/1048576)+" MB");
                                    next=received+1048576;
                                }
                            }
                            if(received==0 || (response.ContentLength>=0 && received!=response.ContentLength))
                                throw new IOException("词库下载不完整。");
                        }
                    }
                    return path;
                }catch(WebException e){
                    using(var response=e.Response as HttpWebResponse){
                        Check();
                        if(response==null || (int)response.StatusCode!=429 || attempt>=3)throw;
                        int seconds;
                        if(!Int32.TryParse(response.Headers["Retry-After"],out seconds))seconds=3;
                        if(seconds>30)throw;
                        Report("下载受限，正在等待重试…");
                        if(cancel.WaitHandle.WaitOne(Math.Max(1,seconds)*1000))Check();
                    }
                }catch(IOException){Check();throw;}
            }
        }
        throw new IOException("词库下载跳转次数过多。");
    }
    public void Dispose()
    {
        try{
            foreach(var path in files)File.Delete(path);
            Directory.Delete(folder);
        }catch(IOException){}catch(UnauthorizedAccessException){}
    }
}
