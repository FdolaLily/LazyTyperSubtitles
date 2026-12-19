using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;

// All transfers in this test use memory. No HTTP requests or user profile.
internal static class DownloadSmoke
{
    static void Check(bool pass,string label)
    {
        if(!pass)throw new InvalidOperationException(label);
        Console.WriteLine("OK  "+label);
    }
    static void Expect<T>(Action run) where T:Exception
    {
        try{run();}catch(T){return;}
        throw new InvalidOperationException("Expected "+typeof(T).Name);
    }
    static string Digest(byte[] bytes)
    {
        using(var hash=SHA256.Create())return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-","");
    }
    static void Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),"download-test-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var items=ModelDownloads.Recommended;
            Check(items.Length==3 && items.Count(i=>i.Translation)==1 && items.Sum(i=>i.Bytes)==4923696640L &&
                items.All(i=>i.Sha256.Length==64 && i.Url.StartsWith("https://huggingface.co/") &&
                             i.Url.EndsWith("/"+i.Name)), "Three pinned HTTPS assets with 64-bit totals");
            items[0]=null;
            Check(ModelDownloads.Recommended[0]!=null,"Catalog cannot be replaced by callers");

            var payload=new byte[2*1024*1024+45];
            new Random(42).NextBytes(payload);
            var item=new ModelAsset("test.gguf","https://example.invalid/test.gguf",payload.Length,Digest(payload),true);
            string path=Path.Combine(dir,item.Name),cache=path+".partial";
            var none=CancellationToken.None;
            ModelDownloads.Transport noNetwork=delegate{throw new InvalidOperationException("Unexpected transfer");};
            var original=(byte[])payload.Clone();
            original[0]^=1;
            File.WriteAllBytes(path,original);
            Expect<ArgumentException>(()=>ModelDownloads.Download(item,dir,null,none));
            Check(File.ReadAllBytes(path).SequenceEqual(original),"Only catalog downloads are public");
            ModelDownloads.Transport send=delegate(long offset,ModelDownloads.ReadResponse read){
                using(var stream=new MemoryStream(payload)){
                    stream.Position=offset;
                    read(stream,206,item.Bytes-offset,"bytes "+offset+"-"+(item.Bytes-1)+"/"+item.Bytes);
                }
            };
            using(var stop=new CancellationTokenSource()){
                Expect<OperationCanceledException>(()=>ModelDownloads.DownloadCore(item,dir,
                    n=>{if(n>=1024*1024)stop.Cancel();},stop.Token,send));
            }
            long partial=new FileInfo(cache).Length;
            Check(partial>0 && partial<item.Bytes && File.ReadAllBytes(path).SequenceEqual(original),
                "Cancellation retains a partial file and preserves the existing model");
            Expect<InvalidDataException>(()=>ModelDownloads.DownloadCore(item,dir,null,none,
                (offset,read)=>read(Stream.Null,206,item.Bytes-offset,"bytes 0-1/2")));
            Check(new FileInfo(cache).Length==partial,"Reject misaligned ranges without appending");
            long seen=-1;
            ModelDownloads.DownloadCore(item,dir,n=>{if(n<seen || n>item.Bytes)throw new Exception("Bad progress");seen=n;},
                none,(offset,read)=>{Check(offset==partial,"Request the remaining bytes");send(offset,read);});
            Check(seen==item.Bytes && !File.Exists(cache) && File.ReadAllBytes(path).SequenceEqual(payload),
                "Resume with cumulative progress and publish only verified bytes");
            seen=-1;
            ModelDownloads.DownloadCore(item,dir,n=>seen=n,none,noNetwork);
            Check(seen==item.Bytes,"Reuse an existing verified model without downloading");

            File.WriteAllBytes(path,original);
            Expect<InvalidDataException>(()=>ModelDownloads.DownloadCore(item,dir,null,none,delegate(long offset,ModelDownloads.ReadResponse read){
                using(var stream=new MemoryStream(original))read(stream,200,item.Bytes,null);
            }));
            Check(File.ReadAllBytes(path).SequenceEqual(original) && new FileInfo(cache).Length==0,
                "Digest mismatch never overwrites existing data or leaves a corrupt resume offset");
            File.WriteAllBytes(cache,new byte[512]);
            ModelDownloads.DownloadCore(item,dir,null,none,delegate(long offset,ModelDownloads.ReadResponse read){
                using(var stream=new MemoryStream(payload))read(stream,200,item.Bytes,null);
            });
            Check(File.ReadAllBytes(path).SequenceEqual(payload),"Handle servers ignoring Range");
            File.Move(path,cache);
            ModelDownloads.DownloadCore(item,dir,null,none,noNetwork);
            Check(!File.Exists(cache) && File.ReadAllBytes(path).SequenceEqual(payload),
                "Finish a previously verified full-length partial without network");

            File.Delete(path);
            int attempts=0;
            ModelDownloads.DownloadCore(item,dir,null,none,delegate(long offset,ModelDownloads.ReadResponse read){
                if(++attempts==1){
                    using(var stream=new MemoryStream(payload,0,256))read(stream,200,item.Bytes,null);
                }else{
                    Check(offset==256,"Retry a dropped connection at the last received byte");
                    send(offset,read);
                }
            });
            Check(attempts==2 && File.ReadAllBytes(path).SequenceEqual(payload),"Retry and verify completed download");
        }
        finally{Directory.Delete(dir,true);}
    }
}
