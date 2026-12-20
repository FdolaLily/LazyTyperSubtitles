using System;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ControlType=System.Windows.Automation.ControlType;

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
        CheckNestedFocus();
        Require(PasteClipboard.CanSave(13) && !PasteClipboard.CanSave(0) && !PasteClipboard.CanSave(2)
            && !PasteClipboard.CanSave(15) && !PasteClipboard.CanSave(0x200),"Preserve non-text clipboard data");
        Console.WriteLine("OK  Literal Unicode dictation, Ctrl+V, app and clipboard selection");
    }

    sealed class FocusNode : AccessibleObject
    {
        internal FocusNode Next;
        internal AccessibleRole Kind=AccessibleRole.Document;
        internal AccessibleStates Flags=AccessibleStates.ReadOnly;
        public override AccessibleObject GetFocused(){return Next;}
        public override AccessibleRole Role{get{return Kind;}}
        public override AccessibleStates State{get{return Flags;}}
        public override string Value{get{throw new InvalidOperationException("Do not read the editor text");}}
    }

    static void CheckNestedFocus()
    {
        Require(VoiceOutput.Container(ControlType.Document,false) && VoiceOutput.Container(ControlType.Pane,false) &&
            !VoiceOutput.Container(ControlType.Edit,false) && !VoiceOutput.Container(ControlType.Button,false) &&
            !VoiceOutput.Container(ControlType.Document,true),"Only a wrapper can lead to a nested editor");
        Require(VoiceOutput.PreferPaste("auto",true,false) && VoiceOutput.PreferPaste("auto",false,true) &&
            !VoiceOutput.PreferPaste("auto",false,false) && !VoiceOutput.PreferPaste("keyboard",true,true) &&
            VoiceOutput.PreferPaste("paste",false,false),"Nested editor and explicit input methods");
        var first=new FocusNode{Kind=AccessibleRole.Text,Flags=AccessibleStates.Focused};
        first.Next=first;
        var doc=new FocusNode{Next=first};
        var host=new FocusNode{Next=doc};
        bool password;
        var original=VoiceEdit.Follow(host);
        Require(original!=null && original.StillFocused(out password) && !password,
            "A read-only document can contain a writable focused text editor");
        foreach(var flag in new[]{AccessibleStates.ReadOnly,AccessibleStates.Unavailable,AccessibleStates.Invisible,
            AccessibleStates.Offscreen,AccessibleStates.Protected}){
            first.Flags=AccessibleStates.Focused|flag;
            Require(!original.StillFocused(out password) && password==(flag==AccessibleStates.Protected),
                "Blocked nested state "+flag);
        }
        first.Flags=AccessibleStates.Focused;
        first.Kind=AccessibleRole.PushButton;
        Require(!original.StillFocused(out password),"A focused button is not a text editor");
        first.Kind=AccessibleRole.Text;
        first.Flags=AccessibleStates.Focusable;
        var second=new FocusNode{Kind=AccessibleRole.Text,Flags=AccessibleStates.Focused};
        second.Next=second;
        doc.Next=second;
        Require(VoiceEdit.Follow(host).StillFocused(out password) && !original.StillFocused(out password),
            "A new focused editor in the same document cannot replace the original");
        doc.Next=null;
        Require(VoiceEdit.Follow(host)==null,"No guessed target when the focus chain is missing");
        doc.Next=host;
        Require(VoiceEdit.Follow(host)==null,"A broken provider must not cause an infinite loop");
        Console.WriteLine("OK  Nested editor, protected and read-only targets, same-document focus changes");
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
            if(text!=null && GetForegroundWindow()!=form.Handle){
                // A shell launched in the background cannot always activate
                // the test. Ask for one real click instead of forcing focus.
                bool clicked=false;
                form.Text="语音输入测试";
                form.FormBorderStyle=FormBorderStyle.FixedDialog;
                form.MinimizeBox=form.MaximizeBox=false;
                form.ClientSize=new Size(550,116);
                form.Font=new Font("Microsoft YaHei UI",10);
                button.Visible=second.Visible=false;
                first.SetBounds(18,60,514,34);
                form.Controls.Add(new Label{Left=18,Top=15,Width=514,Height=40,
                    Text="请单击下方输入框，保持焦点几秒。测试完成后窗口会自动关闭。"});
                first.MouseUp+=delegate(object sender,MouseEventArgs e){clicked=e.Button==MouseButtons.Left;};
                var area=Screen.FromPoint(Cursor.Position).WorkingArea;
                form.Location=new Point(area.Left+(area.Width-form.Width)/2,area.Top+(area.Height-form.Height)/2);
                form.TopMost=true;
                var wait=Stopwatch.StartNew();
                while(!clicked && !form.IsDisposed && wait.ElapsedMilliseconds<45000){
                    Application.DoEvents();
                    Thread.Sleep(15);
                }
                Require(clicked && !form.IsDisposed,"Test window was closed or timed out");
                second.Visible=button.Visible=true;
            }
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
                    issue=WaitFor(target.TryTypeAsync(literal,"auto",stop.Token));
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
