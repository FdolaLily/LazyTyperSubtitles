using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Recognition and subtitle output are separate capabilities. The menu lists
// common languages, not every dialect or every language the LLM may understand.
internal static class CaptionLanguages
{
    sealed class Language
    {
        public readonly string Label, English;
        public Language(string label, string english) { Label = label; English = english; }
    }

    // Qwen ASR uses the English names in the decoder prefix. LazyTyper MCP
    // takes language codes, not the Chinese display labels or decoder names.
    static readonly Dictionary<string,Language> Languages = new Dictionary<string,Language> {
        {"auto",new Language("自动识别","")}, {"original",new Language("仅原文","")},
        {"zh",new Language("简体中文","Chinese")}, {"zh-Hant",new Language("繁体中文","Traditional Chinese")},
        {"en",new Language("英语","English")}, {"ja",new Language("日语","Japanese")},
        {"ko",new Language("韩语","Korean")}, {"yue",new Language("粤语","Cantonese")},
        {"fr",new Language("法语","French")}, {"de",new Language("德语","German")},
        {"es",new Language("西班牙语","Spanish")}, {"pt",new Language("葡萄牙语","Portuguese")},
        {"it",new Language("意大利语","Italian")}, {"ru",new Language("俄语","Russian")},
        {"ar",new Language("阿拉伯语","Arabic")}, {"vi",new Language("越南语","Vietnamese")},
        {"th",new Language("泰语","Thai")}, {"id",new Language("印尼语","Indonesian")},
        {"tr",new Language("土耳其语","Turkish")}, {"hi",new Language("印地语","Hindi")},
        {"ms",new Language("马来语","Malay")}, {"fil",new Language("菲律宾语","Filipino")},
        {"tl",new Language("他加禄语","Tagalog")}, {"nl",new Language("荷兰语","Dutch")},
        {"sv",new Language("瑞典语","Swedish")}, {"da",new Language("丹麦语","Danish")},
        {"fi",new Language("芬兰语","Finnish")}, {"pl",new Language("波兰语","Polish")},
        {"cs",new Language("捷克语","Czech")}, {"fa",new Language("波斯语","Persian")},
        {"el",new Language("希腊语","Greek")}, {"hu",new Language("匈牙利语","Hungarian")},
        {"mk",new Language("马其顿语","Macedonian")}, {"ro",new Language("罗马尼亚语","Romanian")},
        {"uk",new Language("乌克兰语","Ukrainian")}, {"he",new Language("希伯来语","Hebrew")},
        {"no",new Language("挪威语","Norwegian")}, {"bn",new Language("孟加拉语","Bengali")},
        {"ur",new Language("乌尔都语","Urdu")}, {"ta",new Language("泰米尔语","Tamil")},
        {"bg",new Language("保加利亚语","Bulgarian")}, {"hr",new Language("克罗地亚语","Croatian")},
        {"sk",new Language("斯洛伐克语","Slovak")}, {"sl",new Language("斯洛文尼亚语","Slovenian")},
        {"et",new Language("爱沙尼亚语","Estonian")}, {"lv",new Language("拉脱维亚语","Latvian")},
        {"lt",new Language("立陶宛语","Lithuanian")}, {"mt",new Language("马耳他语","Maltese")},
        {"ga",new Language("爱尔兰语","Irish")}, {"km",new Language("高棉语","Khmer")},
        {"lo",new Language("老挝语","Lao")}, {"my",new Language("缅甸语","Burmese")},
        {"sw",new Language("斯瓦希里语","Swahili")}, {"ca",new Language("加泰罗尼亚语","Catalan")}
    };

    public static string Name(string code)
    {
        Language lang;
        return code != null && Languages.TryGetValue(code, out lang) ? lang.Label : code ?? "";
    }

    public static string AsrName(string code)
    {
        Language lang;
        return code != null && Languages.TryGetValue(code, out lang) ? lang.English : "";
    }

    public static string CurrentAsrId()
    {
        string id;
        ModelSources.Resolve(out id);
        return id;
    }

    static readonly Regex Kana=new Regex(@"[\u3041-\u3096\u30a1-\u30fa\uff66-\uff9d]");
    static readonly Regex Hangul=new Regex(@"[\uac00-\ud7a3\u1100-\u11ff\u3131-\u318e]");
    static readonly Regex Han=new Regex(@"[\u3400-\u9fff]");

    // R2T2 can translate Japanese speech when primed with "language English".
    // Probe the onset without that prefix. Restore the English hint on Latin
    // speech, never on a number, punctuation or an ambiguous string of kanji.
    internal static bool EnglishOnset(string text)
    {
        return Regex.IsMatch(text,@"[a-zA-Z]{2,}") && !EastAsian(text);
    }
    internal static bool EastAsian(string text)
    {
        return Kana.IsMatch(text) || Hangul.IsMatch(text) || Han.IsMatch(text);
    }

    // Shared kanji, Latin names and acronyms are ordinary Japanese. Require
    // stronger evidence before asking for a fresh transcription.
    internal static bool MixedJapanese(string text)
    {
        return Kana.IsMatch(text) && (Hangul.IsMatch(text) ||
            Regex.IsMatch(text,@"[你妳][的们們]|[这這][个個是]|[怎什][么麼]") ||
            Regex.Matches(text,@"[说听见们这还语车电时让给吗对测试]").Count>=2);
    }

    internal static bool ClearJapanese(string text)
    {
        return Kana.IsMatch(text) && !MixedJapanese(text);
    }

    internal static bool JapaneseCue(string text,int minimum)
    {
        return Kana.Matches(text).Count>=minimum && !MixedJapanese(text);
    }

    // R2 labels use English names. Segmented MCP results contain text only.
    // A missing label or "English" sometimes accompanies a Chinese transcript.
    // Require evidence beyond the Han script, which is shared with Japanese.
    static readonly Regex ChineseCue=new Regex(
        @"(?:[我你您他她它][们們]|[这這那哪][个個样樣里裡边邊是次些种種]|[怎什][么麼]|天[气氣]|" +
        @"[没沒]有|可以|[应應][该該]|不[是要会會]|[吗嗎呢吧啊][，。？！,.?!\s]*$|[的了在是也就都很还還把被得过過着著].*[的了在是也就都很还還把被得过過着著])");
    internal static string PhraseSource(string source,string detected,string text)
    {
        if (source!="auto" && source!="en") return source;
        bool kana=Kana.IsMatch(text);
        bool hangul=Hangul.IsMatch(text);
        bool han=Han.IsMatch(text);
        if(source=="en" && !kana && !hangul && (!han || (detected!="Japanese" && !ChineseCue.IsMatch(text))))
            return source;
        string code="auto";
        if (!String.IsNullOrEmpty(detected))
            foreach(var pair in Languages)
                if (String.Equals(pair.Value.English,detected,StringComparison.OrdinalIgnoreCase)){
                    code=pair.Key;
                    break;
                }
        if((han || kana || hangul) && Regex.IsMatch(text,@"[a-zA-Z]{2,}\s+[a-zA-Z]{2,}"))return "auto";
        if(kana && hangul)return "auto";
        if(kana)return "ja";
        if(hangul)return "ko";
        if(han && code!="ja" && code!="zh-Hant" && ChineseCue.IsMatch(text))return "zh";
        if(han && code!="zh" && code!="ja" && code!="zh-Hant")return "auto";
        if(!han && (code=="zh" || code=="ja" || code=="ko" || code=="zh-Hant"))return "auto";
        return code;
    }

    const string Common = "fr de es pt it ru ar";
    const string R2Sources = "auto en zh ja ko " + Common;
    internal static string[] R2Languages(){return R2Sources.Split(' ');}
    const string More = "vi th id tr hi ms nl sv da fi pl cs fa el hu mk ro";
    const string Extra = "uk he no bn ur ta bg hr sk sl et lv lt mt km lo my sw ca";

    public static string[] Sources(string asrId)
    {
        string id = (asrId ?? "").Trim().ToLowerInvariant().Replace('_','-');
        // https://huggingface.co/netease-youdao/Confucius4-R2T2#supported-languages
        if (id.StartsWith("r2t2-", StringComparison.Ordinal))
            return R2Languages();
        // https://huggingface.co/Qwen/Qwen3-ASR-1.7B#released-models-description-and-download
        if (id == "qwen3-asr" || id.StartsWith("qwen3-asr-", StringComparison.Ordinal))
            return ("auto en zh ja ko yue " + Common + " " + More + " fil").Split(' ');
        if (id == "paraformer-en") return new[] { "auto", "en" };
        if (id == "paraformer-zh" || id == "x-asr-streaming-zh-en") return new[] { "auto", "en", "zh" };
        if (id.StartsWith("sensevoice", StringComparison.Ordinal)) return new[] { "auto", "en", "zh", "ja", "ko", "yue" };
        // https://huggingface.co/FunAudioLLM/Fun-ASR-Nano-2512
        if (id.StartsWith("funasr-mlt-nano", StringComparison.Ordinal))
            return "auto en zh ja ko yue vi id th ms fil ar hi bg hr cs da nl et fi el hu ga lv lt mt pl pt ro sk sl sv".Split(' ');
        if (id.StartsWith("funasr-nano", StringComparison.Ordinal)) return new[] { "auto", "en", "zh", "ja" };
        // https://github.com/openai/whisper/blob/main/whisper/tokenizer.py
        if (id.StartsWith("whisper-cpp-", StringComparison.Ordinal))
        {
            if (Regex.IsMatch(id, @"[.-]en(?:-|$)")) return new[] { "auto", "en" };
            string cantonese = id.Contains("turbo") || id.Contains("large-v3") ? " yue" : "";
            return ("auto en zh ja ko" + cantonese + " " + Common + " " + More + " tl " + Extra).Split(' ');
        }
        return new[] { "auto" };
    }

    // https://qwenlm.github.io/blog/qwen2.5/ and https://qwenlm.github.io/blog/qwen3/
    // https://huggingface.co/Qwen/Qwen3.5-4B#qwen35-highlights
    public static string[] Targets(TranslationModel model)
    {
        return TargetsForModel(model == null ? null : model.Name);
    }

    internal static string[] TargetsForModel(string name)
    {
        if (String.IsNullOrEmpty(name)) return new[] { "original" };
        string basic = "original zh zh-Hant en ja ko " + Common;
        if (name.StartsWith("Qwen2.5-", StringComparison.OrdinalIgnoreCase))
            return (basic + " vi th id tr").Split(' ');
        return (basic + " yue " + More + " tl " + Extra + " ga").Split(' ');
    }
}
