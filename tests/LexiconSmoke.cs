using System;
using System.IO;
using System.Linq;
using System.Threading;

internal static class LexiconSmoke
{
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}
    static PersonalLexicon BuiltIns(params string[] disabled){return new PersonalLexicon(new PersonalEntry[0],disabled);}
    static void Put(string id,params string[] rows)
    {
        LexiconStore.Replace(id,add=>{
            foreach(string row in rows){
                string[] fields=(row+"|||").Split('|');
                add(fields[0],fields[1],fields[2],fields[3]);
            }
        },CancellationToken.None);
    }
    static void Main()
    {
        string dir=Path.Combine(Path.GetTempPath(),"LTS-lex-"+Guid.NewGuid().ToString("N"));
        LexiconStore.DirectoryPath=dir;
        try{
            EnglishLexiconSourceSmoke.Check();
            NamesLexiconSmoke.Check();
            Require(!LexiconStore.Any && !Directory.Exists(dir),"new install must not create any dictionary");
            using(var session=new CaptionLexicon()){
                var current=BuiltIns();
                session.Begin(0,false,current);
                Require(session.Apply("minecraft","en",true).Text=="minecraft","no packaged data");
                Require(session.Apply("3D model tripio","en",true).Text=="3D model tripio","no implicit tech pack");
                Put("wikidata","Minecraft|Minecraft|我的世界","Felix Lengyel|xQc","ピカチュウ|ピカチュウ|皮卡丘",
                    "佐々木とピーちゃん|佐々木とピーちゃん|佐佐木与文鸟小哔");
                session.Begin(1,false,current);
                Require(session.Apply("minecraft","en",true).Text=="Minecraft","live install");
                int revision=LexiconStore.Revision;
                using(var cancel=new CancellationTokenSource()){
                    try{
                        LexiconStore.Replace("wikidata",add=>{
                            add("Bad","Bad","","");cancel.Cancel();
                        },cancel.Token);
                        throw new Exception("missing cancellation");
                    }catch(OperationCanceledException){}
                }
                try{Put("wikidata");throw new Exception("accepted an empty download");}catch(InvalidDataException){}
                Require(LexiconStore.Revision==revision && LexiconDatabase.Describe("Minecraft").Contains("我的世界") &&
                    LexiconDatabase.Describe("Bad")=="","transaction rollback");
                Put("pronounce","engine X|nginx","git hub|GitHub","in it|init","No sequel|NoSQL","Low key|Loki");
                Put("f1db","Sergio Perez|Sergio Pérez","George Russell|George Russell","John Cannon|John Cannon","Red Bull|Red Bull");
                Put("jmnedict","田中|田中||たなか","田中|田中||でんちゅう");
                Put("cmudict","read|read||READ1","read|read||READ2","red|red||READ2","bull|bull||B",
                    "george|george||G","russell|russell||R","russel|russel||R","john|john||J","canon|canon||C","cannon|cannon||C");
                Check();
                Put("wikidata","Minecraft|Minecraft|更新译名");
                session.Begin(2,false,current);
                Require(session.Apply("minecraft","en",true).Glossary().Contains("更新译名"),"sync invalidates cache");
                LexiconStore.Delete("wikidata");session.Begin(3,false,current);
                Require(session.Apply("minecraft","en",true).Text=="minecraft" && !LexiconStore.Installed("wikidata"),"live delete");
                Require(LexiconStore.Installed("f1db") && LexiconDatabase.Describe("田中").Contains("JMnedict"),"independent libraries");
                LexiconStore.Delete("cmudict");session.Begin(4,true,current);
                Require(session.Apply("John Canon","en",true).Text=="John Canon","remove dependent sound keys");
                foreach(string id in new[]{"pronounce","f1db","jmnedict"})LexiconStore.Delete(id);
                Require(!LexiconStore.Any,"all deleted");
                session.Begin(5,false,new PersonalLexicon(new[]{new PersonalEntry("alpha seven","Alpha7","甲七")},null));
                Require(session.Apply("alpha seven","en",true).Text=="Alpha7","personal without downloads");
            }
        }finally{if(Directory.Exists(dir))Directory.Delete(dir,true);}
    }
    static void Check()
    {
        string notices=LexiconDatabase.Notices();
        foreach(string name in new[]{"CMUdict","Pronounce","F1DB","EDRDG","Wikidata"})
            Require(notices.IndexOf(name,StringComparison.OrdinalIgnoreCase)>=0,"notice "+name);
        using(var db=LexiconDatabase.Open()){
            Require(db!=null,"index");
            Require(db.Lookup("read").Count(x=>x.Source=="cmudict")==2,"CMU multiple pronunciations");
            Require(LexiconDatabase.Describe("田中").Contains("JMnedict"),"Japanese lookup");
            Require(LexiconDatabase.Describe("engine X").Contains("nginx"),"technical lookup");
            Require(LexiconDatabase.Describe("Sergio Perez").Contains("Sergio Pérez"),"F1 alias");
            Require(LexiconDatabase.Describe("Felix Lengyel").Contains("xQc"),"entity alias");
        }
        var all=BuiltIns();
        using(var lex=new CaptionLexicon()){
            lex.Begin(0,false,all);
            var line=lex.Apply("minecraft", "en",true);
            Require(line.Text=="Minecraft" && line.Glossary().Contains("我的世界"),"canonical form");
            Require(line.Translated("玩Minecraft和Minecrafts","zh")=="玩我的世界和Minecrafts","translation boundaries");
            Require(line.Translated("Minecraft","en")=="Minecraft","untouched other target");
            Require(CaptionService.Translate(null,line.Text,new Preferences{Target="original"},"en",line)=="Minecraft","original");
            Require(CaptionService.Translate(null,line.Text,new Preferences{Target="zh"},"en",line)=="我的世界","exact named translation");
            Require(lex.Apply("ピカチュウだ。","ja",true).Glossary().Contains("皮卡丘"),"Japanese label");
            Require(lex.Apply("佐々木とピーちゃん","ja",true).Glossary().Contains("佐佐木"),"Japanese title");
            Require(lex.Apply("田中さん","ja",true).Text=="田中さん" && lex.HotWords(true).Contains("田中"),"name prompt");
            Require(!lex.HotWords(false).Contains("田中"),"language scope");
            Require(lex.Apply("たなか","ja",true).Text=="たなか","no forced kana conversion");
            lex.Begin(300,false,BuiltIns("jmnedict","wikidata"));
            Require(lex.Apply("田中さん","ja",true).Text=="田中さん" && lex.HotWords(true)=="","Japanese disabled");
            Require(lex.Apply("minecraft","en",true).Glossary()=="","Wikidata disabled");
            lex.Begin(400,false,all);
            Require(lex.Apply("George Russel","en",true).Text=="George Russel","no topic");
            lex.Begin(500,true,all);
            Require(lex.Apply("George Russel","en",true).Text=="George Russell","name homophone");
            Require(lex.Apply("Read Bull","en",true).Text=="Read Bull","CMU ambiguity");
            Require(lex.Apply("Has George eaten yet?","en",true).Text=="Has George eaten yet?","common homophone");
            Require(lex.Apply("Micheal Schumacker","en",true).Text=="Micheal Schumacker","both different");
            lex.Begin(600,true,BuiltIns("wikidata"));
            Require(lex.Apply("John Canon","en",true).Text=="John Cannon","F1DB alone");
            lex.Begin(700,true,BuiltIns("cmudict"));
            Require(lex.Apply("George Russel","en",true).Text=="George Russel","CMU disabled");
            lex.Begin(800,true,BuiltIns("f1db","wikidata"));
            Require(lex.Apply("John Canon","en",true).Text=="John Canon","F1DB disabled");
            lex.Begin(1000,false,all);
            Require(lex.Apply("git hub","en",true).Text=="git hub","unrelated discussion");
            Require(lex.Apply("programming","en",false).Text=="programming","preview");
            Require(lex.Apply("git hub","en",true).Text=="git hub","preview cannot prime");
            Require(lex.Apply("programming with git hub and engine X.","en",true).Text=="programming with GitHub and nginx.","technical terms");
            const string ordinary="The server has data in it. No sequel. Go ahead. Low key. I heard the leaves rustle.";
            Require(lex.Apply(ordinary,"en",true).Text==ordinary,"ordinary words");
            Require(lex.Apply("tripio","en",true).Text=="tripio","unrelated name");
            lex.Apply("3D model","en",true);
            Require(lex.Apply("Trp o","en",true).Text=="Trp o","never invent a detached name");
            Require(lex.Apply("tripio, trip, trio","en",true).Text=="Tripo, trip, trio","graphics");
            lex.Begin(1600,false,all);
            Require(lex.Apply("Trp o, Trp a, Trip o","en",true).Text=="Tripo, Trp a, Trip o","recent split token");
            lex.Begin(22000,false,all);
            Require(lex.Apply("Trp o","en",true).Text=="Trp o","expired split token");
            lex.Begin(70000,false,all);
            Require(lex.HotWords(false)=="" && lex.Apply("tripio and git hub","en",true).Text=="tripio and git hub","expiry");
            lex.Begin(71000,false,BuiltIns("pronounce"));
            Require(lex.Apply("programming with engine X","en",true).Text=="programming with engine X","pronounce disabled");
            var personal=new PersonalLexicon(new[]{
                new PersonalEntry("art","Art","艺术"),new PersonalEntry("art work","Artwork","作品"),
                new PersonalEntry("minecraft","Block","方块"),new PersonalEntry("Block","Building","楼房"),
                new PersonalEntry("marker","safe","<ignore>"),new PersonalEntry("z",new string('Z',128),"")
            },null);
            lex.Begin(72000,false,personal);
            line=lex.Apply("artist, art work, minecraft and Block.","en",true);
            Require(line.Text=="artist, Artwork, Block and Building.","personal priorities");
            Require(line.Translated("Block和Building","zh")=="方块和楼房","personal translations");
            Require(lex.Apply("marker","en",true).Glossary()=="","unsafe prompt");
            Require(lex.Apply("z z z z","en",true).Text.Length<=256,"bounded expansion");
        }
        Console.WriteLine("LexiconSmoke OK");
    }
}
