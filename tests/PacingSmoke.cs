using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

internal static class PacingSmoke
{
    static int checks;
    static void Check(bool ok, string what)
    {
        if(!ok)throw new Exception(what);
        checks++;
    }
    static SpeechStep Step(int id,bool final)
    {
        return new SpeechStep{Segment=id,Final=final};
    }
    static void CheckPhrases()
    {
        const string lead="Hamilton takes the lead";
        const string gap="and Norris is closing the gap on fresh tyres";
        const string first=lead+" "+gap;
        var phrases=new CaptionPhrases();
        var preview=phrases.Read(Step(1,false),lead+" and the","en",false).Single();
        Check(!preview.Step.Complete && !phrases.HasParts,"provisional tokens cannot commit text");
        var split=phrases.Read(Step(1,false),first,"en",true).ToArray();
        Check(split.Length==2 && split[0].Text==lead && split[0].Step.Complete && !split[0].Step.Final &&
            split[1].Text==gap && !split[1].Step.Complete,"split at a stable conjunction without ending audio");
        var end=phrases.Read(Step(1,true),first+". "+lead,"en",true).ToArray();
        Check(end.Length==2 && end[0].Text==gap+"." && end[1].Text==lead &&
            end[0].Step.Part==1 && end[1].Step.Part==2 && end[1].Step.Final,
            "only new suffix advances, replay starts a new part");

        var q=new CaptionQueue();
        q.Offer(lead,"",split[0].Step);
        q.Offer(gap,"",split[1].Step);
        q.Offer(gap+".","",end[0].Step);
        Check(q.Take(0).Zh==lead,"next part cannot overwrite a queued phrase");
        q.Offer(lead,"",end[1].Step);
        q.Offer("preview","",Step(2,false));
        Check(q.Take(799)==null && q.Take(800).Zh==gap+"." && q.Take(1600).Zh==lead,
            "prefer both completed phrases to a draft and catch up at the automatic minimum");
        q.Reset();
        var burst=Step(9,true);
        q.Offer("甲","",burst.ForPart(0,true));
        q.Offer("乙","",burst.ForPart(1,true));
        q.Offer("丙","",burst.ForPart(2,false));
        q.Offer("新预览","",Step(10,false));
        Check(q.Take(0).Zh=="甲" && q.Take(800).Zh=="乙" && q.Take(1600).Zh=="丙",
            "automatic hold keeps three simultaneous confirmations from one window");
        const string numbers="Mr. Norris is 0.5 seconds behind on lap 42.";
        int cut=CaptionPhrases.Boundary(numbers+" Box, box!","auto");
        Check(cut==numbers.Length+1,"abbreviation, decimal and lap stay intact");
        Check(CaptionPhrases.Boundary("The battle between Norris and Verstappen is heating up","en")==0,
            "paired driver names stay together");
        Check(CaptionPhrases.Boundary("Watch those front tyres now, Lewis.","en")==0 &&
            CaptionPhrases.Boundary("Watch those front tyres now, Lewis. Keep pushing.","en")==
            "Watch those front tyres now, Lewis. ".Length,"radio call stays with the message");
        Check(CaptionPhrases.Boundary("Norris makes the pass and on lap seven moves up into second place.","en")==
            "Norris makes the pass ".Length,"keep lap number with action");
        foreach(var sample in new[]{
            new {Text="In the final few minutes of the race the leader did not go into the pits",Keep="did not go"},
            new {Text="Coming out of the final corner Lewis Hamilton leads by half a second over Lando Norris",Keep="by half a second"},
            new {Text="He has closed the time gap by two tenths of a second on the last lap",Keep="by two tenths of a second"},
            new {Text="George Russell is falling further behind the race leader by point five seconds per lap",Keep="by point five seconds"}
        }){
            var parts=new CaptionPhrases().Read(Step(5,true),sample.Text,"en",true).ToArray();
            Check(parts.Length>=2 && parts.All(x=>x.Text.Split(' ').Length<=14) &&
                String.Join(" ",parts.Select(x=>x.Text))==sample.Text && parts.Any(x=>x.Text.Contains(sample.Keep)),
                "length fallback preserves "+sample.Keep);
        }
        var context=new RacingContext();
        Check(!context.Begin(0),"no initial racing bias");
        context.End(100,"Press F1 to open the help window.");
        Check(!context.Begin(200),"a keyboard shortcut is not commentary");
        Check(RacingContext.Matches("Down the straight into turn one.") &&
            !RacingContext.Matches("Go straight into the next street."),"a racing straight needs a corner cue");
        Check(RacingContext.DriverName("behind Max Fairtappen",true)=="behind Max Verstappen" &&
            RacingContext.DriverName("Max Fairtappen",false)=="Max Fairtappen" &&
            RacingContext.DriverName("Fair tapin",true)=="Fair tapin" &&
            RacingContext.DriverName("Max Ferguson",true)=="Max Ferguson",
            "correct only a close full driver name in racing context");
        context.End(400,"The Grand Prix starts soon.");
        Check(context.Begin(600) && !context.Begin(4901) && !context.Begin(4950),
            "a pause clears the vocabulary");
        context.End(5100,"The pit lane is open.");
        for(int t=7000;t<=25000;t+=2000){
            Check(context.Begin(t),"topic active during commentary");
            context.End(t+200,"Keep going.");
        }
        Check(!context.Begin(26000),"no indefinite topic carryover");
        Check(CaptionPhrases.Boundary("他落后了0.5秒。下一圈就进站。","zh")=="他落后了0.5秒。".Length,"Chinese punctuation");
        const string repeat="The safety car is out";
        Check(CaptionPhrases.Boundary(repeat+" "+repeat,"en")==repeat.Length+1,"unpunctuated loop");
        const string longText="The driver on the inside is moving up behind Max Verstappen into the first turn at full speed without any chance of passing another car on this lap";
        var lines=new CaptionPhrases().Read(Step(3,true),longText,"en",true).ToList();
        Check(lines.Count>=2 && lines.All(x=>x.Text.Split(' ').Length<=14) &&
            String.Join(" ",lines.Select(x=>x.Text))==longText &&
            lines.Any(x=>x.Text.Contains("Max Verstappen")),"bounded lossless split keeps name");
        Check(new CaptionPhrases().Read(Step(4,true),longText,"en",false).Single().Text==longText,
            "other modes keep original window");
    }

    static short[] Frames(int n,short level)
    {
        return Enumerable.Repeat(level,512*n).ToArray();
    }
    static void CheckBoundaries()
    {
        var steps=new List<SpeechStep>();
        var detector=new StreamSegments(steps.Add,null,"balanced");
        detector.Append(Frames(10,1400),0);
        detector.Append(Frames(10,900),230);
        detector.Append(Frames(8,0),240);
        var finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[0].Segment!=finals[1].Segment && !finals[1].Continuous &&
            finals[1].Samples.All(x=>x!=1400),"capture gap detected even without worker flush");
        steps.Clear();
        detector.Append(Frames(60,1400),250);
        detector.Append(Frames(4,0),260);
        Check(steps.Last().Final,"balanced accepts a short break after sustained speech");
        steps.Clear();
        detector.Append(Frames(3,1400),270);
        detector.Append(Frames(4,0),280);
        Check(!steps.Any(s=>s.Final),"same short gap cannot cut an onset");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,"balanced");
        var continuous=Frames(90,20000).Concat(Frames(2,400)).Concat(Frames(45,20000)).Concat(Frames(8,0)).ToArray();
        detector.Append(continuous,5000);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[1].Continuous &&
            finals[0].Samples.Skip(91*512).All(x=>x==0) &&
            finals[0].Samples.Take(91*512).Concat(finals[1].Samples).SequenceEqual(continuous),
            "soft cut preserves every audio sample, padding only the preceding decoder input");
        Check(steps.GroupBy(s=>s.Segment).All(g=>g.Select(s=>s.Samples.Length)
            .SequenceEqual(g.Select(s=>s.Samples.Length).OrderBy(n=>n))),"decoder windows never shrink");
        steps.Clear();
        new StreamSegments(steps.Add,null).Append(continuous,5000);
        Check(steps.Count(s=>s.Final)==1,"no change to sentence mode at a volume dip");
        steps.Clear();
        new StreamSegments(steps.Add,null,"stream").Append(continuous,5000);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[1].Continuous &&
            finals[0].Samples.Take(91*512).Concat(finals[1].Samples).SequenceEqual(continuous),
            "stream prefers a quiet dip over a hard cut through the next word");
        steps.Clear();
        var edge=Frames(100,1900).Concat(Frames(45,1800)).Concat(Frames(8,0)).ToArray();
        for(int i=100*512-200;i<100*512+200;i++)edge[i]=10;
        new StreamSegments(steps.Add,null,"stream").Append(edge,5000);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[1].Continuous &&
            finals[0].Samples.Take(100*512).Concat(finals[1].Samples).SequenceEqual(edge),
            "quiet samples across two voiced frames leave both sides of a replay intact");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,"stream");
        var ending=Frames(8,1400).Concat(Enumerable.Repeat((short)1700,239)).ToArray();
        detector.Append(ending,0);
        detector.Append(Frames(10,900),230);
        detector.Append(Frames(8,0),240);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[0].Samples.Take(ending.Length).SequenceEqual(ending) &&
            finals[0].Samples.Length==ending.Length+6*512 && finals[0].Samples.Skip(ending.Length).All(x=>x==0) &&
            finals[1].Samples.All(x=>x!=1700),"keep the last partial PCM frame exactly once at playback stop");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,"balanced");
        detector.Append(Frames(175,1800),5600);
        detector.Append(Frames(10,1000),5700);
        detector.Append(Frames(8,0),5800);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[1].Continuous &&
            finals[1].Samples.TakeWhile(x=>x==1800).Count()==2*512 &&
            finals[1].Samples.Count(x=>x==1000)==10*512,
            "only the last 64 ms precede new audio after a hard cut");
    }
    static void CheckSharedSpeech()
    {
        var steps=new List<SpeechStep>();
        var detector=new StreamSegments(steps.Add,null,"stream",true,true);
        detector.Append(Frames(19,1600),0);
        Check(steps.Count==0,"shared stream waits for the first 640 ms of context");
        detector.Append(Frames(30,1800),100);
        Check(steps.Count==2 && steps[0].Samples.Length==20*512 &&
            steps[1].Samples.Take(20*512).SequenceEqual(steps[0].Samples),
            "MCP gets bounded cumulative previews, never isolated fragments of a name");
        detector.Append(Frames(8,0),180);
        Check(steps.Count==3 && steps.Last().Final && steps.All(s=>s.Segment==steps[0].Segment) &&
            steps.Last().Samples.Take(36*512).SequenceEqual(steps[1].Samples),
            "a quiet tail triggers a full shared final without a redundant preview");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,"stream",true,true,true);
        detector.Append(Frames(44,1600).Concat(Frames(3,0)).Concat(Frames(25,1800)).Concat(Frames(8,0)).ToArray(),0);
        var turns=steps.Where(s=>s.Final).ToArray();
        Check(turns.Length==2 && turns[0].Samples.Count(x=>x==1600)==44*512 &&
            !turns[0].Samples.Contains((short)1800) && turns[1].Samples.Count(x=>x==1800)==25*512,
            "an automatic MCP window ends at a brief speaker change without losing either side");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,"stream",true,true,true);
        detector.Append(Frames(44,1600).Concat(Frames(2,0)).Concat(Frames(25,1800)).Concat(Frames(8,0)).ToArray(),0);
        Check(steps.Count(s=>s.Final)==1,"keep both sides of a momentary consonant gap together");
        // A legacy host without a matching R2T2 pair still takes independent clips.
        var clips=new List<short[]>();
        var fast=new Utterances(clips.Add,true);
        var standard=new Utterances(clips.Add);
        var speech=Enumerable.Repeat((short)1800,160*155).ToArray();
        fast.Append(speech);
        standard.Append(speech);
        fast.Append(new short[160*13]);
        standard.Append(new short[160*13]);
        Check(clips.Count==0,"shared stream waits for a real pause");
        fast.Append(new short[160]);
        standard.Append(new short[160]);
        Check(clips.Count==1 && clips[0].Take(speech.Length).SequenceEqual(speech),
            "shared stream submits at a short pause before other modes");
        standard.Append(new short[160*11]);
        Check(clips.Count==2 && clips[1].Length==160*180,"balanced shared timing stays unchanged");
        clips.Clear();
        var continuous=Enumerable.Range(0,160*400).Select(i=>(short)(1500+i%300)).ToArray();
        fast.Append(continuous);
        Check(clips.Count==1 && clips[0].Length<=160*205,"bound the wait for continuous shared speech");
        fast.Append(new short[160*48]);
        Check(clips.Count==2 && clips.SelectMany(x=>x).Take(continuous.Length).SequenceEqual(continuous),
            "carry the soft-cut remainder over without dropping or duplicating samples");
    }

    static void CheckMixedSpeech()
    {
        var calls=new List<string>();
        var answers=new Queue<string>(new[]{"Hello","Hello, everyone.","ねえ、你的行李还在这里。","ねえ、荷物はここだよ。",
            "明日は晴れ","明日は晴れです。","Try again."});
        Func<short[],string,string> listen=(audio,hint)=>{
            calls.Add(hint);
            return answers.Dequeue();
        };
        var speech=new CaptionService.SharedRecognition("en",listen);
        Func<int,bool,SpeechStep> window=(id,final)=>new SpeechStep{Segment=id,Final=final,Samples=Frames(42,1700)};
        Check(speech.Transcribe(window(1,false))=="Hello" && speech.Transcribe(window(1,true))=="Hello, everyone." &&
            calls.SequenceEqual(new[]{"auto","en"}),"R2T2 checks each onset before applying English");
        Check(speech.Transcribe(window(2,true))=="ねえ、荷物はここだよ。" && calls.Last()=="ja",
            "re-listen to mixed output instead of rewriting the original");
        Check(speech.Transcribe(window(3,false))=="明日は晴れ" && speech.Transcribe(window(3,true))=="明日は晴れです。" &&
            calls.Last()=="ja" && speech.Transcribe(window(4,true))=="Try again." && calls.Last()=="auto",
            "Japanese hint stays in its segment");

        calls.Clear();
        answers=new Queue<string>(new[]{"Hello.","明日は晴れ。","駅に着き","", "駅に着きました。",
            "language Japanese,English<asr_text>次は Central Station。","","","Back again.",
            "Bonjour","","明日は","","",""});
        speech=new CaptionService.SharedRecognition("auto",listen);
        var queue=new CaptionQueue();
        queue.Configure("stream",0);
        for(int i=1;i<=7;i++){
            if(i==3)speech.Transcribe(window(i,false));
            var step=window(i,true);
            string text=speech.Transcribe(step);
            queue.Offer(text,"",step);
            var frame=queue.Take(i*1600);
            if(i==3)Check(frame!=null && frame.Zh=="駅に着きました。" && calls.Last()=="ja","retry an empty final with the current draft language");
            if(i==4)Check(frame!=null && frame.Zh=="次は Central Station。" && calls.Last()=="auto","preserve mixed-language words after two finals");
            if(i==7)Check(frame!=null && frame.Zh=="Back again.","empty clips do not block later captions");
            Check(!speech.Stalled,"only consecutive empty speech windows count");
        }
        speech.Transcribe(window(8,false));
        speech.Transcribe(window(8,true));
        Check(calls.Last()=="auto","untagged French does not trigger an English retry");
        speech.Transcribe(window(9,false));
        speech.Transcribe(window(9,true));
        Check(!speech.Stalled,"a draft is not another empty final");
        speech.Transcribe(window(10,true));
        Check(speech.Stalled && answers.Count==0,"empty replies cannot indefinitely hold a shared session open");

        const string draft="出かけよう Ready to go";
        calls.Clear();
        answers=new Queue<string>(new[]{draft,"",draft+" now.","Back again.",draft,"Ready to go.","あ Ready to go",""});
        speech=new CaptionService.SharedRecognition("auto",listen);
        Check(speech.Transcribe(window(1,false))==draft && speech.Transcribe(window(1,true))==draft+" now." &&
            speech.Transcribe(window(2,true))=="Back again." && calls.SequenceEqual(new[]{"auto","auto","ja","auto"}),
            "mixed draft can rescue an empty final without priming the next segment");
        calls.Clear();
        Check(speech.Transcribe(window(3,false))==draft && speech.Transcribe(window(3,true))=="Ready to go." &&
            speech.Transcribe(window(4,false))=="あ Ready to go" && speech.Transcribe(window(4,true))=="" &&
            calls.Count==4 && calls.All(h=>h=="auto") && answers.Count==0,
            "keep a nonempty final and ignore a lone kana in a mixed draft");
        calls.Clear();
        answers=new Queue<string>(new[]{draft,"","Ready to go."});
        speech=new CaptionService.SharedRecognition("en",listen);
        Check(speech.Transcribe(window(1,false))==draft && speech.Transcribe(window(1,true))=="Ready to go." &&
            calls.SequenceEqual(new[]{"auto","auto","en"}),"explicit English keeps its own retry language");
    }

    static void CheckAutoRetry()
    {
        var calls=new List<string>();
        var answers=new Queue<string>(new[]{"夜が明けた。","","星が見える。","Take the next train.",
            "","","明日は晴れ。","","月が出た。","",""});
        var speech=new CaptionService.SharedRecognition("auto",(audio,hint)=>{
            calls.Add(hint);
            return answers.Dequeue();
        });
        Func<int,SpeechStep> clip=i=>new SpeechStep{Segment=i,Final=true,Start=i*2600,LastVoice=i*2600+2200,
            Samples=Frames(70,1250)};
        speech.Transcribe(clip(1));
        Check(speech.Transcribe(clip(2))=="星が見える。" &&
            calls.SequenceEqual(new[]{"auto","auto","ja"}),"nearby language retries only a missing final");
        Check(speech.Transcribe(clip(3))=="Take the next train." && calls.Last()=="auto",
            "a recovered line does not force the next language");
        speech.Transcribe(clip(4));
        Check(calls.Count==5,"no inherited hint after a language change");
        var weak=clip(5);weak.Supplemental=true;
        Check(speech.Transcribe(weak)=="" && !speech.Stalled,"an unconfirmed musical window is not a backend failure");
        speech.Transcribe(clip(6));
        weak=clip(7);weak.Supplemental=true;
        Check(speech.Transcribe(weak)=="月が出た。" && calls.Last()=="ja","weak singing can use recent kana");
        speech.Transcribe(clip(10));
        Check(calls.Count==10,"ignore expired language evidence after playback gaps");
        speech.Transcribe(clip(11));
        Check(speech.Stalled && answers.Count==0,"two long voiced misses can switch before another sentence");
        speech=new CaptionService.SharedRecognition("auto",(audio,hint)=>"");
        var onset=clip(1);onset.Samples=Frames(22,1200);
        speech.Transcribe(onset);
        Check(!speech.Stalled,"a short opening alone cannot trigger a reload");
        var next=clip(2);next.Samples=Frames(54,1200);
        speech.Transcribe(next);
        Check(speech.Stalled && speech.CanReplay,"recover a missed opening without waiting through an interlude");
        Check(!CaptionService.AutoRetry.Plausible("（Music）",null) &&
            !CaptionService.AutoRetry.Plausible("音楽音楽音楽",null) &&
            !CaptionService.AutoRetry.Plausible("Intro go go go go go outro",null) &&
            !CaptionService.AutoRetry.Plausible("一二三四","ja") &&
            !CaptionService.AutoRetry.Plausible("你们は在哪里","ja") &&
            CaptionService.AutoRetry.Plausible("走り出せ Ready to go","ja"),
            "reject generic music tags, loops and incompatible hints without stripping mixed lyrics");
    }

    static void CheckStreamingPhrases()
    {
        var phrases=new CaptionPhrases();
        const string first="Take the next exit. ";
        var preview=phrases.Read(Step(1,false),"Take the next exit","en",true,first+"Turn").Single();
        Check(!phrases.HasParts && !preview.Step.Complete && preview.Text==first+"Turn",
            "provisional punctuation cannot advance the stream");
        var split=phrases.Read(Step(1,false),first+"Turn","en",true,first+"Turn left").ToArray();
        Check(split.Length==2 && split[0].Step.PhraseEnd && split[0].Text==first.TrimEnd() &&
            split[1].Step.Part==1 && !split[1].Step.Complete && split[1].Text=="Turn left",
            "commit stable words and keep the latest provisional tail");
        var revised=phrases.Read(Step(1,false),first+"Turn","en",true,first+"Turn right").Single();
        Check(revised.Step.Part==1 && revised.Text=="Turn right","revise only the open tail");
        Check(phrases.Read(Step(1,false),"","en",true,first).Single().Text=="" &&
            phrases.Read(Step(1,false),first+"Turn","en",true,"Other words").Single().Text=="Turn",
            "ignore truncated or unrelated hypotheses without rewinding");
        var end=phrases.Read(Step(1,true),first+"Turn right. Keep going.","en",true).ToArray();
        Check(end.Length==2 && end[0].Step.Part==1 && end[0].Step.PhraseEnd && end[0].Text=="Turn right." &&
            end[1].Step.Part==2 && end[1].Step.Final && end[1].Text=="Keep going.",
            "fast final preserves each remaining phrase exactly once");
        var chinese=new CaptionPhrases().Read(Step(2,false),"前方有车。请","zh",true,"前方有车。请减速").ToArray();
        Check(chinese.Length==2 && chinese[0].Text=="前方有车。" && chinese[1].Text=="请减速",
            "Chinese stable boundary and draft without spaces");
        CaptionService.CheckStreamProcessing(Check);
    }

    static void CheckRolling()
    {
        Func<CaptionQueue.Frame,int> height=f=>f.Zh.Length>4?2:1;
        var q=new CaptionQueue();
        q.Configure("stream",0);
        q.Offer("开","Start",Step(1,false));
        q.Take(0);
        q.Offer("开始","Begin",Step(1,false));
        Check(q.Take(199)==null && q.Take(200).Zh=="开始","stream revises in place after 200 ms");
        q.Offer("出发","Go",Step(1,true));
        Check(q.Take(400).Zh=="出发" && q.History.Count==0,"a revised final replaces every partial");
        q.Offer("直行","Straight",Step(2,false));
        Check(q.Take(600,height,1)==null && q.Take(1199,height,1)==null,
            "compact window gives a completed line its reading time");
        var next=q.Take(1199,height,2);
        Check(next.Scroll && q.History.Count==1 && q.History[0].Zh=="出发" && q.History[0].En=="Go",
            "expanding the window releases the next draft with its predecessor intact");
        q.Offer("向前直行","Straight ahead",Step(2,true));
        Check(!q.Take(1399,height,2).Scroll && q.History.Count==1,"revision does not scroll");
        q.Offer("左转","Left",Step(3,false));
        Check(q.Take(1599,height,2).Scroll,"two rows let a new phrase start early");
        q.Offer("前方路口左转","Turn left ahead",Step(3,false));
        Check(q.Take(1799,height,2)==null && q.Take(2228,height,2)==null &&
            q.Take(2229,height,2).Zh=="前方路口左转","wrapping cannot evict a fresh final too early");
        q.Offer("","",Step(3,true));
        q.Offer("到了","Here",Step(4,true));
        Check(q.Take(2600,height,3).Zh=="到了" && q.History.Count==2,"cancelled preview is never archived");
        Check(!q.Expire(3399) && q.Expire(3400) && q.History.Count==0,"silence clears the whole stack");

        var burst=Step(5,true);
        for(int i=0;i<3;i++)q.Offer(i.ToString(),"",burst.ForPart(i,i!=2));
        q.Offer("草稿","",Step(6,false));
        Check(q.Take(4000).Zh=="0" && q.Take(4200,height,2).Zh=="1" && q.Take(4400,height,2)==null &&
            q.Take(4800,height,2).Zh=="2","a third phrase cannot scroll the first off before 800 ms");
        Check(q.History.Count==2 && q.History[0].Zh=="1" && q.History[1].Zh=="0",
            "store completed parts in reverse chronological order");
        q.Reset();
        Check(q.History.Count==0 && q.Take(6000)==null,"reset removes history and pending drafts");
        q.Configure("stream",1500);
        q.Offer("甲","",Step(7,true));q.Take(6000);
        q.Offer("乙","",Step(8,true));
        Check(q.Take(7499,height,8)==null && q.Take(7500,height,8).Zh=="乙",
            "manual hold remains authoritative on a tall overlay");
        for(int i=9;i<100;i++){
            q.Offer(i.ToString(),"",Step(i,true));
            q.Take(i*1600);
        }
        Check(q.History.Count==64 && q.History[0].Zh=="98","bounded caption history drops the oldest first");
    }

    static void Main()
    {
        CheckPhrases();
        CheckSharedSpeech();
        SongGateSmoke.Check();
        SessionSmoke.CheckSharing();
        CheckMixedSpeech();
        CheckAutoRetry();
        CheckStreamingPhrases();
        CheckRolling();
        CheckBoundaries();
        Check(!PhrasePacer.Ready("We have the","",620,0),"hanging article");
        Check(!PhrasePacer.Ready("Norris leads by 0.5","",760,0),"wait for time unit");
        Check(!PhrasePacer.Ready("Hamilton did not","",740,0),"wait for negated action");
        Check(!PhrasePacer.Ready("He dives into turn","",900,0),"wait for corner number");
        Check(!PhrasePacer.Ready("And Lewis","",920,0) && !PhrasePacer.Ready("Leclerc says","",920,0),
            "defer fragments of commentary");
        Check(!PhrasePacer.Ready("Hamilton swings","",1600,0) &&
            !PhrasePacer.Ready("Hamilton swings past Lando","",1800,0) &&
            PhrasePacer.Ready("Hamilton swings past Lando Norris","",2100,0),
            "wait for complete overtaking action and name");
        Check(!PhrasePacer.Ready("Go","",250,0),"single early word");
        Check(PhrasePacer.Ready("Lost", "",800,0),"single content word");
        Check(PhrasePacer.Ready("Go!","",560,0),"short command");
        Check(PhrasePacer.Ready("We won","",600,0),"first phrase");
        Check(PhrasePacer.Ready("I can't see","",520,0),"early negation");
        Check(!PhrasePacer.Ready("I can't see the other players","I can't see",1160,620),"rapid revisions");
        Check(!PhrasePacer.Ready("I can't see him","I can't see",1680,1100),"one-word addition");
        Check(PhrasePacer.Ready("I can't see the other players","I can't see",1700,1100),"meaningful addition");
        Check(!PhrasePacer.Ready("I can't see the other players","I can't see",5300,1300),"near cut");
        Check(PhrasePacer.Preview("They opened the door and the")=="They opened the door","trailing article");
        Check(PhrasePacer.Preview("You need the")=="You need the","do not cut off short clauses");
        var q=new CaptionQueue();
        q.Offer("出发","Go",Step(1,false));
        Check(q.Take(560).Zh=="出发","first draw");
        q.Offer("出发吧","Go now",Step(1,false));
        Check(q.Take(830)==null,"hold");
        q.Offer("马上出发。","Go now.",Step(1,true));
        q.Offer("等等","Wait",Step(2,false));
        Check(q.Take(1359)==null,"no flash across segment boundary");
        var f=q.Take(1360);
        Check(f.Zh=="马上出发。" && f.Step.Final,"final supersedes draft before next segment");
        q.Offer("别动","Stay",Step(2,true));
        Check(q.Take(2580).Zh=="别动","newer final replaces pending preview");
        q.Offer("别动。","Stay.",Step(2,true));
        Check(q.Take(3600)==null,"no redraw for punctuation");
        q.Offer("回头","Turn",Step(3,false));
        Check(q.Take(3600).Zh=="回头","confirmation doesn't reset clock");
        q.Offer("等","Wait",Step(4,false));
        q.Offer("","",Step(4,true));
        Check(q.Take(4800)==null,"cancel empty final");
        q.Offer("走","Go",Step(5,true));
        q.Reset();
        Check(q.Take(5900)==null,"pause clears pending captions");
        q.Offer("对面有一整队人正往我们这边过来","They're all heading our way",Step(6,false));
        Check(q.Take(6000)!=null,"start long line");
        q.Offer("撤退","Get back",Step(7,true));
        Check(q.Take(7070)==null && q.Take(7400)!=null,"longer hold for long phrases");
        Check(PhrasePacer.Draft("Go","",250,0,"stream","en",0)=="Go","stream first word");
        Check(PhrasePacer.Draft("The","",250,0,"stream","en",0)=="" &&
            PhrasePacer.Draft("The rain","",410,0,"stream","en",0)=="The rain",
            "skip an isolated article without delaying the noun");
        Check(PhrasePacer.Draft("Go","",250,0,"balanced","en",0)=="","balanced lets first word settle");
        Check(PhrasePacer.Draft("Go","Go",500,250,"stream","en",0)=="","no duplicate translations");
        Check(PhrasePacer.Draft("Go now","Go",450,199,"stream","en",0)=="","stream rate limit");
        Check(PhrasePacer.Draft("Go now","Go",450,200,"stream","en",0)=="Go now","stream cadence");
        Check(PhrasePacer.Draft("Go now","Go",650,290,"stream","en",300)=="","custom stream interval");
        Check(PhrasePacer.Draft("Go now","Go",660,300,"stream","en",300)=="Go now","custom interval boundary");
        Check(PhrasePacer.Draft("We have the","",900,0,"balanced","en",0)=="","balanced hanging article");
        Check(PhrasePacer.Draft("They opened the door and the","",900,0,"balanced","auto",0)=="They opened the door","balanced translated prefix");
        Check(PhrasePacer.Draft("Please wait for me.","",1000,0,"sentence","en",0)=="","no partial sentence");
        Check(PhrasePacer.Draft("...",null,600,0,"stream","en",0)=="","ignore punctuation");
        Check(PhrasePacer.Draft("我们走吧","",350,0,"balanced","auto",0)=="我们走吧","Chinese without word boundaries");
        Check(PhrasePacer.Draft("行嗎","",500,0,"balanced","zh-Hant",0)=="行嗎","short Traditional Chinese");
        Check(PhrasePacer.Draft("扉を開けて","",400,0,"balanced","ja",0)=="扉を開けて","Japanese without word boundaries");
        Check(PhrasePacer.Draft("行きます","行き",1450,1100,"balanced","ja",0)=="","Japanese small addition");
        Check(PhrasePacer.Draft("行きます。","行き",1450,1100,"balanced","ja",0)=="行きます。","Japanese punctuation");
        Check(PhrasePacer.Draft("다시해보자","",410,0,"balanced","ko",0)=="다시해보자","Korean without word boundaries");
        Check(PhrasePacer.Draft("Où est le chat","",710,0,"balanced","fr",0)=="Où est le chat","other languages bypass English heuristics");
        Check(PhrasePacer.Draft("Il y a","",570,0,"balanced","fr",0)=="Il y a","French final verb is not an article");
        Check(PhrasePacer.Draft("听我说","",800,0,"sentence","zh",100)=="","sentence suppresses Chinese drafts");

        q.Reset();q.Configure("stream",0);
        q.Offer("Go",null,Step(8,false));
        f=q.Take(0);
        Check(f.Zh=="Go" && f.En=="","one-line source");
        q.Offer("Go.","",Step(8,true));
        Check(q.Take(80)==null,"identical final doesn't flash");
        q.Offer("late","",Step(8,false));
        Check(q.Take(205)==null,"stale draft cannot undo final");
        q.Offer("","Wait",Step(9,true));
        Func<CaptionQueue.Frame,int> line=row=>1;
        Check(q.Take(205,line,2).Zh=="Wait","secondary-only source becomes primary");
        q.Offer("Stop","",Step(10,false));
        Check(q.Take(404,line,3)==null && q.Take(405,line,3).Zh=="Stop","stream can advance with space for three lines");
        q.Configure("balanced",8000);
        q.Offer("停一下","Stop please",Step(10,true));
        Check(q.Take(8404)==null,"apply longer hold to already displayed line");
        q.Configure("balanced",100);
        Check(q.Take(8404).Zh=="停一下","shorten active hold immediately");
        q.Offer("A","",Step(11,false));
        Check(q.Take(8503)==null && q.Take(8504).Zh=="A","100 ms custom hold");
        q.Offer("B","",Step(12,false));
        q.Configure("sentence",0);
        Check(q.Take(10100)==null,"switch to sentence drops queued preview");
        q.Offer("B","",Step(12,false));
        Check(q.Take(10150)==null,"reject in-flight preview");
        q.Offer("B","",Step(12,true));
        Check(q.Take(10200).Zh=="B","sentence accepts finals");
        q.Offer("B.","",Step(13,true));
        Check(q.Take(10300)==null,"same consecutive final no redraw");
        q.Offer("C","",Step(14,true));
        Check(q.Take(11000).Zh=="C","repeat does not extend hold");
        q.Reset();q.Configure("stream",8000);
        q.Offer("A","",Step(15,true));
        Check(q.Take(20).Zh=="A","first frame immediate for custom hold");
        q.Offer("B","",Step(16,true));
        Check(q.Take(8019)==null && q.Take(8020).Zh=="B","8 second maximum");
        q.Configure("stream",0);
        q.Offer("preview","",Step(17,false));
        q.Offer("next","",Step(18,true));
        q.Offer("final","",Step(17,true));
        Check(q.Take(8220,line,2).Zh=="final" && q.Take(8420,line,3).Zh=="next","late final replaces draft in place");
        q.Offer("new","",Step(19,true));
        q.Configure("balanced",0);
        Check(q.Take(8800)==null,"mode change updates hold");
        q.Configure("stream",0);
        Check(q.Take(8800,line,4).Zh=="new","stream caption scrolls into available space");
        Check(!q.Expire(9599) && q.Expire(9600) && !q.Expire(9601),"clear final exactly once at hold boundary");
        q.Offer("A","",Step(20,true));
        q.Take(10000);
        q.Offer("B","",Step(21,true));
        Check(!q.Expire(11000) && q.Take(11000).Zh=="B","pending caption prevents blank frame");
        q.Configure("sentence",1200);
        Check(!q.Expire(12199) && q.Expire(12200),"custom hold applies to expiration");
        q.Configure("stream",0);
        q.Offer("等","",Step(22,false));
        q.Take(13000);
        Check(!q.Expire(13200),"active preview stays until confirmed");
        q.Offer("等。","",Step(22,true));
        Check(q.Take(13300)==null && !q.Expire(13799) && q.Expire(13800),"identical final starts no new clock");
        q.Offer("preview","",Step(23,false));
        q.Take(14000);
        q.Offer("","",Step(23,true));
        Check(!q.Expire(14919) && q.Expire(14920),"cancelled preview expires after hold");
        q.Offer("lost","",Step(24,false));
        q.Take(15000);
        Check(!q.Expire(20999) && q.Expire(21000),"orphan preview expires after six seconds");
        q.Configure("stream",8000);
        q.Offer("long","",Step(25,false));
        q.Take(22000);
        Check(!q.Expire(29999) && q.Expire(30000),"orphan timeout respects longer hold");
        Console.WriteLine("Phrase pacing: {0} passed.",checks);
    }
}

public sealed partial class CaptionService
{
    internal static void CheckStreamProcessing(Action<bool,string> check)
    {
        using(var steps=new BlockingCollection<SpeechStep>()){
            var first=new SpeechStep{Segment=1,Final=true};
            var latest=new SpeechStep{Segment=2};
            steps.Add(new SpeechStep{Segment=1});
            steps.Add(first);
            steps.Add(new SpeechStep{Segment=2});
            steps.Add(latest);
            check(LatestStep(new SpeechStep{Segment=1},steps)==first && steps.Count==2 &&
                LatestStep(steps.Take(),steps)==latest && steps.Count==0,
                "skip redundant cumulative samples but stop at the first audio final");
        }
        var service=new CaptionService(null,null,null);
        var p=new Preferences{Mode="stream",Source="en",Target="original",Filter="off"};
        var last=new TranslationState();
        var shown=new List<string>();
        service.Present=(text,raw,step)=>shown.Add(text);
        using(var lexicon=new CaptionLexicon()){
            lexicon.Begin(0,false,new PersonalLexicon(new PersonalEntry[0],null));
            foreach(var phrase in new CaptionPhrases().Read(new SpeechStep(),"Go now. Stay","en",true,"Go now. Stay safe"))
                service.RenderPhrase(phrase,null,p,last,"English",lexicon);
            check(shown.SequenceEqual(new[]{"Go now.","Stay safe"}),"new stream draft need not wait for the balanced interval");
            shown.Clear();last=new TranslationState();
            var open=new CaptionPhrases();
            foreach(var phrase in open.Read(new SpeechStep(),"Take the next exit","en",true,"Take the next exit. Turn left"))
                service.RenderPhrase(phrase,null,p,last,"English",lexicon);
            check(!open.HasParts && shown.Single()=="Take the next exit.","a draft cannot translate across a pending boundary");
            foreach(var phrase in open.Read(new SpeechStep{Final=true},"Take the next exit. Turn right.","en",true))
                service.RenderPhrase(phrase,null,p,last,"English",lexicon);
            check(shown.Last()=="Turn right.","a later word can still change before commitment");
            string longLine="The team is ready in the pit lane and the drivers are preparing for the final lap of the race. "+
                "The driver on the inside is moving up behind Max Verstappen but there is no room to pass before the corner.";
            service.RenderPhrase(new CaptionPhrases.Phrase{Text=longLine,Step=new SpeechStep{Final=true}},
                null,p,new TranslationState(),null,lexicon);
            check(shown.Last()==longLine,"full shared source-only final keeps the last words of a long window");
            lexicon.Begin(1,false,new PersonalLexicon(new[]{new PersonalEntry("River seven","River7","七号河")},null));
            service.RenderPhrase(new CaptionPhrases.Phrase{Text="River seven!",Step=new SpeechStep{Final=true}},
                null,p,new TranslationState(),null,lexicon);
            check(shown.Last()=="River7!","personal correction can change length after splitting");
            p.Target="zh";
            service.RenderPhrase(new CaptionPhrases.Phrase{Text="River seven!",Step=new SpeechStep{Final=true}},
                null,p,new TranslationState(),null,lexicon);
            check(shown.Last()=="七号河!","whole name with punctuation uses the personal translation");
        }
        const string mixed="ねえ、你的行李还在这里。";
        const string translated="喂，你的行李还在这里。";
        p.Target="zh";
        service.Present=(text,raw,step)=>shown.Add(text+"|"+raw);
        service.SendCaption(translated,mixed,p,new SpeechStep{Final=true});
        check(shown.Last()==translated+"|","unconfirmed mixed text cannot become a bilingual original");
        p.Source="ja";
        service.SendCaption("东京站","東京駅",p,new SpeechStep{Final=true});
        check(shown.Last()=="东京站|東京駅","legitimate kanji remain visible");
        p.Source="auto";
        service.SendCaption(translated,mixed,p,new SpeechStep{Final=true});
        check(shown.Last()==translated+"|"+mixed,"retain genuine language switches in automatic mode");
        p.Target="original";
        service.SendCaption(mixed,mixed,p,new SpeechStep{Final=true});
        check(shown.Last()==mixed+"|","never discard the sole transcript");
        service.Stop();
    }
}
