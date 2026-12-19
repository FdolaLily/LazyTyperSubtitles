using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

internal static class EnglishLexiconSourceSmoke
{
    static void Require(bool ok,string message){if(!ok)throw new Exception(message);}

    static List<string> Parse(string id,byte[] data)
    {
        var rows=new List<string>();
        using(var input=new MemoryStream(data))
            EnglishLexiconSource.Read(id,input,delegate{},(word,name,zh,reading)=>
                rows.Add(word+"\t"+name+"\t"+zh+"\t"+reading));
        return rows;
    }

    static byte[] RacingData(bool complete)
    {
        using(var data=new MemoryStream()){
            using(var zip=new ZipArchive(data,ZipArchiveMode.Create,true)){
                using(var writer=new StreamWriter(zip.CreateEntry("f1db-drivers.csv").Open()))
                    writer.Write("name,fullName\nSergio Pérez,Sergio Pérez\n");
                using(var writer=new StreamWriter(zip.CreateEntry("f1db-constructors.csv").Open()))
                    writer.Write("fullName,name\n\"Racing, \"\"West\"\"\",Racing\n");
                if(complete)
                    using(var writer=new StreamWriter(zip.CreateEntry("f1db-circuits.csv").Open()))
                        writer.Write("name,fullName,previousNames\nTest-Ring,Test Ring Circuit,Old Ring;Other Ring\n");
            }
            return data.ToArray();
        }
    }

    internal static void Check()
    {
        var cmu=Parse("cmudict",Encoding.UTF8.GetBytes("read R EH1 D\nread(2) R IY1 D # verb\n"));
        Require(cmu.Count==2 && cmu[0]=="read\tread\t\tR EH1 D" && cmu[1]=="read\tread\t\tR IY1 D","CMU variants");
        var pronounce=Parse("pronounce",Encoding.UTF8.GetBytes(
            "# comment\nSQL\t/a/\tsequel\t/b/\tS Q L\t\t\t\t\t\n"+
            "nginx\t/c/\tengine X\t/d/\tsame sound\t\t\t\t\t\n"+
            "other\t/e/\tsame sound\t\t\t\t\t\t\t\n"));
        Require(pronounce.Count==5 && pronounce.Contains("engine X\tnginx\t\t/c/") &&
                pronounce.Contains("S Q L\tSQL\t\t/b/"),"Pronounce alternatives and conflicts");
        var f1=Parse("f1db",RacingData(true));
        Require(f1.Count==9 && f1.Contains("Sergio Perez\tSergio Pérez\t\t") &&
                f1.Contains("Racing, \"West\"\tRacing, \"West\"\t\t") && f1.Contains("Test Ring\tTest-Ring\t\t") &&
                f1.Contains("Other Ring\tOther Ring\t\t"),"F1DB CSV parsing");
        try{Parse("f1db",RacingData(false));throw new Exception("Incomplete F1DB accepted");}
        catch(InvalidDataException){}
        try{Parse("cmudict",Encoding.UTF8.GetBytes("<html>error</html>"));throw new Exception("Invalid CMU data accepted");}
        catch(InvalidDataException){}
    }
}
