using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

// One instance per capture session. Store times only: no prior transcript
// or translation is replayed into a new window.
internal sealed class RacingContext
{
    long lastCue=-30000,lastVoice=-30000;
    internal static bool Matches(string text)
    {
        return Regex.IsMatch(text,@"(?i)\b(?:formula\s*(?:1|one)|grand prix|verstappen|george russell|drs zone|pit lane|break the tow|break the (?:toe|two)[, ]+forcing|the straight into turn|safety car)\b");
    }
    internal bool Begin(long start)
    {
        if(start-lastVoice>4500)lastCue=-30000;
        return start-lastCue<=20000;
    }
    internal void End(long end,string text)
    {
        lastVoice=end;
        if(Matches(text))lastCue=end;
    }
    // The shared API cannot accept hot words. Require racing context,
    // the given name and a close phonetic match, never a lone surname.
    internal static string DriverName(string text,bool racing)
    {
        if(!racing && !Matches(text))return text;
        return Regex.Replace(text,@"(?i)\bmax [fv](?:e|ai)rs?tappen\b","Max Verstappen");
    }
}

// Confucius4-R2T2 stable-prefix decoding. The caller accumulates PCM
// from the start of the utterance and calls Reset() at the next boundary.
public sealed class R2Decoder : IDisposable
{
    // Every R2Continue starts by clearing native memory and prefilling the
    // complete prompt. Serialize a whole update, but keep each stream's text,
    // language and vocabulary on its own decoder, including across Reset.
    sealed class Backend
    {
        internal readonly LocalQwen Model;
        internal readonly R2Encoder Encoder;
        internal readonly string Revision;
        internal int Users;
        internal Backend(string model,string projector,string revision)
        {
            Revision=revision;
            Model=new LocalQwen(model,true);
            try { Encoder=Model.CreateR2Encoder(projector); }
            catch { Model.Dispose(); throw; }
        }
    }
    static readonly object cacheLock=new object();
    static Backend current;
    readonly Backend gate;
    LocalQwen lm {get{return gate.Model;}}
    string englishNames="",japaneseNames="";
    int previousLength;
    bool disposed, finished, balancedEnglish, streamEnglish, racing, preferEnglish=true;
    int kanaCheckSamples;
    internal bool AcceptedJapanese { get; private set; }
    string stable = "", preview = "", language = "";
    public string Preview { get { lock (gate) return preview; } }
    internal string Language { get { lock (gate) return language; } }
    public string DeviceName { get { return lm.DeviceName; } }

    public R2Decoder(string modelPath, string mmprojPath)
    {
        gate=new Backend(modelPath,mmprojPath,null){Users=1};
    }

    internal R2Decoder(R2Files files)
    {
        lock(cacheLock){
            if(current==null || current.Revision!=files.Revision)
                current=new Backend(files.Speech,files.Projector,files.Revision);
            gate=current;
            gate.Users++;
        }
    }

    public string Update(short[] accumulated16kMonoPcm, bool final)
    {
        bool retried;
        return Update(accumulated16kMonoPcm,final,null,false,out retried);
    }

    internal string Update(short[] accumulated16kMonoPcm, bool final, string retryCode, bool supplemental, out bool retried,
        bool sustained=false)
    {
        retried=false;
        if (accumulated16kMonoPcm == null) throw new ArgumentNullException("accumulated16kMonoPcm");
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("R2Decoder");
            AcceptedJapanese=false;
            int n = accumulated16kMonoPcm.Length;
            if (n < previousLength || (finished && n > previousLength))
                throw new InvalidOperationException("Reset the decoder before starting a new utterance.");
            if (n > previousLength || (final && !finished && n>0 &&
                ((preview.Length==0 && (preferEnglish || retryCode!=null)) || CaptionLanguages.MixedJapanese(preview))))
            {
                lm.EnglishNames=englishNames;
                lm.JapaneseNames=japaneseNames;
                float[] features = gate.Encoder.Encode(accumulated16kMonoPcm);
                if (features.Length > 0)
                {
                    string hypothesis;
                    // Let a name or a group of short words settle before
                    // committing the early, often ambiguous syllables.
                    bool detecting=language.Length==0;
                    int reserve=language=="English" || detecting
                        ? (balancedEnglish ? (racing?6:4) : streamEnglish ? 3 : 1) : 1;
                    // A backing track can make automatic ASR alternate between
                    // no speech and English while the singer is using Japanese.
                    // Check the audio header before accepting the first prefix.
                    // If the early check yielded too little text, allow one
                    // more at three seconds, while everything is revisable.
                    bool probe=(sustained || supplemental) && streamEnglish && !preferEnglish && !racing &&
                        detecting && stable.Length==0 && n>=20800 &&
                        (kanaCheckSamples==0 || (kanaCheckSamples<40000 && n>=48000));
                    // Only the main pass with an established language may use
                    // names. Retries must assess the audio on their own.
                    string committed = lm.R2Continue(features, stable, final, ref language, out hypothesis,reserve,racing,
                        probe:probe,useNames:!detecting);
                    if(probe && lm.JapaneseAlternative && (language=="" || language=="English") &&
                        !CaptionLanguages.ClearJapanese(hypothesis)){
                        kanaCheckSamples=n;
                        string hint="Japanese",revised;
                        string prefix=lm.R2Continue(features,"",final,ref hint,out revised,reserve,false);
                        if(CaptionLanguages.JapaneseCue(revised,3) && CaptionService.AutoRetry.Plausible(revised,"ja")){
                            AcceptedJapanese=true;
                            language=hint;
                            committed=prefix;
                            hypothesis=revised;
                        }
                    }
                    // A forced English prefix can produce translations even
                    // before the first word. Probe only until the script settles.
                    bool englishOnset=preferEnglish && detecting && CaptionLanguages.EnglishOnset(hypothesis);
                    if(englishOnset)
                        language="English";
                    if(final && stable.Length==0 && detecting && preferEnglish && hypothesis.Length==0){
                        language="English";
                        committed=lm.R2Continue(features,stable,true,ref language,out hypothesis,reserve,racing);
                    }
                    // An empty final or unusable weak window may retry once
                    // with the same features. Never replace a committed prefix.
                    bool weak=supplemental && !CaptionService.AutoRetry.Plausible(hypothesis,null);
                    if(final && stable.Length==0 && detecting && (weak || (retryCode!=null && hypothesis.Length==0))){
                        retried=true;
                        language=CaptionLanguages.AsrName(retryCode);
                        committed=lm.R2Continue(features,"",true,ref language,out hypothesis,reserve,false,weak);
                    }
                    if(!retried && CaptionLanguages.MixedJapanese(hypothesis)){
                        // Do not feed an accidental language switch into the next
                        // window. A final can be checked once using the same audio.
                        if(!final)committed=stable;
                        else {
                            string hint=language=="Japanese" && !detecting ? "" : "Japanese";
                            string revised;
                            lm.R2Continue(features,"",true,ref hint,out revised,reserve,false);
                            if(revised.Length>stable.Length && revised.StartsWith(stable,StringComparison.Ordinal) &&
                                CaptionLanguages.ClearJapanese(revised)){
                                language=hint;
                                committed=hypothesis=revised;
                            }
                        }
                    }
                    // Reconsider short, ambiguous onsets. The decoder prefix
                    // and language must become stable together.
                    if(detecting && !final && n<14400 && !englishOnset){
                        language="";
                        committed=stable;
                    }
                    // On the first clear cue, reuse the acoustic features to
                    // check only the uncommitted suffix with the vocabulary.
                    if(balancedEnglish && !racing && language=="English" && RacingContext.Matches(hypothesis)){
                        racing=true;
                        committed=lm.R2Continue(features,stable,final,ref language,out hypothesis,6,true);
                    }
                    if(!final && n<14400 && ((balancedEnglish && reserve>1) || language=="Japanese"))committed=stable;
                    stable = committed;
                    preview = hypothesis;
                }
                previousLength = n;
            }
            if (final) { stable = preview; finished = true; }
            return stable;
        }
    }

    public void Reset() { Reset("en"); }
    public void Reset(string source) { Reset(source,"stream",false); }
    internal void Reset(string source,string mode,bool raceContext,CaptionLexicon lexicon=null)
    {
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("R2Decoder");
            preferEnglish=source=="en";
            language = preferEnglish ? "" : CaptionLanguages.AsrName(source);
            balancedEnglish=mode=="balanced" && (source=="en" || source=="auto");
            streamEnglish=mode=="stream" && (source=="en" || source=="auto");
            racing=(balancedEnglish || streamEnglish) && raceContext;
            englishNames=lexicon==null?"":lexicon.HotWords(false);
            japaneseNames=lexicon==null?"":lexicon.HotWords(true);
            kanaCheckSamples=0;
            AcceptedJapanese=false;
            previousLength = 0;
            stable = preview = "";
            finished = false;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            lock(cacheLock){
                if(--gate.Users!=0)return;
                if(current==gate)current=null;
                try { gate.Encoder.Dispose(); } finally { lm.Dispose(); }
            }
        }
    }
}

public sealed partial class LocalQwen
{
    [DllImport(L, CallingConvention=C)] static extern int llama_model_n_embd_inp(IntPtr model);
    const string RaceVocabulary = "Hot words list: [Formula 1, Grand Prix, Max Verstappen, George Russell, Charles Leclerc, Lando Norris, Lewis Hamilton, Oscar Piastri, Fernando Alonso, Ferrari, Red Bull, Mercedes, lap, break the tow]";
    const string AfterAudio = "<|audio_end|><|im_end|>\n<|im_start|>assistant\n";

    internal R2Encoder CreateR2Encoder(string path) { return new R2Encoder(model, path); }
    internal string EnglishNames="",JapaneseNames="";

    // Auto ASR can return plain text or several language labels ahead of
    // one transcript. Only a single clear label may seed the next prefix.
    internal static string ParseTranscript(string text, out string detected)
    {
        detected="";
        if(String.IsNullOrEmpty(text))return "";
        const string marker="<asr_text>";
        const RegexOptions ignore=RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
        int start=text.IndexOf(marker,StringComparison.OrdinalIgnoreCase);
        if(start<0){
            // A stream may stop midway through the header. Don't mistake
            // ordinary speech such as "Language matters." for metadata.
            int partial=text.LastIndexOf('<');
            if(partial>=0 && marker.StartsWith(text.Substring(partial),StringComparison.OrdinalIgnoreCase))
                text=text.Substring(0,partial);
            if(!Regex.IsMatch(text,@"^\s*language(?:\s|$)",ignore))return text;
            var languages=CaptionLanguages.Sources("qwen3-asr");
            foreach(string word in Regex.Split(text.Trim(),@"[\s,;/+]+")){
                if(word.Equals("language",StringComparison.OrdinalIgnoreCase) ||
                    word.Equals("None",StringComparison.OrdinalIgnoreCase))continue;
                if(!Array.Exists(languages,code=>CaptionLanguages.AsrName(code).Equals(word,StringComparison.OrdinalIgnoreCase)))
                    return text;
            }
            return "";
        }
        string body=text.Substring(start+marker.Length).Trim();
        if(body.Length==0)return "";
        if(body.IndexOf(marker,StringComparison.OrdinalIgnoreCase)>=0)
            return Regex.Replace(body,@"\s*(?:language\s+[a-z]+(?:\s*[,;/+]\s*[a-z]+|\s+language\s+[a-z]+)*\s*)?<asr_text>\s*"," ",ignore).Trim();
        var label=Regex.Match(text.Substring(0,start),@"^\s*language\s+([a-z]+)\s*$",ignore);
        // Keep a single "None" label so PhraseSource can still use kana
        // or another unambiguous script while the model label settles.
        if(label.Success)detected=label.Groups[1].Value;
        return body;
    }

    int[] R2Tokens(string input, bool bos, bool special)
    {
        byte[] text = Encoding.UTF8.GetBytes(input);
        var tokens = new int[text.Length + 16];
        int n = llama_tokenize(vocab, text, text.Length, tokens, tokens.Length, (byte)(bos ? 1 : 0), (byte)(special ? 1 : 0));
        if (n < 0 || n > BatchSize) throw new InvalidOperationException("R2T2 prefix exceeds the batch limit.");
        Array.Resize(ref tokens, n);
        return tokens;
    }

    string R2Text(int[] tokens, int n, byte special=0)
    {
        if (n == 0) return "";
        var text = new byte[8192];
        int size = llama_detokenize(vocab, tokens, n, text, text.Length, 0, special);
        if (size < 0) throw new InvalidOperationException("R2T2 text exceeds the output limit.");
        return Encoding.UTF8.GetString(text, 0, size);
    }

    void R2Audio(float[] features, int rows, int past)
    {
        // The qwen3vl audio projector uses four identical section-major
        // position vectors (llama.cpp mtmd set_position_mrope_1d).
        var positions = new int[rows * 4];
        for (int i = 0; i < positions.Length; i++) positions[i] = past + i % rows;
        var audio = GCHandle.Alloc(features, GCHandleType.Pinned);
        var pos = GCHandle.Alloc(positions, GCHandleType.Pinned);
        try
        {
            int status = llama_decode(context, new Batch { count = rows, embd = audio.AddrOfPinnedObject(), positions = pos.AddrOfPinnedObject() });
            if (status != 0) throw new InvalidOperationException("R2T2 embedding decode failed (" + status + ").");
        }
        finally { pos.Free(); audio.Free(); }
    }

    [DllImport(L, CallingConvention=C)] static extern IntPtr llama_get_logits_ith(IntPtr context,int index);
    internal bool JapaneseAlternative { get; private set; }
    // Only consider a second reading for an uncertain sound. Compare
    // alternatives at the language token, never at a transcript token.
    internal static bool AmbiguousJapanese(float none,float english,float japanese,float chinese,float korean)
    {
        // Veto both clear English and an overwhelming no-speech score.
        return english>=none-8 && english<=none+3 && japanese>=Math.Max(chinese,korean)+2;
    }
    float R2Score(IntPtr logits,string word)
    {
        int[] ids=R2Tokens(" "+word,false,false);
        if(ids.Length!=1 || ids[0]<0)return float.NaN;
        var value=new float[1];
        Marshal.Copy(IntPtr.Add(logits,ids[0]*sizeof(float)),value,0,1);
        return value[0];
    }
    // A weak musical window can yield "language None" even with vocals.
    // Compare the model's supported language tokens after the same audio.
    // Use recent context only to resolve a close choice. Do not pick a
    // fixed default language for every soundtrack.
    string R2Candidate(string recent)
    {
        IntPtr logits=llama_get_logits_ith(context,-1);
        if(logits==IntPtr.Zero)return recent;
        string best="";
        float score=float.NegativeInfinity;
        foreach(string code in CaptionLanguages.R2Languages()){
            if(code=="auto")continue;
            string name=CaptionLanguages.AsrName(code);
            float candidate=R2Score(logits,name)+(name==recent?1f:0);
            if(candidate>score){best=name;score=candidate;}
        }
        return best;
    }

    int[] R2Opening(string vocabulary)
    {
        return R2Tokens("<|im_start|>system\n"+vocabulary+"<|im_end|>\n<|im_start|>user\n<|audio_start|>",true,true);
    }

    internal string R2Continue(float[] features, string stable, bool final, ref string language, out string hypothesis,
        int reserve,bool racing,bool selectLanguage=false,bool probe=false,bool useNames=false)
    {
        JapaneseAlternative=false;
        int dim = llama_model_n_embd_inp(model);
        if (dim <= 0 || features.Length % dim != 0) throw new InvalidDataException("R2T2 embedding size mismatch.");
        int rows = features.Length / dim;
        string names=!useNames || selectLanguage || probe?"":language=="English"?EnglishNames:language=="Japanese"?JapaneseNames:"";
        string vocabulary=racing && language=="English" ? RaceVocabulary : "";
        string opening=vocabulary;
        if(names.Length!=0)opening=vocabulary.Length==0?"Hot words list: ["+names+"]":
            vocabulary.Substring(0,vocabulary.Length-1)+", "+names+"]";
        int[] beginning = R2Opening(opening);
        string hint = selectLanguage ? "language" : String.IsNullOrEmpty(language) ? "" : "language "+language+"<asr_text>";
        int[] tail = R2Tokens(AfterAudio + hint + stable, false, true);
        // Leave room for all stable tokens, audio and the normal response.
        // Dropping optional names never requires another encoder/model pass.
        int available=1024-rows-tail.Length-MaxResponse;
        if(names.Length!=0 && beginning.Length>available)beginning=R2Opening(vocabulary);
        if (rows < 1 || rows > BatchSize || beginning.Length > available)
            throw new InvalidOperationException("R2T2 needs a new speech boundary.");

        // The encoder is bidirectional. Re-prefill the changed acoustic context,
        // then condition generation on all previously committed transcript text.
        llama_memory_clear(memory, 0);
        Marshal.Copy(beginning, 0, buffer, beginning.Length);
        Decode(beginning.Length);
        R2Audio(features, rows, beginning.Length);
        Marshal.Copy(tail, 0, buffer, tail.Length);
        Decode(tail.Length);
        if(selectLanguage){
            language=R2Candidate(language);
            if(String.IsNullOrEmpty(language)){hypothesis="";return "";}
            int[] suffix=R2Tokens(" "+language+"<asr_text>",false,true);
            Marshal.Copy(suffix,0,buffer,suffix.Length);
            Decode(suffix.Length);
        }
        var ids = new int[MaxResponse];
        int n = 0;
        while (n < ids.Length)
        {
            int token = llama_sampler_sample(sampler, context, -1);
            if (token < 0 || llama_vocab_is_eog(vocab, token) != 0 || token == 91) break; // "|" = wait
            if(probe && n==1 && R2Text(ids,1)=="language"){
                string label=R2Text(new[]{token},1).Trim();
                IntPtr logits=llama_get_logits_ith(context,-1);
                if((label=="None" || label=="English") && logits!=IntPtr.Zero)
                    JapaneseAlternative=AmbiguousJapanese(R2Score(logits,"None"),R2Score(logits,"English"),
                        R2Score(logits,"Japanese"),R2Score(logits,"Chinese"),R2Score(logits,"Korean"));
            }
            ids[n++] = token;
            Marshal.WriteInt32(buffer, token);
            Decode(1);
        }
        string delta = R2Text(ids, n, (byte)(hint.Length==0?1:0)).Split('|')[0].Replace("\ufffd", "");
        // Auto-detect once per utterance. Keep the language prefix in the
        // next decoder prompt, never in the subtitle or its stable tokens.
        if(hint.Length==0){
            string detected;
            delta=ParseTranscript(delta,out detected);
            if(delta.Length==0){
                hypothesis=stable;
                return stable;
            }
            // R2T2 can already supply words before its language label settles.
            // A provisional result is safe to show, but do not lock in a
            // language when the label and the script visibly disagree.
            string code=detected.Length==0 ? "auto" : CaptionLanguages.PhraseSource("auto",detected,delta);
            if(code=="auto" || (code=="en" && !Regex.IsMatch(delta,"[A-Za-z]") && Regex.IsMatch(delta,@"\p{L}"))){
                hypothesis=delta.Trim();
                return final?hypothesis:stable;
            }
            language=CaptionLanguages.AsrName(code);
        }
        hypothesis = (stable + delta).TrimEnd();
        if (final || hypothesis.Length == 0) return hypothesis;
        int[] words = R2Tokens(hypothesis, false, false);
        for (int i = words.Length - reserve; i > 0; i--)
        {
            string prefix = R2Text(words, i).TrimEnd();
            if (prefix.IndexOf('\ufffd') >= 0) continue;
            if(reserve>1 && language=="English" && prefix.Length>0 && prefix.Length<hypothesis.Length &&
                Char.IsLetterOrDigit(prefix[prefix.Length-1]) && Char.IsLetterOrDigit(hypothesis[prefix.Length]))continue;
            if (prefix.StartsWith(stable, StringComparison.Ordinal)) return prefix;
            break;
        }
        return stable;
    }
}
