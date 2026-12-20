using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

// One target per key press. Never activate a window to deliver a delayed result.
internal sealed class VoiceOutput
{
    [StructLayout(LayoutKind.Sequential)]
    struct GuiInfo
    {
        public int size,flags;
        public IntPtr active,focus,capture,menuOwner,moveSize,caret;
        public int left,top,right,bottom;
    }

    // INPUT contains a union sized for MOUSEINPUT, even for keyboard events (x64).
    [StructLayout(LayoutKind.Explicit,Size=40)]
    internal struct Input
    {
        [FieldOffset(0)] internal int type;
        [FieldOffset(8)] internal ushort key;
        [FieldOffset(10)] internal ushort scan;
        [FieldOffset(12)] internal int flags;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(int id,ref GuiInfo gui);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window,out int pid);
    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd,int index);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd,StringBuilder name,int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(Keys key);
    [DllImport("user32.dll")] static extern uint SendInput(int count,Input[] keys,int size);

    readonly IntPtr window,focus;
    readonly int pid;
    sealed class Target
    {
        internal int[] Id;
        internal VoiceEdit Nested;
    }
    readonly Task<Target> initialElement;
    internal bool Submitted {get;private set;}
    internal volatile bool Password;
    const string Changed="输入焦点已变化";
    const string Unavailable="请选择可编辑的非密码输入框";

    VoiceOutput(GuiInfo gui,int process)
    {
        window=gui.active;focus=gui.focus;pid=process;
        // UI Automation can cross process boundaries. Never do this on the
        // hotkey thread, and never ask another application for its text.
        initialElement=Task.Run(delegate{
            try{return FocusedElement();}
            catch(Exception){return null;} // The provider may disappear even if recording is later cancelled.
        });
    }
    bool IsWeChat
    {
        get{
            try{using(var process=Process.GetProcessById(pid))return WeChatProcess(process.ProcessName);}
            catch(ArgumentException){return false;}
            catch(InvalidOperationException){return false;}
            catch(System.ComponentModel.Win32Exception){return false;}
        }
    }
    internal static bool WeChatProcess(string name)
    {
        return String.Equals(name,"weixin",StringComparison.OrdinalIgnoreCase) ||
               String.Equals(name,"wechatstore",StringComparison.OrdinalIgnoreCase);
    }
    static bool NativeEdit(IntPtr focus)
    {
        var name=new StringBuilder(128);
        GetClassName(focus,name,name.Capacity);
        string cls=name.ToString();
        return cls.Equals("Edit",StringComparison.OrdinalIgnoreCase) ||
               cls.StartsWith("RichEdit",StringComparison.OrdinalIgnoreCase) ||
               cls.StartsWith("WindowsForms10.EDIT.",StringComparison.OrdinalIgnoreCase);
    }
    static bool TryFocus(out GuiInfo gui,out int process)
    {
        gui=new GuiInfo{size=Marshal.SizeOf(typeof(GuiInfo))};
        process=0;
        // Ignore the caret blink flag but reject menu and move/resize loops.
        if(!GetGUIThreadInfo(0,ref gui) || (gui.flags&30)!=0 || gui.focus==IntPtr.Zero ||
           gui.active==IntPtr.Zero || gui.active!=GetForegroundWindow() ||
           GetWindowThreadProcessId(gui.active,out process)==0)return false;
        if(NativeEdit(gui.focus))
            return (GetWindowLong(gui.focus,-16)&(0x20|0x800))==0; // ES_PASSWORD | ES_READONLY
        return true;
    }
    internal static VoiceOutput Capture()
    {
        GuiInfo gui;int process;
        return TryFocus(out gui,out process)?new VoiceOutput(gui,process):null;
    }
    internal bool SameFocus()
    {
        GuiInfo gui;int process;
        return TryFocus(out gui,out process) && pid==process && window==gui.active && focus==gui.focus;
    }
    internal static bool PreferPaste(string method,bool nested,bool weChat)
    {
        return method=="paste" || (method=="auto" && (nested || weChat));
    }
    internal static bool Container(ControlType type,bool focused)
    {
        return !focused && (type==ControlType.Document || type==ControlType.Custom ||
            type==ControlType.Pane || type==ControlType.Group || type==ControlType.Window);
    }
    // Custom editors can expose a generic container instead of an edit control.
    // Require a caret or a supported text pattern for these, except for WeChat's
    // known custom input. Buttons, shell lists and menus are never destinations.
    bool Editable(AutomationElement element,ControlType type,bool native)
    {
        if(true.Equals(element.GetCachedPropertyValue(ValuePattern.IsReadOnlyProperty,true)))return false;
        // .NET Framework can report an ordinary WindowsForms10.EDIT as a Pane.
        if(type==ControlType.Edit || type==ControlType.Document || type==ControlType.ComboBox ||
           native)return true;
        if(type!=ControlType.Custom && type!=ControlType.Pane && type!=ControlType.Group &&
           type!=ControlType.Text && type!=ControlType.Window)return false;
        GuiInfo gui;int process;
        return TryFocus(out gui,out process) && gui.focus==focus && (gui.caret!=IntPtr.Zero ||
            true.Equals(element.GetCachedPropertyValue(AutomationElement.IsTextPatternAvailableProperty)) ||
            true.Equals(element.GetCachedPropertyValue(AutomationElement.IsValuePatternAvailableProperty)) || IsWeChat);
    }
    // One fresh batch per check, scoped to a single element. Do not carry a
    // cached focus or password flag from recording into delivery.
    static AutomationElement FocusSnapshot()
    {
        var request=new CacheRequest{TreeScope=TreeScope.Element,TreeFilter=Automation.RawViewCondition};
        request.Add(AutomationElement.IsPasswordProperty);
        request.Add(AutomationElement.IsEnabledProperty);
        request.Add(AutomationElement.ControlTypeProperty);
        request.Add(AutomationElement.HasKeyboardFocusProperty);
        request.Add(AutomationElement.IsTextPatternAvailableProperty);
        request.Add(AutomationElement.IsValuePatternAvailableProperty);
        request.Add(ValuePattern.IsReadOnlyProperty);
        using(request.Activate())return AutomationElement.FocusedElement;
    }
    // Chromium can host many editable elements in a single Win32 focus HWND.
    Target FocusedElement()
    {
        if(!SameFocus())return null;
        var element=FocusSnapshot();
        if(element==null)return null;
        if(element.Cached.IsPassword){Password=true;return null;}
        if(!element.Cached.IsEnabled)return null;
        var type=element.Cached.ControlType;
        bool native=NativeEdit(focus);
        VoiceEdit nested=null;
        if(!native && Container(type,element.Cached.HasKeyboardFocus)){
            // A read-only document can host a writable control. Never grant
            // access to the document itself based on the application name.
            nested=VoiceEdit.Capture(focus);
            if(nested==null && type==ControlType.Document)return null;
            if(nested!=null && !Confirm(nested))return null;
        }
        if(nested==null && !Editable(element,type,native))return null;
        var id=element.GetRuntimeId();
        return id==null || id.Length==0 || !SameFocus()?null:new Target{Id=id,Nested=nested};
    }
    bool Confirm(VoiceEdit edit)
    {
        bool password;
        bool valid=edit.StillFocused(out password);
        if(password)Password=true;
        return valid;
    }

    internal static string PlainText(string text)
    {
        // Dictation never submits a message, tabs out of a field or executes a command.
        return Regex.Replace(text??"", @"[\p{Cc}\p{Zl}\p{Zp}]+"," ").Trim();
    }
    internal static Input[] KeysFor(string text,bool paste)
    {
        const int up=2,unicode=4;
        if(paste)return new[]{
            new Input{type=1,key=(ushort)Keys.ControlKey},new Input{type=1,key=(ushort)Keys.V},
            new Input{type=1,key=(ushort)Keys.V,flags=up},new Input{type=1,key=(ushort)Keys.ControlKey,flags=up}};
        var events=new Input[text.Length*2];
        for(int i=0;i<text.Length;i++){
            events[2*i]=new Input{type=1,scan=text[i],flags=unicode};
            events[2*i+1]=new Input{type=1,scan=text[i],flags=unicode|up};
        }
        return events;
    }
    string Send(Input[] events,CancellationToken stop)
    {
        if(stop.IsCancellationRequested)return "语音输入已取消";
        if(!SameFocus())return Changed;
        foreach(var key in new[]{Keys.ControlKey,Keys.Menu,Keys.ShiftKey,Keys.LWin,Keys.RWin})
            if(GetAsyncKeyState(key)<0)return "请先松开组合键";
        int size=Marshal.SizeOf(typeof(Input));
        uint sent=SendInput(events.Length,events,size);
        if(sent==events.Length){Submitted=true;return null;}
        if(sent!=0 && events[0].key==(ushort)Keys.ControlKey){
            var release=sent==2?new[]{events[2],events[3]}:new[]{events[3]};
            SendInput(release.Length,release,size);
        }
        return "输入未完成，请检查窗口权限及已输入的文字";
    }
    async Task<string> CompareFocusAsync(CancellationToken stop)
    {
        // Concurrent queries can race when an application starts its provider.
        try{
            var before=await initialElement;
            if(before==null)return Unavailable;
            if(stop.IsCancellationRequested)return "语音输入已取消";
            return await Task.Run(delegate{
                var after=FocusedElement();
                if(after==null)return Unavailable;
                if(!before.Id.SequenceEqual(after.Id) || (before.Nested==null)!=(after.Nested==null))return Changed;
                if(before.Nested!=null && (!before.Nested.SameChild(after.Nested) || !Confirm(before.Nested)))return Changed;
                return SameFocus()?null:Changed;
            });
        }catch(Exception){return Unavailable;} // Inaccessible or stale providers fail closed.
    }
    internal async Task<string> CheckTargetAsync(CancellationToken stop)
    {
        if(stop.IsCancellationRequested)return "语音输入已取消";
        if(!SameFocus())return Changed;
        var checks=CompareFocusAsync(stop);
        if(await Task.WhenAny(checks,Task.Delay(900,stop))!=checks)
            return stop.IsCancellationRequested?"语音输入已取消":"无法确认输入焦点";
        return stop.IsCancellationRequested?"语音输入已取消":await checks;
    }
    // Called on the WinForms thread after release. Return null only for a submitted batch.
    internal async Task<string> TryTypeAsync(string text,string method,CancellationToken stop)
    {
        text=PlainText(text);
        if(text.Length==0)return "没有可输入的文字";
        string issue=await CheckTargetAsync(stop);
        if(issue!=null)return issue;
        bool nested=initialElement.Result.Nested!=null;
        if(PreferPaste(method,nested,method=="auto" && !nested && IsWeChat)){
            using(var clip=new PasteClipboard()){
                // A delayed-rendering clipboard owner can take seconds to
                // respond. Only the short, guarded swap belongs on the UI thread.
                bool saved=await Task.Run(()=>clip.Snapshot(stop));
                issue=await CheckTargetAsync(stop);
                if(issue!=null)return issue;
                if(saved && clip.TryPlace(text,stop)){
                    string error=clip.OwnsText?Send(KeysFor(text,true),stop):"剪贴板已变化";
                    // Leave time for the destination to process Ctrl+V even if
                    // the user cancels immediately after the event was queued.
                    if(error==null)await Task.Delay(400);
                    for(int i=0;i<12 && !clip.Restore();i++)await Task.Delay(40);
                    return clip.Restore() && !clip.Failed?error:"剪贴板未能还原，请检查剪贴板";
                }
                if(clip.Failed)return "剪贴板未能还原，请检查剪贴板";
            }
        }
        return Send(KeysFor(text,false),stop);
    }
}

// Only borrow a clipboard we can restore losslessly. Images, files, opaque
// application formats and a busy clipboard all fall back to Unicode typing.
internal sealed class PasteClipboard : NativeWindow,IDisposable
{
    [DllImport("user32.dll")] static extern bool OpenClipboard(IntPtr window);
    [DllImport("user32.dll")] static extern bool CloseClipboard();
    [DllImport("user32.dll")] static extern bool EmptyClipboard();
    [DllImport("user32.dll")] static extern IntPtr GetClipboardOwner();
    [DllImport("user32.dll")] static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] static extern int CountClipboardFormats();
    [DllImport("user32.dll")] static extern uint EnumClipboardFormats(uint previous);
    [DllImport("user32.dll")] static extern IntPtr GetClipboardData(uint format);
    [DllImport("user32.dll")] static extern IntPtr SetClipboardData(uint format,IntPtr block);
    [DllImport("user32.dll",CharSet=CharSet.Unicode)] static extern uint RegisterClipboardFormat(string name);
    [DllImport("ole32.dll")] static extern IntPtr OleDuplicateData(IntPtr source,ushort format,int flags);
    [DllImport("kernel32.dll")] static extern IntPtr GlobalFree(IntPtr block);

    const uint UnicodeText=13;
    static readonly uint Exclude=RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
    static readonly uint[] Supported={1,7,UnicodeText,16,RegisterClipboardFormat("HTML Format"),
        RegisterClipboardFormat("Rich Text Format")};
    readonly Dictionary<uint,IntPtr> saved=new Dictionary<uint,IntPtr>();
    uint sequence;
    bool placed;
    internal bool Failed {get;private set;}
    internal bool OwnsText {get{return placed && GetClipboardOwner()==Handle && GetClipboardSequenceNumber()==sequence;}}

    internal static bool CanSave(uint format){return format!=0 && Supported.Contains(format);}
    // The clipboard requires moveable HGLOBALs. Copy the bytes, never deserialize them.
    static bool Write(uint format,string text)
    {
        var value=Marshal.StringToHGlobalUni(text);
        try{
            IntPtr copy=OleDuplicateData(value,(ushort)format,0);
            if(copy==IntPtr.Zero)return false;
            if(SetClipboardData(format,copy)!=IntPtr.Zero)return true;
            GlobalFree(copy);
            return false;
        }finally{Marshal.FreeHGlobal(value);}
    }
    internal bool Snapshot(CancellationToken stop)
    {
        if(stop.IsCancellationRequested || Exclude==0 || !OpenClipboard(IntPtr.Zero))return false;
        try{
            int count=CountClipboardFormats();
            var formats=new List<uint>();
            for(uint format=EnumClipboardFormats(0);format!=0;format=EnumClipboardFormats(format)){
                if(!CanSave(format))return false;
                formats.Add(format);
            }
            if(formats.Count!=count)return false;
            foreach(uint format in formats){
                if(stop.IsCancellationRequested)return false;
                IntPtr source=GetClipboardData(format);
                if(source==IntPtr.Zero)return false;
                IntPtr copy=OleDuplicateData(source,(ushort)format,0);
                if(copy==IntPtr.Zero)return false;
                saved.Add(format,copy);
            }
            sequence=GetClipboardSequenceNumber();
            return true;
        }finally{CloseClipboard();}
    }
    internal bool TryPlace(string text,CancellationToken stop)
    {
        CreateHandle(new CreateParams{Parent=new IntPtr(-3)}); // HWND_MESSAGE
        if(!OpenClipboard(Handle))return false;
        try{
            if(stop.IsCancellationRequested || sequence!=GetClipboardSequenceNumber() || !EmptyClipboard())return false;
            bool ready=false;
            try{ready=Write(Exclude,"1") && Write(UnicodeText,text);}
            finally{if(!ready)RestoreLocked();}
            if(!ready)return false;
        }finally{CloseClipboard();}
        sequence=GetClipboardSequenceNumber();
        placed=true;
        Application.ThreadExit+=OnExit;
        return true;
    }
    void RestoreLocked()
    {
        if(!EmptyClipboard()){Failed=true;return;}
        foreach(uint fmt in saved.Keys.ToArray())
            if(SetClipboardData(fmt,saved[fmt])!=IntPtr.Zero)saved.Remove(fmt);
        Failed=saved.Count!=0;
    }
    internal bool Restore()
    {
        if(!placed)return true;
        if(!OpenClipboard(Handle))return false;
        try{
            // Test ownership under the lock so a newer user copy always wins.
            if(OwnsText)RestoreLocked();
            placed=false;
            return true;
        }finally{CloseClipboard();}
    }
    void OnExit(object sender,EventArgs e){Dispose();}
    public void Dispose()
    {
        Application.ThreadExit-=OnExit;
        Restore();
        foreach(IntPtr block in saved.Values)GlobalFree(block);
        saved.Clear();
        if(Handle!=IntPtr.Zero)DestroyHandle();
    }
}
