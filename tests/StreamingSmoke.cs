using System;
using System.Collections.Generic;
using System.IO;
using System.Text.RegularExpressions;

class StreamingSmoke
{
    static void Main()
    {
        var files=R2Files.Find();
        if(files==null)throw new InvalidOperationException("Select a downloaded local R2T2 model in LazyTyper.");
        var audio=SpeechSmoke.MakeClip();
        var steps=new List<SpeechStep>();
        var model=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine","silero_vad.onnx");
        using(var gate=new SpeechGate(Path.Combine(Path.GetDirectoryName(LazySpeech.FindMcp()),"onnxruntime.dll"),model))
        {
            var detector=new StreamSegments(steps.Add,gate);
            detector.Append(new short[16000]);
            if(steps.Count>0)throw new InvalidOperationException("VAD opened on silence.");
            detector.Append(audio);
            detector.Append(new short[16000]);
        }
        if(steps.Count<3||!steps[steps.Count-1].Final)throw new InvalidOperationException("No speech boundaries.");
        using(var decoder=new R2Decoder(files.Speech,files.Projector))
        {
            int segment=-1, previews=0;
            string previous="", full="";
            foreach(var s in steps){
                if(s.Segment!=segment){previous="";segment=s.Segment;decoder.Reset();}
                string text=decoder.Update(s.Samples,s.Final);
                if(!text.StartsWith(previous,StringComparison.Ordinal))
                    throw new InvalidOperationException("Previously committed prefix was revised.");
                previous=text;
                if(s.Final)full+=" "+text;
                else if(decoder.Preview.Length>0)previews++;
            }
            Console.WriteLine("{0} steps, {1} partial hypotheses, final:{2}",steps.Count,previews,full);
            if(previews<2 || !Regex.IsMatch(full,"(?i)hello.*game"))
                throw new InvalidOperationException("Missing partials or unexpected speech result.");
        }
    }
}
