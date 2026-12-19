using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Compile with SpeechSmoke.cs and /main:PortableSmoke. Run beside portable.flag.
internal static class PortableSmoke
{
    static readonly string Root = AppDomain.CurrentDomain.BaseDirectory;

    static void CheckModel(string path, string kind)
    {
        string folder = Path.GetFullPath(Path.Combine(Root, "models", kind));
        if (!File.Exists(path) || !String.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),
                folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Expected a model in " + folder + ", got " + path);
        Console.WriteLine("Model: {0}", path);
    }

    static List<SpeechStep> Detect()
    {
        var steps = new List<SpeechStep>();
        string engine = Path.Combine(Root, "engine");
        using (var gate = new SpeechGate(Path.Combine(engine, "onnxruntime.dll"),
                                         Path.Combine(engine, "silero_vad.onnx")))
        {
            var stream = new StreamSegments(steps.Add, gate);
            stream.Append(new short[16000]);
            if (steps.Count != 0) throw new InvalidDataException("Silero detected speech in silence.");
            stream.Append(SpeechSmoke.MakeClip());
            stream.Append(new short[16000]);
        }
        if (steps.Count == 0 || !steps[steps.Count - 1].Final)
            throw new InvalidDataException("Silero did not detect a complete utterance.");
        Console.WriteLine("Silero VAD (CPU): {0} updates", steps.Count);
        return steps;
    }

    static void CheckText(string text, string expected)
    {
        if (String.IsNullOrWhiteSpace(text) || !Regex.IsMatch(text, expected) ||
            Regex.IsMatch(text, @"(?i)<[/\w|]|language|asr_text|/no_think|/think|im_start|im_end|[\r\n\ufffd]|^\s*(translation|assistant|\u7ffb\u8bd1|\u5206\u6790)[:\uff1a]"))
            throw new InvalidDataException("Empty, unexpected or malformed caption: " + text);
    }

    static string Transcribe(R2Files files, List<SpeechStep> steps)
    {
        var sentences = new List<string>();
        using (var decoder = new R2Decoder(files))
        {
            using(var voice=new VoiceRecognizer(new PersonalLexicon(new PersonalEntry[0],null))){
                var options=new Preferences{ShareAsr=true,VoiceEnabled=true};
                string dictated=voice.Recognize(options,SpeechSmoke.MakeClip(),System.Threading.CancellationToken.None);
                CheckText(dictated,@"(?i)\bhello\b.*\bgame\b");
                Console.WriteLine("Portable voice input OK");
            }
            Console.WriteLine("R2T2 device: {0}", decoder.DeviceName);
            int segment = -1;
            foreach (var step in steps)
            {
                if (step.Segment != segment)
                {
                    decoder.Reset("auto","balanced",false);
                    segment = step.Segment;
                }
                string text = decoder.Update(step.Samples, step.Final);
                if (!step.Final) continue;
                CheckText(text, "[a-zA-Z]");
                if(CaptionLanguages.PhraseSource("auto",decoder.Language,text)!="en")
                    throw new InvalidDataException("Unexpected automatic source language.");
                sentences.Add(text.Trim());
            }
        }
        string english = String.Join(" ", sentences);
        Console.WriteLine("English: {0}", english);
        CheckText(english, @"(?i)\bhello\b.*\bgame\b");
        return english;
    }

    public static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            // Fail before discovery if the package would consult the installed profile.
            if (!ModelSources.Portable) throw new InvalidOperationException("Missing portable.flag.");
            var files = R2Files.Find();
            if (files == null || !files.Standalone) throw new InvalidDataException("Missing standalone R2T2.");
            if(ModelSources.MatchesLocalAsr(files.Id,null,false))
                throw new InvalidOperationException("Cannot share on an independent offline installation.");
            CheckModel(files.Speech, "asr");
            CheckModel(files.Projector, "asr");
            var model = TranslationModel.Preferred(null);
            if (model == null) throw new InvalidDataException("Missing portable Qwen model.");
            CheckModel(model.PathName, "translation");
            if (!LocalQwen.RuntimeReady()) throw new InvalidOperationException("Missing x64 VC++ runtime.");

            string english = Transcribe(files, Detect());
            using (var translator = new LocalQwen(model.PathName))
            {
                Console.WriteLine("Qwen device: {0}", translator.DeviceName);
                string chinese = translator.Translate(english, "en", "zh", "normal");
                Console.WriteLine("Chinese: {0}", chinese);
                CheckText(chinese, @"\u6e38\u620f");
            }
            Console.WriteLine("Portable speech and translation checks passed.");
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex);
            return 1;
        }
    }
}
