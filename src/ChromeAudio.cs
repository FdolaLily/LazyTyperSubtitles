using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using IAudioClient = WasapiPcm.IAudioClient;

// Process loopback only. Every stream uses Windows' INCLUDE_TARGET_PROCESS_TREE.
// Caller supplies the browser parent PID and a short, nonblocking PCM callback.
public static class ChromeAudio
{
    [StructLayout(LayoutKind.Sequential)]
    struct BlobVariant
    {
        public long vtAndReserved;
        public int size;
        public IntPtr data;
    }

    [ComImport, Guid("72A22D78-CDE4-431D-B8CC-843A71199B6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IActivation
    {
        [PreserveSig] int GetActivateResult(out int status, [MarshalAs(UnmanagedType.IUnknown)] out object client);
    }

    [ComVisible(true), Guid("41D949AB-9862-444A-80F6-C261334DA5EB"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface ICompletion
    {
        [PreserveSig] int ActivateCompleted(IActivation operation);
    }

    [ComVisible(true), Guid("94EA2B94-E9CC-49E0-C0FF-EE64CA8F5B90"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    public interface IAgileObject { }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    public sealed class Completion : ICompletion, IAgileObject
    {
        internal readonly TaskCompletionSource<object> Signal = new TaskCompletionSource<object>();
        public int ActivateCompleted(IActivation operation)
        {
            try
            {
                int status;
                object client;
                WasapiPcm.Check(operation.GetActivateResult(out status, out client));
                WasapiPcm.Check(status);
                Signal.TrySetResult(client);
            }
            catch (Exception e) { Signal.TrySetException(e); }
            return 0;
        }
    }

    [DllImport("Mmdevapi.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
    static extern int ActivateAudioInterfaceAsync(string path, ref Guid id, ref BlobVariant config,
        ICompletion handler, out IActivation operation);
    [DllImport("ole32.dll")] static extern int CoInitializeEx(IntPtr reserved, uint mode);
    [DllImport("ole32.dll")] static extern void CoUninitialize();

    static IAudioClient Open(int pid, CancellationToken stop)
    {
        var config = new BlobVariant { vtAndReserved=65, size=12, data=Marshal.AllocCoTaskMem(12) };
        IActivation op = null;
        var completed = new Completion();
        try
        {
            Marshal.Copy(new int[] { 1, pid, 0 }, 0, config.data, 3);
            Guid iid = typeof(IAudioClient).GUID;
            WasapiPcm.Check(ActivateAudioInterfaceAsync(@"VAD\Process_Loopback", ref iid, ref config, completed, out op));
            var result = completed.Signal.Task;
            int eventId = WaitHandle.WaitAny(new WaitHandle[] { ((IAsyncResult)result).AsyncWaitHandle, stop.WaitHandle }, 6000);
            if (eventId == 1) return null;
            if (eventId == WaitHandle.WaitTimeout) throw new TimeoutException("Windows audio activation timed out.");
            return (IAudioClient)result.GetAwaiter().GetResult();
        }
        finally
        {
            GC.KeepAlive(completed);
            Marshal.FreeCoTaskMem(config.data);
            if (op != null) Marshal.ReleaseComObject(op);
        }
    }

    public static void Capture(int pid, Action<short[]> accept, CancellationToken stop)
    {
        if (pid <= 0) throw new ArgumentOutOfRangeException("pid");
        if (accept == null) throw new ArgumentNullException("accept");
        if (stop.IsCancellationRequested) return;
        WasapiPcm.Check(CoInitializeEx(IntPtr.Zero, 0));
        try { CaptureMta(pid, accept, stop); }
        finally { CoUninitialize(); }
    }

    static void CaptureMta(int pid, Action<short[]> accept, CancellationToken stop)
    {
        using (Process target = Process.GetProcessById(pid))
        {
            if (target.Handle == IntPtr.Zero || target.HasExited) throw new InvalidOperationException("Browser not running.");
            WasapiPcm.Read(() => Open(pid, stop), target, accept, stop);
        }
    }
}

// Each source opens its own client. Keep the event alive until that client
// has been released on the capture thread.
internal static class WasapiPcm
{
    [StructLayout(LayoutKind.Sequential, Pack=2)]
    internal struct Format
    {
        public ushort tag, channels;
        public int rate, bytesPerSecond;
        public ushort blockAlign, bits, extra;
    }

    [ComImport, Guid("1CB9AD4C-DBFA-4c32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(int mode, uint flags, long duration, long period, ref Format format, IntPtr session);
        [PreserveSig] int GetBufferSize(out uint size);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint padding);
        [PreserveSig] int IsFormatSupported(int mode, ref Format format, out IntPtr closest);
        [PreserveSig] int GetMixFormat(out IntPtr mix);
        [PreserveSig] int GetDevicePeriod(out long typical, out long minimum);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        [PreserveSig] int Reset();
        [PreserveSig] int SetEventHandle(IntPtr handle);
        [PreserveSig] int GetService(ref Guid id, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48a0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out IntPtr data, out int frames, out int flags, out long position, out long time);
        [PreserveSig] int ReleaseBuffer(int frames);
        [PreserveSig] int GetNextPacketSize(out int frames);
    }

    internal static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr, new IntPtr(-1)); }

    internal static void Read(Func<IAudioClient> open, Process target, Action<short[]> accept, CancellationToken stop)
    {
        using (var ready = new AutoResetEvent(false))
        {
            var client = open();
            if (client == null) return;
            object service = null;
            bool started = false;
            try
            {
                if (stop.IsCancellationRequested) return;
                var format = new Format { tag=1, channels=1, rate=16000, bytesPerSecond=32000, blockAlign=2, bits=16 };
                uint flags = 0x40000 | 0x80000000; // Event callback, PCM conversion
                if (target != null) flags |= 0x20000; // Process loopback
                Check(client.Initialize(0, flags, 0, 0, ref format, IntPtr.Zero));
                Guid iid = typeof(IAudioCaptureClient).GUID;
                Check(client.GetService(ref iid, out service));
                var capture = (IAudioCaptureClient)service;
                Check(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()));
                if (stop.IsCancellationRequested) return;
                Check(client.Start());
                started = true;
                var wait = new WaitHandle[] { stop.WaitHandle, ready };
                var clock = Stopwatch.StartNew();
                while (WaitHandle.WaitAny(wait, 300) != 0)
                {
                    if (target != null && clock.ElapsedMilliseconds >= 500)
                    {
                        if (target.HasExited) throw new InvalidOperationException("Browser exited.");
                        clock.Restart();
                    }
                    while (!stop.IsCancellationRequested)
                    {
                        int n, info;
                        IntPtr ptr;
                        long devicePos, qpc;
                        Check(capture.GetNextPacketSize(out n));
                        if (n == 0) break;
                        Check(capture.GetBuffer(out ptr, out n, out info, out devicePos, out qpc));
                        if (n == 0) break;
                        short[] pcm;
                        try
                        {
                            pcm = new short[n];
                            if ((info & 2) == 0 && ptr != IntPtr.Zero) Marshal.Copy(ptr, pcm, 0, n);
                        }
                        finally { Check(capture.ReleaseBuffer(n)); }
                        accept(pcm);
                    }
                }
            }
            finally
            {
                if (started) client.Stop();
                if (service != null) Marshal.ReleaseComObject(service);
                Marshal.ReleaseComObject(client);
            }
        }
    }
}
