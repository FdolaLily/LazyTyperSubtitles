using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using Microsoft.Win32;

/// <summary>Reusable, synchronous LazyTyper MCP client. Input is 16kHz mono PCM16.</summary>
public sealed class LazySpeech : IDisposable
{
    static readonly string AppDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "com.lazytyper.desktop");
    readonly object gate = new object();
    readonly JavaScriptSerializer json = new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024 };
    Process server;
    int id;
    bool disposed, warmed;
    readonly string expectedModel;
    const string McpName = "lazytyper-mcp.exe";

    public LazySpeech() { }
    internal LazySpeech(string expected) { expectedModel=expected; }

    internal static string RunningMcp()
    {
        string found=null;
        using (var self = Process.GetCurrentProcess())
        foreach (var app in Process.GetProcessesByName("LazyTyper"))
        using (app)
        {
            try
            {
                if (app.SessionId != self.SessionId) continue;
                var module=app.MainModule;
                if(module==null)continue;
                string path = Path.Combine(Path.GetDirectoryName(module.FileName), McpName);
                if (File.Exists(path)) found=path;
            }
            catch (System.ComponentModel.Win32Exception) { } // A protected process may hide its path.
            catch (InvalidOperationException) { } // The desktop app may have exited.
        }
        return found;
    }

    internal static string FindMcp()
    {
        string live=RunningMcp();
        if (live!=null) return live;
        // The installer records a quoted directory, including custom installation drives.
        const string key = @"\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\LazyTyper";
        foreach (string hive in new[] { "HKEY_LOCAL_MACHINE", "HKEY_CURRENT_USER" })
        {
            string dir = Registry.GetValue(hive + key, "InstallLocation", null) as string;
            if (String.IsNullOrWhiteSpace(dir)) continue;
            dir = dir.Trim().Trim('"');
            if (!Path.IsPathRooted(dir)) continue;
            string path = Path.Combine(dir, McpName);
            if (File.Exists(path)) return path;
        }
        throw new FileNotFoundException("Cannot find lazytyper-mcp.exe. Start the installed LazyTyper desktop app.");
    }

    void RequireLocal()
    {
        if(expectedModel!=null){
            if(expectedModel!=ModelSources.LazyAsrId(TranslationModel.Folder))
                throw new InvalidOperationException("LazyTyper's local model changed. No audio sent.");
            return;
        }
        foreach (string file in new[] { "current_provider.txt", "api_provider.txt" })
        {
            string value;
            try { value = File.ReadAllText(Path.Combine(AppDir, file), Encoding.UTF8).Trim(); }
            catch (Exception ex) { throw new InvalidOperationException("Cannot verify LazyTyper local mode. No audio sent.", ex); }
            if (!String.Equals(value, "local", StringComparison.Ordinal))
                throw new InvalidOperationException("LazyTyper must use local transcription. No audio sent.");
        }
    }

    static string Wav(short[] samples)
    {
        int count = checked(samples.Length * 2);
        using (var ms = new MemoryStream(44 + count))
        using (var writer = new BinaryWriter(ms))
        {
            writer.Write(0x46464952); writer.Write(36 + count); writer.Write(0x45564157);
            writer.Write(0x20746d66); writer.Write(16); writer.Write((short)1); writer.Write((short)1);
            writer.Write(16000); writer.Write(32000); writer.Write((short)2); writer.Write((short)16);
            writer.Write(0x61746164); writer.Write(count);
            Buffer.BlockCopy(samples, 0, ms.GetBuffer(), 44, count);
            return Convert.ToBase64String(ms.GetBuffer(), 0, count + 44);
        }
    }

    static void Wait(Task job, int ms)
    {
        try
        {
            if (ms <= 0 || !job.Wait(ms))
                throw new TimeoutException("LazyTyper MCP timed out.");
        }
        catch (AggregateException ex) { throw new IOException("LazyTyper MCP pipe failed.", ex.GetBaseException()); }
    }

    void Send(object request, bool audio)
    {
        byte[] line = Encoding.UTF8.GetBytes(json.Serialize(request) + "\n");
        Stream pipe = server.StandardInput.BaseStream;
        if (audio) RequireLocal();
        Wait(Task.Run(delegate { pipe.Write(line, 0, line.Length); pipe.Flush(); }), 4000);
    }

    Dictionary<string,object> Receive(int expected, int timeout)
    {
        var clock = Stopwatch.StartNew();
        for (;;)
        {
            var job = server.StandardOutput.ReadLineAsync();
            Wait(job, timeout - (int)clock.ElapsedMilliseconds);
            string line = job.Result;
            if (line == null) throw new IOException("LazyTyper MCP closed the connection.");
            if (line.Length == 0) continue;
            var reply = json.Deserialize<Dictionary<string,object>>(line);
            object val;
            if (reply == null || !reply.TryGetValue("id", out val) || !expected.Equals(val)) continue;
            if (reply.ContainsKey("error") || !reply.TryGetValue("result", out val) || !(val is Dictionary<string,object>))
                throw new InvalidOperationException("LazyTyper MCP request failed. Check that LazyTyper is running.");
            return (Dictionary<string,object>)val;
        }
    }

    void Connect()
    {
        if (server != null && !server.HasExited) return;
        Disconnect();
        string exe = FindMcp();
        var info = new ProcessStartInfo(exe) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(exe),
            RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardOutputEncoding = new UTF8Encoding(false), RedirectStandardError = true
        };
        server = Process.Start(info);
        server.BeginErrorReadLine();
        id = 1;
        Send(new { jsonrpc = "2.0", id = id, method = "initialize", @params = new {
            protocolVersion = "2025-03-26", capabilities = new Dictionary<string,object>(),
            clientInfo = new { name = "caption-local", version = "1.0" } } }, false);
        Receive(id, 5000);
        Send(new { jsonrpc = "2.0", method = "notifications/initialized", @params = new Dictionary<string,object>() }, false);
    }

    internal static Dictionary<string,object> TranscriptionArguments(short[] samples, string source)
    {
        var args = new Dictionary<string,object> {
            { "audio_base64", Wav(samples) }, { "audio_format", "wav" }
        };
        // Omitting this key is the MCP contract for automatic language detection.
        if (!String.IsNullOrWhiteSpace(source) && source != "auto")
        {
            if (source == "zh-Hant") source = "zh";
            if (CaptionLanguages.AsrName(source).Length == 0)
                throw new ArgumentException("Unknown recognition language.", "source");
            args.Add("language", source);
        }
        return args;
    }

    public string Transcribe(short[] samples) { return Transcribe(samples, "en"); }

    public string Transcribe(short[] samples, string source)
    {
        if (samples == null) throw new ArgumentNullException("samples");
        if (samples.Length > 16000 * 90) throw new ArgumentOutOfRangeException("samples", "Use clips up to 90 seconds.");
        lock (gate)
        {
            if (disposed) throw new ObjectDisposedException("LazySpeech");
            if (samples.Length == 0) return String.Empty;
            try
            {
                RequireLocal();
                Connect();
                ++id;
                Send(new { jsonrpc = "2.0", id = id, method = "tools/call", @params = new {
                    name = "transcribe", arguments = TranscriptionArguments(samples, source) } }, true);
                // Give model loading and long standalone calls the full budget.
                // A stuck, already warm subtitle request would otherwise block
                // every following language while the audio meter keeps moving.
                var result = Receive(id, expectedModel!=null && warmed && samples.Length<=16000*6 ? 5000 : 20000);
                object val;
                if (result.TryGetValue("isError", out val) && true.Equals(val))
                    throw new InvalidOperationException("LazyTyper could not transcribe. Check the desktop app and local model.");
                if (!result.TryGetValue("content", out val) || !(val is IEnumerable))
                    throw new InvalidDataException("LazyTyper returned an invalid transcription result.");
                var texts = new List<string>();
                foreach (object item in (IEnumerable)val)
                {
                    var part = item as Dictionary<string,object>;
                    object text;
                    if (part != null && part.TryGetValue("text", out text) && text is string) texts.Add((string)text);
                }
                warmed=true;
                return String.Join(" ", texts).Trim();
            }
            catch { Disconnect(); throw; }
        }
    }

    void Disconnect()
    {
        Process p = server;
        server = null;
        warmed=false;
        if (p == null) return;
        try { p.StandardInput.Close(); } catch { }
        try { if (!p.WaitForExit(300)) p.Kill(); } catch { }
        p.Dispose();
    }

    public void Dispose() { lock (gate) { disposed = true; Disconnect(); } }
}
