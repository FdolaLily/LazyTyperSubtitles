using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

// Win64 llama.cpp b13494 audio projection for Confucius4-R2T2.
// The caller owns the llama_model and keeps it alive until this encoder is disposed.
// Each call takes the current complete 16 kHz mono PCM prefix. The text decoder
// owns the persistent transcript; the bidirectional audio tower sees the entire prefix.
public sealed class R2Encoder : IDisposable
{
    const string M = "mtmd.dll";
    const CallingConvention C = CallingConvention.Cdecl;
    const int AudioChunk = 2;

    [StructLayout(LayoutKind.Sequential)]
    struct Settings
    {
        public byte useGpu;
        public IntPtr device;
        public byte printTimings;
        public int threads;
        public IntPtr imageMarker, mediaMarker;
        public int flashAttention;
        public byte warmup;
        public int minImageTokens, maxImageTokens;
        public IntPtr eval, evalData;
        public int batchMaxTokens;
        public IntPtr progress, progressData;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Text
    {
        public IntPtr data;
        public UIntPtr length;
        public byte addSpecial, parseSpecial;
    }

    [DllImport("kernel32.dll", CharSet=CharSet.Unicode, ExactSpelling=true, SetLastError=true)]
    static extern IntPtr LoadLibraryExW(string path, IntPtr reserved, uint flags);
    [DllImport("llama.dll", CallingConvention=C)] static extern int llama_model_n_embd_inp(IntPtr model);
    [DllImport("ggml.dll", CallingConvention=C)] static extern UIntPtr ggml_backend_dev_count();
    [DllImport("ggml.dll", CallingConvention=C)] static extern IntPtr ggml_backend_dev_get(UIntPtr index);
    [DllImport("ggml-base.dll", CallingConvention=C)] static extern IntPtr ggml_backend_dev_name(IntPtr device);
    [DllImport("ggml-base.dll", CallingConvention=C)] static extern IntPtr ggml_backend_dev_description(IntPtr device);
    [DllImport(M, CallingConvention=C)] static extern Settings mtmd_context_params_default();
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_init_from_file(byte[] path, IntPtr model, Settings options);
    [DllImport(M, CallingConvention=C)] static extern void mtmd_free(IntPtr context);
    [DllImport(M, CallingConvention=C)] static extern int mtmd_get_audio_sample_rate(IntPtr context);
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_get_marker(IntPtr context);
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_bitmap_init_from_audio(UIntPtr samples, float[] data);
    [DllImport(M, CallingConvention=C)] static extern void mtmd_bitmap_free(IntPtr bitmap);
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_input_chunks_init();
    [DllImport(M, CallingConvention=C)] static extern void mtmd_input_chunks_free(IntPtr chunks);
    [DllImport(M, CallingConvention=C)] static extern UIntPtr mtmd_input_chunks_size(IntPtr chunks);
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_input_chunks_get(IntPtr chunks, UIntPtr index);
    [DllImport(M, CallingConvention=C)] static extern int mtmd_input_chunk_get_type(IntPtr chunk);
    [DllImport(M, CallingConvention=C)] static extern UIntPtr mtmd_input_chunk_get_n_tokens(IntPtr chunk);
    [DllImport(M, CallingConvention=C)] static extern int mtmd_tokenize(IntPtr context, IntPtr chunks, ref Text text, ref IntPtr bitmap, UIntPtr count);
    [DllImport(M, CallingConvention=C)] static extern int mtmd_encode_chunk(IntPtr context, IntPtr chunk);
    [DllImport(M, CallingConvention=C)] static extern IntPtr mtmd_get_output_embd(IntPtr context);

    static readonly object libraryGate = new object();
    static IntPtr module;
    static void LoadLibrary()
    {
        lock (libraryGate)
        {
            if (module != IntPtr.Zero) return;
            if (IntPtr.Size != 8 || Marshal.SizeOf(typeof(Settings)) != 96 || Marshal.SizeOf(typeof(Text)) != 24)
                throw new PlatformNotSupportedException("Expected llama.cpp b13494 for Windows x64.");
            string fullPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "engine", M);
            module = LoadLibraryExW(fullPath, IntPtr.Zero, 0x900);
            if (module == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Cannot load engine\\mtmd.dll");
        }
    }

    static IntPtr FindDevice()
    {
        IntPtr selected = IntPtr.Zero;
        ulong count = ggml_backend_dev_count().ToUInt64();
        for (ulong i = 0; i < count; ++i)
        {
            var device = ggml_backend_dev_get(new UIntPtr(i));
            string name = Marshal.PtrToStringAnsi(ggml_backend_dev_name(device));
            if (!name.StartsWith("Vulkan", StringComparison.OrdinalIgnoreCase)) continue;
            if (selected == IntPtr.Zero) selected = device;
            string desc = Marshal.PtrToStringAnsi(ggml_backend_dev_description(device));
            if (desc.IndexOf("NVIDIA", StringComparison.OrdinalIgnoreCase) >= 0) return device;
        }
        return selected;
    }

    readonly object gate = new object();
    readonly int width;
    IntPtr context;
    Text text;

    public R2Encoder(IntPtr model, string mmprojPath)
    {
        if (model == IntPtr.Zero) throw new ArgumentNullException("model");
        if (!File.Exists(mmprojPath)) throw new FileNotFoundException("R2T2 projection file not found.", mmprojPath);
        LoadLibrary();
        width = llama_model_n_embd_inp(model);
        if (width != 2048) throw new InvalidDataException("Expected R2T2 1.7B with 2048-dimensional input.");
        var options = mtmd_context_params_default();
        options.warmup = 0;
        options.printTimings = 0;
        options.threads = 4;
        options.device = FindDevice();
        options.useGpu = (byte)(options.device == IntPtr.Zero ? 0 : 1);
        byte[] path = Encoding.UTF8.GetBytes(Path.GetFullPath(mmprojPath) + "\0");
        context = mtmd_init_from_file(path, model, options);
        if (context == IntPtr.Zero && options.useGpu != 0)
        {
            options.device = IntPtr.Zero;
            options.useGpu = 0;
            context = mtmd_init_from_file(path, model, options);
        }
        if (context == IntPtr.Zero) throw new InvalidDataException("R2T2 audio projector failed to load.");
        try
        {
            if (mtmd_get_audio_sample_rate(context) != 16000)
                throw new InvalidDataException("Expected a 16 kHz audio projector.");
            // The marker is owned by the context. No text or delimiters are
            // included in the returned embedding matrix.
            text.data = mtmd_get_marker(context);
            if (text.data == IntPtr.Zero) throw new InvalidDataException("Missing media marker.");
            text.length = (UIntPtr)Marshal.PtrToStringAnsi(text.data).Length;
            text.addSpecial = text.parseSpecial = 1;
        }
        catch { Dispose(); throw; }
    }

    public float[] Encode(short[] samples)
    {
        if (samples == null) throw new ArgumentNullException("samples");
        lock (gate)
        {
            if (context == IntPtr.Zero) throw new ObjectDisposedException("R2Encoder");
            if (samples.Length == 0) return new float[0];
            // Even a very short trailing block needs an FFT window.
            var signal = new float[Math.Max(1280, samples.Length)];
            for (int i=0; i<samples.Length; ++i) signal[i] = samples[i] / 32768f;
            IntPtr bitmap = IntPtr.Zero, chunks = IntPtr.Zero;
            try
            {
                bitmap = mtmd_bitmap_init_from_audio((UIntPtr)signal.Length, signal);
                chunks = mtmd_input_chunks_init();
                if (bitmap == IntPtr.Zero || chunks == IntPtr.Zero) throw new OutOfMemoryException();
                int status = mtmd_tokenize(context, chunks, ref text, ref bitmap, (UIntPtr)1);
                if (status != 0) throw new InvalidDataException("R2T2 audio preprocessing failed (" + status + ").");
                int count = checked((int)mtmd_input_chunks_size(chunks).ToUInt64());
                int total = 0;
                for (int i=0; i<count; ++i)
                {
                    var chunk = mtmd_input_chunks_get(chunks, (UIntPtr)i);
                    if (mtmd_input_chunk_get_type(chunk) == AudioChunk)
                        total = checked(total + width * (int)mtmd_input_chunk_get_n_tokens(chunk).ToUInt64());
                }
                if (total == 0) throw new InvalidDataException("No R2T2 audio rows.");
                var result = new float[total];
                int offset = 0;
                for (int i=0; i<count; ++i)
                {
                    var chunk = mtmd_input_chunks_get(chunks, (UIntPtr)i);
                    if (mtmd_input_chunk_get_type(chunk) != AudioChunk) continue;
                    int length = checked(width * (int)mtmd_input_chunk_get_n_tokens(chunk).ToUInt64());
                    if (length == 0) continue;
                    if (mtmd_encode_chunk(context, chunk) != 0) throw new InvalidDataException("R2T2 audio encoding failed.");
                    IntPtr data = mtmd_get_output_embd(context);
                    if (data == IntPtr.Zero) throw new InvalidDataException("No projected R2T2 audio.");
                    Marshal.Copy(data, result, offset, length);
                    offset += length;
                }
                return result;
            }
            finally
            {
                if (chunks != IntPtr.Zero) mtmd_input_chunks_free(chunks);
                if (bitmap != IntPtr.Zero) mtmd_bitmap_free(bitmap);
            }
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (context == IntPtr.Zero) return;
            mtmd_free(context);
            context = IntPtr.Zero;
        }
    }
}
