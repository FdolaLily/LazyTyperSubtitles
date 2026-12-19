using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Text.RegularExpressions;

class StreamingSmoke
{
    // Synthesize straight to memory. Some Windows installations have only an English voice.
    static short[] MakeChineseClip()
    {
        using(var audio=new MemoryStream())
        using(var synth=new SpeechSynthesizer())
        {
            var voice=synth.GetInstalledVoices()
                .Where(v=>v.Enabled && v.VoiceInfo.Culture.TwoLetterISOLanguageName=="zh")
                .OrderByDescending(v=>v.VoiceInfo.Culture.Name=="zh-CN").FirstOrDefault();
            if(voice==null)return null;
            synth.SetOutputToAudioStream(audio,new SpeechAudioFormatInfo(16000,
                AudioBitsPerSample.Sixteen,AudioChannel.Mono));
            synth.SelectVoice(voice.VoiceInfo.Name);
            synth.Speak("今天天气很好，我们一起去公园散步。");
            synth.SetOutputToNull();
            byte[] bytes=audio.ToArray();
            if(bytes.Length==0 || bytes.Length%2!=0)throw new InvalidDataException("Invalid synthetic Chinese audio.");
            var pcm=new short[bytes.Length/2];
            Buffer.BlockCopy(bytes,0,pcm,0,bytes.Length);
            return pcm;
        }
    }

    static List<SpeechStep> Detect(short[] audio)
    {
        var steps=new List<SpeechStep>();
        var model=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","silero_vad.onnx");
        using(var gate=new SpeechGate(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","onnxruntime.dll"),model))
        {
            var detector=new StreamSegments(steps.Add,gate);
            detector.Append(new short[16000]);
            if(steps.Count>0)throw new InvalidOperationException("VAD opened on silence.");
            detector.Append(audio);
            detector.Append(new short[16000]);
        }
        if(steps.Count<3||!steps[steps.Count-1].Final)throw new InvalidOperationException("No speech boundaries.");
        return steps;
    }

    static void CheckClip(R2Decoder decoder,List<SpeechStep> steps,string source,bool chinese)
    {
        int segment=-1, previews=0;
        string previous="", full="";
        foreach(var s in steps){
            if(s.Segment!=segment){
                previous="";segment=s.Segment;
                if(source=="en")decoder.Reset();
                else decoder.Reset(source);
                if(decoder.Preview.Length!=0)throw new InvalidOperationException("Stale preview after reset.");
            }
            string text=decoder.Update(s.Samples,s.Final);
            string preview=decoder.Preview;
            if(Regex.IsMatch(text+" "+preview,"language|asr_text",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("ASR metadata leaked into "+source+" output.");
            if(!text.StartsWith(previous,StringComparison.Ordinal))
                throw new InvalidOperationException("Previously committed prefix was revised.");
            previous=text;
            if(s.Final)full+=" "+text;
            else if(preview.Length>0)previews++;
        }
        Console.WriteLine("{0} -> {1}: {2} steps, {3} partial hypotheses, final:{4}",
            chinese?"Chinese":"English",source,steps.Count,previews,full);
        // Allow common homophones and traditional variants in the Chinese sample.
        string han=Regex.Replace(full,@"[^\u3400-\u9fff]","");
        bool recognized=chinese
            ? new[]{"今天","天[气氣]","一起","公[园園圆圓]","散[步布]"}.Count(pattern=>Regex.IsMatch(han,pattern))>=3
            : Regex.IsMatch(full,"(?i)hello.*game");
        if(previews<2 || !recognized)
            throw new InvalidOperationException("Missing partials or unexpected "+source+" speech result.");
    }

    static void Main()
    {
        Console.OutputEncoding=new UTF8Encoding(false);
        var files=R2Files.Find();
        if(files==null)throw new InvalidOperationException("Select a downloaded local R2T2 model in LazyTyper.");
        var english=Detect(SpeechSmoke.MakeClip());
        var chinese=MakeChineseClip();
        using(var decoder=new R2Decoder(files.Speech,files.Projector))
        {
            CheckClip(decoder,english,"en",false);
            CheckClip(decoder,english,"auto",false);
            if(chinese==null)Console.WriteLine("SKIP Chinese cases: no installed Chinese voice.");
            else {
                var steps=Detect(chinese);
                CheckClip(decoder,steps,"zh",true);
                CheckClip(decoder,steps,"auto",true);
            }
        }
    }
}
