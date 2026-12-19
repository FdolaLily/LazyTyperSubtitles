using System;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The modifier-only shortcut has no non-modifier key for RegisterHotKey.
// Poll just the chord while enabled. Other shortcuts use WM_HOTKEY so their
// final key is not also delivered to the focused application.
internal sealed class VoiceKeys : NativeWindow,IDisposable
{
    [DllImport("user32.dll")] static extern bool RegisterHotKey(IntPtr window,int id,uint modifiers,Keys key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window,int id);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(Keys key);
    [DllImport("user32.dll")] static extern void keybd_event(byte key,byte scan,uint flags,UIntPtr extra);
    const int Record=1,Replay=2,Cancel=3;
    const uint Ctrl=2,Alt=1,Shift=4,NoRepeat=0x4000;
    readonly Action<bool> start;
    readonly string hotkey;
    readonly Keys replayKey;
    readonly bool registered;
    internal readonly string ReplayLabel,Conflict;
    long since=-1;
    bool latched;
    Action cancel;

    internal VoiceKeys(Preferences p,Action<bool> start)
    {
        this.start=start;
        hotkey=p.VoiceHotkey;
        CreateHandle(new CreateParams{Parent=new IntPtr(-3)}); // HWND_MESSAGE
        bool space=hotkey=="ctrl-alt-space";
        if(hotkey!="ctrl-win"){
            registered=RegisterHotKey(Handle,Record,NoRepeat|(space?Ctrl|Alt:0),space?Keys.Space:Keys.F8);
            if(!registered)Conflict="录音快捷键已被占用，请在语音输入设置中换键";
        }
        if(p.VoiceReplay!="off"){
            bool v=p.VoiceReplay=="ctrl-alt-v";
            replayKey=v?Keys.V:Keys.F9;
            if(RegisterHotKey(Handle,Replay,NoRepeat|Ctrl|(v?Alt:Shift),replayKey))
                ReplayLabel=v?"Ctrl + Alt + V":"Ctrl + Shift + F9";
            else if(Conflict==null)Conflict="重输快捷键已被占用，请在语音输入设置中换键";
        }
    }

    static bool Down(Keys key){return GetAsyncKeyState(key)<0;}
    static bool Win {get{return Down(Keys.LWin) || Down(Keys.RWin);}}
    internal static bool Escape {get{return Down(Keys.Escape);}}
    internal bool Holding()
    {
        if(hotkey=="f8")return Down(Keys.F8);
        return Down(Keys.ControlKey) && (hotkey=="ctrl-win"?Win:Down(Keys.Menu) && Down(Keys.Space));
    }
    internal bool Released(bool replay)
    {
        if(Down(Keys.ControlKey) || Win || Down(Keys.Menu) || Down(Keys.ShiftKey))return false;
        if(replay)return !Down(replayKey);
        return hotkey=="ctrl-win" || !Down(hotkey=="f8"?Keys.F8:Keys.Space);
    }
    internal bool OtherChord()
    {
        // Leave common Ctrl+Win combinations (in particular virtual desktops)
        // to the shell, even when the user releases the third key first.
        if(hotkey!="ctrl-win" || !Holding())return false;
        for(var digit=Keys.D0;digit<=Keys.D9;digit++)if(Down(digit))return true;
        return Down(Keys.Menu) || Down(Keys.ShiftKey) || Down(Keys.Left) ||
            Down(Keys.Right) || Down(Keys.D) || Down(Keys.F4) || Down(Keys.Enter) || Down(Keys.O) ||
            Down(Keys.Space) || Down(Keys.Q) || Down(Keys.C) || Down(Keys.V) || Down(Keys.L) ||
            Down(Keys.S) || Down(Keys.N) || Down(Keys.F) || Down(Keys.Tab);
    }
    internal void OnCancel(Action action)
    {
        if(cancel!=null)UnregisterHotKey(Handle,Cancel);
        cancel=action!=null && RegisterHotKey(Handle,Cancel,NoRepeat,Keys.Escape)?action:null;
    }
    internal static bool Trigger(ref long since,ref bool latched,bool held,bool blocked,long now)
    {
        if(!held){since=-1;latched=false;return false;}
        if(blocked)latched=true;
        if(since<0)since=now;
        if(latched || now-since<100)return false;
        latched=true;
        return true;
    }
    internal void Poll(long now,bool busy)
    {
        if(hotkey!="ctrl-win")return;
        bool held=Holding();
        if(!Trigger(ref since,ref latched,held,busy || (held && (Escape || OtherChord())),now))return;
        // Mark the Win chord as used so releasing Win does not open Start.
        // 0xE8 is unassigned and produces no text.
        keybd_event(0xe8,0,0,UIntPtr.Zero);
        keybd_event(0xe8,0,2,UIntPtr.Zero);
        start(false);
    }
    protected override void WndProc(ref Message m)
    {
        if(m.Msg==0x312){
            int id=m.WParam.ToInt32();
            if(id==Record && registered && Holding())start(false);
            if(id==Replay && ReplayLabel!=null)start(true);
            if(id==Cancel && cancel!=null)cancel();
            return;
        }
        base.WndProc(ref m);
    }
    public void Dispose()
    {
        OnCancel(null);
        if(registered)UnregisterHotKey(Handle,Record);
        if(ReplayLabel!=null)UnregisterHotKey(Handle,Replay);
        DestroyHandle();
    }
}
