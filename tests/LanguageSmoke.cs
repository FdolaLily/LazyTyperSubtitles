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
            Check(CaptionLanguages.PhraseSource("auto","English","He takes the lead.")=="en" &&
                CaptionLanguages.PhraseSource("auto","Spanish","No quiero salir.")=="es" &&
                CaptionLanguages.PhraseSource("auto","Japanese","東京駅")=="ja" &&
                CaptionLanguages.PhraseSource("auto","Chinese","電車はどこですか")=="ja" &&
                CaptionLanguages.PhraseSource("auto","English","안녕하세요")=="ko","Use each utterance's language");
            Check(CaptionLanguages.PhraseSource("en","Chinese","中文")=="en" &&
                CaptionLanguages.PhraseSource("auto","Chinese","Let's go!")=="auto" &&
                CaptionLanguages.PhraseSource("auto","English","你好")=="auto" &&
                CaptionLanguages.PhraseSource("auto",null,"Bonjour")=="auto" &&
                CaptionLanguages.PhraseSource("auto",null,"東京駅")=="auto","Manual hint and uncertain labels");
            Check(CaptionLanguages.PhraseSource("auto","English","这是我们的行李。")=="zh" &&
                CaptionLanguages.PhraseSource("auto","None","你们准备好了吗？")=="zh" &&
                CaptionLanguages.PhraseSource("auto","Chinese","我想说 thank you.")=="auto",
                "Recover Chinese from a conflicting tag without bypassing translation of mixed speech");
            var automatic=new Preferences {Source="auto",Target="zh"};
            Check(CaptionService.Translate(null,"請開門",automatic,"zh")=="请开门" &&
                automatic.Source=="auto" && automatic.Target=="zh","Automatic same-language script conversion");
            automatic.Target="zh-Hant";
            Check(CaptionService.Translate(null,"请开门",automatic,"zh")=="請開門","Automatic Traditional Chinese");
            automatic.Target="es";
            Check(CaptionService.Translate(null,"No quiero salir.",automatic,"es")=="No quiero salir.",
                "Never retranslate a recognized target-language utterance");
            var service=new CaptionService(null,null,null);
            var before=new Preferences();
            service.Configure(before);
            var shared=before.Copy();shared.ShareAsr=true;
            service.Configure(shared);
            Check(!service.Current(0) && service.Current(1),"Sharing switch discards old recognition callbacks");
            service.Configure(before);
            Check(!service.Current(1) && service.Current(2),"Returning to independent recognition resets the session");
            service.Stop();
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
            const string race = "Box, box! Norris is P2 on lap 17.";
            foreach (string source in new[] { "en", "auto" })
            foreach (string target in new[] { "zh", "zh-Hant" })
            {
                string prompt = LocalQwen.TranslationPrompt(source, target, "normal", race);
                Check(prompt.Contains("进站") && prompt.Contains("名次") && prompt.Contains("时间差"), "Missing racing hints");
                Check(!prompt.Contains("杆位") && !prompt.Contains(race), "Unrelated terms or transcript in system prompt");
                string plain = LocalQwen.TranslationPrompt(source, target, "normal", "Press F1 to open the box.");
                Check(!plain.Contains("赛车") && !plain.Contains("游戏主播"), "Incorrect topic after racing clip");
                Check(plain == LocalQwen.TranslationPrompt(source, target, "normal", "The box is on my lap."), "Ambiguous lap");
                Check(prompt == LocalQwen.TranslationPrompt(source, target, "normal", race), "Prompt changed after replay");
            }
            Check(LocalQwen.TranslationPrompt("en", "zh", "normal", "He pits for the undercut on lap 20.").Contains("提前进站"),
                "Missing strategy hint");
            Check(!LocalQwen.TranslationPrompt("en", "ja", "normal", race).Contains("赛车"), "Chinese hints leaked to Japanese");
            string racing=LocalQwen.TranslationPrompt("en","zh","normal","Leclerc is trying to break the tow.");
            Check(racing.Contains("后车") && racing.Contains("尾流"),"Describe the effect on the following car");
            Check(!LocalQwen.TranslationPrompt("en","zh","normal","Please call a tow truck.").Contains("尾流"),
                "Do not use racing jargon for an ordinary tow");
            string gap=LocalQwen.TranslationPrompt("en","zh","light","Norris is closing the gap on fresh tires.");
            Check(gap.Contains("前车") && gap.Contains("使用新胎") &&
                !LocalQwen.TranslationPrompt("en","zh","light","Closing the gap between two estimates.").Contains("前车"),
                "distinguish a racing gap from an ordinary comparison");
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
