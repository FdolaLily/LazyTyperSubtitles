using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal static class VoiceOutputSmoke
{
    static void Require(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
    }

    // Inspect what would be queued. No global input or clipboard writes in tests.
    internal static void Check()
    {
        string text=VoiceOutput.PlainText(" \0中文\r\nA\tB\b\u001bC\u2028D\u2029😀 {ENTER}^+%~ ");
        Require(text=="中文 A B C D 😀 {ENTER}^+%~" && VoiceOutput.PlainText("\t\r\n")=="",
            "Voice input should be a single literal line.");
        var keys=VoiceOutput.KeysFor(text,false);
        Require(Marshal.SizeOf(typeof(VoiceOutput.Input))==40 && keys.Length==text.Length*2,"Invalid x64 INPUT array");
        for(int i=0;i<keys.Length;i++)
            Require(keys[i].type==1 && keys[i].key==0 && keys[i].scan==text[i/2] && keys[i].flags==(i%2==0?4:6),
                "Expected a pair of Unicode events for each UTF-16 code unit.");
        var paste=VoiceOutput.KeysFor(text,true);
        Require(paste.Length==4 && paste.Select(k=>(Keys)k.key).SequenceEqual(new[]{Keys.ControlKey,Keys.V,Keys.V,Keys.ControlKey})
            && paste.Select(k=>k.flags).SequenceEqual(new[]{0,0,2,2}),"Paste must be Ctrl+V without submit");
        Require(VoiceOutput.WeChatProcess("Weixin") && VoiceOutput.WeChatProcess("WeChatStore") &&
            !VoiceOutput.WeChatProcess("WeixinHelper") && !VoiceOutput.WeChatProcess("chrome"),"Paste application match");
        Require(PasteClipboard.CanSave(13) && !PasteClipboard.CanSave(0) && !PasteClipboard.CanSave(2)
            && !PasteClipboard.CanSave(15) && !PasteClipboard.CanSave(0x200),"Preserve non-text clipboard data");
        Console.WriteLine("OK  Literal Unicode dictation, Ctrl+V, app and clipboard selection");
    }

    static void PumpUntil(Func<bool> complete)
    {
        var clock=Stopwatch.StartNew();
        while(!complete() && clock.ElapsedMilliseconds<3000){
            Application.DoEvents();
            // Each UIA property can synchronously message this same test form.
            Thread.Yield();
        }
        Require(complete(),"Timed out waiting for foreground control");
    }
    static string WaitFor(Task<string> work)
    {
        PumpUntil(()=>work.IsCompleted);
        return work.GetAwaiter().GetResult();
    }

    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    internal static void CheckDialog(){CheckControls(null);}
    // Explicit opt-in only on an isolated desktop. The normal dialog suite never
    // sends a keystroke. Cancel as soon as the test control loses focus.
    internal static void CheckTyping(string text){CheckControls(text);}
    static void CheckControls(string text)
    {
        using(var stop=new CancellationTokenSource())
        using(var form=new Form{Location=new Point(-15000,-15000),StartPosition=FormStartPosition.Manual,ShowInTaskbar=false}){
            var first=new TextBox();
            var second=new TextBox{Top=45};
            var button=new Button{Top=80};
            form.Controls.AddRange(new Control[]{first,second,button});
            form.Show();
            form.Activate();
            first.Focus();
            Application.DoEvents();
            if(!first.Focused || Form.ActiveForm!=form || GetForegroundWindow()!=form.Handle){
                Require(text==null,"Cannot test typing outside the isolated foreground form");
                Console.WriteLine("SKIP  Test form did not receive foreground focus");
                return;
            }
            form.Deactivate+=delegate{stop.Cancel();};
            first.LostFocus+=delegate{stop.Cancel();};
            var target=VoiceOutput.Capture();
            Require(target!=null && target.SameFocus(),"Cannot identify the focused edit control");
            string issue=WaitFor(target.CheckTargetAsync(stop.Token));
            Require(issue==null,"UI Automation did not confirm the edit control. "+issue);
            if(text!=null){
                string literal=text+" 中文 A {ENTER} +3";
                using(var notice=new VoiceNotice(1f)){
                    notice.Display("语音输入测试",4000);
                    Application.DoEvents();
                    notice.Display("正在验证输入焦点与键盘输入");
                    Application.DoEvents();
                    Require(IsWindowVisible(notice.Handle) && first.Focused && GetForegroundWindow()==form.Handle &&
                        !stop.IsCancellationRequested,"Indicator took foreground focus");
                    issue=WaitFor(target.TryTypeAsync(literal,false,stop.Token));
                    Require(issue==null,"Unicode typing failed. "+issue);
                    PumpUntil(()=>first.Text==literal);
                    notice.Dismiss();
                    Require(!IsWindowVisible(notice.Handle) && first.Focused,"Dismiss changed focus");
                    Console.WriteLine("OK  Nonactivating notice and literal Unicode input in the original field");
                }
            }
            second.Focus();
            Require(!target.SameFocus(),"Changing fields must invalidate the original target");
            second.UseSystemPasswordChar=true;
            second.Focus();
            Require(VoiceOutput.Capture()==null,"Reject password fields");
            first.ReadOnly=true;
            first.Focus();
            Require(VoiceOutput.Capture()==null,"Reject read-only fields");
            button.Focus();
            target=VoiceOutput.Capture();
            Require(target==null || WaitFor(target.CheckTargetAsync(CancellationToken.None))!=null,
                "Reject non-editable controls");
            Console.WriteLine("OK  UI Automation focus, password, read-only and button checks");
        }
    }
}
