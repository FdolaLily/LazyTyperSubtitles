using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// Only synthesized speech. No microphone, keyboard, clipboard, history,
// personal dictionary, saved caption preferences or translation model.
internal static class VoiceComparison
{
    sealed class Results
    {
        readonly string name;
        readonly Func<short[],string> transcribe;
        readonly List<long> warm=new List<long>();
        int count,missing,matches;
        long first;

        internal Results(string label,Func<short[],string> listen){name=label;transcribe=listen;}

        internal string Run(short[] pcm,string expected)
        {
            var watch=Stopwatch.StartNew();
            string text=transcribe(pcm);
            watch.Stop();
            long ms=watch.ElapsedMilliseconds;
            string actual=Normalize(text);
            if(count++==0)first=ms;
            else if(actual.Length>0)warm.Add(ms);
            if(actual.Length==0)missing++;
            if(actual==expected)matches++;
            Console.WriteLine("  {0} {1} ms  {2}  {3}",name,ms,
                actual.Length==0?"漏句":actual==expected?"相符":"有差异",text);
            return text;
        }

        internal void Summary()
        {
            warm.Sort();
            int n=warm.Count;
            string median=n==0?"无数据":((warm[(n-1)/2]+warm[n/2])/2.0).ToString("0.#")+" ms";
            Console.WriteLine("{0}  相符 {1}/{2}，漏句 {3}，首句 {4} ms，后续非空中位数 {5}（{6} 条）",
                name,matches,count,missing,first,median,n);
        }
    }

    static string Normalize(string text)
    {
        return Regex.Replace(text.Normalize(NormalizationForm.FormKC).ToLowerInvariant(),@"[\s\p{P}]","");
    }

    static short[] Join(short[] first,short[] last)
    {
        return first.Concat(new short[16000]).Concat(last).ToArray();
    }

    static int Main()
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        try{
            var files=R2Files.Find();
            if(files==null || !CaptionService.CanShare(files.Id))
                throw new InvalidOperationException("请先启动 LazyTyper，确认使用本地 R2T2 且两个程序的模型型号一致。");
            var prefs=new Preferences{AsrPath=Path.GetDirectoryName(files.Speech)};
            using(var host=new LazySpeech(files.Id))
            using(var voice=new VoiceRecognizer(new PersonalLexicon(new PersonalEntry[0],null))){
                var lazy=new Results("LazyTyper",pcm=>host.Transcribe(pcm,"auto"));
                var local=new Results("语音输入",pcm=>voice.Recognize(prefs,pcm,CancellationToken.None));
                Console.WriteLine("{0}，自动识别，16 kHz 单声道合成语音。只计提交完整音频到返回定稿，首句含初始化，宿主可能已预热。",files.Id);
                Console.WriteLine("按 NFKC 归一化，忽略大小写、标点和空白，保留数字写法。漏句指整条没有文字。");
                int total=0,agree=0,exact=0;
                Action<string,short[]> compare=(reference,pcm)=>{
                    if(!CaptionService.CanShare(files.Id) || !SameFiles(files))
                        throw new InvalidOperationException("本地模型或 LazyTyper 运行状态已变化，已停止对照。");
                    Console.WriteLine("{0:D2}  {1:0.00} 秒  参考  {2}",++total,pcm.Length/16000.0,reference);
                    string expected=Normalize(reference);
                    string baseline=lazy.Run(pcm,expected);
                    string result=local.Run(pcm,expected);
                    if(Normalize(baseline).Length!=0 && Normalize(baseline)==Normalize(result)){
                        agree++;
                        if(baseline==result)exact++;
                    }
                };
                foreach(var text in new[]{
                    "Hello everyone. Today we are playing a new game together.",
                    "All right.", "Please do not close this window.", "The ticket number is 42.",
                    "Open the project on GitHub.", "Wait, wait, wait for me."
                })compare(text,SpeechSmoke.MakeClip(text));
                compare("Bring the notebook. Leave the door open.",
                    Join(SpeechSmoke.MakeClip("Bring the notebook."),SpeechSmoke.MakeClip("Leave the door open.")));
                const string first="今天天气很好，我们一起去公园散步。";
                var chinese=SpeechSmoke.MakeClip(first,0,"zh");
                if(chinese==null)Console.WriteLine("缺少中文合成语音，跳过中文和混合语种样本。");
                else{
                    compare(first,chinese);
                    foreach(var text in new[]{
                        "好的。","请不要修改这份文件。","会议室在第八层，房间号是305。","等一下，等一下，我还没说完。",
                        "这段代码需要重新编译。","打开浏览器，先看一下今天的天气预报，然后帮我查一查明天上午从北京出发到上海的高铁还有没有座位。"
                    })compare(text,SpeechSmoke.MakeClip(text,0,"zh"));
                    compare("请打开编辑器。Visual Studio Code.",
                        Join(SpeechSmoke.MakeClip("请打开编辑器。",0,"zh"),SpeechSmoke.MakeClip("Visual Studio Code.")));
                }
                lazy.Summary();
                local.Summary();
                Console.WriteLine("两边非空，原样一致 {0}/{2}，归一化一致 {1}/{2}。",exact,agree,total);
            }
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine("对照未完成。"+e.Message);return 1;}
    }

    static bool SameFiles(R2Files expected)
    {
        var current=R2Files.Find();
        return current!=null && current.Revision==expected.Revision;
    }
}
