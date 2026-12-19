using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;


// Confucius4-R2T2 stable-prefix decoding, U=1. The caller accumulates PCM
// from the start of the utterance and calls Reset() at the next boundary.
public sealed class R2Decoder : IDisposable
{
    readonly object gate = new object();
    readonly LocalQwen lm;
    readonly R2Encoder encoder;
    int previousLength;
    bool disposed, finished;
    string stable = "", preview = "", language = "English";
    public string Preview { get { lock (gate) return preview; } }
    public string DeviceName { get { return lm.DeviceName; } }

    public R2Decoder(string modelPath, string mmprojPath)
    {
        lm = new LocalQwen(modelPath, true);
        try { encoder = lm.CreateR2Encoder(mmprojPath); }
        catch { lm.Dispose(); throw; }
    }

    public string Update(short[] accumulated16kMonoPcm, bool final)
    {
        if (accumulated16kMonoPcm == null) throw new ArgumentNullException("accumulated16kMonoPcm");
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("R2Decoder");
            int n = accumulated16kMonoPcm.Length;
            if (n < previousLength || (finished && n > previousLength))
                throw new InvalidOperationException("Reset the decoder before starting a new utterance.");
            if (n > previousLength)
            {
                float[] features = encoder.Encode(accumulated16kMonoPcm);
                if (features.Length > 0)
                {
                    string hypothesis;
                    string committed = lm.R2Continue(features, stable, final, ref language, out hypothesis);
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
    public void Reset(string source)
    {
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("R2Decoder");
            language = CaptionLanguages.AsrName(source);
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
            try { encoder.Dispose(); } finally { lm.Dispose(); }
        }
    }
}

public sealed partial class LocalQwen
{
    [DllImport(L, CallingConvention=C)] static extern int llama_model_n_embd_inp(IntPtr model);
    const string BeforeAudio = "<|im_start|>system\n<|im_end|>\n<|im_start|>user\n<|audio_start|>";
    const string AfterAudio = "<|audio_end|><|im_end|>\n<|im_start|>assistant\n";

    internal R2Encoder CreateR2Encoder(string path) { return new R2Encoder(model, path); }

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

    internal string R2Continue(float[] features, string stable, bool final, ref string language, out string hypothesis)
    {
        int dim = llama_model_n_embd_inp(model);
        if (dim <= 0 || features.Length % dim != 0) throw new InvalidDataException("R2T2 embedding size mismatch.");
        int rows = features.Length / dim;
        int[] beginning = R2Tokens(BeforeAudio, true, true);
        string hint = String.IsNullOrEmpty(language) ? "" : "language "+language+"<asr_text>";
        int[] tail = R2Tokens(AfterAudio + hint + stable, false, true);
        if (rows < 1 || rows > BatchSize || rows + beginning.Length + tail.Length + MaxResponse > 1024)
            throw new InvalidOperationException("R2T2 needs a new speech boundary.");

        // The encoder is bidirectional. Re-prefill the changed acoustic context,
        // then condition generation on all previously committed transcript text.
        llama_memory_clear(memory, 0);
        Marshal.Copy(beginning, 0, buffer, beginning.Length);
        Decode(beginning.Length);
        R2Audio(features, rows, beginning.Length);
        Marshal.Copy(tail, 0, buffer, tail.Length);
        Decode(tail.Length);
        var ids = new int[MaxResponse];
        int n = 0;
        while (n < ids.Length)
        {
            int token = llama_sampler_sample(sampler, context, -1);
            if (token < 0 || llama_vocab_is_eog(vocab, token) != 0 || token == 91) break; // "|" = wait
            ids[n++] = token;
            Marshal.WriteInt32(buffer, token);
            Decode(1);
        }
        string delta = R2Text(ids, n, (byte)(hint.Length==0?1:0)).Split('|')[0].Replace("\ufffd", "");
        // Auto-detect once per utterance. Keep the language prefix in the
        // next decoder prompt, never in the subtitle or its stable tokens.
        if(hint.Length==0){
            var match=Regex.Match(delta,@"^\s*language\s+([A-Za-z]+)\s*<asr_text>\s*",RegexOptions.IgnoreCase);
            if(!match.Success || match.Length==delta.Length){
                hypothesis=stable;
                return stable;
            }
            string detected=match.Groups[1].Value;
            delta=delta.Substring(match.Length);
            // R2T2 can already supply words before its language label settles.
            // A provisional result is safe to show, but do not lock in a
            // language when the label and the script visibly disagree.
            if(detected.Equals("None",StringComparison.OrdinalIgnoreCase) ||
               (detected=="English" && !Regex.IsMatch(delta,"[A-Za-z]") && Regex.IsMatch(delta,@"\p{L}"))){
                hypothesis=delta.Trim();
                return final?hypothesis:stable;
            }
            language=detected;
        }
        hypothesis = (stable + delta).TrimEnd();
        if (final || hypothesis.Length == 0) return hypothesis;
        int[] words = R2Tokens(hypothesis, false, false);
        for (int i = words.Length - 1; i > 0; i--)
        {
            string prefix = R2Text(words, i).TrimEnd();
            if (prefix.IndexOf('\ufffd') >= 0) continue;
            if (prefix.StartsWith(stable, StringComparison.Ordinal)) return prefix;
            break;
        }
        return stable;
    }
}
