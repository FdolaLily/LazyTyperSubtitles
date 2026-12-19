using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

sealed partial class Subtitles : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [STAThread] static void Main(string[] args)
    {
        bool login=LoginStartup.IsLogin(args);
        bool first;
        using(var signal=new EventWaitHandle(false,EventResetMode.AutoReset,RestoreId))
        using(var singleton = new Mutex(true,@"Local\LTQwenChromeSubtitles_v1",out first))
        {
            if(!first){
                if(!login)signal.Set();
                return;
            }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            LatencyProbe.Begin();
            try{
                using(var app=new Subtitles()){
                    if(!login)Application.Run(app);
                    else using(var context=new ApplicationContext()){
                        // A context without a MainForm keeps the message loop
                        // alive without briefly showing the overlay at login.
                        app.FormClosed+=delegate{context.ExitThread();};
                        app.WaitInTray();
                        Application.Run(context);
                    }
                }
            }finally{LatencyProbe.End();}
        }
    }
    readonly CaptionService service;
    readonly Func<Preferences,bool> savePreferences;
    Preferences preferences;
    readonly Color muted=Color.FromArgb(181,193,208);
    readonly CaptionButton model=new CaptionButton(CaptionButton.Part.Model);
    readonly CaptionButton pin=new CaptionButton(CaptionButton.Part.Pin);
    readonly CaptionButton pause=new CaptionButton(CaptionButton.Part.Pause);
    readonly CaptionButton bilingual=new CaptionButton(CaptionButton.Part.Languages);
    readonly CaptionButton settings=new CaptionButton(CaptionButton.Part.Settings);
    readonly CaptionButton quit=new CaptionButton(CaptionButton.Part.Close);
    readonly CaptionButton[] toolbar;
    int ToolbarHeight {get{return U(40);}}
    bool toolbarVisible;
    long hideToolbarAt;
    readonly ToolTip help=new ToolTip(){InitialDelay=500,ReshowDelay=150,AutoPopDelay=5000};
    readonly System.Windows.Forms.Timer anim=new System.Windows.Forms.Timer(){Interval=50};
    TranslationModel choice;
    readonly CaptionQueue captions=new CaptionQueue();
    SpeechStep pendingPaint;
    string mode;
    ContextMenuStrip popup;
    bool paused,sleeping,exiting,speaking;
    Action pendingStart;
    string shown="正在准备离线字幕…",original="";
    float scale;
    int U(int px){return (int)Math.Round(scale*px);}
    Font F(float px, bool bold){return new Font("Microsoft YaHei UI",px*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
    protected override bool ShowWithoutActivation{get{return true;}}

    public Subtitles() : this(Preferences.Load())
    {
        voiceReady=true;
        ConfigureVoice();
        captions.Current=service.Current;
        pendingStart=delegate{service.Start();BeginInvoke((Action)FirstRun);};
        Shown+=delegate{
            PaintOverlay();StartWhenReady();anim.Start();
        };
        FormClosing+=delegate{if(pendingStart==null || Visible){RememberBounds();preferences.Save();}};
    }
    void WaitInTray()
    {
        // Close() must raise FormClosed even if the window was never shown.
        if(!IsHandleCreated)CreateHandle();
        SetPaused(true);
        anim.Interval=350;
        anim.Start();
    }
    void StartWhenReady()
    {
        if(exiting || paused || pendingStart==null || !Visible)return;
        var start=pendingStart;
        pendingStart=null;
        anim.Interval=50;
        start();
    }

    // Construct the controls independently of audio startup and disk settings.
    internal Subtitles(Preferences initial,Func<Preferences,bool> persist=null)
    {
        preferences=initial;
        savePreferences=persist??(p=>p.Save());
        Text="LazyTyper · Chrome 中文字幕";
        FormBorderStyle=FormBorderStyle.None;
        StartPosition=FormStartPosition.Manual;
        AutoScaleMode=AutoScaleMode.None;
        BackColor=Color.FromArgb(16,19,24);
        ForeColor=Color.White;
        ShowInTaskbar=false;TopMost=preferences.AlwaysOnTop; DoubleBuffered=true;
        IntPtr hwnd; CaptionService.Chrome(out hwnd);
        var rect=Screen.FromHandle(hwnd).Bounds;
        using(var g=CreateGraphics())scale=Math.Max(1f,Math.Min(1.8f,g.DpiX/96f));
        if(rect.Width>=2100)scale=Math.Max(1.1f,scale);
        scale=Math.Min(scale,(rect.Width-40)/670f);
        ModelSources.AsrFolder=preferences.AsrPath;
        choice=TranslationModel.Preferred(preferences.ModelPath);
        StyleFonts();
        PositionOverlay(false);
        toolbar=new[]{model,settings,pin,bilingual,pause,quit};
        MakeButton(model,"模型","选择翻译模型",delegate{ShowModels();});
        MakeButton(settings,"","字幕设置",delegate{EditSettings();});
        MakeButton(pin,"","字幕置顶",delegate{TogglePin();});
        MakeButton(bilingual,"","双语显示",delegate{
            if(!CanTranslate)return;
            preferences.Bilingual=!preferences.Bilingual; LayoutLines(); Save();
        });
        MakeButton(pause,"","暂停",delegate{SetPaused(!paused);});
        MakeButton(quit,"","关闭字幕",delegate{if(preferences.CloseToTray)Hide();else Close();});
        model.Font=F(12,true);
        service=new CaptionService(choice,Publish,Selected);
        service.Present=Present;
        service.Configure(preferences);
        captions.Configure(preferences.Mode,preferences.HoldMs);
        SetupTray();
        UpdateModel();
        LayoutLines();
        VisibleChanged+=delegate{
            if(exiting || Disposing)return;
            if(pendingStart!=null)anim.Interval=Visible?50:350;
            if(!Visible){StopScroll();SetToolbarVisible(false);}
            else TrackToolbar(PointToClient(Cursor.Position),StreamSegments.Now);
            SyncSleep(service.Sleeping);
            service.SetHidden(!Visible);
            RefreshTray();
            if(Visible){
                if(sleeping && !paused){shown="正在唤醒字幕…";LayoutLines();}
                else drawPending=true;
            }
        };
        anim.Tick+=delegate{
            if(restore.WaitOne(0))RestoreOverlay();
            if(pendingStart!=null && !Visible)return;
            // Empty space between glyphs is click-through and sends no MouseMove.
            if(Visible)TrackToolbar(PointToClient(Cursor.Position),StreamSegments.Now);
            SyncSleep(service.Sleeping);
            if(scrollAt>=0)drawPending=true;
            ShowNextCaption(StreamSegments.Now);
            LatencyProbe.Tick();
            if(mode!=service.Recognition){mode=service.Recognition;UpdateModel();}
            int v=paused?0:service.Meter;
            if(toolbarVisible && model.Level!=v){model.Level=v;drawPending=true;}
            if(drawPending)PaintOverlay();
        };
        FormClosing+=delegate{exiting=true;anim.Stop();if(voice!=null)voice.Dispose();service.Stop();};
        FormClosed+=delegate{DisposeTray();if(popup!=null)popup.Dispose();anim.Dispose();help.Dispose();};
    }

    void MakeButton(CaptionButton b,string text,string hint,EventHandler handler)
    {
        b.Visible=b.Enabled=false;
        b.Text=text;b.Font=F(13,true);b.AccessibleName=hint;
        b.Invalidated+=delegate{drawPending=true;};
        b.Click+=handler;help.SetToolTip(b,hint);Controls.Add(b);
    }
    void SetToolbarVisible(bool show)
    {
        hideToolbarAt=0;
        if(toolbarVisible==show)return;
        toolbarVisible=show;
        if(!show)ActiveControl=null;
        foreach(var b in toolbar){
            b.Enabled=show && (b!=bilingual || CanTranslate);
            b.Visible=show;
        }
        drawPending=true;
    }
    void TrackToolbar(Point point,long now)
    {
        // The transparent strip belongs to the video until the pointer enters
        // the caption body. Once open, include child buttons in the hover area.
        if(ClientRectangle.Contains(point) && (toolbarVisible || point.Y>=ToolbarHeight)){
            SetToolbarVisible(true);
            return;
        }
        if(!toolbarVisible)return;
        if(dragging || Capture || toolbar.Any(b=>b.Capture) ||
            (popup!=null && popup.Visible) || shortcuts.Visible){
            hideToolbarAt=0;
            return;
        }
        if(hideToolbarAt==0)hideToolbarAt=now+120;
        else if(now>=hideToolbarAt)SetToolbarVisible(false);
    }
    void RememberBounds(){
        if(WindowState==FormWindowState.Normal && Width>0 && Height>0)
            OverlayBounds.Remember(preferences,Bounds);
    }
    void Save()
    {
        RememberBounds();
        if(!savePreferences(preferences))
            help.Show("未能保存设置，本次选择仍然有效。",model,0,-U(24),3200);
    }
    void TogglePin()
    {
        TopMost=preferences.AlwaysOnTop=!preferences.AlwaysOnTop;
        LayoutLines();
        Save();
    }
    void SyncToggle(CaptionButton button,bool active,string action)
    {
        button.Active=active;
        if(button.AccessibleName==action)return;
        button.AccessibleName=action;
        help.SetToolTip(button,action);
    }
    void UpdateModel()
    {
        model.Text=choice==null?"模型":choice.Name;
        model.Active=!paused && !sleeping && choice!=null;
        model.AccessibleName="选择翻译模型 · "+model.Text;
        help.SetToolTip(model,"下载、导入或切换本地模型 · "+model.Text+"\n"+(mode??"正在连接本地听写"));
        model.Invalidate();
    }
    void ShowModels()
    {
        if(popup!=null)popup.Dispose();
        help.Hide(model);
        var installed=TranslationModel.Installed(TranslationModel.Folder,preferences.ModelPath,
            choice==null ? null : choice.PathName);
        popup=BuildModelMenu(installed);
        popup.Show(model,new Point(0,-U(4)),ToolStripDropDownDirection.AboveRight);
    }
    ContextMenuStrip BuildModelMenu(IList<TranslationModel> installed)
    {
        var menu=new ContextMenuStrip();
        StyleMenu(menu);
        menu.Items.Add(new ToolStripMenuItem(mode??"正在连接本地听写"){Enabled=false});
        menu.Items.Add("下载或导入模型",null,delegate{SetupModels();});
        menu.Items.Add("选择 R2T2 听写目录",null,delegate{PickAsr();});
        var automatic=new ToolStripMenuItem("自动查找听写模型"){Checked=String.IsNullOrEmpty(preferences.AsrPath)};
        automatic.Click+=delegate{SetAsr("");};
        menu.Items.Add(automatic);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("本地翻译模型"){Enabled=false});
        foreach(var item in installed)
        {
            var entry=item;
            bool duplicate=installed.Count(m=>m.Name==item.Name)>1;
            string text=duplicate ? Path.GetFileName(item.PathName) : item.Name;
            var row=new ToolStripMenuItem(text){Checked=item.SameAs(choice),ToolTipText=item.PathName};
            row.Click+=delegate{Choose(entry);};
            menu.Items.Add(row);
        }
        if(installed.Count==0)menu.Items.Add(new ToolStripMenuItem("尚未下载可用的 Qwen 模型"){Enabled=false});
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("选择本地 GGUF 文件",null,delegate{
            using(var dialog=new OpenFileDialog{Title="选择本地 Qwen 翻译模型",Filter="Qwen 模型 (*.gguf)|*.gguf",
                InitialDirectory=Directory.Exists(ModelSources.TranslationFolder)?ModelSources.TranslationFolder:AppDomain.CurrentDomain.BaseDirectory,RestoreDirectory=true,CheckFileExists=true})
            {
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                var file=TranslationModel.FromFile(dialog.FileName);
                if(file==null){
                    MessageBox.Show(this,"请选用完整的 Qwen3.5、Qwen3 或 Qwen2.5 Instruct 文本模型，文件名需以型号开头。","无法使用此文件",MessageBoxButtons.OK,MessageBoxIcon.Information);
                    return;
                }
                Choose(file);
            }
        });
        menu.Items.Add("重新扫描模型",null,delegate{Rescan();BeginInvoke((Action)ShowModels);});
        return menu;
    }
    void Choose(TranslationModel entry)
    {
        if(entry.SameAs(choice) && choice.IsCurrent)return;
        captions.Reset();pendingPaint=null;
        choice=entry;
        UpdateModel();
        shown=paused?PauseStatus():"正在切换到 "+entry.Name+"…";original="";speaking=false;
        LayoutLines();
        if(preferences.Target=="original" || preferences.Target==preferences.Source){
            preferences.ModelPath=entry.PathName;Save();
        }
        service.Select(entry);
    }
    void Selected(TranslationModel loaded,string error)
    {
        OnUI(delegate{
            if(error==null && (loaded==null || !loaded.SameAs(choice)))return;
            choice=loaded;UpdateModel();LayoutLines();
            if(error!=null){help.Show(error,model,0,-U(28),4400);}
            else {preferences.SpeechOnlySetup=false;preferences.ModelPath=loaded.PathName;Save();}
            if(paused){shown=PauseStatus();LayoutLines();}
        });
    }
    string PauseStatus()
    {
        return CanTranslate && !String.Equals(preferences.ModelPath,choice.PathName,StringComparison.OrdinalIgnoreCase)
            ?"字幕已暂停，开始听写后加载模型并保存选择":"字幕已暂停";
    }
    void SyncSleep(bool next)
    {
        if(sleeping==next)return;
        sleeping=next;
        if(sleeping){
            captions.Reset();pendingPaint=null;
            shown=paused?PauseStatus():"";original="";speaking=false;
            LayoutLines();
        }
        UpdateModel();
        RefreshTray();
    }
    void SetPaused(bool value)
    {
        if(paused==value)return;
        captions.Reset();pendingPaint=null;
        paused=value;
        RefreshTray();
        service.SetPaused(paused);
        pause.Active=paused;pause.AccessibleName=paused?"继续":"暂停";
        help.SetToolTip(pause,paused?"继续听取 Chrome 声音":"暂停听取 Chrome 声音");
        UpdateModel();
        shown=paused?PauseStatus():sleeping?"正在唤醒字幕…":"";original="";speaking=false;
        LayoutLines();Invalidate(true);
        if(!paused)StartWhenReady();
    }
    void OnUI(Action action)
    {
        if(exiting)return;
        try {BeginInvoke((Action)delegate{if(!exiting)action();});}
        catch(InvalidOperationException){}
    }
    void Present(string zh,string raw,SpeechStep stamp)
    {
        OnUI(delegate{
            if(paused || !service.Current(stamp.Epoch))return;
            captions.Offer(zh,raw,stamp);
            ShowNextCaption(StreamSegments.Now);
        });
    }
    void ShowNextCaption(long now)
    {
        var frame=captions.Take(now,CaptionCost,CaptionSpace+RowGap);
        if(frame==null){
            if(!preferences.KeepLast && captions.Expire(now)){
                pendingPaint=null;shown=original="";speaking=false;LayoutLines();
            }
            return;
        }
        shown=frame.Zh;original=frame.En;speaking=true;
        pendingPaint=frame.Step;
        LayoutLines(frame.Scroll);
    }
    void Publish(string zh,string raw,bool ok)
    {
        OnUI(delegate{
            if(paused || service.Sleeping)return;
            captions.Reset();pendingPaint=null;
            shown=zh;original=raw;speaking=ok;
            LayoutLines();
        });
    }
    bool CanTranslate {get{return choice!=null && preferences.Target!="original" && preferences.Target!=preferences.Source;}}
    bool Bilingual {get{return preferences.Bilingual && CanTranslate;}}
    void LayoutToolbar()
    {
        int size=U(32),gap=U(8),split=U(20);
        int y=(ToolbarHeight-size)/2,edge=U(10);
        model.Bounds=new Rectangle(edge,y,U(134),size);
        settings.Bounds=new Rectangle(model.Right+split,y,size,size);
        quit.Bounds=new Rectangle(ClientSize.Width-edge-size,y,size,size);
        pause.Bounds=new Rectangle(quit.Left-gap-size,y,size,size);
        bilingual.Bounds=new Rectangle(pause.Left-split-size,y,size,size);
        pin.Bounds=new Rectangle(bilingual.Left-gap-size,y,size,size);
        pinItem.Checked=preferences.AlwaysOnTop;
        SyncToggle(pin,preferences.AlwaysOnTop,preferences.AlwaysOnTop?"取消置顶":"置顶字幕");
        bilingual.Enabled=toolbarVisible && CanTranslate;
        SyncToggle(bilingual,Bilingual,!CanTranslate?"仅原文，双语不可用":Bilingual?"关闭双语显示":"开启双语显示");
    }
    void LayoutLines(bool scroll=false)
    {
        if(sourceFont==null)return;
        var min=MinimumOverlay();
        if(Height<min.Height || Width<min.Width){
            var r=Bounds;
            if(Height<min.Height){r.Y=Bottom-min.Height;r.Height=min.Height;}
            Bounds=OverlayBounds.Fit(r,Screen.FromRectangle(Bounds).WorkingArea,min);
        }
        LayoutToolbar();
        AccessibleName=shown+(Bilingual?" "+original:"");
        StopScroll();
        if(scroll && Visible && anim.Enabled && SystemInformation.IsMenuAnimationEnabled){
            scrollAt=StreamSegments.Now;
            anim.Interval=16;
        }
        PaintOverlay();
    }
}
