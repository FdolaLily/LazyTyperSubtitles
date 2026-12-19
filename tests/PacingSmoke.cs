using System;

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
    static void Main()
    {
        Check(!PhrasePacer.Ready("We have the","",620,0),"hanging article");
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
