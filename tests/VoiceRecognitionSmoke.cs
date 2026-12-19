using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;

internal static class VoiceRecognitionSmoke
{
    internal static void Check(short[] chinese)
    {
        var files=R2Files.Find();
        var prefs=new Preferences{
            AsrPath=Path.GetDirectoryName(files.Speech),ShareAsr=true,
            Source="ja",Target="zh",Filter="strong"
        };
        var personal=new PersonalLexicon(new[]{
            new PersonalEntry("river","Stream","溪流"),
            new PersonalEntry("river seven","River7","河流七号"),
            new PersonalEntry("River7","Other","其他")
        },null);
        if(CaptionLexicon.ApplyPersonal("river seven, rivers, river!",personal)!="River7, rivers, Stream!")
            throw new InvalidOperationException("Unexpected alias, translation or repeated correction in dictation.");

        using(var voice=new VoiceRecognizer(personal)){
            voice.Prepare(prefs);
            if(voice.Recognize(prefs,new short[32123],CancellationToken.None)!="")
                throw new InvalidOperationException("Dictation emitted text on silence.");
            var english=SpeechSmoke.MakeClip();
            var repeated=english.Concat(new short[16000]).Concat(english).ToArray();
            string words=voice.Recognize(prefs,repeated,CancellationToken.None);
            if(Regex.Matches(words,@"(?i)\bhello\b").Count!=2 ||
                Regex.Matches(words,@"(?i)\bgame\b").Count!=2 ||
                Regex.IsMatch(words,@"(?i)asr_text|language|<\||[\r\n]"))
                throw new InvalidOperationException("Dictation lost or duplicated a phrase, or followed caption preferences.");
            var longer=repeated.Concat(new short[16000]).Concat(repeated).ToArray();
            words=voice.Recognize(prefs,longer,CancellationToken.None);
            if(Regex.Matches(words,@"(?i)\bhello\b").Count!=4 || Regex.Matches(words,@"(?i)\bgame\b").Count!=4)
                throw new InvalidOperationException("Long dictation lost or duplicated a phrase.");
            if(voice.Recognize(prefs,new short[32123],CancellationToken.None)!="")
                throw new InvalidOperationException("A previous recording leaked into silence.");
            if(chinese!=null){
                string han=voice.Recognize(prefs,chinese,CancellationToken.None);
                if(!Regex.IsMatch(han,"今天.*公[园園圆圓]") || Regex.IsMatch(han,@"[\u3400-\u9fff] [\u3400-\u9fff]"))
                    throw new InvalidOperationException("Dictation did not switch to Chinese.");
            }
            bool cancelled=false;
            try{voice.Recognize(prefs,english,new CancellationToken(true));}
            catch(OperationCanceledException){cancelled=true;}
            if(!cancelled)throw new InvalidOperationException("Dictation ignored cancellation.");
            prefs.AsrPath=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,Guid.NewGuid().ToString("N"));
            bool missing=false;
            try{voice.Recognize(prefs,english,CancellationToken.None);}
            catch(InvalidOperationException){missing=true;}
            if(!missing)throw new InvalidOperationException("Dictation reused an invalidated model.");
        }
        Console.WriteLine("Local dictation passed (silence, repeated speech, aliases, cancellation, model selection).");
    }
}
