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

            feed=new Feed(shared);
            feed.Push(78,.01f,800);
            feed.Push(84,.15f,900);
            Require(feed.Steps.Count==0,"no singing inferred from the second half alone");
            feed.Push(78,.15f,1000);
            var tail=feed.Steps.Single();
            Require(tail.Supplemental && tail.Start==78*32 && tail.Samples.Length==156*512 &&
                tail.Samples.Count(x=>x==900)==84*512 && tail.Samples.Count(x=>x==1000)==72*512,
                "retain only unsubmitted audio after a rejected window");
            feed.Push(24,.85f,1300);
            feed.Push(8,0,0);
            Require(feed.Steps.Last().Final && feed.Steps.Last().Samples.Count(x=>x==1000)==6*512 &&
                feed.Steps.Last().Samples.Count(x=>x==1300)==24*512,"no duplicate after sliding the weak window");
        }
        CheckSinging();
        foreach(var feed in new[]{new Feed(true,"stream",false),new Feed(false,"balanced"),new Feed(false,"sentence")}){
            feed.Push(200,.20f);
            Require(feed.Steps.Count==0,"other modes and explicit languages retain their thresholds");
        }
    }

    static void CheckSinging()
    {
        var song=new Feed(false);
        song.Push(160,.01f);
        song.Push(20,.9f,1300);
        song.Push(10,.18f,1000);
        Require(song.Steps.Count>0 && song.Steps.All(s=>!s.Final && s.Sustained),
            "keep previews during a short dip after an instrumental passage");
        song.Push(34,.85f,1500);
        song.Push(8,0,0);
        var line=song.Steps.Single(s=>s.Final);
        Require(line.Samples.Count(x=>x==1300)==20*512 && line.Samples.Count(x=>x==1500)==34*512 &&
            line.Samples.Count(x=>x==1000)==10*512,"the complete sung onset survives as one final");

        var ordinary=new Feed(false);
        ordinary.Push(30,.9f);
        ordinary.Push(8,.2f);
        Require(ordinary.Steps.Last().Final && !ordinary.Steps.Last().Sustained,
            "a single dip at the end of clear speech never extends it");
        var independent=new Feed(false);
        foreach(var speech in new[]{independent,new Feed(true),new Feed(false,"balanced"),
            new Feed(false,"stream",false)}){
            speech.Push(46,.12f);
            speech.Push(20,.9f,1300);
            speech.Push(8,.02f);
            Require(speech.Steps.Count(s=>s.Final)==1,"a loss of voice evidence still ends the line");
            speech.Push(20,.9f,1700);
            speech.Push(10,.2f);
            Require(speech.Steps.Last().Final==(speech!=independent) &&
                speech.Steps.Last().Sustained==(speech==independent),"bridge only sustained automatic independent streams");
            if(speech==independent){
                speech.Push(22,.2f);
                Require(speech.Steps.Last().Final,"bounded wait for the next sung word");
            }
        }
        var gap=new Feed(false);
        gap.Push(120,.12f);
        gap.Time+=300;
        gap.Push(20,.88f);
        gap.Push(8,.15f);
        Require(gap.Steps.Last().Final && !gap.Steps.Last().Sustained,
            "do not carry soundtrack evidence across a seek");
    }
}
