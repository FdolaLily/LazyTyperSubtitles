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
        voiceItem=new ToolStripMenuItem("语音输入设置"),
        playItem=new ToolStripMenuItem("开始听写"),pauseItem=new ToolStripMenuItem("暂停听写"),
        modeItem=new ToolStripMenuItem("显示模式"),sourceItem=new ToolStripMenuItem("原声语言");
    Form lexiconWindow;
    CaptionSettings settingsWindow;
    Icon trayIcon;
    Point? trayAnchor;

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

    void StyleMenu(ToolStripDropDownMenu menu)
    {
        menu.BackColor=Color.FromArgb(26,31,39);menu.ForeColor=Color.White;
        menu.Font=menu==shortcuts?F(13,false):shortcuts.Font;
        menu.ShowImageMargin=false;menu.ShowCheckMargin=true;
        menu.Renderer=menu==shortcuts?new ModelMenuRenderer():shortcuts.Renderer;
        menu.ItemAdded+=delegate(object sender,ToolStripItemEventArgs e){
            if(e.Item is ToolStripMenuItem)e.Item.Padding=new Padding(U(9),U(6),U(9),U(6));
        };
    }
    ToolStripDropDownMenu Submenu(ToolStripMenuItem parent)
    {
        shortcuts.Items.Add(parent);
        var menu=(ToolStripDropDownMenu)parent.DropDown;
        StyleMenu(menu);
        return menu;
    }
    void SourceMenu(string asr,Action<Preferences> apply)
    {
        var items=sourceItem.DropDownItems;
        for(int i=items.Count-1;i>=0;i--)items[i].Dispose();
        string[] languages=CaptionLanguages.Sources(asr);
        string selected=Array.IndexOf(languages,preferences.Source)>=0?preferences.Source:"auto";
        foreach(string id in languages){
            var item=new ToolStripMenuItem(CaptionSettings.SourceName(id)){Checked=id==selected};
            item.Click+=delegate{var p=preferences.Copy();p.Source=id;apply(p);};
            items.Add(item);
        }
    }
    void RefreshMenuItems(string asr)
    {
        SourceMenu(asr,ApplySettings);
        pinItem.Checked=preferences.AlwaysOnTop;
        foreach(ToolStripMenuItem item in modeItem.DropDownItems)item.Checked=(string)item.Tag==preferences.Mode;
    }
    static Point TrayMenuOrigin(Point anchor,Size size,Rectangle work,int gap)
    {
        int x=anchor.X-size.Width,y=anchor.Y-size.Height-gap;
        if(x<work.Left)x=anchor.X;
        if(y<work.Top)y=anchor.Y+gap;
        return new Point(Math.Max(work.Left,Math.Min(x,work.Right-size.Width)),
            Math.Max(work.Top,Math.Min(y,work.Bottom-size.Height)));
    }
    void SetupTray()
    {
        StyleMenu(shortcuts);
        shortcuts.Items.Add(showItem);
        showItem.Click+=delegate{if(Visible)Hide();else RestoreOverlay();};
        shortcuts.Items.Add(playItem);
        playItem.Click+=delegate{RestoreOverlay();SetPaused(false);};
        shortcuts.Items.Add(pauseItem);
        pauseItem.Click+=delegate{SetPaused(true);};
        shortcuts.Items.Add(new ToolStripSeparator());
        shortcuts.Items.Add("字幕设置",null,delegate{EditSettings();});
        shortcuts.Items.Add(voiceItem);
        voiceItem.Click+=delegate{EditSettings(true);};
        shortcuts.Items.Add("词库管理",null,delegate{EditLexicon();});
        shortcuts.Items.Add("下载或导入模型",null,delegate{RestoreOverlay();SetupModels();});
        shortcuts.Items.Add("重置浮窗位置和大小",null,delegate{RestoreOverlay();PositionOverlay(true);});
        Submenu(sourceItem);
        var modes=Submenu(modeItem);
        for(int i=0;i<CaptionSettings.Modes.Length;i++){
            string id=CaptionSettings.Modes[i];
            var item=new ToolStripMenuItem(CaptionSettings.ModeNames[i]){Tag=id};
            item.Click+=delegate{var p=preferences.Copy();p.Mode=id;ApplySettings(p);};
            modes.Items.Add(item);
        }
        shortcuts.Items.Add(pinItem);
        pinItem.Click+=delegate{TogglePin();};
        shortcuts.Items.Add(new ToolStripSeparator());
        shortcuts.Items.Add("退出字幕",null,delegate{Close();});
        tray.MouseDown+=delegate(object sender,MouseEventArgs e){
            if(e.Button==MouseButtons.Right)trayAnchor=Cursor.Position;
        };
        shortcuts.Opening+=delegate(object o,System.ComponentModel.CancelEventArgs e){
            if(lexiconWindow!=null || setup!=null){trayAnchor=null;e.Cancel=true;(lexiconWindow??setup).Activate();return;}
            if(shortcuts.SourceControl!=null)trayAnchor=null;
            else if(!trayAnchor.HasValue)trayAnchor=Cursor.Position;
            SyncSleep(service.Sleeping);
            RefreshMenuItems(CaptionLanguages.CurrentAsrId());
        };
        // NotifyIcon chooses a location before the popup HWND has the target
        // monitor's scale. Position it after native layout, before returning
        // to the message loop. Keep the overlay's own context menu untouched.
        shortcuts.Opened+=delegate{
            if(!trayAnchor.HasValue)return;
            Point anchor=trayAnchor.Value;
            trayAnchor=null;
            shortcuts.Location=TrayMenuOrigin(anchor,shortcuts.Size,Screen.FromPoint(anchor).WorkingArea,U(4));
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
        voiceItem.Checked=preferences.VoiceEnabled;
        tray.Text="LazyTyper 字幕 · "+name+(paused?" · 已暂停":"")+(sleeping?" · 已休眠":"")+
            (preferences.VoiceEnabled?" · 语音输入已启用":"");
        showItem.Text=Visible?"隐藏字幕":"显示字幕";
        playItem.Enabled=paused || !Visible;
        pauseItem.Enabled=!paused && !sleeping;
        quit.AccessibleName=preferences.CloseToTray?"隐藏到托盘":"退出程序";
        help.SetToolTip(quit,quit.AccessibleName);
        settings.AccessibleName="字幕设置 · "+name;
        help.SetToolTip(settings,"字幕设置 · "+name+"模式");
    }
    void RestoreOverlay()
    {
        if(lexiconWindow!=null){lexiconWindow.Activate();return;}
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
    void EditLexicon()
    {
        if(lexiconWindow!=null){lexiconWindow.Activate();return;}
        using(var dialog=new LexiconDialog(PersonalLexicon.Current,Screen.FromControl(this).WorkingArea,scale,
            value=>value.Save())){
            lexiconWindow=dialog;
            try{dialog.ShowDialog(this);}
            finally{lexiconWindow=null;}
        }
    }
    void EditSettings(bool voicePage=false)
    {
        if(exiting)return;
        if(lexiconWindow!=null || setup!=null){(lexiconWindow??setup).Activate();return;}
        if(settingsWindow!=null){
            if(voicePage)settingsWindow.ShowVoicePage();
            settingsWindow.Activate();
            return;
        }
        string asr=CaptionLanguages.CurrentAsrId();
        bool live=asr.StartsWith("r2t2-",StringComparison.Ordinal) && mode!="LazyTyper 分段听写";
        bool? login=LoginStartup.Enabled();
        var work=Screen.FromControl(this).WorkingArea;
        var dialog=new CaptionSettings(preferences,choice,asr,live,work,scale,CaptionService.CanShare(asr),login);
        if(voicePage)dialog.ShowVoicePage();
        if(Visible)dialog.AvoidOverlay(Bounds,work);
        ShowSettings(dialog,login);
    }
    void ShowSettings(CaptionSettings dialog,bool? login)
    {
        settingsWindow=dialog;
        string modeAtOpen=dialog.Result.Mode,sourceAtOpen=dialog.Result.Source;
        bool hadTranslation=choice!=null;
        dialog.FormClosing+=delegate(object sender,FormClosingEventArgs e){
            if(e.CloseReason!=CloseReason.UserClosing || dialog.DialogResult!=DialogResult.OK ||
                !login.HasValue || login==dialog.StartAtLogin)return;
            if(LoginStartup.SetEnabled(dialog.StartAtLogin))return;
            e.Cancel=true;
            dialog.DialogResult=DialogResult.None;
            MessageBox.Show(dialog,"无法更新当前账户的启动项。请检查写入权限，或还原此选项后保存。",
                "开机自启动",MessageBoxButtons.OK,MessageBoxIcon.Warning);
        };
        dialog.FormClosed+=delegate(object sender,FormClosedEventArgs e){
            settingsWindow=null;
            if(exiting || e.CloseReason!=CloseReason.UserClosing || dialog.DialogResult!=DialogResult.OK)return;
            // The toolbar and tray remain live while this copy is being edited.
            var result=dialog.Result;
            result.AlwaysOnTop=preferences.AlwaysOnTop;
            result.Bilingual=preferences.Bilingual;
            result.ModelPath=preferences.ModelPath;
            result.AsrPath=preferences.AsrPath;
            result.SpeechOnlySetup=preferences.SpeechOnlySetup;
            if(result.Mode==modeAtOpen)result.Mode=preferences.Mode;
            if(result.Source==sourceAtOpen)result.Source=preferences.Source;
            if(!hadTranslation || choice==null)result.Target=preferences.Target;
            ApplySettings(result);
        };
        // The owner keeps its mouse input and closes the settings window on exit.
        dialog.Show(this);
    }
    void ApplySettings(Preferences value)
    {
        ConfigureSettings(value);
        Save();
    }
    void ConfigureSettings(Preferences value)
    {
        bool restart=value.Mode!=preferences.Mode || value.Filter!=preferences.Filter ||
            value.Source!=preferences.Source || value.Target!=preferences.Target || value.ShareAsr!=preferences.ShareAsr;
        preferences=value;
        ConfigureVoice();
        StyleFonts();
        if(restart){captions.Reset();pendingPaint=null;shown=original="";speaking=false;}
        captions.Configure(value.Mode,value.HoldMs);
        service.Configure(value);
        TopMost=value.AlwaysOnTop;
        if(paused)shown=PauseStatus();
        RefreshTray();LayoutLines();
    }
}
