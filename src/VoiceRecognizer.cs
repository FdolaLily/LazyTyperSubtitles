using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

// The dictation worker owns this decoder. Never send microphone samples to
// the optional subtitle host, or feed them into a running caption session.
internal sealed class VoiceRecognizer : IDisposable
{
    readonly PersonalLexicon personal;
    SpeechGate gate;
    R2Decoder decoder;
    string revision;

    internal VoiceRecognizer(PersonalLexicon personal=null){this.personal=personal;}

    const int Frame=SpeechGate.FrameSize, MaxFrames=12*16000/Frame;

    // Once the recording is complete we can look ahead for the best pause
    // in the second half of a window, instead of cutting at every short dip.
    static int Cut(short[] pcm,bool[] voiced,int start)
    {
        int end=start+MaxFrames;
        if(end>=voiced.Length)return voiced.Length;
        int cut=end,quiet=0,best=0;
        long minimum=Int64.MaxValue;
        for(int i=start+MaxFrames/2;i<end;i++){
            quiet=voiced[i]?0:quiet+1;
            if(quiet>=5 && quiet>=best){
                best=quiet;
                cut=i+1-quiet/2;
            }else if(best==0 && i>=end-64){
                // Continuous speech without a VAD gap. Prefer the softest
                // 32 ms in the last two seconds to a fixed time boundary.
                long energy=0;
                for(int j=i*Frame;j<(i+1)*Frame;j++)energy+=pcm[j]*pcm[j];
                if(energy<minimum){minimum=energy;cut=i;}
            }
        }
        return cut;
    }

    List<short[]> Detect(short[] pcm,CancellationToken stop)
    {
        var clips=new List<short[]>();
        int frames=(pcm.Length+Frame-1)/Frame,active=0;
        var voiced=new bool[frames];
        var block=new short[Frame];
        for(int i=0;i<frames;i++){
            stop.ThrowIfCancellationRequested();
            int n=Math.Min(Frame,pcm.Length-i*Frame);
            Array.Copy(pcm,i*Frame,block,0,n);
            if(n<Frame)Array.Clear(block,n,Frame-n);
            active=gate.Score(block)>=(active==0?.50f:.30f)?active+1:0;
            if(active<3)continue;
            // Use the original samples exactly once for ordinary dictation.
            // Pauses, punctuation and repetitions belong to one sentence.
            if(frames<=MaxFrames){clips.Add(pcm);return clips;}
            voiced[i-2]=voiced[i-1]=voiced[i]=true;
        }
        for(int start=0;start<frames;){
            int first=Array.IndexOf(voiced,true,start);
            if(first<0)break;
            start=Math.Max(start,first-8);
            int end=Cut(pcm,voiced,start);
            int last=Array.LastIndexOf(voiced,true,end-1,end-start);
            int limit=Math.Min(pcm.Length,Math.Min(end,last+9)*Frame);
            var clip=new short[limit-start*Frame];
            Array.Copy(pcm,start*Frame,clip,0,clip.Length);
            clips.Add(clip);
            start=end;
        }
        return clips;
    }

    static void Append(StringBuilder output,string text)
    {
        text=Regex.Replace(text,@"\s+"," ").Trim();
        if(!CaptionService.IsSpeech(text) || text.Contains("<|") || text.Contains("<asr_text>"))return;
        if(output.Length!=0){
            char last=output[output.Length-1];
            // Preserve word spacing across pauses without splitting CJK text.
            if(last<'\u3000' && text[0]<'\u3000' && Char.IsLetterOrDigit(text[0]))output.Append(' ');
        }
        output.Append(text);
    }

    // Can be called while capture is starting to overlap model loading with
    // speech. Check the file revisions again at release, after any rescan.
    internal void Prepare(Preferences prefs)
    {
        string id;
        var files=ModelSources.Resolve(prefs.AsrPath,ModelSources.DefaultAsrFolder,
            ModelSources.Portable?null:TranslationModel.Folder,out id);
        if(decoder!=null && (files==null || files.Revision!=revision))Dispose();
        if(files==null)throw new InvalidOperationException("请在“模型”中选择包含 R2T2 和 mmproj 的听写目录。");
        if(decoder!=null)return;
        if(!LocalQwen.RuntimeReady())throw new InvalidOperationException("请安装 x64 版 Microsoft Visual C++ 运行库。");
        string engine=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"engine");
        try{gate=new SpeechGate(engine,Path.Combine(engine,"silero_vad.onnx"));}
        catch(Exception e){throw new InvalidOperationException("人声检测失败，请检查引擎目录和 Silero 模型。",e);}
        try{
            decoder=new R2Decoder(files);
            revision=files.Revision;
        }
        catch(Exception e){Dispose();throw new InvalidOperationException("R2T2 加载失败，请检查听写模型和引擎。",e);}
    }

    internal string Recognize(Preferences prefs,short[] pcm,CancellationToken stop)
    {
        stop.ThrowIfCancellationRequested();
        if(pcm.Length==0)return "";
        Prepare(prefs);
        List<short[]> clips;
        try{clips=Detect(pcm,stop);}
        catch(OperationCanceledException){throw;}
        catch(Exception e){throw new InvalidOperationException("人声检测失败，请检查引擎目录和 Silero 模型。",e);}
        finally{gate.Reset();}
        if(clips.Count==0)return "";
        var snapshot=personal??PersonalLexicon.Current;
        var output=new StringBuilder();
        try{
            foreach(var clip in clips){
                stop.ThrowIfCancellationRequested();
                decoder.Reset("auto","sentence",false);
                Append(output,decoder.Update(clip,true));
            }
        }
        catch(OperationCanceledException){throw;}
        catch(Exception e){
            Dispose();
            throw new InvalidOperationException("本地语音识别失败，请检查 R2T2 模型和引擎。",e);
        }
        finally{if(decoder!=null)decoder.Reset("auto");}
        stop.ThrowIfCancellationRequested();
        return CaptionLexicon.ApplyPersonal(output.ToString(),snapshot);
    }

    public void Dispose()
    {
        if(gate!=null)gate.Dispose();
        gate=null;
        if(decoder!=null)decoder.Dispose();
        decoder=null;
        revision=null;
    }
}
