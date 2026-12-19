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
            if (String.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path)) return null;
            string full = Path.GetFullPath(path);
            if (full.StartsWith(@"\\") || !File.Exists(full)) return null;
            string file = Path.GetFileName(full);
            var match = FilePattern.Match(file);
            if (!match.Success || Regex.IsMatch(file, "mmproj|embed|rerank|asr|vl-|coder|incomplete|partial|of-000", RegexOptions.IgnoreCase))
                return null;
            using (var data = File.Open(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (data.Length < 1024 || data.ReadByte()!=71 || data.ReadByte()!=71 || data.ReadByte()!=85 || data.ReadByte()!=70)
                    return null;
            }
            string ver = match.Groups["version"].Value.Replace("_",".");
            if(ver=="35" || ver=="25") ver=ver.Insert(1,".");
            return new TranslationModel { PathName=full, Name="Qwen"+ver+"-"+match.Groups["size"].Value+"B" };
        }
        catch (Exception e) {
            if (e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is NotSupportedException) return null;
            throw;
        }
    }

    public static List<TranslationModel> Installed(string folder, params string[] extra)
    {
        var files = new List<string>();
        try
        {
            if (Directory.Exists(folder))
                foreach (var dir in Directory.GetDirectories(folder, "polish-qwen*"))
                {
                    try { files.AddRange(Directory.GetFiles(dir,"*.gguf")); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        files.AddRange(extra);
        return files.Distinct(StringComparer.OrdinalIgnoreCase).Select(FromFile)
            .Where(m=>m!=null).OrderByDescending(m=>m.Name=="Qwen3.5-4B")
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
    static readonly string Config = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LazyTyperSubtitles", "settings.json");
    static readonly Regex LanguageTag = new Regex(
        @"\A[a-z]{2,3}(?:-[a-z]{4})?(?:-[a-z]{2}|-[0-9]{3})?\z", RegexOptions.CultureInvariant);
    string mode = "balanced", filter = "normal", source = "en", target = "zh";
    int holdMs;

    public bool Bilingual { get; set; }
    public string ModelPath { get; set; }
    public bool AlwaysOnTop { get; set; }
    public bool KeepLast { get; set; }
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

    public Preferences() { Bilingual = AlwaysOnTop = KeepLast = true; }
    public Preferences Copy() { return (Preferences)MemberwiseClone(); }

    static string Normalize(string value) { return (value ?? "").Trim().ToLowerInvariant(); }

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

    public static Preferences Load() { return Load(Config); }
    internal static Preferences Load(string path)
    {
        try
        {
            // Type-check each field so a malformed value cannot discard the others.
            var data = new JavaScriptSerializer().DeserializeObject(File.ReadAllText(path, Encoding.UTF8))
                as Dictionary<string, object>;
            var p = new Preferences();
            if (data == null) return p;
            object v;
            if (data.TryGetValue("Bilingual", out v) && v is bool) p.Bilingual = (bool)v;
            if (data.TryGetValue("ModelPath", out v)) p.ModelPath = v as string;
            if (data.TryGetValue("AlwaysOnTop", out v) && v is bool) p.AlwaysOnTop = (bool)v;
            if (data.TryGetValue("KeepLast", out v) && v is bool) p.KeepLast = (bool)v;
            if (data.TryGetValue("Mode", out v)) p.Mode = v as string;
            if (data.TryGetValue("Filter", out v)) p.Filter = v as string;
            if (data.TryGetValue("HoldMs", out v) && v is int) p.HoldMs = (int)v;
            if (data.TryGetValue("Source", out v)) p.Source = v as string;
            if (data.TryGetValue("Target", out v)) p.Target = v as string;
            return p;
        }
        catch (Exception) { return new Preferences(); }
    }
    public bool Save() { return Save(Config); }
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
