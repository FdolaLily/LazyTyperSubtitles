using System;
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
        var context=new RacingContext();
        Check(!context.Begin(0),"no initial racing bias");
        context.End(100,"Press F1 to open the help window.");
        Check(!context.Begin(200),"a keyboard shortcut is not commentary");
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
        var detector=new StreamSegments(steps.Add,null,true);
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
        detector=new StreamSegments(steps.Add,null,true);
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
        Check(steps.Count(s=>s.Final)==1,"no change to other modes at a volume dip");
        steps.Clear();
        detector=new StreamSegments(steps.Add,null,true);
        detector.Append(Frames(175,1800),5600);
        detector.Append(Frames(10,1000),5700);
        detector.Append(Frames(8,0),5800);
        finals=steps.Where(s=>s.Final).ToList();
        Check(finals.Count==2 && finals[1].Continuous &&
            finals[1].Samples.TakeWhile(x=>x==1800).Count()==2*512 &&
            finals[1].Samples.Count(x=>x==1000)==10*512,
            "only the last 64 ms precede new audio after a hard cut");
    }
    static void Main()
    {
        CheckPhrases();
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
        Check(q.Take(205).Zh=="Wait","secondary-only source becomes primary");
        q.Offer("Stop","",Step(10,false));
        Check(q.Take(404)==null && q.Take(405).Zh=="Stop","stream auto hold 200 ms");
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
        Check(q.Take(8220).Zh=="final" && q.Take(8420).Zh=="next","late final replaces draft in place");
        q.Offer("new","",Step(19,true));
        q.Configure("balanced",0);
        Check(q.Take(8800)==null,"mode change updates hold");
        q.Configure("stream",0);
        Check(q.Take(8800).Zh=="new","shorter automatic hold applied now");
        Check(!q.Expire(8999) && q.Expire(9000) && !q.Expire(9001),"clear final exactly once at hold boundary");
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
        Check(q.Take(13300)==null && q.Expire(13300),"identical final starts no new clock");
        q.Offer("preview","",Step(23,false));
        q.Take(14000);
        q.Offer("","",Step(23,true));
        Check(!q.Expire(14199) && q.Expire(14200),"cancelled preview expires after hold");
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
