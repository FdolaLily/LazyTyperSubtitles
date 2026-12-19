using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// One per listening session. Never feed the preceding transcript into a
// model. Retain only a few recognized names and a deadline for each topic.
internal sealed class CaptionLexicon : IDisposable
{
    const RegexOptions Ignore=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
    static readonly Regex Tools=new Regex(@"\b(?:coding|programming|source code|codebase|github|database|javascript|python|compiler|chatgpt|openai|ai models?|api|server|gpu|ssd|llm)\b",Ignore);
    static readonly Regex Graphics=new Regex(@"\b(?:3[dD] (?:models?|printing|assets?|meshes|software|animation)|blender (?:models?|files?|assets?|plugins?)|(?:model|render|mesh) in blender|text.to.3d)\b",Ignore);
    static readonly Regex Latin=new Regex(@"[A-Za-z0-9][A-Za-z0-9_+#'à-žÀ-Þ.-]*");
    static readonly Regex Japanese=new Regex(@"[\u3400-\u9fff々]{2,10}|[\u30a1-\u30faー]{3,14}");
    static readonly Regex SpokenTech=new Regex(@"\A(?:git hub|engine x|jay son|[a-z](?: [a-z]){2,3})\z",Ignore);
    static readonly Regex SplitToken=new Regex(@"\A[A-Z][bcdfghjklmnpqrstvwxyz]{2,7} [aeou]\z");
    static readonly Regex DistinctName=new Regex(@"\A(?:minecraft|github|xqc|openai|chatgpt|nvidia|javascript|youtube|playstation|wikidata|pokemon)\z",Ignore);
    static readonly Regex WesternName=new Regex(@"\A[A-Za-z0-9À-ž .+#_’'-]+\z");
    static readonly Regex JapaneseName=new Regex(@"\A[\u3041-\u30ff\u3400-\u9fff々 ]+\z");
    static readonly Regex SafeName=new Regex(@"\A[\p{L}\p{M}\p{N}][\p{L}\p{M}\p{N} .+#_’'・ー-]{0,47}\z");
    static readonly LexiconDatabase.Entry[] Empty=new LexiconDatabase.Entry[0];
    readonly Dictionary<string,LexiconDatabase.Entry[]> cache=new Dictionary<string,LexiconDatabase.Entry[]>(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<char,List<PersonalEntry>> custom=new Dictionary<char,List<PersonalEntry>>();
    readonly Dictionary<string,long> names=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
    PersonalLexicon settings;
    LexiconDatabase db;
    long now,techUntil=-1,graphicsUntil=-1;
    bool race;
    int revision=-1;
    public void Dispose(){if(db!=null){db.Dispose();db=null;}}

    internal sealed class Line
    {
        internal string Text;
        internal readonly Dictionary<string,string> Terms=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        internal string Glossary()
        {
            var pairs=new List<string>();
            int bytes=0;
            foreach(var term in Terms){
                if(!SafeName.IsMatch(term.Key) || !SafeName.IsMatch(term.Value))continue;
                string pair=term.Key+"→"+term.Value;
                bytes+=Encoding.UTF8.GetByteCount(pair);
                if(bytes>160 || pairs.Count==5)break;
                pairs.Add(pair);
            }
            return pairs.Count==0?"":"本句术语表（原文→译名）"+String.Join("，",pairs)+"。";
        }
        internal string Translated(string translation,string target)
        {
            if(Terms.Count==0 || (target!="zh" && target!="zh-Hant"))return translation;
            // Resolve any verbatim source names left in the translation.
            // Never substitute inside a longer English word or a previous replacement.
            string pattern=String.Join("|",Terms.Keys.OrderByDescending(s=>s.Length).Select(Regex.Escape));
            return Regex.Replace(translation,pattern,m=>{
                string replacement;
                return Boundary(translation,m.Index,m.Length) && Terms.TryGetValue(m.Value,out replacement)?
                    LocalQwen.ChineseScript(replacement,target):m.Value;
            },Ignore);
        }
    }

    void Add(PersonalEntry entry,string key)
    {
        char first=Char.ToUpperInvariant(key[0]);
        List<PersonalEntry> group;
        if(!custom.TryGetValue(first,out group))custom[first]=group=new List<PersonalEntry>();
        group.Add(entry);
    }

    internal void Begin(long start,bool racing,PersonalLexicon snapshot)
    {
        now=start;
        if(revision!=LexiconStore.Revision){
            revision=LexiconStore.Revision;
            Dispose();
            cache.Clear();
            db=LexiconDatabase.Available?LexiconDatabase.Open():null;
            settings=null;
        }
        UsePersonal(snapshot);
        race=racing;
        foreach(string name in names.Where(k=>k.Value<now).Select(k=>k.Key).ToArray())names.Remove(name);
    }

    void UsePersonal(PersonalLexicon snapshot)
    {
        if(settings!=snapshot){
            settings=snapshot;
            custom.Clear();
            var literals=new HashSet<string>(settings.Entries.Select(e=>e.Alias),StringComparer.OrdinalIgnoreCase);
            foreach(var item in settings.Entries){
                Add(item,item.Alias);
                if(literals.Add(item.Original))
                    Add(new PersonalEntry(item.Original,item.Original,item.Chinese),item.Original);
            }
            foreach(var group in custom.Values)group.Sort((x,y)=>y.Alias.Length.CompareTo(x.Alias.Length));
            names.Clear();
            techUntil=graphicsUntil=-1;
        }
    }

    // Dictation uses only the user's aliases. No downloaded dictionaries,
    // language-specific guesses, topic memory or translated names.
    internal static string ApplyPersonal(string text,PersonalLexicon snapshot)
    {
        if(!snapshot.Entries.Any())return text;
        using(var lexicon=new CaptionLexicon()){
            lexicon.UsePersonal(snapshot);
            return lexicon.Apply(text,null,false).Text;
        }
    }

    internal string HotWords(bool japanese)
    {
        var selected=new List<string>();
        int remaining=120;
        IEnumerable<string> candidates=names.OrderByDescending(x=>x.Value).Select(x=>x.Key);
        // Never pick the first few entries of a large imported dictionary.
        var script=japanese?JapaneseName:WesternName;
        var explicitNames=settings.Entries.Where(x=>x.Alias==x.Original && script.IsMatch(x.Original)).Take(7).ToList();
        if(explicitNames.Count<=6)candidates=explicitNames.Select(x=>x.Original).Concat(candidates);
        foreach(string name in candidates.Distinct(StringComparer.OrdinalIgnoreCase)){
            if(name.Length<2 || !SafeName.IsMatch(name) || !script.IsMatch(name))continue;
            int bytes=Encoding.UTF8.GetByteCount(name)+2;
            if(bytes>remaining)continue;
            selected.Add(name);
            remaining-=bytes;
            if(selected.Count==6)break;
        }
        return String.Join(", ",selected);
    }

    LexiconDatabase.Entry[] Find(string key)
    {
        LexiconDatabase.Entry[] rows;
        if(db==null)return Empty;
        if(cache.TryGetValue(key,out rows))return rows;
        try{
            if(cache.Count>=512)cache.Clear();
            return cache[key]=db.Lookup(key);
        }catch(IOException){
            Dispose();
            LatencyProbe.Note("lexicon_unavailable",null,0);
            return Empty;
        }
    }

    static bool Word(char c){return c=='_' || (c<0x3000 && Char.IsLetterOrDigit(c));}
    static bool Boundary(string text,int i,int length)
    {
        int end=i+length;
        return !(i>0 && Word(text[i-1]) && Word(text[i])) &&
            !(end<text.Length && Word(text[end-1]) && Word(text[end]));
    }

    PersonalEntry Personal(string text,int pos)
    {
        List<PersonalEntry> list;
        if(custom.TryGetValue(Char.ToUpperInvariant(text[pos]),out list))
            foreach(var entry in list){
                int n=entry.Alias.Length;
                if(n<=text.Length-pos && String.Compare(text,pos,entry.Alias,0,n,StringComparison.OrdinalIgnoreCase)==0 &&
                    Boundary(text,pos,n))return entry;
            }
        return null;
    }

    string Phones(string key)
    {
        var rows=Find(key).Where(x=>x.Source=="cmudict").Take(2).ToArray();
        return rows.Length==1?rows[0].Reading:null;
    }
    LexiconDatabase.Entry HeardPair(string key,bool racing)
    {
        if(!settings.Enabled("cmudict"))return null;
        var parts=key.Split(' ');
        if(parts.Length!=2 || !Char.IsUpper(parts[0][0]) || !Char.IsUpper(parts[1][0]))return null;
        var left=Phones(parts[0]);
        if(left==null)return null;
        var right=Phones(parts[1]);
        if(right==null)return null;
        LexiconDatabase.Entry match=null;
        foreach(var item in Find(LexiconDatabase.SoundKey(left,right))){
            if(!settings.Enabled(item.Source) || (item.Source=="f1db" && !racing))continue;
            var name=item.Original.Split(' ');
            if(name.Length!=2 || !(String.Equals(parts[0],name[0],StringComparison.OrdinalIgnoreCase) ||
                String.Equals(parts[1],name[1],StringComparison.OrdinalIgnoreCase)))continue;
            if(match!=null && item.Original!=match.Original)return null;
            match=item;
        }
        return match;
    }

    LexiconDatabase.Entry BuiltIn(string key,bool tech,bool graphics,bool racing)
    {
        bool phrase=key.Contains(" ");
        if(tech && phrase && settings.Enabled("pronounce") && LexiconStore.Installed("pronounce") && SplitToken.IsMatch(key)){
            // A consonant cluster followed by a detached vowel can be a
            // fragmented product name. Require a unique, recently seen name
            // with the same letters apart from one missing interior vowel.
            string joined=key.Replace(" ",""),match=null;
            foreach(string name in names.Keys){
                if(name.Length!=joined.Length+1)continue;
                for(int i=1;i<name.Length-1;i++){
                    if("aeiou".IndexOf(name[i])<0 || name.Remove(i,1)!=joined)continue;
                    if(match!=null && match!=name)return null;
                    match=name;
                }
            }
            if(match!=null)return new LexiconDatabase.Entry{Original=match,Chinese=""};
        }
        // Small application vocabulary for 3D software not covered by
        // Pronounce. Avoid rewriting ordinary words such as "trip" or "trio".
        if(graphics && settings.Enabled("pronounce") && LexiconStore.Installed("pronounce") && Regex.IsMatch(key,@"\A(?:trip[iey]?o(?: ai)?|try poe)\z",Ignore))
            return new LexiconDatabase.Entry{Original=key.EndsWith(" AI",StringComparison.OrdinalIgnoreCase)?"Tripo AI":"Tripo",Chinese=""};
        LexiconDatabase.Entry best=null;
        var rows=Find(key);
        foreach(var item in rows){
            if(item.Source=="cmudict" || item.Source=="jmnedict" || !settings.Enabled(item.Source))continue;
            if(item.Source=="f1db" && !racing)continue;
            if(item.Source=="pronounce" && !tech)continue;
            string name=item.Original;
            if(!SafeName.IsMatch(name) || name.Length<2)continue;
            bool same=String.Equals(name,key,StringComparison.OrdinalIgnoreCase);
            // Many pronunciation hints are ordinary phrases ("in it", "no sequel").
            // Only accept unambiguous spellings or selected spoken forms.
            if(item.Source=="pronounce" && !same && !SpokenTech.IsMatch(key))continue;
            if(!phrase && !DistinctName.IsMatch(key)){
                if(key.Length<=2 || !same)continue;
                // A common word remains ambiguous even with phonetic
                // correction turned off. Never promote it just for its case.
                if((!LexiconStore.Installed("cmudict") || rows.Any(row=>row.Source=="cmudict")) && item.Source!="f1db" &&
                    !(graphics && key.Equals("Blender",StringComparison.OrdinalIgnoreCase)))continue;
            }
            // In a verbatim caption an abbreviation or alias is not permission
            // to expand the speaker's words to the entity's full label.
            if(item.Source=="wikidata" && !same &&
                !String.Equals(key.Replace(" ",""),name.Replace(" ",""),StringComparison.OrdinalIgnoreCase)){
                if(item.Chinese.Length==0)continue;
                return new LexiconDatabase.Entry{Original=key,Chinese=item.Chinese};
            }
            if(best!=null && !String.Equals(name,best.Original,StringComparison.OrdinalIgnoreCase))return null;
            if(best==null || item.Chinese.Length>0)best=item;
        }
        if(best!=null)return best;
        return phrase && (tech || racing)?HeardPair(key,racing):null;
    }

    void Remember(string name)
    {
        if(names.Count<16 || names.ContainsKey(name))names[name]=now+18000;
    }

    // Run on the current phrase after segmentation. These corrections can
    // change string lengths without moving offsets in the decoder's prefix.
    internal Line Apply(string text,string source,bool complete)
    {
        var line=new Line{Text=text};
        if(String.IsNullOrEmpty(text))return line;
        bool english=source=="en" || source=="auto";
        bool graphics=english && (now<=graphicsUntil || Graphics.IsMatch(text));
        bool tech=english && (graphics || now<=techUntil || Tools.IsMatch(text));
        bool racing=english && (race || RacingContext.Matches(text));
        if(complete && english){
            if(Graphics.IsMatch(text))graphicsUntil=now+60000;
            if(Tools.IsMatch(text))techUntil=now+25000;
        }
        var output=new StringBuilder();
        for(int i=0;i<text.Length;){
            var local=Personal(text,i);
            if(local!=null){
                // Do not let a repeated one-letter rule expand a short phrase
                // beyond the translation context.
                if(output.Length+local.Original.Length+text.Length-i-local.Alias.Length>Math.Max(256,text.Length+96)){
                    output.Append(text,i,local.Alias.Length);
                    i+=local.Alias.Length;continue;
                }
                output.Append(local.Original);
                if(local.Chinese.Length>0)line.Terms[local.Original]=local.Chinese;
                if(complete)Remember(local.Original);
                i+=local.Alias.Length;
                continue;
            }
            if(english && (i==0 || !Word(text[i-1])) && text[i]<128 && Char.IsLetterOrDigit(text[i])){
                int end=i;
                var ends=new List<int>();
                for(int n=0;n<4;n++){
                    Match m=Latin.Match(text,end);
                    if(!m.Success || m.Index!=end || (n>0 && Personal(text,end)!=null))break;
                    int last=end+m.Value.TrimEnd('.').Length;
                    ends.Add(last);
                    if(last+1>=text.Length || text[last]!=' ')break;
                    end=last+1;
                }
                bool matched=false;
                for(int k=ends.Count-1;k>=0;k--){
                    string candidate=text.Substring(i,ends[k]-i);
                    var row=BuiltIn(candidate,tech,graphics,racing);
                    if(row==null)continue;
                    output.Append(row.Original);
                    if(!String.IsNullOrWhiteSpace(row.Chinese) && !line.Terms.ContainsKey(row.Original))
                        line.Terms.Add(row.Original,row.Chinese);
                    if(complete && (row.Original.Contains(" ") || Regex.IsMatch(row.Original,"[A-Z]")))
                        Remember(row.Original);
                    i=ends[k];matched=true;break;
                }
                if(matched)continue;
            }
            output.Append(text[i++]);
        }
        line.Text=output.ToString();
        if(source=="ja" || (source=="auto" && CaptionLanguages.ClearJapanese(line.Text))){
            JapaneseTitle(line,line.Text.TrimEnd('。','！','？','!','?'));
            foreach(Match match in Japanese.Matches(line.Text)){
                JapaneseTitle(line,match.Value);
                if(!complete || !settings.Enabled("jmnedict"))continue;
                var rows=Find(match.Value).Where(x=>x.Source=="jmnedict").ToArray();
                if(rows.Length==0)continue;
                if(!Regex.IsMatch(line.Text.Substring(match.Index+match.Length),@"\A(?:さん|くん|ちゃん|さま|様|君|先生|氏)") &&
                    !line.Terms.ContainsKey(match.Value))continue;
                Remember(rows[0].Original);
                if(rows.Length==1 && rows[0].Reading.Length>1)Remember(rows[0].Reading);
            }
        }
        return line;
    }

    void JapaneseTitle(Line line,string title)
    {
        if(!settings.Enabled("wikidata") || title.Length<2 || line.Terms.ContainsKey(title))return;
        var row=Find(title).FirstOrDefault(e=>e.Source=="wikidata" && e.Original==title && e.Chinese.Length>0);
        if(row!=null)line.Terms[title]=row.Chinese;
    }
}
