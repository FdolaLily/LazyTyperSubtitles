using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

// Build alongside LocalQwen.cs and place the vendor/engine folder beside this test.
class TranslationSmoke
{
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
