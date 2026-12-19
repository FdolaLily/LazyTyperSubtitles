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

    static List<SpeechStep> Detect(short[] audio,bool balanced=false)
    {
        var steps=new List<SpeechStep>();
        var model=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","silero_vad.onnx");
        using(var gate=new SpeechGate(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","onnxruntime.dll"),model))
        {
            var detector=new StreamSegments(steps.Add,gate,balanced?"balanced":"stream",true);
            detector.Append(new short[16000]);
            if(steps.Count>0)throw new InvalidOperationException("VAD opened on silence.");
            detector.Append(audio);
            detector.Append(new short[16000]);
        }
        if(steps.Count<3||!steps[steps.Count-1].Final)throw new InvalidOperationException("No speech boundaries.");
        return steps;
    }

    static void CheckFastLoop(R2Decoder decoder,bool balanced)
    {
        var audio=SpeechSmoke.MakeClip("Hamilton takes the lead and Norris is closing the gap on fresh tyres as they head down the straight into turn one",5);
        int start=Array.FindIndex(audio,x=>Math.Abs((int)x)>90);
        int end=Array.FindLastIndex(audio,x=>Math.Abs((int)x)>90);
        var lap=audio.Skip(Math.Max(0,start-240)).Take(end-start+480).ToArray();
        var steps=Detect(lap.Concat(lap).Concat(lap).ToArray(),balanced);
        var lines=new List<string>();
        int early=0;
        foreach(var group in steps.GroupBy(s=>s.Segment)){
            decoder.Reset("en",balanced?"balanced":"stream",balanced);
            var phrases=new CaptionPhrases();
            var segment=new List<string>();
            string stable="";
            foreach(var step in group){
                string next=Regex.Replace(decoder.Update(step.Samples,step.Final),@"\s+"," ").Trim();
                if(!next.StartsWith(stable,StringComparison.Ordinal) || next.Contains("Hot words"))
                    throw new InvalidOperationException("ASR revised committed text or echoed vocabulary.");
                stable=next;
                string preview=balanced?null:Regex.Replace(decoder.Preview,@"\s+"," ").Trim();
                if(!balanced && !step.Final && stable.Length>0 && stable.Length<preview.Length &&
                    Char.IsLetterOrDigit(stable[stable.Length-1]) && Char.IsLetterOrDigit(preview[stable.Length]))
                    throw new InvalidOperationException("Streaming English committed half a word.");
                foreach(var phrase in phrases.Read(step,stable,"en",true,preview)){
                    if(phrase.Step.Complete && phrase.Text.Length!=0){
                        segment.Add(phrase.Text);
                        if(!step.Final)early++;
                    }else if(!balanced && !step.Final && (String.Join(" ",segment)+" "+phrase.Text).Trim()!=preview)
                        throw new InvalidOperationException("Stream draft lost or repeated part of the preview.");
                }
            }
            if(String.Join(" ",segment)!=stable)throw new InvalidOperationException("Lost or duplicated ASR text after splitting.");
            lines.AddRange(segment);
        }
        Console.WriteLine("{0} fast loop x3 ({1} ms each), {2} windows, {3} phrases ({4} early): {5}",
            balanced?"Balanced":"Stream",lap.Length/16,steps.Count(s=>s.Final),lines.Count,early,String.Join(" / ",lines));
        if(!balanced && early==0)throw new InvalidOperationException("No stream phrase committed before the audio final.");
        if(lines.Count<5 || lines.Any(s=>s.Split(' ').Length>14) ||
            lines.Count(s=>Regex.IsMatch(s,@"(?i)\b(?:lead|gap)\b"))<3 ||
            lines.Count(s=>Regex.IsMatch(s,@"(?i)\bturn (?:one|1)\b"))<2)
            throw new InvalidOperationException("Fast repeated commentary missing or merged.");
    }

    static void CheckClip(R2Decoder decoder,List<SpeechStep> steps,string source,bool chinese,bool afterRace=false)
    {
        int segment=-1, previews=0;
        string previous="", full="",detected="";
        foreach(var s in steps){
            if(s.Segment!=segment){
                previous="";segment=s.Segment;
                if(source=="en")decoder.Reset();
                else decoder.Reset(source,source=="auto"?"balanced":"stream",afterRace);
                if(decoder.Preview.Length!=0)throw new InvalidOperationException("Stale preview after reset.");
                if(source=="auto" && decoder.Language.Length!=0)throw new InvalidOperationException("Stale language after reset.");
            }
            string text=decoder.Update(s.Samples,s.Final);
            string preview=decoder.Preview;
            if(Regex.IsMatch(text+" "+preview,"language|asr_text",RegexOptions.IgnoreCase))
                throw new InvalidOperationException("ASR metadata leaked into "+source+" output.");
            if(!text.StartsWith(previous,StringComparison.Ordinal))
                throw new InvalidOperationException("Previously committed prefix was revised.");
            previous=text;
            if(s.Final){
                full+=" "+text;
                if(text.Length>0)detected=CaptionLanguages.PhraseSource(source,decoder.Language,text);
            }
            else if(preview.Length>0)previews++;
        }
        Console.WriteLine("{0} -> {1}: {2} steps, {3} partial hypotheses, final:{4}",
            chinese?"Chinese":"English",source,steps.Count,previews,full);
        // Allow common homophones and traditional variants in the Chinese sample.
        string han=Regex.Replace(full,@"[^\u3400-\u9fff]","");
        bool recognized=chinese
            ? new[]{"今天","天[气氣]","一起","公[园園圆圓]","散[步布]"}.Count(pattern=>Regex.IsMatch(han,pattern))>=3
            : Regex.IsMatch(full,"(?i)hello.*game");
        if(previews<2 || !recognized || detected!=(chinese?"zh":"en"))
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
            // Exercise the native language-token selection on a deliberately
            // empty window. The VAD normally keeps silence out of this path.
            decoder.Reset("auto");
            bool retried;
            decoder.Update(new short[80000],true,null,true,out retried);
            if(!retried || !CaptionLanguages.R2Languages().Any(code=>code!="auto" &&
                    CaptionLanguages.AsrName(code)==decoder.Language))
                throw new InvalidOperationException("Missing R2T2 retry language.");
            decoder.Reset("auto");
            string speech=decoder.Update(SpeechSmoke.MakeClip(),true,"ja",false,out retried);
            if(retried || !Regex.IsMatch(speech,"(?i)hello.*game"))
                throw new InvalidOperationException("Recent language must never override clear English.");
            decoder.Reset("auto");
            speech=decoder.Update(SpeechSmoke.MakeClip(),true,"ja",false,out retried,true);
            if(decoder.AcceptedJapanese || retried || !Regex.IsMatch(speech,"(?i)hello.*game"))
                throw new InvalidOperationException("Sustained audio must preserve a clear switch to English.");
            Console.WriteLine("Automatic retry and new language onset passed.");
            CheckClip(decoder,english,"en",false);
            CheckClip(decoder,english,"auto",false);
            CheckFastLoop(decoder,true);
            CheckFastLoop(decoder,false);
            if(chinese==null)Console.WriteLine("SKIP Chinese cases: no installed Chinese voice.");
            else {
                var steps=Detect(chinese);
                CheckClip(decoder,steps,"auto",true,true);
                CheckClip(decoder,english,"auto",false);
                CheckClip(decoder,steps,"zh",true);
            }
        }
    }
}
