using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// One cursor per audio segment. Offsets refer to the normalized stable ASR
// prefix, before filler removal, never to a translated or provisional string.
internal sealed class CaptionPhrases
{
    internal sealed class Phrase
    {
        internal SpeechStep Step;
        internal string Text;
    }

    int offset,part;
    internal bool HasParts { get { return part!=0; } }

    internal IEnumerable<Phrase> Read(SpeechStep step,string raw,string source,bool split,string preview=null)
    {
        string tail=raw.Length>offset?raw.Substring(offset):"";
        if(split){
            int cut;
            while((cut=Boundary(tail,source))>0){
                yield return new Phrase{Step=step.ForPart(part++,true),Text=tail.Substring(0,cut).TrimEnd()};
                offset+=cut;
                tail=tail.Substring(cut);
            }
        }
        // A streaming draft may extend the last word or start another one.
        // Only use it for the open tail, never to decide a committed boundary.
        if(!step.Final && preview!=null && raw.Length>=offset && preview.StartsWith(raw,StringComparison.Ordinal))
            tail=preview.Substring(offset);
        yield return new Phrase{Step=part==0?step:step.ForPart(part,false),Text=tail};
    }

    static readonly Regex Stop=new Regex(@"[.!?;]+[""”’')]*$");
    static readonly Regex Abbreviation=new Regex(@"(?i)^(?:Mr|Mrs|Dr|Ms|Prof|St|Jr|Sr|(?:[a-z]\.)*[a-z])\.$");
    static readonly Regex Clause=new Regex(@"(?i)^(?:and|but|while|because|although|so|as|then|now|yet)$");
    static readonly Regex Subject=new Regex(@"^(?:[A-Z]|(?i:he|she|they|we|it|there|that|this|the|you|i)$)");
    static readonly Regex Unfinished=new Regex(
        @"(?i)^(?:an?|the|my|your|his|her|our|their|and|or|but|if|as|than|with|by|to|of|from|in|at|on|for|into|through|is|are|was|were|has|have|had|will|can|cannot|not|never|no|.*n['’]t|he|she|i|we|it|they|pit|lap|turn|sector|" +
        @"half|point|tenths?|hundredths?|thousandths?|\d+(?:[.:]\d+)*)$");
    static readonly Regex Attached=new Regex(
        @"(?i)^(?:not|never|point|tenths?|hundredths?|thousandths?|milliseconds?|seconds?|minutes?)\b");

    // Wait for the next word before committing punctuation. This keeps the
    // final period of an utterance with its text and leaves decimals intact.
    internal static int Boundary(string text,string source)
    {
        var mark=Regex.Match(text,@"[。！？；]+[」』”’）]*\s*(?=[\p{L}\p{N}])");
        if(mark.Success && mark.Index>=2)return mark.Index+mark.Length;
        var words=Regex.Matches(text,@"\S+");
        bool english=SpeechCleanup.Language(text,source)=="en";
        int fallback=0,between=-10;
        for(int i=1;i<words.Count;i++){
            string last=words[i-1].Value;
            if(i>=2 && Stop.IsMatch(last) && !Abbreviation.IsMatch(last))return words[i].Index;
            if(last.Equals("between",StringComparison.OrdinalIgnoreCase))between=i;
            if(!english || i<4)continue;
            string next=words[i].Value;
            // A final name after a comma is often a radio call sign. It
            // belongs with the message even when more speech follows.
            if(last.EndsWith(",") && i+1<words.Count && !Stop.IsMatch(next) &&
                (i>=7 || Subject.IsMatch(next) || Clause.IsMatch(next)))
                return words[i].Index;
            bool paired=i-between<=4 && next.Equals("and",StringComparison.OrdinalIgnoreCase);
            if(!paired && i+2<words.Count && Clause.IsMatch(next) && !Stop.IsMatch(words[i+1].Value) &&
                (Subject.IsMatch(words[i+1].Value) ||
                Regex.IsMatch(words[i+1].Value+" "+words[i+2].Value,@"(?i)^(?:on lap|into turn|at turn)$")))
                return words[i].Index;
            // Unpunctuated replay of the start of this phrase. Keep both
            // occurrences, each on its own line, even under heavy backlog.
            if(i>=5 && i+3<words.Count && String.Equals(next,words[0].Value,StringComparison.OrdinalIgnoreCase)){
                int j=1;
                while(j<4 && String.Equals(words[i+j].Value,words[j].Value,StringComparison.OrdinalIgnoreCase))j++;
                if(j==4)return words[i].Index;
            }
            // Keep an earlier safe cut if a negated action or a spoken
            // time gap spans the whole preferred range (words 7 to 11).
            if(i<=11 && !paired && !Unfinished.IsMatch(last) && !Attached.IsMatch(next) &&
                !(Char.IsUpper(last[0]) && Char.IsUpper(next[0])))fallback=words[i].Index;
            // No reliable break. Leave several words for the following
            // phrase and avoid separating names, negations and time gaps.
            if(i==14)return fallback==0?words[11].Index:fallback;
        }
        return 0;
    }
}
