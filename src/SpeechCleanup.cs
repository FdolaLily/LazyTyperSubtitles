using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Operate on a copy for subtitles only. The recognizer still sees its own
// complete token prefix, including disfluencies and provisional words.
public static class SpeechCleanup
{
    const RegexOptions Ignore = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    public static string Source(string text, bool final, string source, string filter)
    {
        return Clean(text, final, source, filter);
    }

    public static string Result(string text, string target, string filter)
    {
        // A translation has already been selected for display. Do not apply
        // the English recognizer's unfinished-prefix suppression to it.
        return Clean(text, true, target, filter);
    }

    internal static string Language(string text, string language)
    {
        string code = (language ?? "").Trim().ToLowerInvariant().Split('-', '_')[0];
        if (code != "" && code != "auto") return code;
        // Automatic recognition is primarily for English and Chinese. Keep
        // kana, Hangul and other scripts out of both languages' filler rules.
        int han = 0, latin = 0;
        foreach (char c in text ?? "")
        {
            if (c >= '\u3400' && c <= '\u9fff') ++han;
            else if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z')) ++latin;
            else if (Char.IsLetter(c)) return "other";
        }
        return han > 0 && han * 3 >= latin ? "zh" : "en";
    }

    static string Clean(string text, bool final, string language, string filter)
    {
        if (text == null) return "";
        if (filter == "off") return text;
        if (String.IsNullOrWhiteSpace(text)) return "";
        string code = Language(text, language);
        if (code != "en" && code != "zh") return text;
        bool en = code == "en";
        if (filter == "light") return Light(text, en);
        string filtered = en ? English(text, final) : Chinese(text);
        if (filter != "strong" || filtered.Length == 0) return filtered;
        string reduced = RemoveAsides(filtered, en);
        if (reduced == filtered) return filtered;
        return en ? English(reduced, final) : Chinese(reduced);
    }

    // Light filtering preserves forms of address, repetitions, discourse
    // markers, and unfinished speech. Only remove separated hesitation sounds.
    static string Light(string text, bool en)
    {
        var quotes = new List<string>();
        string s = Protect(text.Trim(), quotes);
        if (en)
        {
            if (Regex.IsMatch(s, @"^(?:uh huh|mm hmm)[.!?]*$", Ignore)) return s;
            s = Regex.Replace(s, @",\s*" + Noise + WordEnd + @"\s*,", " ", Ignore);
            s = Hesitation.Replace(s, " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            s = Regex.Replace(s, @"\s+([,.;:!?])", "$1");
            s = Regex.Replace(s, @"[,;:]+(?=[.!?])", "");
        }
        else
        {
            const string filler = @"[嗯呃唔额額]+";
            s = Regex.Replace(s, @"^(?:" + filler + @"[\s，、,。.!！…—]+)+", "");
            s = Regex.Replace(s, @"[，,、]\s*(?:" + filler + @"\s*[，,、]\s*)+", "");
            s = Regex.Replace(s, @"(?:^|[，,、]\s*)" + filler + @"(?=[。.!！…]*$)", "");
        }
        if (!Regex.IsMatch(s, @"[\p{L}\p{N}\ue000-\uf8ff]")) return "";
        return Restore(s, quotes);
    }

    // For the strongest preset, remove extra spoken asides only when
    // punctuation separates them from the words they might otherwise modify.
    static string RemoveAsides(string text, bool en)
    {
        var quotes = new List<string>();
        string s = Protect(text.Trim(), quotes);
        if (en)
        {
            const string aside = @"(?:basically|honestly|actually|literally|anyway|you know what i mean|to be honest)";
            s = Regex.Replace(s, @"^(?:(?:" + aside + @")\s*[,;:…–—]+\s*)+(?=\S)", "", Ignore);
            if (s.Length >= 2 && Char.IsLower(s[0]) && !Char.IsUpper(s[1]) && s != text.Trim())
                s = Char.ToUpperInvariant(s[0]) + s.Substring(1);
            s = Regex.Replace(s, @"[,–—]\s*(?:basically|honestly|actually|literally|you know what i mean|to be honest)\s*[,–—]\s*", " ", Ignore);
        }
        else
        {
            const string extra = @"(?:其实|其實|然后|然後|就是说|就是說|就是|怎么说呢|怎麼說呢|说实话|說實話|对吧|對吧|是吧)";
            s = Regex.Replace(s, @"^(?:(?:" + ZhNoise + "|" + extra + @")[\s，、,。.!！…—]+)+(?=[\p{L}\p{N}\ue000-\uf8ff])", "");
            s = Regex.Replace(s, @"[，,、]\s*" + extra + @"\s*[，,、]\s*", "，");
            s = Regex.Replace(s, @"[，,]\s*(?:对吧|對吧|是吧|你懂的)(?=[。.!！…]*$)", "");
        }
        return Restore(s, quotes);
    }
    // A quoted filler may be the entire point of a sentence. Also protect an
    // open quote while the rest of the phrase is still being recognized.
    static readonly Regex Quotes = new Regex(
        "\"[^\"]*(?:\"|$)|“[^”]*(?:”|$)|「[^」]*(?:」|$)|『[^』]*(?:』|$)|" +
        @"(?<!\w)['‘].*?(?:['’](?!\w)|$)");
    static string Protect(string text, List<string> quotes)
    {
        return Quotes.Replace(text, delegate(Match m) {
            quotes.Add(m.Value);
            return ((char)(0xe000 + quotes.Count - 1)).ToString();
        });
    }
    static string Restore(string text, List<string> quotes)
    {
        if (quotes.Count == 0) return text;
        return Regex.Replace(text, @"[\ue000-\uf8ff]", delegate(Match m) {
            int i = m.Value[0] - 0xe000;
            return i < quotes.Count ? quotes[i] : m.Value;
        });
    }

    const string Noise = @"(?:u+h+m*|u+m+|e+rm+|h+m+|m{3,}|ahh+|ehh+)";
    const string Address = @"(?:(?:hey\s+)?(?:chat|bro|dude|guys|folks))";
    const string Aside = @"(?:you know|i mean|like(?!\s*,\s*(?:and\s+)?(?:subscribe|share|comment|follow|dislike)\b))";
    const string Subject = @"(?:i|we|you|they|he|she|it|this|that|there)";
    const string WordEnd = @"(?![\w'’\-])";
    const string Sep = @"[\s,….–—\-]+";
    static readonly Regex Hesitation = new Regex(
        @"(?<![\w'’\-])" + Noise + WordEnd + @"(?:\s*[,;:…–—\-]+)?", Ignore);
    static readonly Regex Lead = new Regex(
        @"^(?:(?:" + Address + "|" + Aside + @"|well|so)\s*[,;:…–—\-]+|" +
        @"(?:ok(?:ay)?|ah+|er+|eh+|yo)\s*[,;:…–—]+\s*(?=\S)|" +
        @"ok(?:ay)?\s+so\s*[,;:…–—]*\s+(?=\S)|" +
        Address + @"\s*[.!]+|(?:bro|dude|guys|chat)\s+(?=" + Subject + @"\b)|" +
        @"(?:you know|like|i mean)\s+(?=(?:you know|i mean|like|bro|dude|chat)\b)|" +
        @"i mean\s+(?=(?:i|we|they|he|she)\b))\s*", Ignore);
    static readonly Regex Interjection = new Regex(
        @"(?:\s*[,–—]\s*(?:" + Address + "|" + Aside + @"))+(?:(?:\s*[,–—]\s*)|(?=\s*[.!?]*$))", Ignore);
    static readonly Regex Empty = new Regex(
        @"^(?:(?:" + Noise + "|" + Address + @"|i mean|you know|like|well|so|oh|ah|er|eh|huh|hmm)" +
        @"(?:[\s,.!…–—]+|$))+$", Ignore);
    // Match repeated starts, not unrestricted word runs. Keep "go go go",
    // "very very", "had had", deliberate negation and other emphasis.
    static readonly Regex Restart = new Regex(
        @"(?<![\w'’])(" + Subject + @"(?:['’](?:m|re|ve|s|ll|d))?(?: [a-z'’]+){0,4})" +
        @"(?:" + Sep + @"\1)+" + WordEnd, Ignore);
    static readonly Regex Stutter = new Regex(
        @"(?<![\w'’])(the|a|an|but|and|so|like|what|why|how|where|when|who|is|are|do|can|to)" +
        @"(?:" + Sep + @"\1)+" + WordEnd, Ignore);
    static readonly Regex Contracted = new Regex(
        @"(?<![\w'’])(" + Subject + @")(?:" + Sep + @"\1)+(?=['’](?:m|re|ve|s|ll|d)\b)", Ignore);
    static readonly Regex Incomplete = new Regex(
        @"^(?:ok(?:ay)?|ok(?:ay)? so|a|an|the|or|so|and|but|to|because|if|then|i|i['’]m|i['’]ve|he|she|they|we|it|that|this|" +
        @"(?:he|she|it|there|that|what)['’]s|(?:we|you|they)['’]re|i think|i guess|i mean|you know|i was|i am)[,….]*$", Ignore);

    public static string English(string raw, bool final)
    {
        if (String.IsNullOrWhiteSpace(raw)) return "";
        var quotes = new List<string>();
        string s = Protect(raw.Trim(), quotes);
        s = Regex.Replace(s, @"\s+", " ");
        if (Regex.IsMatch(s, @"^(?:uh huh|mm hmm)[.!?]*$", Ignore)) return s;
        if (Empty.IsMatch(s)) return "";
        // Drop surrounding commas for "I, um, think". Keep a sentence-ending
        // mark when the hesitation is at the end of the spoken phrase.
        s = Lead.Replace(s, "");
        s = Regex.Replace(s, @",\s*" + Noise + WordEnd + @"\s*,", " ", Ignore);
        s = Hesitation.Replace(s, " ");
        s = Regex.Replace(s, @"\s+", " ").Trim();
        string before;
        do {
            before = s;
            s = Regex.Replace(s, @"^(?:[\s,;:!?…–—]|[.\-](?!\d))+", "");
            s = Lead.Replace(s, "");
        } while (s != before);
        s = Interjection.Replace(s, " ").Trim();
        s = Regex.Replace(s, @"\s+([,.;:!?])", "$1");
        s = Regex.Replace(s, @"[,;:]+(?=[.!?])", "");
        s = Regex.Replace(s, @"([.!?])\s*[.]+(?=\s|$)", "$1");
        s = Contracted.Replace(s, "$1");
        s = Restart.Replace(s, "$1");
        s = Stutter.Replace(s, "$1");
        s = s.Trim(' ', ',', '–', '—');
        if (s.Length == 0 || Empty.IsMatch(s) || (!final && Incomplete.IsMatch(s))) return "";
        if (!Regex.IsMatch(s, @"[\p{L}\p{N}\ue000-\uf8ff]")) return "";
        if (s.Length >= 2 && Char.IsLower(s[0]) && !Char.IsUpper(s[1]) && s != raw.Trim())
            s = Char.ToUpperInvariant(s[0]) + s.Substring(1);
        return Restore(s, quotes);
    }

    const string ZhNoise = @"(?:[嗯呃唔]{1,8}|[额額]+|啊+|那[个個]|[这這][个個]|你知道(?:吗|嗎|的)?|我的意思是|我是[说說]|兄弟(?:们|們)?|哥[们們](?:儿|兒)?|伙计们|夥計們|[弹彈]幕)";
    public static string Chinese(string text)
    {
        if (String.IsNullOrWhiteSpace(text)) return "";
        var quotes = new List<string>();
        string s = Protect(text.Trim(), quotes);
        s = Regex.Replace(s, @"^(?:" + ZhNoise + @"[\s，、,。.!！…—]+)+(?=[\p{L}\p{N}\ue000-\uf8ff])", "");
        s = Regex.Replace(s, @"[，,、]\s*(?:[嗯呃唔额額]+|你知道的|我是[说說]|我的意思是|兄弟[们們]|伙计们|夥計們)\s*[，,、]", "");
        s = Regex.Replace(s, @"[，,]\s*(?:[嗯呃唔]+|兄弟[们們]?|哥[们們][儿兒]?|伙计们|夥計們|[弹彈]幕)(?=[。.!！?？]*$)", "");
        s = Regex.Replace(s, @"(我[觉覺]得|我想|我不知道|[我你他][们們]|[这這那][个個]|我|你|他|她)(?:[，,、…—\s]*\1)+", "$1");
        s = s.Trim(' ', '，', '、', ',');
        if (Regex.IsMatch(s, @"^(?:[嗯呃唔啊额額]+|我是[说說]|我的意思是|兄弟[们們]|伙计们|夥計們|你知道的)?[。.!！…]*$")) return "";
        return Restore(s, quotes);
    }
}
