using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

// Resolve models from disk without opening a decoder, starting an application
// or writing to either the portable directory or the LazyTyper profile.
internal static class ModelSources
{
    static readonly string Models = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "models");
    internal static readonly bool Portable=File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"portable.flag"));
    static volatile string manual = "";
    internal static string AsrFolder
    {
        get { return manual; }
        set { manual = (value ?? "").Trim(); }
    }
    internal static string TranslationFolder { get { return Path.Combine(Models, "translation"); } }
    internal static string DefaultAsrFolder { get { return Path.Combine(Models, "asr"); } }
    internal static bool Standalone
    {
        get {
            var files = R2Files.Find();
            return files != null && files.Standalone;
        }
    }

    // The native runtime checks tensor compatibility at load time. Discovery
    // only inspects local paths, file headers and cheap revision metadata.
    internal static bool LocalPath(string path)
    {
        return !String.IsNullOrWhiteSpace(path) && Regex.IsMatch(path, @"^[A-Za-z]:[\\/]");
    }
    internal static string Revision(string path)
    {
        if (!LocalPath(path)) return null;
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < 1024) return null;
            using (var data = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (data.ReadByte()!=71 || data.ReadByte()!=71 || data.ReadByte()!=85 || data.ReadByte()!=70)
                    return null;
            }
            return info.FullName + "|" + info.Length + "|" + info.LastWriteTimeUtc.Ticks + "|" + info.CreationTimeUtc.Ticks;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (ArgumentException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    static string Variant(string path)
    {
        string file = Path.GetFileNameWithoutExtension(path).ToLowerInvariant();
        if (file.Contains("-q8")) return "q8";
        if (file.Contains("-q4")) return "q4";
        if (file.Contains("-f16")) return "f16";
        return "local";
    }
    static string Pick(string[] files, string prefix, out string revision)
    {
        var choices = files.Where(f => Path.GetFileName(f).StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => Variant(f) == "q8" ? 0 : Variant(f) == "q4" ? 1 : 2)
            .ThenBy(f => f, StringComparer.OrdinalIgnoreCase);
        foreach (string path in choices)
        {
            revision = Revision(path);
            if (revision != null) return path;
        }
        revision = null;
        return null;
    }
    internal static bool TryFolder(string folder, out R2Files files)
    {
        files = null;
        if (!LocalPath(folder) || !Directory.Exists(folder)) return false;
        try
        {
            var paths = Directory.GetFiles(Path.GetFullPath(folder), "*.gguf")
                .Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(mmproj-)?Confucius4-R2T2-[\w.-]+\.gguf$",
                    RegexOptions.IgnoreCase | RegexOptions.CultureInvariant))
                .Where(f => !Regex.IsMatch(Path.GetFileName(f), @"partial|incomplete|of-000|\.part\.", RegexOptions.IgnoreCase))
                .ToArray();
            string decoderStamp, projectorStamp;
            string decoder = Pick(paths, "Confucius4-R2T2-", out decoderStamp);
            string projector = Pick(paths, "mmproj-Confucius4-R2T2-", out projectorStamp);
            if (decoder == null || projector == null) return false;
            // A Q4 language decoder can use the official Q8 audio projector.
            files = new R2Files(decoder, projector, "r2t2-" + Variant(decoder), decoderStamp + "|" + projectorStamp);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
        catch (ArgumentException) { return false; }
        catch (NotSupportedException) { return false; }
    }

    internal static R2Files Resolve(out string id)
    {
        return Resolve(AsrFolder, DefaultAsrFolder, Portable?null:TranslationModel.Folder, out id);
    }
    // Optional sharing never participates in the standalone model search.
    internal static bool MatchesLocalAsr(string id,string legacy,bool running)
    {
        return running && !String.IsNullOrEmpty(id) && id==LazyAsrId(legacy);
    }
    internal static string LazyAsrId(string legacy)
    {
        if (!LocalPath(legacy)) return "";
        try
        {
            string root = Path.GetDirectoryName(legacy);
            foreach (string file in new[] { "current_provider.txt", "api_provider.txt" })
                if (File.ReadAllText(Path.Combine(root, file), Encoding.UTF8).Trim() != "local") return "";
            string id = File.ReadAllText(Path.Combine(root, "local_model.txt"), Encoding.UTF8).Trim().ToLowerInvariant();
            return Regex.IsMatch(id, @"^[a-z0-9][a-z0-9_.-]{0,99}$") ? id : "";
        }
        catch (IOException) { return ""; }
        catch (UnauthorizedAccessException) { return ""; }
    }
    internal static R2Files Resolve(string chosen, string portable, string legacy, out string id)
    {
        id = "";
        R2Files files;
        bool explicitFolder = !String.IsNullOrWhiteSpace(chosen);
        if (TryFolder(explicitFolder ? chosen : portable, out files))
        {
            id = files.Id;
            return files;
        }
        // A broken explicit choice must not silently route audio to another provider.
        if (explicitFolder) return null;
        id = LazyAsrId(legacy);
        if ((id != "r2t2-q8" && id != "r2t2-q4") || !TryFolder(Path.Combine(legacy, id), out files)) return null;
        files.Standalone = false;
        id = files.Id;
        return files;
    }
}
