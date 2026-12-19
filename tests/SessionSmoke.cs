using System;

internal static class SessionSmoke
{
    static void Check(bool ok,string description)
    {
        if(!ok)throw new Exception(description);
    }

    internal static void CheckSharing()
    {
        var r=new CaptionService.SharingRecovery();
        Check(r.Begin(0,"q8",true,0) && !r.Handoff,"first load presents setup status");
        var missed=new SpeechStep{Segment=10,Epoch=0,Final=true,Captured=900,Samples=new short[25600]};
        r.Remember(1,missed);
        r.Defer(1000);
        r.End(0,"q8",true);
        Check(!r.Begin(1,"q8",true,1200) && r.Handoff,"empty shared results select independent ASR");
        Check(r.TakeMiss(1,1,2200)==missed && missed.Epoch==1 && r.TakeMiss(1,1,2201)==null,
            "handoff can replay a missing final exactly once");
        missed.Epoch=0;
        r.Remember(1,missed);
        Check(r.TakeMiss(2,1,2300)==null,"never replay into another browser");
        r.Remember(1,missed);
        Check(r.TakeMiss(1,1,4600)==null,"discard stale audio after a slow model load");
        r.Remember(1,missed);
        Check(r.TakeMiss(1,2,2300)==null,"discard audio if the user changed sessions");
        Check(!r.CanRetry(30999),"a pause alone cannot bypass backoff");
        r.Observe(new short[]{0,Int16.MinValue},30000);
        Check(!r.CanRetry(31000),"do not unload a working decoder on the timer");
        r.Observe(new short[]{0,0,-40},37000);
        r.Observe(new short[]{0,1,-1},44999);
        Check(!r.CanRetry(44999) && r.CanRetry(45000),"quiet playback counts even after a loud peak");
        r.End(1,"q8",false);
        Check(r.Begin(2,"q8",true,45000) && r.Handoff,"retry after silence without more packets");
        r.End(2,"q8",true);
        Check(!r.Begin(3,"q8",false,46000) && r.Handoff && !r.CanRetry(48000),
            "a disappearing host also backs off");
        Check(r.Begin(4,"q8",true,49000) && !r.Handoff,"a user change ends automatic recovery");
        r.Defer(50000);
        r.End(4,"q8",true);
        Check(r.Begin(5,"q4",true,51000) && !r.Handoff,"a different model starts a new session");
        r.Defer(52000);
        r.End(5,"q4",true);
        r.Reset();
        Check(r.Begin(6,"q4",true,53000) && !r.Handoff,"rescan or failed decoder releases the hold");
        CaptionService.CheckHandoff(Check);
    }
}

public sealed partial class CaptionService
{
    internal static void CheckHandoff(Action<bool,string> check)
    {
        int updates=0;
        var service=new CaptionService(null,delegate{updates++;},null);
        var q=new CaptionQueue{Current=service.Current};
        service.recovery.Begin(0,"q8",true,0);
        service.Ready();
        q.Offer("first","",new SpeechStep{Segment=1,Epoch=0,Final=true});
        check(q.Take(0).Zh=="first" && updates==1,"initial ready event");
        q.Offer("stale","",new SpeechStep{Segment=2,Epoch=0,Final=true});
        service.SharedUnavailable(0);
        service.recovery.End(0,"q8",true);
        service.generation++;
        service.recovery.Begin(1,"q8",true,StreamSegments.Now);
        service.Ready();
        check(updates==1 && q.Take(2000)==null,"automatic handoff neither clears nor publishes old work");
        q.Offer("next","",new SpeechStep{Segment=3,Epoch=1,Final=true});
        check(q.Take(2100).Zh=="next" && q.History.Count==1 && q.History[0].Zh=="first",
            "the next real caption can scroll the retained line");
        service.Stop();
    }
}
