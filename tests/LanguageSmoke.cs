using System;
using System.Linq;
using System.Text;

// Offline checks. No desktop app, GPU, user settings or microphone required.
internal static class LanguageSmoke
{
    static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    static void CheckCodes(string[] codes, bool source)
    {
        Check(codes.Distinct().Count() == codes.Length, "Duplicate menu entry");
        Check(codes.Contains("auto") == source && codes.Contains("original") != source, "Invalid special option");
        foreach (string code in codes)
        {
            Check(CaptionLanguages.Name(code) != code, "Unknown label " + code);
            if (code != "auto" && code != "original")
                Check(CaptionLanguages.AsrName(code).Length != 0, "Missing language name " + code);
        }
    }

    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        try
        {
            foreach (string id in new[] { "r2t2-q4", "r2t2-q8", "qwen3-asr", "qwen3-asr-1.7b", "paraformer-en", "paraformer-zh",
                "x-asr-streaming-zh-en", "whisper-cpp-turbo", "whisper-cpp-tiny.en", "sensevoice", "funasr-nano-llm-gguf",
                "funasr-mlt-nano", null, "unknown" })
                CheckCodes(CaptionLanguages.Sources(id), true);
            Check(CaptionLanguages.Sources("r2t2-q4").Length == 12, "R2T2 languages");
            Check(CaptionLanguages.Sources("qwen3-asr-1.7b").Length == 31, "Qwen ASR languages");
            Check(CaptionLanguages.Sources("funasr-mlt-nano").Length == 32, "Fun ASR MLT languages");
            Check(CaptionLanguages.Sources("unknown").SequenceEqual(new[] { "auto" }), "Unknown ASR fallback");
            Check(!CaptionLanguages.Sources("paraformer-en").Contains("zh"), "English-only model");
            Check(!CaptionLanguages.Sources("funasr-nano-llm-gguf").Contains("ko"), "Wrong Nano checkpoint");
            Check(CaptionLanguages.Sources("sensevoice").Contains("yue"), "Cantonese missing");
            Check(CaptionLanguages.AsrName("ja") == "Japanese" && CaptionLanguages.AsrName("auto") == "", "ASR markers");
            Check(CaptionLanguages.Targets(null).SequenceEqual(new[] { "original" }), "Missing model");
            foreach (string name in new[] { "Qwen2.5-3B", "Qwen3-8B", "Qwen3.5-4B" })
            {
                var targets = CaptionLanguages.TargetsForModel(name);
                CheckCodes(targets, false);
                foreach (string code in new[] { "zh", "zh-Hant", "en", "ja", "ko" })
                    Check(targets.Contains(code), "Missing target " + code);
                foreach (string code in targets.Where(c => c != "original"))
                    Check(LocalQwen.TranslationPrompt("auto",code,"normal").Contains(CaptionLanguages.Name(code)), "Missing target label");
            }
            Check(new[] { "off", "light", "normal", "strong" }.Select(f => LocalQwen.TranslationPrompt("en","zh",f)).Distinct().Count()==4,
                "Expected four different filter instructions");
            var pcm = new short[160];
            Check(!LazySpeech.TranscriptionArguments(pcm,"auto").ContainsKey("language"), "MCP auto must omit language");
            Check((string)LazySpeech.TranscriptionArguments(pcm,"ja")["language"] == "ja", "MCP explicit language");
            Check(LocalQwen.ChineseScript("请打开车门。", "zh-Hant") == "請打開車門。", "Traditional script");
            Check(LocalQwen.ChineseScript("請打開車門。", "zh") == "请打开车门。", "Simplified script");
            Console.WriteLine("Language menu, prompt, script mapping and MCP request checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
