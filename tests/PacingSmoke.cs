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
        Console.WriteLine("Phrase pacing: {0} passed.",checks);
    }
}
