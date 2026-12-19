using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;

// Silero VAD v6.3 16 kHz, opset 15, batch size 1. Reuse input and output
// OrtValues, including the two 2x1x128 recurrent state buffers.
public sealed class SpeechGate : IDisposable
{
    public const int FrameSize = 512;
    const int History = 64;
    const int Float32 = 1, Int64Type = 7;
    const uint ApiVersion = 16;

    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Unicode, SetLastError=true)]
    static extern IntPtr LoadLibraryExW(string file, IntPtr reserved, uint flags);
    [DllImport("kernel32.dll", ExactSpelling=true, CharSet=CharSet.Ansi, SetLastError=true)]
    static extern IntPtr GetProcAddress(IntPtr module, string symbol);
    [DllImport("kernel32.dll", ExactSpelling=true)]
    static extern bool FreeLibrary(IntPtr module);

    // Win64 OrtApiBase and stable OrtApi table in onnxruntime_c_api.h.
    delegate IntPtr GetBase();
    delegate IntPtr GetApi(uint version);
    delegate IntPtr ErrorMessage(IntPtr status);
    delegate IntPtr CreateEnv(int logLevel, string name, out IntPtr env);
    delegate IntPtr DisableTelemetry(IntPtr env);
    delegate IntPtr CreateOptions(out IntPtr options);
    delegate IntPtr SetThreads(IntPtr options, int n);
    delegate IntPtr CreateSession(IntPtr env, [MarshalAs(UnmanagedType.LPWStr)] string file, IntPtr options, out IntPtr session);
    delegate IntPtr CreateMemory(int allocator, int memoryType, out IntPtr memory);
    delegate IntPtr CreateTensor(IntPtr memory, IntPtr data, UIntPtr bytes, long[] dims, UIntPtr rank, int type, out IntPtr value);
    delegate IntPtr RunSession(IntPtr session, IntPtr options, IntPtr[] inNames, IntPtr[] inValues, UIntPtr inCount,
        IntPtr[] outNames, UIntPtr outCount, [In, Out] IntPtr[] outValues);
    delegate void Release(IntPtr obj);

    readonly object gate = new object();
    readonly IntPtr[] inputNames = new IntPtr[3], inputs = new IntPtr[3];
    readonly IntPtr[] outputNames = new IntPtr[2], outputs = new IntPtr[2];
    readonly float[] audio = new float[History + FrameSize];
    readonly float[] stateA = new float[256], stateB = new float[256], score = new float[1];
    readonly GCHandle[] pins = new GCHandle[5];
    IntPtr module, api, env, session, options, memory;
    RunSession run;
    Release releaseEnv, releaseStatus, releaseMemory, releaseSession, releaseTensor, releaseOptions;
    ErrorMessage errorMessage;
    int pinCount;

    static T Function<T>(IntPtr address) where T : class
    {
        if (address == IntPtr.Zero) throw new EntryPointNotFoundException(typeof(T).Name);
        return (T)(object)Marshal.GetDelegateForFunctionPointer(address, typeof(T));
    }
    T Slot<T>(int index) where T : class
    {
        return Function<T>(Marshal.ReadIntPtr(api, index * IntPtr.Size));
    }
    void Check(IntPtr status)
    {
        if (status == IntPtr.Zero) return;
        try { throw new InvalidOperationException("Silero VAD: " + Marshal.PtrToStringAnsi(errorMessage(status))); }
        finally { releaseStatus(status); }
    }
    IntPtr Tensor(Array array, int type, params long[] dims)
    {
        var pin = GCHandle.Alloc(array, GCHandleType.Pinned);
        pins[pinCount++] = pin;
        IntPtr tensor;
        Check(Slot<CreateTensor>(49)(memory, pin.AddrOfPinnedObject(), (UIntPtr)Buffer.ByteLength(array),
            dims, (UIntPtr)dims.Length, type, out tensor));
        return tensor;
    }

    public SpeechGate(string runtimePath, string modelPath)
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException("Requires Windows x64.");
        if (Directory.Exists(runtimePath)) runtimePath = Path.Combine(runtimePath, "onnxruntime.dll");
        if (!File.Exists(runtimePath) || !String.Equals(Path.GetFileName(runtimePath), "onnxruntime.dll", StringComparison.OrdinalIgnoreCase))
            throw new FileNotFoundException("ONNX Runtime DLL not found.", runtimePath);
        if (!File.Exists(modelPath)) throw new FileNotFoundException("Silero VAD model not found.", modelPath);
        try
        {
            // Restrict dependency search to the specified installation and System32.
            module = LoadLibraryExW(Path.GetFullPath(runtimePath), IntPtr.Zero, 0x900);
            if (module == IntPtr.Zero) throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot load onnxruntime.dll.");
            IntPtr apiBase = Function<GetBase>(GetProcAddress(module, "OrtGetApiBase"))();
            if (apiBase == IntPtr.Zero) throw new InvalidOperationException("Missing OrtApiBase.");
            api = Function<GetApi>(Marshal.ReadIntPtr(apiBase))(ApiVersion);
            if (api == IntPtr.Zero) throw new NotSupportedException("Requires ONNX Runtime 1.16 or later.");
            errorMessage = Slot<ErrorMessage>(2);
            releaseEnv = Slot<Release>(92);
            releaseStatus = Slot<Release>(93);
            releaseMemory = Slot<Release>(94);
            releaseSession = Slot<Release>(95);
            releaseTensor = Slot<Release>(96);
            releaseOptions = Slot<Release>(100);
            run = Slot<RunSession>(9);
            Check(Slot<CreateEnv>(3)(3, "CaptionVAD", out env));
            Check(Slot<DisableTelemetry>(6)(env));
            Check(Slot<CreateOptions>(10)(out options));
            Check(Slot<SetThreads>(24)(options, 1));  // intra-op
            Check(Slot<SetThreads>(25)(options, 1));  // inter-op
            Check(Slot<CreateSession>(7)(env, Path.GetFullPath(modelPath), options, out session));
            Check(Slot<CreateMemory>(69)(1, 0, out memory));
            inputNames[0] = Marshal.StringToHGlobalAnsi("input");
            inputNames[1] = Marshal.StringToHGlobalAnsi("state");
            inputNames[2] = Marshal.StringToHGlobalAnsi("sr");
            outputNames[0] = Marshal.StringToHGlobalAnsi("output");
            outputNames[1] = Marshal.StringToHGlobalAnsi("stateN");
            inputs[0] = Tensor(audio, Float32, 1, audio.Length);
            inputs[1] = Tensor(stateA, Float32, 2, 1, 128);
            inputs[2] = Tensor(new long[] { 16000 }, Int64Type);
            outputs[0] = Tensor(score, Float32, 1, 1);
            outputs[1] = Tensor(stateB, Float32, 2, 1, 128);
        }
        catch { Dispose(); throw; }
    }

    public float Score(short[] frame)
    {
        if (frame == null || frame.Length != FrameSize)
            throw new ArgumentException("Expected exactly 512 mono samples at 16 kHz.", "frame");
        lock (gate)
        {
            if (session == IntPtr.Zero) throw new ObjectDisposedException("SpeechGate");
            for (int i=0; i<FrameSize; ++i) audio[i+History] = frame[i] / 32768f;
            Check(run(session, IntPtr.Zero, inputNames, inputs, (UIntPtr)3, outputNames, (UIntPtr)2, outputs));
            Array.Copy(audio, FrameSize, audio, 0, History);
            IntPtr previous = inputs[1];
            inputs[1] = outputs[1];
            outputs[1] = previous;
            return score[0];
        }
    }

    // Start a new independent stream after a seek, source change or long gap.
    public void Reset()
    {
        lock (gate)
        {
            if (session == IntPtr.Zero) throw new ObjectDisposedException("SpeechGate");
            Array.Clear(stateA, 0, stateA.Length);
            Array.Clear(stateB, 0, stateB.Length);
            Array.Clear(audio, 0, audio.Length);
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (module == IntPtr.Zero) return;
            foreach (IntPtr t in inputs) if (t != IntPtr.Zero) releaseTensor(t);
            foreach (IntPtr t in outputs) if (t != IntPtr.Zero) releaseTensor(t);
            for (int i=0; i<pinCount; ++i) pins[i].Free();
            foreach (IntPtr name in inputNames) Marshal.FreeHGlobal(name);
            foreach (IntPtr name in outputNames) Marshal.FreeHGlobal(name);
            if (memory != IntPtr.Zero) releaseMemory(memory);
            if (session != IntPtr.Zero) releaseSession(session);
            if (options != IntPtr.Zero) releaseOptions(options);
            if (env != IntPtr.Zero) releaseEnv(env);
            session = IntPtr.Zero;
            FreeLibrary(module);
            module = IntPtr.Zero;
        }
    }
}
