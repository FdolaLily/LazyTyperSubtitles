using System;
using System.Collections.Generic;
using System.Linq;

internal static class SongGateSmoke
{
    static void Require(bool ok,string what)
    {
        if(!ok)throw new Exception(what);
    }
    // A scripted VAD keeps the timing and PCM assertions independent of
    // model files. Each block carries a distinct level to detect overlaps.
    sealed class Feed
    {
        internal readonly List<SpeechStep> Steps=new List<SpeechStep>();
        internal readonly StreamSegments Stream;
        internal long Time;
        internal int Resets;
        float score;
        internal Feed(bool shared,string mode="stream",bool automatic=true)
        {
            Stream=new StreamSegments(Steps.Add,mode,true,shared,automatic,b=>score,()=>Resets++);
        }
        internal void Push(int frames,float confidence,short level=900)
        {
            score=confidence;
            var frame=Enumerable.Repeat(level,512).ToArray();
            for(int i=0;i<frames;i++)Stream.Append(frame,Time+=32);
        }
    }
    internal static void Check()
    {
        foreach(bool shared in new[]{false,true}){
            var feed=new Feed(shared);
            feed.Push(80,.17f);
            feed.Push(1,.62f);
            feed.Push(79,.12f);
            Require(feed.Steps.Count==0,"no weak preview or clipped onset");
            feed.Push(2,.12f);
            var weak=feed.Steps.Single();
            Require(weak.Supplemental && weak.Final && !weak.Continuous && weak.Samples.Length==156*512 &&
                weak.Start==0 && weak.LastVoice==156*32,"bounded supplemental final through a single spike");
            feed.Push(156,.18f,1100);
            var next=feed.Steps.Last();
            Require(feed.Steps.Count==2 && next.Supplemental && next.Start==weak.LastVoice &&
                next.Segment!=weak.Segment && next.Samples.Count(x=>x==900)==6*512,
                "non-overlapping consecutive weak windows retain unused samples");
            feed.Push(30,.9f,1700);
            feed.Push(8,0,0);
            var final=feed.Steps.Last();
            Require(final.Final && !final.Supplemental && final.Samples.Count(x=>x==1100)==6*512 &&
                final.Samples.Count(x=>x==1700)==30*512 &&
                feed.Steps.Any(s=>s.Segment==final.Segment && !s.Final),"normal onset keeps pre-roll and previews");

            feed=new Feed(shared);
            feed.Push(136,.14f);
            feed.Push(6,.16f,1200);
            feed.Push(25,.8f,1400);
            feed.Push(8,0,0);
            Require(feed.Steps.First().Supplemental && feed.Steps.First().Samples.Length==136*512 &&
                feed.Steps.First().Samples.All(x=>x==900) && feed.Steps.Last().Samples.Count(x=>x==1200)==6*512 &&
                feed.Steps.First().Segment<feed.Steps.Last().Segment &&
                feed.Steps.All(s=>s.Supplemental || !s.Samples.Contains((short)900)),
                "confirmed speech owns its full onset even after weak singing");

            feed=new Feed(shared);
            feed.Push(80,.18f);
            feed.Time+=240;
            feed.Push(80,.18f,1200);
            Require(feed.Steps.Count==0 && feed.Resets==1,"never stitch a seek or long capture gap");
            feed.Push(48,.13f,1200);
            feed.Time+=240;
            feed.Push(8,0,0);
            Require(feed.Steps.Single().Samples.All(x=>x==1200),"finish a long weak tail before playback stops");

            feed=new Feed(shared);
            feed.Push(350,.19f,0);
            feed.Push(350,.25f,45);
            feed.Push(350,.02f);
            feed.Push(16,.24f);
            feed.Push(190,.01f);
            Require(feed.Steps.Count==0,"silence, low noise, loud accompaniment and a single burst stay quiet");
            feed.Push(10,0,0);
            feed.Push(90,.13f);
            feed.Push(10,0,0);
            feed.Push(90,.13f);
            Require(feed.Steps.Count==0,"silent boundary ends weak accumulation");
            feed=new Feed(shared);
            feed.Push(70,.02f);
            feed.Push(16,.24f);
            feed.Push(76,.02f);
            Require(feed.Steps.Count==0,"one centered burst is not sustained singing");
        }
        foreach(var feed in new[]{new Feed(true,"stream",false),new Feed(false,"balanced"),new Feed(false,"sentence")}){
            feed.Push(200,.20f);
            Require(feed.Steps.Count==0,"other modes and explicit languages retain their thresholds");
        }
    }
}
