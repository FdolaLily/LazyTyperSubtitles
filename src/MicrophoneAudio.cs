using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

// Opening settings only reads endpoint properties. Voice input obtains a fresh
// capture endpoint for each recording, so a changed Windows default takes effect.
internal static class MicrophoneAudio
{
    const int CaptureFlow = 1, Active = 1, ConsoleRole = 0;

    [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
    class MMDeviceEnumerator { }

    [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceEnumerator
    {
        void EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection devices);
        [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice endpoint);
    }

    [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDeviceCollection
    {
        void GetCount(out int count);
        void Item(int index, out IMMDevice endpoint);
    }

    [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IMMDevice
    {
        void Activate(ref Guid id, int context, IntPtr parameters, out WasapiPcm.IAudioClient client);
        void OpenPropertyStore(int access, out IPropertyStore properties);
    }

    [ComImport, Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IPropertyStore
    {
        void GetCount(out int count);
        void GetAt(int index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct PropertyKey
    {
        public Guid format;
        public int id;
    }

    [StructLayout(LayoutKind.Explicit, Size=24)]
    struct PropVariant
    {
        [FieldOffset(0)] public ushort type;
        [FieldOffset(8)] public IntPtr text;
    }

    [DllImport("ole32.dll")] static extern int PropVariantClear(ref PropVariant value);

    static string FriendlyName(IMMDevice endpoint)
    {
        IPropertyStore properties;
        endpoint.OpenPropertyStore(0, out properties);
        try
        {
            var key = new PropertyKey { format=new Guid("A45C254E-DF1C-4EFD-8020-67D146A850E0"), id=14 };
            PropVariant value;
            properties.GetValue(ref key, out value);
            try { return value.type == 31 ? Marshal.PtrToStringUni(value.text) : null; } // VT_LPWSTR
            finally { PropVariantClear(ref value); }
        }
        finally { Marshal.ReleaseComObject(properties); }
    }

    // Keep the list and the device indices tied to the same enumeration.
    static string[] Names(IMMDeviceCollection devices)
    {
        int count;
        devices.GetCount(out count);
        var names = new string[count];
        for (int i = 0; i < count; ++i)
        {
            IMMDevice endpoint;
            devices.Item(i, out endpoint);
            try { names[i] = FriendlyName(endpoint); }
            finally { Marshal.ReleaseComObject(endpoint); }
        }
        return names;
    }

    internal static string[] Devices()
    {
        try
        {
            var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
            try
            {
                IMMDeviceCollection devices;
                enumerator.EnumAudioEndpoints(CaptureFlow, Active, out devices);
                try { return Names(devices).Where(n => !String.IsNullOrWhiteSpace(n)).Distinct().ToArray(); }
                finally { Marshal.ReleaseComObject(devices); }
            }
            finally { Marshal.ReleaseComObject(enumerator); }
        }
        catch (COMException) { return new string[0]; }
        catch (UnauthorizedAccessException) { return new string[0]; }
    }

    static IMMDevice Select(string device)
    {
        var enumerator = (IMMDeviceEnumerator)new MMDeviceEnumerator();
        try
        {
            IMMDevice endpoint;
            if (String.IsNullOrEmpty(device))
            {
                if (enumerator.GetDefaultAudioEndpoint(CaptureFlow, ConsoleRole, out endpoint) < 0)
                    throw new InvalidOperationException("没有可用的默认麦克风，请检查 Windows 声音设置。");
                return endpoint;
            }
            IMMDeviceCollection devices;
            enumerator.EnumAudioEndpoints(CaptureFlow, Active, out devices);
            try
            {
                string[] names = Names(devices);
                int index = Array.IndexOf(names, device);
                if (index < 0)
                    throw new InvalidOperationException("所选麦克风不可用，请重新连接或选择其他麦克风。");
                if (index != Array.LastIndexOf(names, device))
                    throw new InvalidOperationException("有多个同名麦克风，请改用系统默认设备或在 Windows 中重命名。");
                devices.Item(index, out endpoint);
                return endpoint;
            }
            finally { Marshal.ReleaseComObject(devices); }
        }
        finally { Marshal.ReleaseComObject(enumerator); }
    }

    static WasapiPcm.IAudioClient Open(string device, CancellationToken stop)
    {
        IMMDevice endpoint = Select(device);
        try
        {
            if (stop.IsCancellationRequested) return null;
            Guid id = typeof(WasapiPcm.IAudioClient).GUID;
            WasapiPcm.IAudioClient client;
            endpoint.Activate(ref id, 23, IntPtr.Zero, out client); // CLSCTX_ALL
            return client;
        }
        finally { Marshal.ReleaseComObject(endpoint); }
    }

    internal static void Capture(string device, Action<short[]> accept, CancellationToken stop)
    {
        if (accept == null) throw new ArgumentNullException("accept");
        if (stop.IsCancellationRequested) return;
        try { WasapiPcm.Read(() => Open(device, stop), null, accept, stop); }
        catch (UnauthorizedAccessException e)
        {
            throw new InvalidOperationException("请在 Windows 隐私设置中允许桌面应用访问麦克风。", e);
        }
        catch (COMException e)
        {
            throw new InvalidOperationException("无法采集麦克风声音，请检查设备连接和录音权限。", e);
        }
    }
}
