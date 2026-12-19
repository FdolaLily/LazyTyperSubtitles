using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

sealed partial class Subtitles
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr handle);
    const string RestoreId=@"Local\LazyTyperSubtitleRestore_v1";
    readonly EventWaitHandle restore=new EventWaitHandle(false,EventResetMode.AutoReset,RestoreId);
    readonly NotifyIcon tray=new NotifyIcon();
    readonly ContextMenuStrip shortcuts=new ContextMenuStrip();
    readonly ToolStripMenuItem showItem=new ToolStripMenuItem(),pinItem=new ToolStripMenuItem("字幕置顶"),
        playItem=new ToolStripMenuItem(),modeItem=new ToolStripMenuItem("显示模式");
    CaptionSettings editor;
    Icon trayIcon;

    static Icon CreateTrayIcon()
    {
        using(var bitmap=new Bitmap(32,32))
        using(var g=Graphics.FromImage(bitmap))
        using(var pen=new Pen(Color.FromArgb(111,247,198),3))
        {
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var bg=new SolidBrush(Color.FromArgb(19,30,36)))g.FillEllipse(bg,0,0,31,31);
            pen.StartCap=pen.EndCap=LineCap.Round;
            g.DrawLine(pen,6,13,6,18);g.DrawLine(pen,11,9,11,22);
            g.DrawLine(pen,16,6,16,25);g.DrawLine(pen,21,10,21,21);g.DrawLine(pen,26,13,26,18);
            IntPtr handle=bitmap.GetHicon();
            try{using(var tmp=Icon.FromHandle(handle))return (Icon)tmp.Clone();}
            finally{DestroyIcon(handle);}
        }
    }

    void SetupTray()
    {
        shortcuts.BackColor=Color.FromArgb(26,31,39);shortcuts.ForeColor=Color.White;
        shortcuts.Font=F(13,false);
        shortcuts.ShowImageMargin=false;shortcuts.ShowCheckMargin=true;
        shortcuts.Renderer=new ModelMenuRenderer();
        shortcuts.Items.Add(showItem);
        showItem.Click+=delegate{if(Visible)Hide();else RestoreOverlay();};
        shortcuts.Items.Add("字幕设置…",null,delegate{EditSettings();});
        shortcuts.Items.Add("下载或导入模型…",null,delegate{RestoreOverlay();SetupModels();});
        shortcuts.Items.Add("重置浮窗位置和大小",null,delegate{RestoreOverlay();PositionOverlay(true);});
        shortcuts.Items.Add(modeItem);
        var modes=(ToolStripDropDownMenu)modeItem.DropDown;
        modes.BackColor=shortcuts.BackColor;modes.ForeColor=Color.White;
        modes.Renderer=shortcuts.Renderer;modes.ShowCheckMargin=true;modes.ShowImageMargin=false;
        for(int i=0;i<CaptionSettings.Modes.Length;i++){
            string id=CaptionSettings.Modes[i];
            var item=new ToolStripMenuItem(CaptionSettings.ModeNames[i]){Tag=id};
            item.Click+=delegate{var p=preferences.Copy();p.Mode=id;ApplySettings(p);};
            modes.Items.Add(item);
        }
        shortcuts.Items.Add(pinItem);
        pinItem.Click+=delegate{var p=preferences.Copy();p.AlwaysOnTop=!p.AlwaysOnTop;ApplySettings(p);};
        shortcuts.Items.Add(playItem);
        playItem.Click+=delegate{Toggle();};
        shortcuts.Items.Add(new ToolStripSeparator());
        shortcuts.Items.Add("退出字幕",null,delegate{Close();});
        foreach(ToolStripItem item in shortcuts.Items)
            if(item is ToolStripMenuItem)item.Padding=new Padding(U(6),U(4),U(10),U(4));
        shortcuts.Opening+=delegate(object o,System.ComponentModel.CancelEventArgs e){
            if(editor!=null || setup!=null){e.Cancel=true;if(editor!=null)editor.Activate();else setup.Activate();return;}
            showItem.Text=Visible?"隐藏字幕":"显示字幕";
            playItem.Text=paused?"继续听写":"暂停听写";
            pinItem.Checked=preferences.AlwaysOnTop;
            foreach(ToolStripMenuItem item in modes.Items)item.Checked=(string)item.Tag==preferences.Mode;
        };
        ContextMenuStrip=shortcuts;
        trayIcon=CreateTrayIcon();
        tray.Icon=trayIcon;tray.ContextMenuStrip=shortcuts;
        tray.MouseClick+=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Left)RestoreOverlay();
        };
        RefreshTray();tray.Visible=true;
    }
    void RefreshTray()
    {
        string name=CaptionSettings.ModeLabel(preferences.Mode);
        tray.Text="LazyTyper 字幕 · "+name+(paused?" · 已暂停":"");
        settings.AccessibleName="字幕设置 · "+name;
        help.SetToolTip(settings,"字幕设置 · "+name+"模式");
    }
    void RestoreOverlay()
    {
        if(editor!=null){editor.Activate();return;}
        if(setup!=null){setup.Activate();return;}
        if(!Visible)Show();
        WindowState=FormWindowState.Normal;
        BringToFront();Activate();
    }
    void DisposeTray()
    {
        tray.Visible=false;tray.Dispose();shortcuts.Dispose();restore.Dispose();
        if(trayIcon!=null)trayIcon.Dispose();
    }
    void EditSettings()
    {
        if(editor!=null){editor.Activate();return;}
        RestoreOverlay();
        string id=CaptionLanguages.CurrentAsrId();
        bool live=id.StartsWith("r2t2-",StringComparison.Ordinal) && mode!="LazyTyper 分段听写";
        using(var dialog=new CaptionSettings(preferences,choice,id,live,Screen.FromControl(this).WorkingArea,scale))
        {
            editor=dialog;
            try{
                if(dialog.ShowDialog(this)==DialogResult.OK){
                    dialog.Result.ModelPath=preferences.ModelPath;
                    dialog.Result.AsrPath=preferences.AsrPath;
                    dialog.Result.SpeechOnlySetup=preferences.SpeechOnlySetup;
                    if(choice==null)dialog.Result.Target=preferences.Target;
                    ApplySettings(dialog.Result);
                }
            }finally{editor=null;}
        }
    }
    void ApplySettings(Preferences value)
    {
        bool restart=value.Mode!=preferences.Mode || value.Filter!=preferences.Filter ||
            value.Source!=preferences.Source || value.Target!=preferences.Target;
        preferences=value;
        StyleFonts();
        if(restart){captions.Reset();pendingPaint=null;}
        captions.Configure(value.Mode,value.HoldMs);
        service.Configure(value);
        TopMost=value.AlwaysOnTop;
        RefreshTray();LayoutLines();Save();
    }
}
