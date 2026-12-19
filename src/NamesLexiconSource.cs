using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using JsonObject=System.Collections.Generic.Dictionary<string,object>;

// Requests are independent of subtitles, personal entries and installed dictionaries.
// Only upstream identifiers are stored here. No name or translation is bundled.
internal static class NamesLexiconSource
{
    const int MiB=1024*1024;
    const string Latest="https://api.github.com/repos/scriptin/jmdict-simplified/releases/latest";
    const string Downloads="https://github.com/scriptin/jmdict-simplified/releases/download/";
    const string Entities="https://www.wikidata.org/w/api.php?action=wbgetentities&props=labels%7Caliases"+
        "&languages=en%7Cmul%7Czh-cn%7Czh-hans%7Czh%7Cja&format=json&ids=";
    static readonly UTF8Encoding Utf8=new UTF8Encoding(false,true);

    internal static void Fetch(string id,LexiconDownload source,Action<string,string,string,string> emit)
    {
        source.Check();
        if(id=="jmnedict"){
            source.Report("正在查询 JMnedict 最新版本");
            string digest;
            string url=ReleaseUrl(File.ReadAllText(source.Get(Latest,"release.json",2*MiB),Utf8),out digest);
            source.Report("正在下载 JMnedict 日语专名");
            string zip=source.Get(url,"jmnedict.zip",48*MiB);
            source.Check();
            using(var sha=SHA256.Create())
            using(var file=File.OpenRead(zip)){
                string actual=BitConverter.ToString(sha.ComputeHash(file)).Replace("-","");
                if(!String.Equals(actual,digest,StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("JMnedict 下载文件与发布的 SHA-256 不符。");
                file.Position=0;
                source.Report("正在整理 JMnedict 读音");
                if(ReadJapaneseNames(file,source.Check,source.Report,emit)<500000)
                    throw new InvalidDataException("JMnedict 数据不完整。");
            }
        }else if(id=="wikidata"){
            var names=new Dictionary<string,string[]>(StringComparer.OrdinalIgnoreCase);
            const int batch=50;
            for(int i=0;i<Ids.Length;i+=batch){
                source.Check();
                source.Report("正在查询 Wikidata 第 "+(i/batch+1)+" 批，共 "+((Ids.Length+batch-1)/batch)+" 批");
                int count=Math.Min(batch,Ids.Length-i);
                string url=Entities+String.Join("%7C",Ids,i,count);
                string file=source.Get(url,"entities-"+i+".json",2*MiB);
                AddEntities(File.ReadAllText(file,Utf8),new ArraySegment<string>(Ids,i,count),names);
            }
            int rows=0;
            foreach(var item in names){
                if(item.Value==null)continue;
                source.Check();
                emit(item.Key,item.Value[0],item.Value[1],"");
                rows++;
            }
            if(rows<600)throw new InvalidDataException("Wikidata 数据不完整。");
        }else throw new ArgumentException("未知专名词库。","id");
        source.Check();
    }

    static JsonObject Parse(string json)
    {
        var reader=new JavaScriptSerializer{MaxJsonLength=2*MiB,RecursionLimit=24};
        var result=reader.DeserializeObject(json) as JsonObject;
        if(result==null)throw new InvalidDataException("无法解析词库数据。");
        return result;
    }
    static object Get(JsonObject obj,string key)
    {
        object value;
        return obj!=null && obj.TryGetValue(key,out value)?value:null;
    }
    static string Text(JsonObject obj,string key)
    {
        return (Get(obj,key) as string ?? "").Trim();
    }

    // Construct the URL from a validated tag. Never follow an arbitrary URL in the manifest.
    internal static string ReleaseUrl(string json,out string digest)
    {
        var release=Parse(json);
        string tag=Text(release,"tag_name");
        var assets=Get(release,"assets") as object[];
        if(assets!=null && Regex.IsMatch(tag,@"\A[0-9]{1,4}(\.[0-9]{1,4}){2}\+[0-9]{14}\z")){
            string expected="jmnedict-all-"+tag+".json.zip";
            foreach(var value in assets){
                var asset=value as JsonObject;
                if(Text(asset,"name")!=expected)continue;
                string hash=Text(asset,"digest");
                if(!Regex.IsMatch(hash,@"\Asha256:[a-fA-F0-9]{64}\z"))break;
                digest=hash.Substring(7);
                return Downloads+Uri.EscapeDataString(tag)+"/"+Uri.EscapeDataString(expected);
            }
        }
        throw new InvalidDataException("未找到带 SHA-256 的 JMnedict 最新发行文件。");
    }

    // Bound both actual expanded bytes and line length before decoding the JSON.
    // ZIP metadata alone is not an expansion limit. Never extract files by name.
    static IEnumerable<string> Lines(ZipArchiveEntry entry,Action check)
    {
        if(entry.Length<=0 || entry.Length>320*MiB)throw new InvalidDataException("JMnedict 文件大小异常。");
        var block=new byte[32768];
        var line=new byte[65536];
        long total=0;
        int count,used=0;
        using(var stream=entry.Open()){
            while((count=stream.Read(block,0,block.Length))!=0){
                check();
                total+=count;
                if(total>entry.Length)throw new InvalidDataException("JMnedict 解压长度超限。");
                for(int start=0;start<count;){
                    int end=Array.IndexOf(block,(byte)10,start,count-start);
                    int length=(end<0?count:end)-start;
                    if(used+length>line.Length)throw new InvalidDataException("JMnedict 词条过长。");
                    Buffer.BlockCopy(block,start,line,used,length);
                    used+=length;
                    if(end<0)break;
                    yield return Utf8.GetString(line,0,used).Trim();
                    used=0;
                    start=end+1;
                }
            }
        }
        if(total!=entry.Length)throw new InvalidDataException("JMnedict 解压文件不完整。");
        if(used!=0)yield return Utf8.GetString(line,0,used).Trim();
    }

    static string JapaneseField(object value)
    {
        string field=Text(value as JsonObject,"text");
        if(field.Length==0 || field.Length>128 || field.IndexOfAny(InvalidCharacters)>=0)
            throw new InvalidDataException("JMnedict 词条格式异常。");
        return field;
    }
    static readonly char[] InvalidCharacters={'\0','\r','\n','\t'};

    // The upstream JSON export writes one word per line. Decode one entry at
    // a time and match each kana reading to its applicable kanji only.
    internal static int ReadJapaneseNames(Stream file,Action check,Action<string> report,
        Action<string,string,string,string> emit)
    {
        var reader=new JavaScriptSerializer{MaxJsonLength=65536,RecursionLimit=16};
        int rows=0;
        bool words=false,finished=false;
        using(var zip=new ZipArchive(file,ZipArchiveMode.Read,true)){
            if(zip.Entries.Count!=1 || !zip.Entries[0].Name.EndsWith(".json",StringComparison.Ordinal))
                throw new InvalidDataException("JMnedict 压缩文件格式异常。");
            foreach(string line in Lines(zip.Entries[0],check)){
                if(!words){
                    if(line.StartsWith("\"words\":",StringComparison.Ordinal) && line.EndsWith("[",StringComparison.Ordinal))words=true;
                    continue;
                }
                if(line.Length==0 || line=="}")continue;
                if(finished)throw new InvalidDataException("JMnedict 存在多余数据。");
                finished=line.EndsWith("]",StringComparison.Ordinal);
                if(line=="]")continue;
                var word=reader.DeserializeObject(line.TrimEnd(',',']')) as JsonObject;
                string id=Text(word,"id");
                if(id=="9999990")continue; // Dictionary creation date.
                var spellings=Get(word,"kanji") as object[];
                var readings=Get(word,"kana") as object[];
                if(id.Length==0 || spellings==null || readings==null || readings.Length==0 ||
                    readings.Length>64 || spellings.Length>64)
                    throw new InvalidDataException("JMnedict 词条结构异常。");
                foreach(var kana in readings){
                    string reading=JapaneseField(kana);
                    var targets=Get(kana as JsonObject,"appliesToKanji") as object[];
                    if(targets==null || targets.Length>64)throw new InvalidDataException("JMnedict 读音标记异常。");
                    // A kana-only name uses its own spelling. Do not generate aliases
                    // that would force an arbitrary kanji for a shared pronunciation.
                    for(int i=0;i<Math.Max(1,spellings.Length);i++){
                        string name=spellings.Length==0?reading:JapaneseField(spellings[i]);
                        if(spellings.Length!=0 && Array.IndexOf(targets,"*")<0 && Array.IndexOf(targets,name)<0)continue;
                        if(++rows>1500000)throw new InvalidDataException("JMnedict 词条数量超限。");
                        if(rows%25000==0)report("已整理 JMnedict 读音 "+rows.ToString("N0",CultureInfo.InvariantCulture)+" 条");
                        emit(name,name,"",reading);
                    }
                }
            }
        }
        if(!finished)throw new InvalidDataException("JMnedict 文件不完整。");
        return rows;
    }

    static readonly Regex UnsafeField=new Regex(@"[\p{C}\p{Zl}\p{Zp}<>|]");
    static string Label(JsonObject labels,params string[] languages)
    {
        foreach(string lang in languages){
            string name=Text(Get(labels,lang) as JsonObject,"value");
            if(name.Length>0 && name.Length<=72 && !UnsafeField.IsMatch(name))return name;
        }
        return "";
    }
    static void Add(Dictionary<string,string[]> names,string key,string original,string chinese)
    {
        string[] previous;
        if(!names.TryGetValue(key,out previous))names.Add(key,new[]{original,chinese});
        else if(previous!=null && (previous[0]!=original || previous[1]!=chinese))
            names[key]=null; // An ambiguous name must not depend on the order of requests.
    }

    static readonly Regex AliasText=new Regex(@"\A[\p{L}\p{N}][\p{L}\p{N} .:&+'-]+\z");
    static readonly Regex Person=new Regex(@"\A\p{Lu}\p{Ll}{1,20} \p{Lu}\p{Ll}{1,20}\z");
    static readonly Regex Acronym=new Regex(@"\A[A-Z][A-Z0-9:]{1,6}( ?[A-Z0-9][A-Za-z0-9]{0,10})?\z");
    static readonly Regex WordBreaks=new Regex(@"[ .-]");
    static bool Equivalent(string id,string name,string alias)
    {
        if(alias.Length<3 || alias.Length>72 || !AliasText.IsMatch(alias) ||
           alias.Equals(name,StringComparison.OrdinalIgnoreCase))return false;
        if(WordBreaks.Replace(alias,"").Equals(WordBreaks.Replace(name,""),StringComparison.OrdinalIgnoreCase))return true;
        if(Handles.Contains(id) && Person.IsMatch(alias))return true;
        if(alias.StartsWith(name,StringComparison.Ordinal) &&
            Regex.IsMatch(alias.Substring(name.Length),@"\A([A-Z]{2}| [0-9]D|\.[a-z]{2})\z"))return true;
        if(TitleVariants.Contains(id) && alias.Length>=10 && alias.Contains(" "))return true;
        // Many game and anime initials coincide with unrelated brands. Limit
        // acronym expansion to reviewed entities with distinctive abbreviations.
        return Abbreviations.Contains(id) && Acronym.IsMatch(alias);
    }

    internal static void AddEntities(string json,IEnumerable<string> ids,Dictionary<string,string[]> names)
    {
        var entities=Get(Parse(json),"entities") as JsonObject;
        if(entities==null)throw new InvalidDataException("Wikidata 查询未返回实体。");
        foreach(string id in ids){
            var entity=Get(entities,id) as JsonObject;
            if(Text(entity,"id")!=id)throw new InvalidDataException("Wikidata 未返回实体 "+id+"。");
            var labels=Get(entity,"labels") as JsonObject;
            string name=Label(labels,"en","mul");
            if(name.Length<2)continue;
            string zh=Label(labels,"zh-cn","zh-hans","zh");
            if(SkipTranslation.Contains(id) || !Regex.IsMatch(zh,@"[\u3400-\u9fff]"))zh="";
            else zh=Regex.Replace(LocalQwen.ChineseScript(zh,"zh"),@"\s+\([\u3400-\u9fff]{1,10}\)\z","");
            Add(names,name,name,zh);
            string ja=Label(labels,"ja");
            if(Regex.IsMatch(ja,@"[\u3041-\u3096\u30a1-\u30fa\u3400-\u9fff]"))
                Add(names,ja,ja,zh);
            var aliases=Get(entity,"aliases") as JsonObject;
            foreach(string lang in new[]{"en","mul"}){
                var entries=Get(aliases,lang) as object[];
                if(entries==null)continue;
                foreach(var value in entries){
                    string alias=Text(value as JsonObject,"value");
                    if(Equivalent(id,name,alias))Add(names,alias,name,zh);
                }
            }
        }
    }

    // Reviewed IDs where the upstream translation is ambiguous, refers to
    // a different work, or literally translates a broadcaster's handle.
    static readonly HashSet<string> SkipTranslation=new HashSet<string>{
        "Q106539012","Q64747569","Q21708200","Q7893816","Q1141245","Q117084855","Q643572",
        "Q178570","Q128896","Q11354","Q633182","Q54913666","Q115641899","Q717600"
    };
    static readonly HashSet<string> Handles=new HashSet<string>{"Q50716407","Q55956238"};
    static readonly HashSet<string> TitleVariants=new HashSet<string>{"Q110157755"};
    static readonly HashSet<string> Abbreviations=new HashSet<string>{
        "Q1092448","Q3063041","Q106239881","Q28456226","Q183484","Q5295","Q5300",
        "Q115305900","Q121362277","Q189436","Q30642","Q19841877","Q456157","Q17054505",
        "Q21707789","Q171477","Q63184502","Q17452","Q23648408","Q842146","Q214232",
        "Q5449393","Q179412","Q14594724","Q173604"
    };

    // Selected broadcasters, games, 3D and software development, anime and racing.
    // Selecting by ID also distinguishes entities with identical titles.
    static readonly string[] Ids=(@"
Q50716407 Q55956238 Q72219322 Q50825725 Q30502174 Q104589878 Q113818347 Q104833873 Q50825729 Q61789029
Q83566876 Q114834007 Q56486675 Q50279901 Q24204118 Q104641928 Q64747569 Q104883362 Q13423853 Q57618112
Q16729001 Q20089050 Q106539012 Q99196256 Q105396829 Q104589982 Q110084960 Q59240315 Q105071044 Q108688199
Q111435389 Q106650126 Q124515827 Q102526993 Q15618298 Q48428626 Q65246991 Q113450352 Q16729535 Q1060165
Q1054000 Q19827848 Q21161576 Q22019716 Q945632 Q483981 Q55726679 Q647793 Q24884615 Q24702794
Q25223187 Q55656993 Q173136 Q2595529 Q272597 Q212324 Q1092448 Q135964 Q79604 Q251322
Q3353120 Q83570 Q751281 Q110779090 Q628051 Q608276 Q63966 Q16972633 Q870033 Q643572
Q21658271 Q243720 Q260080 Q97167512 Q1470268 Q460296 Q112144378 Q188695 Q19407678 Q178570
Q375913 Q28957081 Q28957041 Q681360 Q477690 Q18154350 Q619942 Q72948 Q1801300 Q106239881
Q1531701 Q633182 Q494750 Q927221 Q851953 Q752176 Q28456226 Q1821756 Q190149 Q676252
Q1813564 Q1501872 Q568742 Q189177 Q115800674 Q7922776 Q1154597 Q663554 Q735256 Q3063041
Q2119595 Q60997373 Q229367 Q94701573 Q184793 Q121362472 Q123134457 Q183484 Q487343 Q5295
Q5300 Q56274119 Q825762 Q295089 Q28845729 Q19481932 Q182477 Q248 Q128896 Q713418
Q21708200 Q116758847 Q115564437 Q116709136 Q125919502 Q135297698 Q138940795 Q107435063 Q116793893 Q138457287
Q116698014 Q131577453 Q123361035 Q116894231 Q130234299 Q119718658 Q112114913 Q124333951 Q108943604 Q113070628
Q113660857 Q105078662 Q124544998 Q123367593 Q116798355 Q120759195 Q15733006 Q131980386 Q132451509 Q117286419
Q108941486 Q115305900 Q2539 Q197536 Q830687 Q11660 Q121362277 Q47509047 Q21447895 Q165277
Q197520 Q124636097 Q130145067 Q189436 Q30642 Q1406 Q107269746 Q18168774 Q388 Q381
Q7715973 Q94 Q14944085 Q48524 Q777 Q698 Q133247080 Q35773 Q22906900 Q41242
Q9661 Q18913176 Q19841877 Q1206660 Q1688472 Q1484375 Q250328 Q13233410 Q189722 Q131382
Q28975246 Q267193 Q2033 Q82268 Q186055 Q364 Q16639197 Q2493781 Q549037 Q15206305
Q22661306 Q7725312 Q28957072 Q7491312 Q456157 Q17054505 Q725967 Q4778915 Q56069184 Q56102498
Q11354 Q306144 Q192490 Q319417 Q850 Q2136322 Q3050461 Q1165204 Q787177 Q185524
Q18150728 Q82231 Q39162 Q165194 Q25104949 Q749568 Q44484 Q859938 Q2063 Q281876
Q2115 Q46441 Q8811 Q2053 Q1193600 Q5310 Q2005 Q978185 Q28865 Q37227
Q251 Q15777 Q2407 Q2370 Q161053 Q575650 Q17118377 Q59 Q42478 Q406009
Q188531 Q47607 Q189248 Q840410 Q5289 Q21622213 Q756100 Q65070939 Q19399674 Q28925578
Q24589705 Q56062435 Q55641291 Q16863097 Q21614124 Q39072787 Q55774523 Q102173844 Q893195 Q16878131
Q842014 Q289281 Q101119404 Q190478 Q178817 Q720314 Q13166 Q847465 Q607119 Q21707789
Q22907849 Q17130715 Q96186334 Q129793 Q83380 Q215016 Q360424 Q17628502 Q9587 Q191782
Q8038 Q604945 Q8041 Q171477 Q60747998 Q103994532 Q11255 Q11272 Q9344 Q9340
Q9334 Q28406404 Q94979732 Q4555537 Q39052374 Q117084855 Q866 Q99438379 Q48938223 Q1136
Q15718485 Q209330 Q355 Q3077586 Q697233 Q92526 Q283233 Q860580 Q55606242 Q196259
Q1359568 Q14772 Q95 Q2283 Q312 Q380 Q3884 Q1636958 Q160120 Q20718
Q41187 Q8093 Q337535 Q59510068 Q1486288 Q1323662 Q63184502 Q15281614 Q98973368 Q19610114
Q122761124 Q107542665 Q170519 Q119090835 Q193559 Q121717742 Q173941 Q94912 Q344341 Q178824
Q200491 Q188273 Q739711 Q7098994 Q684425 Q207784 Q1194689 Q14428 Q2414469 Q315577
Q22123955 Q122741 Q45700 Q1129295 Q735267 Q28686397 Q720871 Q4042609 Q7884447 Q1141245
Q780528 Q4035237 Q109342583 Q49740 Q56884780 Q112430705 Q349375 Q50822580 Q223341 Q67650639
Q86919275 Q17452 Q23648408 Q14594724 Q27438121 Q15717790 Q111165107 Q842146 Q771541 Q139995476
Q61478103 Q192156 Q125962931 Q54913666 Q131007 Q207948 Q239288 Q290106 Q244030 Q73154387
Q8262784 Q15139655 Q28937399 Q125175413 Q20031743 Q692989 Q65059474 Q108896777 Q111983519 Q29169625
Q117750031 Q63789030 Q105344455 Q42404311 Q18339082 Q864 Q20966579 Q12393 Q17185964 Q64577191
Q11168 Q28234671 Q13427106 Q64566657 Q2569953 Q105552720 Q1765733 Q54093632 Q30252256 Q123699158
Q99441852 Q615908 Q214232 Q5449393 Q99397792 Q15225985 Q119294958 Q119362054 Q275950 Q96216515
Q64826862 Q99431276 Q20112508 Q54906424 Q17154554 Q1153708 Q115641899 Q24666782 Q115641709 Q717600
Q98582386 Q108481438 Q109820884 Q17634308 Q116980062 Q110999026 Q105486599 Q118374430 Q18345763 Q107214683
Q55679 Q124679947 Q133560582 Q10896671 Q127162066 Q127328619 Q124357469 Q23013817 Q332697 Q16267631
Q21039924 Q58045522 Q29300592 Q63294487 Q59756366 Q115641620 Q110726215 Q30639210 Q48078440 Q62569141
Q28451532 Q18149495 Q96417649 Q85760410 Q123404756 Q99990957 Q133247101 Q23038939 Q15304961 Q10279881
Q16267841 Q110379185 Q21039915 Q105100327 Q113989188 Q15297043 Q20113718 Q29045915 Q7969348 Q3790509
Q75135732 Q24514682 Q17183996 Q132178505 Q106686950 Q118645527 Q193581 Q279446 Q472909 Q382108
Q837923 Q7766240 Q4267401 Q3182559 Q323862 Q10493813 Q64441774 Q20899735 Q126462072 Q28062624
Q27950674 Q18345138 Q99397916 Q20155528 Q99397854 Q117716202 Q97120062 Q1757876 Q12579896 Q24050047
Q126405953 Q34852 Q18149274 Q16972008 Q62049495 Q19581568 Q1471545 Q55662649 Q21246348 Q105038239
Q131433899 Q16829376 Q300920 Q28667972 Q26971382 Q2020 Q477916 Q904 Q24862683 Q586025
Q55522899 Q65240543 Q18047903 Q1834 Q189562 Q696071 Q5102879 Q696918 Q65231576 Q97310775
Q65235667 Q98642652 Q48751907 Q20718351 Q27863 Q110157755 Q482494 Q662 Q207981 Q101244908
Q92580 Q108069627 Q103888159 Q65551313 Q11102941 Q63981675 Q235311 Q120300 Q1643098 Q49182
Q1134906 Q53353 Q22101190 Q482482 Q24867647 Q10913555 Q552682 Q550596 Q95688943 Q104012678
Q11604296 Q182950 Q55400 Q155653 Q39571 Q21697406 Q110126272 Q59692464 Q335080 Q877325
Q11231001 Q306422 Q770328 Q1142035 Q907311 Q477948 Q931 Q2142 Q105037411 Q85805158
Q18206694 Q9351 Q12379 Q191626 Q1968 Q2239218 Q9673 Q17319645 Q17541912 Q22007193
Q28741262 Q10514 Q544856 Q112073790 Q82805 Q59209579 Q82816 Q9671 Q10490 Q42311
Q75820 Q11192 Q173663 Q169898 Q172030 Q65954812 Q25412511 Q171337 Q16300222 Q120756696
Q131323328 Q171402 Q172851 Q171417 Q171400 Q171358 Q9102 Q8019 Q8000 Q7980
Q173604 Q565573 Q3496485 Q28135989 Q128210968 Q76638952 Q118876059 Q123688361 Q117246174 Q55080116
Q55630549 Q14116 Q48493 Q134067 Q81414 Q1438774 Q204474 Q24228 Q114268910 Q29034274
Q21078985 Q254255 Q20031747 Q55004330 Q1500337 Q3853685 Q179412 Q174170 Q87416343 Q918
Q870780 Q131416873 Q85738917 Q25106376 Q130288245 Q131535482 Q113940039 Q192776 Q17062154 Q848985
Q627877 Q14636918 Q117715451 Q96677963 Q85518571 Q96237091 Q7893816
").Split((char[])null,StringSplitOptions.RemoveEmptyEntries);
}
