using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

// A translation model is a downloaded text GGUF, never an ASR or projector file.
public sealed class TranslationModel
{
    public string PathName { get; private set; }
    public string Name { get; private set; }
    internal string Revision { get; private set; }
    internal bool IsCurrent { get { return Revision == ModelSources.Revision(PathName); } }
    public static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        @"com.lazytyper.desktop\local-models");

    static readonly Regex FilePattern = new Regex(
        @"^qwen(?<version>3[._]?5|3|2[._]?5)[-_](?<size>\d+(?:\.\d+)?)b(?:[-_.].*)?\.gguf$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static TranslationModel FromFile(string path)
    {
        try
        {
            if (!ModelSources.LocalPath(path)) return null;
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\") || !File.Exists(full)) return null;
            string file = Path.GetFileName(full);
            var match = FilePattern.Match(file);
            if (!match.Success || Regex.IsMatch(file, "mmproj|embed|rerank|asr|vl-|coder|incomplete|partial|of-000", RegexOptions.IgnoreCase))
                return null;
            string revision = ModelSources.Revision(full);
            if (revision == null) return null;
            string ver = match.Groups["version"].Value.Replace("_",".");
            if(ver=="35" || ver=="25") ver=ver.Insert(1,".");
            return new TranslationModel { PathName=full, Revision=revision, Name="Qwen"+ver+"-"+match.Groups["size"].Value+"B" };
        }
        catch (Exception e) {
            if (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) return null;
            throw;
        }
    }

    public static List<TranslationModel> Installed(string folder, params string[] extra)
    {
        string portable = String.Equals(folder, Folder, StringComparison.OrdinalIgnoreCase)
            ? ModelSources.TranslationFolder : folder;
        return Discover(portable,ModelSources.Portable && String.Equals(folder,Folder,StringComparison.OrdinalIgnoreCase)?null:folder,extra);
    }

    internal static List<TranslationModel> Discover(string portable, string legacy, params string[] extra)
    {
        var files = new List<string>();
        try
        {
            if (ModelSources.LocalPath(portable) && Directory.Exists(portable))
                files.AddRange(Directory.GetFiles(portable, "qwen*.gguf"));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        var adjacent = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
        try
        {
            if (ModelSources.LocalPath(legacy) && Directory.Exists(legacy))
                foreach (var dir in Directory.GetDirectories(legacy, "polish-qwen*"))
                {
                    try { files.AddRange(Directory.GetFiles(dir,"*.gguf")); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        if (extra != null) files.AddRange(extra);
        return files.Distinct(StringComparer.OrdinalIgnoreCase).Select(FromFile)
            .Where(m=>m!=null).OrderByDescending(m=>adjacent.Contains(m.PathName))
            .ThenByDescending(m=>m.Name=="Qwen3.5-4B")
            .ThenBy(m=>m.Name,StringComparer.OrdinalIgnoreCase).ThenBy(m=>m.PathName,StringComparer.OrdinalIgnoreCase).ToList();
    }

    public static TranslationModel Preferred(string savedPath)
    {
        return FromFile(savedPath) ?? Installed(Folder).FirstOrDefault();
    }

    public bool SameAs(TranslationModel other)
    {
        return other != null && String.Equals(PathName, other.PathName, StringComparison.OrdinalIgnoreCase);
    }
}

// Only UI preferences are stored. Save a new model after successfully loading it.
public sealed class Preferences
{
    static readonly string Root=AppDomain.CurrentDomain.BaseDirectory;
    internal static readonly string Config = ModelSources.Portable?Path.Combine(Root,"settings.json"):Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LazyTyperSubtitles", "settings.json");
    static readonly Regex LanguageTag = new Regex(
        @"\A[a-z]{2,3}(?:-[a-z]{4})?(?:-[a-z]{2}|-[0-9]{3})?\z", RegexOptions.CultureInvariant);
    internal static readonly string[] VoiceHotkeys={"ctrl-win","ctrl-alt-space","f8"};
    internal static readonly string[] VoiceReplayKeys={"ctrl-alt-v","ctrl-shift-f9","off"};
    internal static readonly string[] VoiceMethods={"auto","keyboard","paste"};
    string voiceDevice="",voiceHotkey=VoiceHotkeys[0],voiceReplay=VoiceReplayKeys[0],voiceMethod=VoiceMethods[0];
    string mode = "balanced", filter = "normal", source = "auto", target = "zh";
    int holdMs;
    int sourceFont=15, translationFont=25, transparency=4;
    string sourceInk="#B5C1D0", translationInk="#FFFFFF";
    static string ColorCode(string value,string fallback){
        return Regex.IsMatch(value??"", @"\A#[0-9a-fA-F]{6}\z") ? value.ToUpperInvariant() : fallback;
    }
    public int SourceFontSize {get{return sourceFont;}set{sourceFont=Math.Max(10,Math.Min(64,value));}}
    public int TranslationFontSize {get{return translationFont;}set{translationFont=Math.Max(10,Math.Min(64,value));}}
    public string SourceColor {get{return sourceInk;}set{sourceInk=ColorCode(value,"#B5C1D0");}}
    public string TranslationColor {get{return translationInk;}set{translationInk=ColorCode(value,"#FFFFFF");}}
    public int BackgroundTransparency {get{return transparency;}set{transparency=Math.Max(0,Math.Min(100,value));}}
    public bool AutoHideBackground {get;set;}
    public int WindowLeft {get;set;}
    public int WindowTop {get;set;}
    public int WindowWidth {get;set;}
    public int WindowHeight {get;set;}
    public string AsrPath {get;set;}
    public bool ShareAsr {get;set;}
    public bool VoiceEnabled {get;set;}
    public bool VoiceKeepReady {get;set;}
    public string VoiceDevice
    {
        get { return voiceDevice; }
        set {
            voiceDevice = String.IsNullOrWhiteSpace(value) || value.Length>256 || value.Any(Char.IsControl)
                ? "" : value;
        }
    }
    public string VoiceHotkey { get {return voiceHotkey;} set {voiceHotkey=Choice(value,VoiceHotkeys);} }
    public string VoiceReplay { get {return voiceReplay;} set {voiceReplay=Choice(value,VoiceReplayKeys);} }
    public string VoiceMethod { get {return voiceMethod;} set {voiceMethod=Choice(value,VoiceMethods);} }
    // An explicit ASR-only setup is complete even without a translation file.
    // Retain Target so adding a translator later restores the preferred language.
    public bool SpeechOnlySetup {get;set;}
    internal bool NeedsTranslationSetup {
        get {return !SpeechOnlySetup && Target!="original" && Source!=Target;}
    }

    public bool Bilingual { get; set; }
    public string ModelPath { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool KeepLast { get; set; }
    public bool CloseToTray { get; set; }
    public bool AutoSleep { get; set; }
    public string Mode
    {
        get { return mode; }
        set {
            string key = Normalize(value);
            mode = key == "stream" || key == "sentence" ? key : "balanced";
        }
    }
    public string Filter
    {
        get { return filter; }
        set {
            string key = Normalize(value);
            filter = key == "off" || key == "light" || key == "strong" ? key : "normal";
        }
    }
    public int HoldMs
    {
        get { return holdMs; }
        set { holdMs = value >= 100 && value <= 8000 ? value : 0; }
    }
    public string Source
    {
        get { return source; }
        set { source = Language(value, "auto", "en"); }
    }
    public string Target
    {
        get { return target; }
        set { target = Language(value, "original", "zh"); }
    }

    public Preferences() { Bilingual = AlwaysOnTop = KeepLast = AutoSleep = AutoHideBackground = true; }
    public Preferences Copy() { return (Preferences)MemberwiseClone(); }

    static string Normalize(string value) { return (value ?? "").Trim().ToLowerInvariant(); }
    static string Choice(string value,string[] choices)
    {
        string key=Normalize(value);
        return Array.IndexOf(choices,key)>=0 ? key : choices[0];
    }

    // Keep the selection independent of the languages available in the current model.
    static string Language(string value, string special, string fallback)
    {
        string tag = Normalize(value).Replace('_', '-');
        if (tag == special) return tag;
        if (!LanguageTag.IsMatch(tag)) return fallback;
        string[] parts = tag.Split('-');
        for (int i = 1; i < parts.Length; i++)
            parts[i] = parts[i].Length == 4
                ? Char.ToUpperInvariant(parts[i][0]) + parts[i].Substring(1)
                : parts[i].ToUpperInvariant();
        return String.Join("-", parts);
    }

    static string ResolveLocal(string path)
    {
        if(path==null || !path.StartsWith(@".\",StringComparison.Ordinal))return path;
        try{
            string full=Path.GetFullPath(Path.Combine(Root,path));
            if(full.StartsWith(Root,StringComparison.OrdinalIgnoreCase))return full;
        }catch(ArgumentException){}catch(IOException){}catch(NotSupportedException){}
        return null;
    }
    static string Relative(string path)
    {
        return path!=null && path.StartsWith(Root,StringComparison.OrdinalIgnoreCase)
            ? @".\"+path.Substring(Root.Length) : path;
    }
    public static Preferences Load()
    {
        var p=Load(Config);
        if(ModelSources.Portable){
            p.AsrPath=ResolveLocal(p.AsrPath);
            p.ModelPath=ResolveLocal(p.ModelPath);
        }
        return p;
    }
    internal static Preferences Load(string path)
    {
        // Existing profiles used English when Source was absent or invalid.
        // Start with automatic detection only when no profile exists.
        var p = new Preferences { Source = "en" };
        try
        {
            // Type-check each field so a malformed value cannot discard the others.
            var data = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8))
                as Dictionary<string, object>;
            if (data == null) return p;
            object v;
            if (data.TryGetValue("AsrPath", out v)) p.AsrPath = v as string;
            if (data.TryGetValue("ShareAsr", out v) && v is bool) p.ShareAsr = (bool)v;
            if (data.TryGetValue("VoiceEnabled", out v) && v is bool) p.VoiceEnabled = (bool)v;
            if (data.TryGetValue("VoiceKeepReady", out v) && v is bool) p.VoiceKeepReady = (bool)v;
            if (data.TryGetValue("VoiceDevice", out v)) p.VoiceDevice = v as string;
            if (data.TryGetValue("VoiceHotkey", out v)) p.VoiceHotkey = v as string;
            if (data.TryGetValue("VoiceReplay", out v)) p.VoiceReplay = v as string;
            if (data.TryGetValue("VoiceMethod", out v)) p.VoiceMethod = v as string;
            if (data.TryGetValue("SpeechOnlySetup", out v) && v is bool) p.SpeechOnlySetup = (bool)v;
            if (data.TryGetValue("SourceFontSize", out v) && v is int) p.SourceFontSize = (int)v;
            if (data.TryGetValue("TranslationFontSize", out v) && v is int) p.TranslationFontSize = (int)v;
            if (data.TryGetValue("BackgroundTransparency", out v) && v is int) p.BackgroundTransparency = (int)v;
            if (data.TryGetValue("AutoHideBackground", out v) && v is bool) p.AutoHideBackground = (bool)v;
            if (data.TryGetValue("SourceColor", out v)) p.SourceColor = v as string;
            if (data.TryGetValue("TranslationColor", out v)) p.TranslationColor = v as string;
            if (data.TryGetValue("WindowLeft", out v) && v is int) p.WindowLeft = (int)v;
            if (data.TryGetValue("WindowTop", out v) && v is int) p.WindowTop = (int)v;
            if (data.TryGetValue("WindowWidth", out v) && v is int) p.WindowWidth = (int)v;
            if (data.TryGetValue("WindowHeight", out v) && v is int) p.WindowHeight = (int)v;
            if (data.TryGetValue("Bilingual", out v) && v is bool) p.Bilingual = (bool)v;
            if (data.TryGetValue("ModelPath", out v)) p.ModelPath = v as string;
            if (data.TryGetValue("AlwaysOnTop", out v) && v is bool) p.AlwaysOnTop = (bool)v;
            if (data.TryGetValue("KeepLast", out v) && v is bool) p.KeepLast = (bool)v;
            if (data.TryGetValue("CloseToTray", out v) && v is bool) p.CloseToTray = (bool)v;
            if (data.TryGetValue("AutoSleep", out v) && v is bool) p.AutoSleep = (bool)v;
            if (data.TryGetValue("Mode", out v)) p.Mode = v as string;
            if (data.TryGetValue("Filter", out v)) p.Filter = v as string;
            if (data.TryGetValue("HoldMs", out v) && v is int) p.HoldMs = (int)v;
            if (data.TryGetValue("Source", out v)) p.Source = v as string;
            if (data.TryGetValue("Target", out v)) p.Target = v as string;
            return p;
        }
        catch (FileNotFoundException) { return new Preferences(); }
        catch (DirectoryNotFoundException) { return new Preferences(); }
        catch (Exception) { return p; }
    }
    public bool Save()
    {
        if(!ModelSources.Portable)return Save(Config);
        var snapshot=Copy();
        snapshot.AsrPath=Relative(AsrPath);
        snapshot.ModelPath=Relative(ModelPath);
        return snapshot.Save(Config);
    }
    internal bool Save(string path)
    {
        string temp = null;
        try
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(dir);
            temp = Path.Combine(dir, Path.GetRandomFileName());
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this), new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
            temp = null;
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        finally {
            if (temp != null) {
                try { File.Delete(temp); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }
}
