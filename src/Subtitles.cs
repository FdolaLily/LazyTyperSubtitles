using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

sealed partial class Subtitles : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    [STAThread] static void Main()
    {
        bool first;
        using(var singleton = new Mutex(true,@"Local\LTQwenChromeSubtitles_v1",out first))
        {
            if(!first){
                try{using(var signal=EventWaitHandle.OpenExisting(RestoreId))signal.Set();}
                catch(WaitHandleCannotBeOpenedException){}
                return;
            }
            SetProcessDPIAware();
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            LatencyProbe.Begin();
            try{Application.Run(new Subtitles());}finally{LatencyProbe.End();}
        }
    }
    readonly CaptionService service;
    Preferences preferences=Preferences.Load();
    readonly Color muted=Color.FromArgb(181,193,208);
    readonly CaptionButton model=new CaptionButton(CaptionButton.Part.Model);
    readonly CaptionButton pause=new CaptionButton(CaptionButton.Part.Pause);
    readonly CaptionButton bilingual=new CaptionButton(CaptionButton.Part.Languages);
    readonly CaptionButton settings=new CaptionButton(CaptionButton.Part.Settings);
    readonly CaptionButton quit=new CaptionButton(CaptionButton.Part.Close);
    readonly ToolTip help=new ToolTip(){InitialDelay=500,ReshowDelay=150,AutoPopDelay=5000};
    readonly System.Windows.Forms.Timer anim=new System.Windows.Forms.Timer(){Interval=50};
    TranslationModel choice;
    readonly CaptionQueue captions=new CaptionQueue();
    SpeechStep pendingPaint;
    string mode;
    ContextMenuStrip popup;
    bool paused,exiting,speaking;
    string shown="正在准备离线字幕…",original="";
    float scale;
    int U(int px){return (int)Math.Round(scale*px);}
    Font F(float px, bool bold){return new Font("Microsoft YaHei UI",px*scale,bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
    protected override bool ShowWithoutActivation{get{return true;}}

    public Subtitles()
    {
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
        MakeButton(model,"模型","选择翻译模型",delegate{ShowModels();});
        MakeButton(bilingual,"双语","切换双语",delegate{
            preferences.Bilingual=!preferences.Bilingual; LayoutLines(); Save();
        });
        MakeButton(settings,"","字幕设置",delegate{EditSettings();});
        MakeButton(pause,"","暂停",delegate{Toggle();});
        MakeButton(quit,"","关闭字幕",delegate{Close();});
        model.Font=F(12,true);
        service=new CaptionService(choice,Publish,Selected);
        service.Present=Present;
        service.Configure(preferences);
        captions.Configure(preferences.Mode,preferences.HoldMs);
        SetupTray();
        UpdateModel();
        LayoutLines();
        Shown+=delegate{
            int round=2;DwmSetWindowAttribute(Handle,33,ref round,4);
            PaintOverlay();service.Start();anim.Start();
            BeginInvoke((Action)FirstRun);
        };
        VisibleChanged+=delegate{
            if(Visible)drawPending=true;
        };
        anim.Tick+=delegate{
            if(restore.WaitOne(0))RestoreOverlay();
            ShowNextCaption();
            LatencyProbe.Tick();
            if(mode!=service.Recognition){mode=service.Recognition;UpdateModel();}
            int v=paused?0:service.Meter;
            if(model.Level!=v){model.Level=v;drawPending=true;}
            if(drawPending)PaintOverlay();
        };
        FormClosing+=delegate{RememberBounds();preferences.Save();exiting=true;anim.Stop();service.Stop();};
        FormClosed+=delegate{DisposeTray();if(popup!=null)popup.Dispose();anim.Dispose();help.Dispose();};
    }

    void MakeButton(CaptionButton b,string text,string hint,EventHandler handler)
    {
        b.Text=text;b.Font=F(13,true);b.AccessibleName=hint;
        b.Invalidated+=delegate{drawPending=true;};
        b.Click+=handler;help.SetToolTip(b,hint);Controls.Add(b);
    }
    void RememberBounds(){
        if(WindowState==FormWindowState.Normal && Width>0 && Height>0)
            OverlayBounds.Remember(preferences,Bounds);
    }
    void Save()
    {
        RememberBounds();
        if(!preferences.Save())
            help.Show("未能保存设置，本次选择仍然有效。",model,0,-U(24),3200);
    }
    void UpdateModel()
    {
        model.Text=choice==null?"模型":choice.Name;
        model.Active=!paused && choice!=null;
        model.AccessibleName="选择翻译模型 · "+model.Text;
        help.SetToolTip(model,"下载、导入或切换本地模型 · "+model.Text+"\n"+(mode??"正在连接本地听写"));
        model.Invalidate();
    }
    void ShowModels()
    {
        if(popup!=null)popup.Dispose();
        help.Hide(model);
        var menu=popup=new ContextMenuStrip {
            Font=F(13,false), ShowImageMargin=false, ShowCheckMargin=true,
            BackColor=Color.FromArgb(26,31,39), ForeColor=Color.White, Renderer=new ModelMenuRenderer()
        };
        menu.Items.Add(new ToolStripMenuItem(mode??"正在连接本地听写"){Enabled=false});
        menu.Items.Add("下载或导入模型…",null,delegate{SetupModels();});
        menu.Items.Add("选择 R2T2 听写目录…",null,delegate{PickAsr();});
        var automatic=new ToolStripMenuItem("自动查找听写模型"){Checked=String.IsNullOrEmpty(preferences.AsrPath)};
        automatic.Click+=delegate{SetAsr("");};
        menu.Items.Add(automatic);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(new ToolStripMenuItem("本地翻译模型"){Enabled=false});
        var installed=TranslationModel.Installed(TranslationModel.Folder,preferences.ModelPath,
            choice==null ? null : choice.PathName);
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
        menu.Items.Add("选择本地 GGUF 文件…",null,delegate{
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
        foreach(ToolStripItem row in menu.Items)
            if(row is ToolStripMenuItem)row.Padding=new Padding(U(5),U(6),U(12),U(6));
        menu.Show(model,new Point(0,-U(4)),ToolStripDropDownDirection.AboveRight);
    }
    void Choose(TranslationModel entry)
    {
        if(entry.SameAs(choice) && choice.IsCurrent)return;
        captions.Reset();
        choice=entry;
        UpdateModel();
        shown="正在切换到 "+entry.Name+"…";original="";speaking=false;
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
            if(paused){shown="字幕已暂停";LayoutLines();}
        });
    }
    void Toggle()
    {
        captions.Reset();
        paused=!paused;
        RefreshTray();
        service.SetPaused(paused);
        pause.Active=paused;pause.AccessibleName=paused?"继续":"暂停";
        help.SetToolTip(pause,paused?"继续听取 Chrome 声音":"暂停听取 Chrome 声音");
        UpdateModel();
        shown=paused?"字幕已暂停":"";original="";speaking=false;
        LayoutLines();Invalidate(true);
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
            ShowNextCaption();
        });
    }
    void ShowNextCaption()
    {
        var frame=captions.Take(StreamSegments.Now);
        if(frame==null){
            if(!preferences.KeepLast && captions.Expire(StreamSegments.Now)){
                pendingPaint=null;shown=original="";speaking=false;LayoutLines();
            }
            return;
        }
        shown=frame.Zh;original=frame.En;speaking=true;
        pendingPaint=frame.Step;
        LayoutLines();
    }
    void Publish(string zh,string raw,bool ok)
    {
        OnUI(delegate{
            if(paused)return;
            captions.Reset();
            shown=zh;original=raw;speaking=ok;
            LayoutLines();
        });
    }
    bool CanTranslate {get{return choice!=null && preferences.Target!="original" && preferences.Target!=preferences.Source;}}
    bool Bilingual {get{return preferences.Bilingual && CanTranslate;}}
    void LayoutLines()
    {
        if(sourceFont==null)return;
        var min=MinimumOverlay();
        if(Height<min.Height || Width<min.Width){
            var r=Bounds;
            if(Height<min.Height){r.Y=Bottom-min.Height;r.Height=min.Height;}
            Bounds=OverlayBounds.Fit(r,Screen.FromRectangle(Bounds).WorkingArea,min);
        }
        int bar=U(32), y=(ClientSize.Height-bar)/2;
        model.Bounds=new Rectangle(U(9),y,U(134),bar);
        quit.Bounds=new Rectangle(ClientSize.Width-U(9)-bar,y,bar,bar);
        pause.Bounds=new Rectangle(quit.Left-U(4)-bar,y,bar,bar);
        bilingual.Bounds=new Rectangle(pause.Left-U(2)-U(44),y,U(44),bar);
        bilingual.Visible=CanTranslate;
        settings.Bounds=new Rectangle((CanTranslate?bilingual.Left:pause.Left)-U(2)-bar,y,bar,bar);
        bilingual.Active=Bilingual;
        AccessibleName=shown+(Bilingual?" "+original:"");
        PaintOverlay();
    }
}
