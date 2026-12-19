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
    static readonly string Dir = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LazyTyperSubtitles");
    static readonly string Config = Path.Combine(Dir, "settings.json");
    public bool Bilingual { get; set; }
    public string ModelPath { get; set; }
    public Preferences() { Bilingual = true; }

    public static Preferences Load()
    {
        try
        {
            return new JavaScriptSerializer().Deserialize<Preferences>(File.ReadAllText(Config, Encoding.UTF8)) ?? new Preferences();
        }
        catch (Exception) { return new Preferences(); }
    }
    public bool Save()
    {
        try
        {
            Directory.CreateDirectory(Dir);
            string temp=Config+".tmp";
            File.WriteAllText(temp, new JavaScriptSerializer().Serialize(this),new UTF8Encoding(false));
            if (File.Exists(Config)) File.Replace(temp,Config,null);
            else File.Move(temp,Config);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }
}
