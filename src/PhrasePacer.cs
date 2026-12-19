using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Called on the recognition thread. Full audio and text still go into the
// next R2T2 step even when this draft won't be translated.
internal static class PhrasePacer
{
    static readonly Regex Word=new Regex(@"[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*");
    static readonly Regex OpenEnd=new Regex(
        @"(?i)(?:^|\s)(?:a|an|the|to|of|for|my|our|your|their|his|its|and|or|but|because|if|when|with|from|into|gonna|wanna|just|really|very|is|are|was|were|am|i|we|they|he|she|i'm|it's|that's|there's|you're|we're|they're)$");
    static readonly Regex ShortReply=new Regex(
        @"(?i)^(?:yes|no|nope|stop|wait|go|run|help|why|what|thanks|sorry|nice|right|wrong)[.?!]*$");

    // A conjunction or article at the very end is often the beginning of
    // the next phrase. Show the preceding phrase while the noun arrives.
    internal static string Preview(string text)
    {
        string prefix=Regex.Replace(text,@"(?i)(?:\s+(?:and|or|but|if|because|a|an|the|with|my|your|our|their))+$","");
        return prefix!=text && Word.Matches(prefix).Count>=3 ? prefix : text;
    }

    internal static bool Ready(string text,string previous,long age,long sinceLast)
    {
        int words=Word.Matches(text).Count;
        if(words==0 || OpenEnd.IsMatch(text.TrimEnd('.','…',',')))return false;
        // Give the first token a chance to settle. Never delay short answers
        // at a real pause (final steps bypass this function).
        if(previous.Length==0){
            if(words>=3)return true;
            if(words==2)return age>=420;
            if(ShortReply.IsMatch(text))return age>=460;
            return age>=(text.TrimEnd('.','!','?').Length>=5 ? 660 : 765);
        }
        if(sinceLast<980 || text==previous || age>5080)return false;
        int added=words-Word.Matches(previous).Count;
        return added>=3 || (added>0 && (sinceLast>=1510 || Regex.IsMatch(text,@"[.?!]$")));
    }
}

// Owned by the UI thread. A final supersedes its queued draft; an identical
// confirmation doesn't reset the reading time or invalidate either label.
internal sealed class CaptionQueue
{
    internal sealed class Frame
    {
        internal string Zh,En;
        internal SpeechStep Step;
    }
    readonly List<Frame> pending=new List<Frame>(2);
    Frame visible;
    long nextChange;
    public void Reset(){pending.Clear();visible=null;nextChange=0;}

    public void Offer(string zh,string en,SpeechStep step)
    {
        int last=pending.Count-1;
        if(last>=0 && pending[last].Step.Segment==step.Segment)pending.RemoveAt(last);
        if(String.IsNullOrEmpty(zh))return; // cancelled draft
        if(pending.Count==2){
            LatencyProbe.Note("display_overrun",pending[0].Step,0);
            pending.RemoveAt(0);
        }
        pending.Add(new Frame {Zh=zh,En=en,Step=step});
    }

    static bool Same(Frame a, Frame b)
    {
        return a!=null && a.Step.Segment==b.Step.Segment &&
            a.Zh.TrimEnd('。','.')==b.Zh.TrimEnd('。','.') &&
            String.Equals(a.En.TrimEnd('.'),b.En.TrimEnd('.'),StringComparison.OrdinalIgnoreCase);
    }
    public Frame Take(long now)
    {
        while(pending.Count!=0){
            var frame=pending[0];
            if(Same(visible,frame)){
                pending.RemoveAt(0);
                if(frame.Step.Final)LatencyProbe.Confirm(frame.Step,visible.Zh);
                continue;
            }
            if(now<nextChange)return null;
            pending.RemoveAt(0);
            visible=frame;
            // A brief answer shouldn't keep the next speaker waiting as
            // long as a full line. Longer previews still get up to 1.4 s.
            int length=frame.Zh.TrimEnd('。','，','！','？','…','.','!','?').Length;
            nextChange=now+Math.Min(1400,800+Math.Max(0,length-3)*30);
            return frame;
        }
        return null;
    }
}
