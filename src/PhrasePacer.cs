using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

// Called on the recognition thread. Full audio and text still go into the
// next R2T2 step even when this draft won't be translated.
internal static class PhrasePacer
{
    static readonly Regex Word=new Regex(@"[\p{L}\p{N}]+(?:['’-][\p{L}\p{N}]+)*");
    static readonly Regex OpenEnd=new Regex(
        @"(?i)(?:^|\s)(?:a|an|the|to|of|for|my|our|your|their|his|its|and|or|but|because|if|when|with|from|into|as|while|between|on|at|by|not|did|does|gonna|wanna|just|really|very|is|are|was|were|am|i|we|they|he|she|i'm|it's|that's|there's|you're|we're|they're)$");
    static readonly Regex PendingNumber=new Regex(@"(?i)\b(?:on lap|into turn|through turn|by \d+(?:\.\d+)?)$");
    static readonly Regex PendingAction=new Regex(
        @"(?i)(?:\b(?:might be|could be|just go|says?|says? thank|(?:try|tries) to break|is what|he's|she's|forcing|through|past|(?:my|our) best)|^(?:and|or|but|of) \w+(?:['’]s)?)$");
    // "swings" and "swings past" can imply very different actions.
    // Wait for the object, allowing a first name to acquire a surname.
    static readonly Regex PendingPass=new Regex(@"\b(?:swings?|swoops?|dives?)(?: past [A-Z]\w*)?$");
    static readonly Regex ShortReply=new Regex(
        @"(?i)^(?:yes|no|nope|stop|wait|go|run|help|why|what|thanks|sorry|nice|right|wrong)[.?!]*$");
    static readonly Regex Compact=new Regex(@"[\u3040-\u30ff\u3400-\u9fff\uac00-\ud7af\u0e00-\u0e7f]");
    static readonly Regex Content=new Regex(@"[\p{L}\p{N}]");

    internal static int Hold(int value)
    {
        return value>=100 && value<=8000 ? value : 0;
    }
    static int Units(string text,bool compact)
    {
        return compact ? Content.Matches(text).Count : Word.Matches(text).Count;
    }

    // Only partial recognition steps enter here. The caller always sends a
    // final through immediately, even when it confirms the last preview.
    internal static string Draft(string text,string previous,long age,long sinceLast,
        string mode,string source,int holdMs)
    {
        if(mode=="sentence" || String.IsNullOrWhiteSpace(text))return "";
        previous=previous??"";
        int hold=Hold(holdMs);
        if(mode=="stream"){
            if(!Content.IsMatch(text) || text==previous)return "";
            if(previous.Length!=0 && sinceLast<(hold==0?200:hold))return "";
            return text;
        }
        bool compact=Compact.IsMatch(text);
        bool english=!compact && SpeechCleanup.Language(text,source)=="en";
        if(english)text=Preview(text);
        return Ready(text,previous,age,sinceLast,english,compact,hold)?text:"";
    }

    // A conjunction or article at the very end is often the beginning of
    // the next phrase. Show the preceding phrase while the noun arrives.
    internal static string Preview(string text)
    {
        string prefix=Regex.Replace(text,@"(?i)(?:\s+(?:and|or|but|if|because|a|an|the|with|my|your|our|their))+$","");
        return prefix!=text && Word.Matches(prefix).Count>=3 ? prefix : text;
    }

    internal static bool Ready(string text,string previous,long age,long sinceLast)
    {
        return Ready(text,previous,age,sinceLast,true,false,0);
    }

    static bool Ready(string text,string previous,long age,long sinceLast,bool english,bool compact,int hold)
    {
        int words=Units(text,compact);
        if(words==0 || (english && (OpenEnd.IsMatch(text.TrimEnd('.','…',',')) ||
            PendingNumber.IsMatch(text) || PendingAction.IsMatch(text) || PendingPass.IsMatch(text))))return false;
        // Give the first token a chance to settle. Never delay short answers
        // at a real pause (final steps bypass this function).
        if(previous.Length==0){
            if(compact)return words>=4 || age>=(words>=2 ? 420 : 550);
            if(words>=3)return true;
            if(words==2)return age>=420;
            if(english && ShortReply.IsMatch(text))return age>=460;
            return age>=(text.TrimEnd('.','!','?').Length>=5 ? 660 : 765);
        }
        if(sinceLast<(hold==0?980:hold) || text==previous || age>5080)return false;
        int added=words-Units(previous,compact);
        return added>=(compact?4:3) ||
            (added>0 && (sinceLast>=(hold==0?1510:hold) || Regex.IsMatch(text,@"[.?!。？！]$")));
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
    string mode="balanced";
    int hold;
    long shownAt;
    bool cancelled;
    public void Reset(){pending.Clear();visible=null;shownAt=0;cancelled=false;}

    public void Configure(string mode,int holdMs)
    {
        this.mode=mode=="stream" || mode=="sentence" ? mode : "balanced";
        hold=PhrasePacer.Hold(holdMs);
        if(this.mode=="sentence")pending.RemoveAll(p=>!p.Step.Final);
    }

    public void Offer(string zh,string en,SpeechStep step)
    {
        if(step==null || (mode=="sentence" && !step.Final))return;
        bool sameSegment=visible!=null && SamePart(visible.Step,step);
        if(sameSegment && (visible.Step.Complete || cancelled) && !step.Complete)return;
        if(String.IsNullOrEmpty(zh)){zh=en;en="";}
        en=en??"";
        int slot=pending.FindIndex(p=>SamePart(p.Step,step));
        if(slot>=0 && pending[slot].Step.Complete && !step.Complete)return;
        if(String.IsNullOrEmpty(zh)){
            if(slot>=0)pending.RemoveAt(slot);
            if(sameSegment && step.Complete)cancelled=true;
            return;
        }
        var frame=new Frame {Zh=zh,En=en,Step=step};
        if(slot>=0){pending[slot]=frame;return;}
        // A delayed decode can deliver several completed phrases together.
        // Allow one extra slot for that burst, only with automatic pacing.
        int limit=mode=="balanced" && hold==0 && step.Complete &&
            pending.Count>=2 && pending.TrueForAll(p=>p.Step.Complete && p.Step.Segment==step.Segment) ? 3 : 2;
        while(pending.Count>=limit){
            if(mode=="balanced" && !step.Complete && pending.TrueForAll(p=>p.Step.Complete))return;
            LatencyProbe.Note("display_overrun",pending[0].Step,0);
            pending.RemoveAt(0);
        }
        pending.Add(frame);
    }

    static bool SamePart(SpeechStep a,SpeechStep b)
    {
        return a.Segment==b.Segment && a.Part==b.Part;
    }
    static bool Same(Frame a, Frame b)
    {
        return a!=null && (SamePart(a.Step,b.Step) || (a.Step.Final && b.Step.Final)) &&
            a.Zh.TrimEnd('。','.')==b.Zh.TrimEnd('。','.') &&
            String.Equals(a.En.TrimEnd('。','.'),b.En.TrimEnd('。','.'),StringComparison.OrdinalIgnoreCase);
    }
    int Duration()
    {
        if(hold!=0)return hold;
        if(mode=="stream")return 200;
        // When continuous speech is already a phrase ahead, use the short
        // end of the reading range instead of letting whole lines queue up.
        if(mode=="balanced" && pending.Count>0 && pending[0].Step.Complete &&
            !SamePart(visible.Step,pending[0].Step) &&
            (visible.Step.PhraseEnd || visible.Step.Part>0 || pending[0].Step.PhraseEnd))return 800;
        // Keep the original 0.8–1.4 s range for balanced and final-only lines.
        int length=visible.Zh.TrimEnd('。','，','！','？','…','.','!','?').Length;
        return Math.Min(1400,800+Math.Max(0,length-3)*30);
    }

    // Called only if the UI should clear captions during silence. A live
    // preview stays on screen while the current utterance is being decoded.
    public bool Expire(long now)
    {
        if(visible==null || pending.Count!=0)return false;
        int timeout=Duration();
        if(!visible.Step.Complete && !cancelled)timeout=Math.Max(6000,timeout);
        if(now-shownAt<timeout)return false;
        Reset();
        return true;
    }

    public Frame Take(long now)
    {
        while(pending.Count!=0){
            var frame=pending[0];
            if(Same(visible,frame)){
                pending.RemoveAt(0);
                if(frame.Step.Complete){
                    if(frame.Step.Final)LatencyProbe.Confirm(frame.Step,visible.Zh);
                    visible.Step=frame.Step;
                }
                continue;
            }
            // Recompute against the original start so changing settings while
            // a subtitle is on screen takes effect without restarting its clock.
            if(visible!=null && now-shownAt<Duration())return null;
            pending.RemoveAt(0);
            visible=frame;
            cancelled=false;
            shownAt=now;
            return frame;
        }
        return null;
    }
}
