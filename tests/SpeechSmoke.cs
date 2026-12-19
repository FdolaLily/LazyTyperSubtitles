using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Speech.AudioFormat;
using System.Speech.Synthesis;
using System.Text;
using System.Text.RegularExpressions;

// Exercises two local MCP calls with an in-memory synthetic voice. No audio device is opened.
internal static class SpeechSmoke
{
    const string Phrase = "Hello everyone. Today we are playing a new game together.";

    internal static short[] MakeClip(string phrase=Phrase,int rate=0,string language="en")
    {
        using (var ms = new MemoryStream())
        using (var synth = new SpeechSynthesizer())
        {
            synth.SetOutputToAudioStream(ms, new SpeechAudioFormatInfo(16000,
                AudioBitsPerSample.Sixteen, AudioChannel.Mono));
            foreach (var voice in synth.GetInstalledVoices().Where(v=>v.Enabled &&
                v.VoiceInfo.Culture.TwoLetterISOLanguageName==language)
                .OrderByDescending(v=>language=="zh" && v.VoiceInfo.Culture.Name=="zh-CN"))
            {
                synth.SelectVoice(voice.VoiceInfo.Name);
                synth.Rate=rate;
                synth.Speak(phrase);
                synth.SetOutputToNull();
                var data = ms.ToArray();
                if (data.Length == 0 || data.Length % 2 != 0) throw new InvalidDataException("Empty or truncated synthetic audio.");
                var samples = new short[data.Length / 2];
                Buffer.BlockCopy(data, 0, samples, 0, data.Length);
                return samples;
            }
            if(language=="zh")return null;
            throw new InvalidOperationException("An installed English System.Speech voice is required.");
        }
    }

    static string Words(string text)
    {
        return Regex.Replace(text.ToLowerInvariant(), "[^a-z]+", " ").Trim();
    }

    static int Main()
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        try
        {
            short[] samples = MakeClip();
            Console.WriteLine("Synthetic English, {0:0.00}s", samples.Length / 16000.0);
            string id=ModelSources.LazyAsrId(TranslationModel.Folder);
            if(!CaptionService.CanShare(id))
                throw new InvalidOperationException("Sharing needs a running LazyTyper and a matching local model.");
            using (var client = new LazySpeech(id))
            {
                for (int i = 1; i <= 2; i++)
                {
                    var timer = Stopwatch.StartNew();
                    string text = client.Transcribe(samples,i==1?"en":"auto");
                    Console.WriteLine("Call {0} ({1} ms): {2}", i, timer.ElapsedMilliseconds, text);
                    if (Words(text) != Words(Phrase)) throw new InvalidDataException("Unexpected words in transcription.");
                }
            }
            return 0;
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine(ex.Message);
            return 1;
        }
    }
}
