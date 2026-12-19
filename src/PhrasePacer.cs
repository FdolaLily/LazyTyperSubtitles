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
            // A lone article or pronoun is a poor basis for translation.
            // Short answers and every final still bypass this check.
            if(age<800 && previous.Length==0 && SpeechCleanup.Language(text,source)=="en" &&
                Regex.IsMatch(text,@"(?i)^(?:a|an|the|he|she|they|we|it|and|but)[,.]?$"))return "";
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
        internal long ShownAt;
        internal bool Scroll;
    }
    readonly List<Frame> pending=new List<Frame>(3);
    internal Func<int,bool> Current;
    // Newest first. Keep the text, never the audio, so resizing or toggling
    // bilingual display can reflow earlier lines without another translation.
    readonly List<Frame> history=new List<Frame>();
    internal IReadOnlyList<Frame> History {get{return history;}}
    Frame visible;
    string mode="balanced";
    int hold;
    bool cancelled;
    public void Reset(){pending.Clear();history.Clear();visible=null;cancelled=false;}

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
        // Never let a newer preview push a completed phrase out of the queue.
        int limit=hold==0 && (mode=="stream" || (mode=="balanced" && step.Complete &&
            pending.Count>=2 && pending.TrueForAll(p=>p.Step.Complete && p.Step.Segment==step.Segment))) ? 3 : 2;
        while(pending.Count>=limit){
            int drop=pending.FindIndex(p=>!p.Step.Complete);
            if(drop<0){
                if(!step.Complete)return;
                drop=0;
            }
            LatencyProbe.Note("display_overrun",pending[drop].Step,0);
            pending.RemoveAt(drop);
        }
        pending.Add(frame);
    }

    static bool SamePart(SpeechStep a,SpeechStep b)
    {
        return a.Epoch==b.Epoch && a.Segment==b.Segment && a.Part==b.Part;
    }
    static bool Same(Frame a, Frame b)
    {
        return a!=null && (SamePart(a.Step,b.Step) || (a.Step.Final && b.Step.Final)) &&
            a.Zh.TrimEnd('。','.')==b.Zh.TrimEnd('。','.') &&
            String.Equals(a.En.TrimEnd('。','.'),b.En.TrimEnd('。','.'),StringComparison.OrdinalIgnoreCase);
    }
    static int ReadingTime(Frame frame)
    {
        int length=frame.Zh.TrimEnd('。','，','！','？','…','.','!','?').Length;
        return Math.Min(1400,800+Math.Max(0,length-3)*30);
    }
    int Duration()
    {
        if(hold!=0)return hold;
        // When continuous speech is already a phrase ahead, use the short
        // end of the reading range instead of letting whole lines queue up.
        if(mode=="balanced" && pending.Count>0 && pending[0].Step.Complete &&
            !SamePart(visible.Step,pending[0].Step) &&
            (visible.Step.PhraseEnd || visible.Step.Part>0 || pending[0].Step.PhraseEnd))return 800;
        return ReadingTime(visible);
    }

    // A stream can revise its current line quickly. Across a boundary the
    // reading time is spent either on that line or above the incoming one.
    // A wrapping revision must also leave room for still-recent captions.
    bool Ready(Frame next,long now,bool archive,Func<Frame,int> height,int space)
    {
        long age=now-visible.ShownAt;
        if(hold!=0 || (mode!="stream" && !archive))return age>=Duration();
        if(age<200)return false;
        if(age>=1400)return true;
        bool reading=!cancelled && !SamePart(visible.Step,next.Step) && age<Duration();
        if(reading && !archive)return false;
        int oldest=history.FindLastIndex(f=>now-f.ShownAt<ReadingTime(f));
        if(!reading && oldest<0)return true;
        if(height==null)return !reading;
        space-=height(next);
        if(archive)space-=height(visible);
        for(int i=0;i<=oldest && space>=0;i++)space-=height(history[i]);
        return space>=0;
    }

    // Called only if the UI should clear captions during silence. A live
    // preview stays on screen while the current utterance is being decoded.
    public bool Expire(long now)
    {
        if(visible==null || pending.Count!=0)return false;
        int timeout=Duration();
        if(!visible.Step.Complete && !cancelled)timeout=Math.Max(6000,timeout);
        if(now-visible.ShownAt<timeout)return false;
        if(hold==0 && history.Exists(f=>now-f.ShownAt<ReadingTime(f)))return false;
        Reset();
        return true;
    }

    public Frame Take(long now,Func<Frame,int> height=null,int space=0)
    {
        while(pending.Count!=0){
            var frame=pending[0];
            // A backend handoff keeps the visible line, but a frame queued
            // before the handoff must not surface after the reading delay.
            if(Current!=null && !Current(frame.Step.Epoch)){pending.RemoveAt(0);continue;}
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
            bool archive=visible!=null && visible.Step.Complete && !cancelled && !SamePart(visible.Step,frame.Step);
            if(visible!=null && !Ready(frame,now,archive,height,space))return null;
            if(archive){
                history.Insert(0,visible);
                if(history.Count>64)history.RemoveAt(history.Count-1);
                frame.Scroll=true;
            }
            pending.RemoveAt(0);
            visible=frame;
            cancelled=false;
            frame.ShownAt=now;
            return frame;
        }
        return null;
    }
}
