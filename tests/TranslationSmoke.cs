using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Run scripts/test.ps1 with the selected Qwen GGUF path.
class TranslationSmoke
{
    static void VerifyLanguage(LocalQwen model, string input, string source, string target, string filter, string expected)
    {
        string result = model.Translate(input, source, target, filter);
        Console.WriteLine("{0} -> {1} ({2}): {3}", source, target, filter, result);
        if (!Regex.IsMatch(result, expected) || Regex.IsMatch(result, @"(?i)<[/\w|]|/no_think|/think|思考过程|^分析[:：]|^翻译[:：]|\r|\n"))
            throw new InvalidOperationException("Unexpected translation into " + target);
    }

    static string Verify(LocalQwen model, string source, string expected)
    {
        var timer = Stopwatch.StartNew();
        string result = model.Translate(source);
        Console.WriteLine("{0,5} ms  {1} -> {2}", timer.ElapsedMilliseconds, source, result);
        if (String.IsNullOrWhiteSpace(result) ||
            !Regex.IsMatch(result, @"[\u3400-\u9fff]") ||
            !Regex.IsMatch(result, expected) ||
            Regex.IsMatch(result, @"(?i)<[/\w|]|/no_think|/think|思考过程|^分析[:：]|^翻译[:：]|\r|\n"))
            throw new InvalidOperationException("Invalid translation, missing key term or leaked control tokens.");
        return result;
    }

    public static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;
        if (args.Length != 1 || !Path.IsPathRooted(args[0]) || !File.Exists(args[0]))
        {
            Console.Error.WriteLine("Usage: TranslationSmoke.exe <absolute-path-to-Qwen-GGUF>");
            return 2;
        }
        try
        {
            const string line = "I left my red backpack at the train station.";
            for (int pass=1; pass<=2; pass++)
            {
                var timer = Stopwatch.StartNew();
                var model = new LocalQwen(args[0]);
                using (model)
                {
                    Console.WriteLine("Load {0} in {1} ms on {2}", pass, timer.ElapsedMilliseconds, model.DeviceName);
                    if (model.Translate("  \r\n ") != String.Empty)
                        throw new InvalidOperationException("Expected empty output for silence.");
                    Verify(model, line, "红.*包");
                    Verify(model, "Chat, where did that blue car go?", "蓝.*车");
                    Verify(model, "Do not open the door!", "门");
                    string phrase=SpeechCleanup.English("Uh, chat, I, I can't find the blue key, bro.",true);
                    string caption=SpeechCleanup.Chinese(Verify(model, phrase, "蓝.*钥匙"));
                    if(!Regex.IsMatch(caption,"不|没|无法") || Regex.IsMatch(caption,"嗯|呃|兄弟|弹幕"))
                        throw new InvalidOperationException("Expected a concise negative answer without fillers.");
                    if (pass == 1)
                    {
                        using(var lexicon=new CaptionLexicon()){
                            lexicon.Begin(0,false,new PersonalLexicon(new[]{new PersonalEntry("River Seven","River7","七号河")},null));
                            var named=lexicon.Apply("I didn't go to River Seven.","en",true);
                            string result=CaptionService.Translate(model,named.Text,new Preferences{Target="zh",Filter="normal"},"en",named);
                            Console.WriteLine("Personal term in a negative sentence -> {0}",result);
                            if(!result.Contains("七号河") || !Regex.IsMatch(result,"没|未|不") || result.Contains("术语表"))
                                throw new InvalidOperationException("Lost a personal translation or negation.");
                        }
                        if (model.Translate(line,"en","original","off") != line || model.Translate(line,"en","en","normal") != line)
                            throw new InvalidOperationException("Original text changed in pass-through mode.");
                        VerifyLanguage(model, "请打开车门。", "zh", "zh-Hant", "normal", "請打開車門");
                        VerifyLanguage(model, "请关门。", "zh", "en", "off", @"(?i)\bdoor\b");
                        VerifyLanguage(model, "Please close the door.", "en", "ja", "light", @"[\u3041-\u30ff]");
                        VerifyLanguage(model, "Please close the door.", "en", "ko", "normal", @"[\uac00-\ud7a3]");
                        VerifyLanguage(model, "Please close the door.", "auto", "zh-Hant", "strong", "門");
                        Verify(model, "Hamilton did not pit on lap 42.", @"(?=.*(?:42|四十二)\s*圈)(?=.*(?:未|没|不).*(?:进站|进维修))");
                        VerifyLanguage(model, "The safety car is 0.5 seconds ahead.", "auto", "zh", "normal",
                            @"(?=.*安全车)(?=.*(?:领先|在前|快))(?=.*(?:0\.5|零点五|半)\s*秒)");
                        Verify(model, "as they head down the straight into turn one.", @"直(?:道|线).*(?:一|1)\s*(?:号|个)?弯");
                    }
                    Verify(model, line, "红.*包");
                }
                model.Dispose();
                try { model.Translate(line); }
                catch (ObjectDisposedException) { continue; }
                throw new InvalidOperationException("A disposed translator was reused.");
            }
            Console.WriteLine("Translation and reload checks passed.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
