using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Exercise the real controls off screen, with audio startup and settings
// writes disconnected. The dialog tests save only to a temporary directory.
sealed partial class Subtitles
{
    internal static void CheckSettingsWindow(TranslationModel model)
    {
        int saves=0;
        var offscreen=new Point(-15000,-15000);
        var work=new Rectangle(-1920,0,1920,1080);
        using(var app=new Subtitles(new Preferences(),p=>{saves++;return true;})){
            app.choice=model;
            app.Location=offscreen;
            app.shown="";
            app.Show();
            Func<CaptionSettings> open=delegate{
                var d=new CaptionSettings(app.preferences,model,"r2t2-q8",true,work,1);
                var overlay=new Rectangle(-1400,710,1000,230);
                d.AvoidOverlay(overlay,work);
                if(!work.Contains(d.Bounds) || d.Bounds.IntersectsWith(overlay))
                    throw new InvalidOperationException("Settings cover the overlay despite available room");
                d.Location=offscreen;d.Opacity=0;
                app.ShowSettings(d,null);
                if(!app.Enabled || d.Modal || !d.Visible || d.Owner!=app || app.settingsWindow!=d)
                    throw new InvalidOperationException("Settings must leave the overlay interactive");
                return d;
            };
            var dialog=open();
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="强力").PerformClick();
            app.EditSettings();
            app.voiceItem.PerformClick();
            if(app.settingsWindow!=dialog || app.OwnedForms.Length!=1 || dialog.Result.Filter!="strong" ||
                !dialog.Controls.OfType<CheckBox>().Single(c=>c.Text=="启用语音输入").Visible)
                throw new InvalidOperationException("Repeated open must reuse the same draft");

            app.SetToolbarVisible(true);
            app.pin.PerformClick();
            app.bilingual.PerformClick();
            app.modeItem.DropDownItems[0].PerformClick();
            app.SourceMenu("r2t2-q8",app.ApplySettings);
            app.sourceItem.DropDownItems.OfType<ToolStripMenuItem>().Single(i=>i.Text=="日语").PerformClick();
            app.SetToolbarVisible(false);
            app.PaintOverlay();
            int previous=saves;
            // Move the empty transparent test overlay without moving the system pointer.
            var mouse=new MouseEventArgs(MouseButtons.Left,1,app.Width/2,app.Height/2,0);
            app.OnMouseDown(mouse);
            app.mouseOrigin=Point.Subtract(app.mouseOrigin,new Size(20,10));
            app.OnMouseMove(new MouseEventArgs(MouseButtons.Left,1,-1,-1,0));
            app.OnMouseUp(mouse);
            var moved=app.Bounds;
            if(app.dragging || app.Location==offscreen || saves!=previous+1 ||
                app.preferences.WindowLeft!=app.Left || app.preferences.Filter=="strong")
                throw new InvalidOperationException("Dragging with settings open must save only the movement");
            dialog.AcceptButton.PerformClick();
            if(!dialog.IsDisposed || app.settingsWindow!=null || saves!=previous+2 ||
               app.TopMost || app.preferences.Bilingual || app.preferences.Mode!="stream" ||
               app.preferences.Source!="ja" || app.preferences.Filter!="strong" || app.Bounds!=moved ||
               app.preferences.WindowTop!=moved.Top || app.preferences.WindowLeft!=moved.Left)
                throw new InvalidOperationException("Save must keep the new position, toolbar and tray choices");
            app.Location=offscreen;
            previous=saves;
            dialog=open();
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="轻度").PerformClick();
            dialog.CancelButton.PerformClick();
            if(!dialog.IsDisposed || app.settingsWindow!=null || saves!=previous || app.preferences.Filter!="strong")
                throw new InvalidOperationException("Cancel must discard the settings draft");
            app.Hide();
            app.WaitInTray();
            dialog=open();
            if(app.Visible || !app.paused)throw new InvalidOperationException("Settings woke the login tray");
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="轻度").PerformClick();
            dialog.Close();
            if(app.settingsWindow!=null || saves!=previous || app.preferences.Filter!="strong")
                throw new InvalidOperationException("Close saved the draft");
            dialog=open();
            dialog.Controls.OfType<Button>().Single(b=>b.Text=="轻度").PerformClick();
            app.shortcuts.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="退出字幕").PerformClick();
            if(!dialog.IsDisposed || !app.IsDisposed || saves!=previous || app.preferences.Filter!="strong")
                throw new InvalidOperationException("Owner exit failed to discard the settings draft");
        }
        Console.WriteLine("OK  Modeless settings, drag, live toolbar and tray, save, cancel and owner exit");
    }

    internal static void CheckLoginTray()
    {
        foreach(bool sleep in new[]{false,true})
        foreach(bool play in new[]{false,true})
        using(var app=new Subtitles(new Preferences{AutoSleep=sleep,VoiceEnabled=true,VoiceKeepReady=true},p=>true)){
            int starts=0,shown=0;
            app.Location=new Point(-15000,-15000);
            app.pendingStart=delegate{starts++;};
            app.Shown+=delegate{shown++;app.StartWhenReady();};
            app.WaitInTray();
            Application.DoEvents();
            if(starts!=0 || shown!=0 || app.Visible || !app.tray.Visible || !app.paused ||
                !app.anim.Enabled || !app.playItem.Enabled || app.pauseItem.Enabled)
                throw new InvalidOperationException("Login must remain hidden and idle regardless of auto sleep");
            if(play){
                // Keep voice preferences enabled without registering real hotkeys.
                // Saving a change that normally restarts subtitles must not start capture.
                var settings=new CaptionSettings(app.preferences,null,"r2t2-q8",true,
                    new Rectangle(0,0,1920,1080),1){Location=app.Location,Opacity=0};
                app.ShowSettings(settings,null);
                settings.Controls.OfType<Button>().Single(b=>b.Text=="强力").PerformClick();
                settings.AcceptButton.PerformClick();
                Application.DoEvents();
                if(starts!=0 || shown!=0 || app.Visible || !app.paused || app.settingsWindow!=null ||
                    app.preferences.Filter!="strong" || !app.preferences.VoiceEnabled || !app.preferences.VoiceKeepReady)
                    throw new InvalidOperationException("Saving settings at login must preserve voice and leave captions idle");
                app.RestoreOverlay();
                Application.DoEvents();
                if(starts!=0 || !app.paused || app.anim.Interval!=50)
                    throw new InvalidOperationException("Restored overlay should respond to hover without starting recognition");
                app.Hide();
                app.playItem.PerformClick();
                app.pauseItem.PerformClick();
                app.playItem.PerformClick();
                Application.DoEvents();
                if(starts!=1 || app.paused || !app.Visible || app.anim.Interval!=50)
                    throw new InvalidOperationException("Start must start one worker and restore the overlay");
            }
            app.shortcuts.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="退出字幕").PerformClick();
            if(!app.IsDisposed || (!play && starts!=0))
                throw new InvalidOperationException("Failed to exit from login tray");
        }
        Console.WriteLine("OK  Silent login with auto sleep on/off, captions idle after save and restore, start once, exit before first show");
    }
    internal static void CheckTray(TranslationModel model)
    {
        foreach(bool closeToTray in new[]{false,true})using(var overlay=new Subtitles(new Preferences{CloseToTray=closeToTray,ShareAsr=false})){
            try{
                overlay.Location=new Point(-15000,-15000);
                overlay.Show();
                if(overlay.ShowInTaskbar || !overlay.tray.Visible || overlay.tray.Icon==null ||
                   overlay.TopMost!=overlay.preferences.AlwaysOnTop ||
                   overlay.tray.ContextMenuStrip!=overlay.shortcuts || overlay.modeItem.DropDownItems.Count!=3)
                    throw new InvalidOperationException("Tray or startup flag mismatch");
                if(overlay.ControlsMissing())throw new InvalidOperationException("Missing menu action.");
                overlay.CheckSourceMenu();
                if(overlay.playItem.Enabled || !overlay.pauseItem.Enabled)
                    throw new InvalidOperationException("Unexpected initial start or pause command");
                overlay.pauseItem.PerformClick();
                if(!overlay.paused || !overlay.pause.Active || !overlay.playItem.Enabled || overlay.pauseItem.Enabled)
                    throw new InvalidOperationException("Tray pause did not update the overlay");
                overlay.Choose(model);
                if(!overlay.shown.Contains("开始听写") || overlay.preferences.ModelPath!=null)
                    throw new InvalidOperationException("Paused model switch should wait for start and validation");
                overlay.playItem.PerformClick();
                if(overlay.paused || overlay.pause.Active || overlay.playItem.Enabled || !overlay.pauseItem.Enabled)
                    throw new InvalidOperationException("Tray start did not resume the overlay");
                overlay.SetToolbarVisible(true);
                overlay.quit.PerformClick();
                if(closeToTray){
                    if(overlay.IsDisposed || overlay.Visible || overlay.toolbarVisible || !overlay.playItem.Enabled || !overlay.tray.Visible)
                        throw new InvalidOperationException("Close to tray did not keep start available");
                    overlay.shown="旧字幕";overlay.pendingPaint=new SpeechStep();
                    overlay.SyncSleep(true);
                    if(overlay.shown!="" || overlay.pendingPaint!=null || !overlay.tray.Text.Contains("已休眠") ||
                        !overlay.playItem.Enabled || overlay.pauseItem.Enabled)
                        throw new InvalidOperationException("Sleeping did not clear pending captions or update tray");
                    overlay.playItem.PerformClick();
                    if(!overlay.Visible || overlay.paused)throw new InvalidOperationException("Start did not restore the overlay");
                    overlay.SetToolbarVisible(true);
                    overlay.pause.PerformClick();
                    overlay.quit.PerformClick();
                    overlay.showItem.PerformClick();
                    if(!overlay.Visible || !overlay.paused)throw new InvalidOperationException("Showing resumed a manual pause");
                    overlay.SetToolbarVisible(true);
                    overlay.quit.PerformClick();
                    overlay.shortcuts.Items.OfType<ToolStripMenuItem>().Single(i=>i.Text=="退出字幕").PerformClick();
                }
                if(!overlay.IsDisposed)throw new InvalidOperationException("Exit did not close the overlay");
                Console.WriteLine("OK  Tray controls, explicit exit and close to tray = "+closeToTray);
            }finally{
                if(!overlay.IsDisposed){overlay.DisposeTray();overlay.help.Dispose();overlay.anim.Dispose();}
            }
        }
    }
    void CheckSourceMenu()
    {
        SourceMenu("r2t2-q8",ConfigureSettings);
        var rows=sourceItem.DropDownItems.OfType<ToolStripMenuItem>();
        string target=preferences.Target;
        if(!rows.Single(i=>i.Text=="自动识别").Checked || rows.Any(i=>i.Text=="粤语"))
            throw new InvalidOperationException("Unexpected default source menu");
        rows.Single(i=>i.Text=="日语").PerformClick();
        if(preferences.Source!="ja" || preferences.Target!=target)
            throw new InvalidOperationException("Manual source command changed the target");
        shown="旧译文";original="旧原文";speaking=true;pendingPaint=new SpeechStep();
        captions.Offer(shown,original,new SpeechStep{Final=true});
        var p=preferences.Copy();p.ShareAsr=true;
        ConfigureSettings(p);
        if(shown!="" || original!="" || speaking || pendingPaint!=null || captions.Take(StreamSegments.Now)!=null)
            throw new InvalidOperationException("Stale caption after switching ASR provider");
        SourceMenu("r2t2-q8",ConfigureSettings);
        rows=sourceItem.DropDownItems.OfType<ToolStripMenuItem>();
        if(!rows.Single(i=>i.Text=="日语").Checked || rows.Any(i=>i.Text=="粤语"))
            throw new InvalidOperationException("Sharing should retain the local source language list");
        rows.Single(i=>i.Text=="自动识别").PerformClick();
        if(preferences.Source!="auto" || preferences.Target!=target || !preferences.ShareAsr)
            throw new InvalidOperationException("Automatic source command changed the target or ASR provider");
        Console.WriteLine("OK  Source menu preserves the target and clears stale captions");
    }
    bool ControlsMissing()
    {
        return !shortcuts.Items.Contains(showItem) || !shortcuts.Items.Contains(playItem) ||
            !shortcuts.Items.Contains(pauseItem) || playItem.Text!="开始听写" || pauseItem.Text!="暂停听写" ||
            !shortcuts.Items.Contains(sourceItem) || sourceItem.Text!="原声语言" ||
            !shortcuts.Items.Contains(pinItem) || !Controls.Contains(settings) ||
            !shortcuts.Items.OfType<ToolStripMenuItem>().Any(i=>i.Text=="词库管理");
    }
}
internal static class DialogSmoke
{
    static void Expect(bool ready,string label)
    {
        if(!ready)throw new InvalidOperationException(label);
        Console.WriteLine("OK  "+label);
    }
    static T Find<T>(Control root,string name) where T:Control
    {
        return root.Controls.OfType<T>().Single(c=>c.Text==name || c.AccessibleName==name);
    }
    static CaptionSettings Open(Preferences p,TranslationModel model,bool canShare=false,bool? login=false,bool voice=false)
    {
        var dialog=new CaptionSettings(p,model,"r2t2-q8",true,new Rectangle(0,0,1920,1080),1.1f,canShare,login);
        dialog.Location=new Point(-15000,-15000);
        dialog.Opacity=0;
        if(voice)dialog.ShowVoicePage();
        dialog.Show();
        return dialog;
    }
    static void SavePreview(CaptionSettings dialog,string path)
    {
        using(var img=new Bitmap(dialog.Width,dialog.Height)){
            dialog.DrawToBitmap(img,new Rectangle(Point.Empty,dialog.Size));
            // WM_PRINT draws a legacy non-client frame even on Windows 11.
            // Only export the application's own client area.
            Point offset=dialog.PointToScreen(Point.Empty);
            offset.Offset(-dialog.Left,-dialog.Top);
            using(var content=img.Clone(new Rectangle(offset,dialog.ClientSize),img.PixelFormat))
                content.Save(path,System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    static void CheckArrowSurface(Control field)
    {
        using(var img=new Bitmap(field.Width,field.Height)){
            field.DrawToBitmap(img,field.ClientRectangle);
            // The arrow region has no text. Catch the white system button
            // and light outlines in both the disabled and enabled states.
            for(int y=0;y<img.Height;y++)
                for(int x=img.Width-14;x<img.Width;x++){
                    var c=img.GetPixel(x,y);
                    if(c.R>215 && c.G>215 && c.B>215)
                        throw new InvalidOperationException("Unexpected white surface on "+field.AccessibleName);
                }
        }
    }
    static Bitmap Sample(Control preview)
    {
        var image=new Bitmap(preview.Width,preview.Height);
        preview.DrawToBitmap(image,preview.ClientRectangle);
        return image;
    }
    static bool HasColor(Bitmap sample,Color wanted)
    {
        for(int y=0;y<sample.Height;y++)
            for(int x=0;x<sample.Width;x++){
                Color here=sample.GetPixel(x,y);
                if(Math.Abs(here.R-wanted.R)+Math.Abs(here.G-wanted.G)+Math.Abs(here.B-wanted.B)<24)
                    return true;
            }
        return false;
    }
    static void CheckAppearance(CaptionSettings dialog,string[] args)
    {
        var main=Find<Button>(dialog,"字幕");
        var settings=Find<Button>(dialog,"外观");
        var original=Find<NumericUpDown>(dialog,"原文字号");
        var translated=Find<NumericUpDown>(dialog,"译文字号");
        var sourceColor=Find<Button>(dialog,"原文颜色");
        var translationColor=Find<Button>(dialog,"译文颜色");
        var percent=Find<NumericUpDown>(dialog,"背景透明度百分比");
        var autoHide=Find<CheckBox>(dialog,"鼠标移出时隐藏背景");
        var preview=Find<Control>(dialog,"双语效果预览");
        var reset=Find<Button>(dialog,"恢复默认外观");
        Expect(!preview.Visible && !reset.Visible && !translated.Visible,"Starts on the subtitles page");
        settings.PerformClick();
        Expect(preview.Visible && reset.Visible && !Find<ComboBox>(dialog,"原声语言").Visible &&
            Find<Button>(dialog,"保存").Visible && Find<Button>(dialog,"取消").Visible,"Appearance page and shared footer");
        Expect(original.Minimum==10 && original.Maximum==64 && translated.Minimum==10 &&
            translated.Maximum==64 && percent.Minimum==0 && percent.Maximum==100,"Appearance ranges");
        Expect(original.Value==15 && translated.Value==25 && sourceColor.Text=="#B5C1D0" &&
            translationColor.Text=="#FFFFFF" && percent.Value==4 && autoHide.Checked &&
            autoHide.Visible && autoHide.Top>=percent.Bottom && autoHide.Bottom<reset.Top,"Appearance defaults");
        CheckArrowSurface(original);CheckArrowSurface(translated);CheckArrowSurface(percent);
        if(args.Length>=3)SavePreview(dialog,args[2]);
        // Exercise the same color-change events as OK in the system picker,
        // without opening a native dialog or sampling anything on the desktop.
        original.Value=20;translated.Value=32;
        sourceColor.Text="#39FF62";translationColor.Text="#FF51EA";
        percent.Value=0;
        using(var hidden=Sample(preview)){
            int uncovered=hidden.GetPixel(3,hidden.Height/2).ToArgb();
            percent.Focus();
            using(var editing=Sample(preview))
                Expect(editing.GetPixel(3,editing.Height/2).ToArgb()!=uncovered,
                    "Adjusting transparency previews the panel even with auto-hide enabled");
            autoHide.Focus();
            using(var idle=Sample(preview))
                Expect(idle.GetPixel(3,idle.Height/2).ToArgb()==uncovered,
                    "Auto-hide preview returns to captions only");
        }
        autoHide.Checked=false;
        Expect(!dialog.Result.AutoHideBackground && percent.Value==0,"Background toggle keeps slider value");
        using(var opaque=Sample(preview)){
            var dark=opaque.GetPixel(3,opaque.Height/2);
            Expect(dark.R==16 && dark.G==19 && dark.B==24,"Zero transparency paints opaque backdrop");
            percent.Value=100;
            using(var clear=Sample(preview)){
                var color=clear.GetPixel(3,clear.Height/2);
                Expect(color.ToArgb()!=dark.ToArgb(),"Full transparency reveals the preview scene");
                Expect(HasColor(clear,ColorTranslator.FromHtml(sourceColor.Text)) &&
                    HasColor(clear,ColorTranslator.FromHtml(translationColor.Text)),"Both text colors remain visible");
            }
        }
        original.Value=64;translated.Value=64;
        using(var large=Sample(preview))
            Expect(HasColor(large,ColorTranslator.FromHtml(sourceColor.Text)) &&
                HasColor(large,ColorTranslator.FromHtml(translationColor.Text)),"Maximum sizes keep both preview lines");
        reset.PerformClick();
        Expect(original.Value==15 && translated.Value==25 && sourceColor.Text=="#B5C1D0" &&
            translationColor.Text=="#FFFFFF" && percent.Value==4 && autoHide.Checked && dialog.Result.Mode=="sentence" &&
            dialog.Result.Filter=="strong","Reset affects appearance only");
        original.Value=18;translated.Value=31;percent.Value=60;
        autoHide.Checked=false;
        sourceColor.Text="#CAEAFE";translationColor.Text="#FFE485";
        main.PerformClick();
        Expect(!preview.Visible && Find<ComboBox>(dialog,"原声语言").Text=="日语" &&
            Find<NumericUpDown>(dialog,"最短停留秒数").Value==2.4M,"Page changes preserve subtitle edits");
        settings.PerformClick();
        Expect(original.Value==18 && translated.Value==31 && percent.Value==60 && !autoHide.Checked,
            "Page changes preserve appearance edits");
    }
    static void CheckSharing(TranslationModel model)
    {
        var prefs=new Preferences{Source="ja",Target="ko",ShareAsr=false};
        using(var d=Open(prefs,model,true)){
            var input=Find<ComboBox>(d,"原声语言");
            var share=Find<CheckBox>(d,"优先共用 LazyTyper 听写模型");
            Expect(!share.Checked && !input.Items.Contains("粤语"),"Local language list before sharing");
            Find<Button>(d,"后台").PerformClick();
            share.Checked=true;
            Find<Button>(d,"字幕").PerformClick();
            Expect(!input.Items.Contains("粤语") && input.Text=="日语" &&
                d.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("共用听写仅显示分段定稿")),
                "Matching ASR shares recognition and retains the language list");
            Find<Button>(d,"流式").PerformClick();
            Expect(d.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("共用听写先显示预览")),
                "Shared preview is available in stream mode");
            Find<Button>(d,"平衡").PerformClick();
            Find<Button>(d,"后台").PerformClick();
            share.Checked=false;
            Find<Button>(d,"字幕").PerformClick();
            Expect(input.Text=="日语" &&
                d.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("按短语更新")),
                "Switching back restores R2T2 capabilities");
            Find<Button>(d,"后台").PerformClick();
            share.Checked=true;
            Find<Button>(d,"取消").PerformClick();
            Expect(!prefs.ShareAsr && prefs.Source=="ja","Cancel keeps ASR provider and source");
        }
        using(var d=Open(prefs,model)){
            Find<Button>(d,"后台").PerformClick();
            Find<CheckBox>(d,"优先共用 LazyTyper 听写模型").Checked=true;
            Find<Button>(d,"字幕").PerformClick();
            Expect(Find<ComboBox>(d,"原声语言").Enabled &&
                d.Controls.OfType<Label>().Any(l=>l.Visible && l.Text.Contains("按短语更新")),
                "Unavailable shared ASR keeps independent streaming");
            Find<Button>(d,"保存").PerformClick();
            Expect(d.Result.ShareAsr && d.Result.Source=="ja" && d.Result.Target=="ko",
                "Missing shared model preserves both language preferences");
            Expect(d.Result.AlwaysOnTop && d.Result.Bilingual,"Sharing keeps enabled overlay options");
        }
    }
    static void CheckVoice(TranslationModel model,string[] args)
    {
        var prefs=new Preferences{Source="ja",Target="ko",ShareAsr=true};
        Preferences saved;
        using(var d=Open(prefs,model)){
            var toggle=Find<CheckBox>(d,"启用语音输入");
            var mic=Find<ComboBox>(d,"麦克风");
            var key=Find<ComboBox>(d,"录音快捷键");
            var replay=Find<ComboBox>(d,"重输上一条");
            var tab=Find<Button>(d,"语音输入");
            Expect(!toggle.Visible && mic.Items.Count==0,"No microphone enumeration on the subtitle page");
            tab.PerformClick();
            Expect(toggle.Visible && !toggle.Checked && mic.Text=="跟随系统默认" &&
                key.Text=="Ctrl + Win" && replay.Text=="Ctrl + Alt + V" &&
                Find<Button>(d,"自动").AccessibleDescription=="已选中","Voice input is opt-in with default shortcuts");
            var engine=d.Controls.OfType<Label>().Single(c=>c.Text.Contains("R2T2-Q8"));
            Expect(tab.Right<=engine.Left && key.Right<=replay.Left && mic.Right<=Find<Button>(d,"刷新").Left &&
                Find<Button>(d,"保存").Bottom<d.ClientSize.Height,"Voice page and header fit without overlap");
            CheckArrowSurface(mic);CheckArrowSurface(key);CheckArrowSurface(replay);
            if(args.Length>=6)SavePreview(d,args[5]);
            toggle.Checked=true;
            Find<CheckBox>(d,"预加载并常驻听写模型（占用显存或内存）").Checked=true;
            key.SelectedItem="F8";replay.SelectedItem="关闭";
            Find<Button>(d,"键盘输入").PerformClick();
            Find<Button>(d,"后台").PerformClick();
            d.ShowVoicePage();
            Expect(toggle.Checked && key.Text=="F8" && replay.Text=="关闭" && !prefs.VoiceEnabled,
                "Voice edits survive page changes without enabling live recording");
            Find<Button>(d,"保存").PerformClick();
            saved=d.Result;
            Expect(d.DialogResult==DialogResult.OK && saved.VoiceEnabled && saved.VoiceKeepReady && saved.VoiceHotkey=="f8" &&
                saved.VoiceReplay=="off" && saved.VoiceMethod=="keyboard" && saved.VoiceDevice=="" &&
                saved.ShareAsr && saved.Source=="ja" && saved.Target=="ko","Save dictation independently of captions");
        }
        string missing="测试设备-"+Guid.NewGuid().ToString("N");
        saved.VoiceDevice=missing;
        using(var d=Open(saved,model,voice:true)){
            var mic=Find<ComboBox>(d,"麦克风");
            Find<Button>(d,"刷新").PerformClick();
            Expect(mic.Visible && mic.Text.Contains(missing) && mic.Text.Contains("不可用") &&
                d.Result.VoiceDevice==missing,"Direct open and refresh preserve a disconnected microphone");
            mic.SelectedIndex=0;
            Find<CheckBox>(d,"启用语音输入").Checked=false;
            Find<ComboBox>(d,"录音快捷键").SelectedIndex=1;
            Find<ComboBox>(d,"重输上一条").SelectedIndex=1;
            Find<Button>(d,"优先粘贴").PerformClick();
            Expect(!d.Result.VoiceEnabled && d.Result.VoiceDevice=="" && d.Result.VoiceHotkey=="ctrl-alt-space" &&
                d.Result.VoiceReplay=="ctrl-shift-f9" && d.Result.VoiceMethod=="paste","Alternate voice controls");
            Find<Button>(d,"取消").PerformClick();
            Expect(d.DialogResult==DialogResult.Cancel && saved.VoiceEnabled && saved.VoiceDevice==missing &&
                saved.VoiceHotkey=="f8" && saved.VoiceReplay=="off" && saved.VoiceMethod=="keyboard",
                "Cancel preserves the saved microphone, shortcuts and output");
        }
    }
    static void MainCore(string[] args)
    {
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"qwen3.5-4b-test.gguf"),cfg=Path.Combine(dir,"prefs.json");
        try{
            File.WriteAllText(path,"GGUF"+new string(' ',1024));
            var model=TranslationModel.FromFile(path);
            Subtitles.CheckLoginTray();
            Subtitles.CheckSettingsWindow(model);
            VoiceOutputSmoke.CheckDialog();
            Subtitles.CheckTray(model);
            CheckSharing(model);
            CheckVoice(model,args);
            using(var d=Open(new Preferences{ShareAsr=true},model,true,true)){
                Find<Button>(d,"后台").PerformClick();
                var login=Find<CheckBox>(d,"开机自启动到托盘");
                Expect(login.Checked && login.Enabled && d.StartAtLogin,"Existing login registration");
                if(args.Length>=5)SavePreview(d,args[4]);
                login.Checked=false;
                Find<Button>(d,"取消").PerformClick();
                Expect(d.DialogResult==DialogResult.Cancel,"Cancel login changes");
            }
            using(var d=Open(new Preferences(),model,false,null)){
                Find<Button>(d,"后台").PerformClick();
                Expect(!Find<CheckBox>(d,"开机自启动到托盘").Enabled,"Unavailable startup entry is read only");
            }
            var prefs=new Preferences{ShareAsr=false,AlwaysOnTop=false,Bilingual=false};
            var safe=CaptionService.ForModels(new Preferences{Source="da",Target="xx"},model,"r2t2-q8");
            Expect(safe.Source=="auto" && safe.Target=="zh","Unavailable language fallback");
            Expect(CaptionService.IsSpeech("ひらがな") && CaptionService.IsSpeech("你好") &&
                CaptionService.IsSpeech("한국어") && CaptionService.IsSpeech("مرحبا"),"Accept Unicode speech");
            using(var d=Open(prefs,model)){
                if(args.Length>=1)SavePreview(d,args[0]);
                Expect(!d.ShowInTaskbar,"Settings stays off the taskbar");
                var save=Find<Button>(d,"保存");
                var cancel=Find<Button>(d,"取消");
                Expect(save.Right<=cancel.Left,"Save is left of Cancel without overlap");
                Expect(d.AcceptButton==save && d.CancelButton==cancel,"Enter saves and Escape cancels");
                var input=Find<ComboBox>(d,"原声语言");
                var output=Find<ComboBox>(d,"字幕语言");
                var keep=Find<CheckBox>(d,"静音时保留末句");
                var automatic=Find<CheckBox>(d,"自动");
                var seconds=Find<NumericUpDown>(d,"最短停留秒数");
                Expect(d.Controls.OfType<CheckBox>().Count(c=>c.Visible)==2 &&
                    keep.Visible && keep.Left==input.Left && Math.Abs(keep.Right-output.Right)<=1 &&
                    keep.Top>=seconds.Bottom && keep.Bottom<save.Top && !String.IsNullOrEmpty(keep.AccessibleDescription),
                    "Only timing and silence controls remain on the subtitle page");
                Expect(automatic.Checked && !seconds.Enabled,"Automatic hold disables manual changes");
                CheckArrowSurface(input);CheckArrowSurface(output);CheckArrowSurface(seconds);
                Expect(input.Text=="自动识别" && output.Text=="简体中文" &&
                    input.AccessibleDescription.Contains("自动识别"),"Default direction");
                Find<Button>(d,"流式").PerformClick();
                Expect(d.Result.Mode=="stream","Switch to stream");
                Find<Button>(d,"整句").PerformClick();
                Find<Button>(d,"强力").PerformClick();
                output.SelectedItem="日语";
                Expect(output.Text=="日语" && input.Text=="自动识别","Select a different subtitle language");
                input.SelectedItem="日语";
                Expect(input.Text=="日语" && output.Text=="日语","Same transcription and subtitle language");
                output.SelectedItem="仅原文";
                Expect(output.Text=="仅原文" && input.Text=="日语","Original only retains the source language");
                output.SelectedItem="韩语";
                Expect(output.Text=="韩语" && input.Text=="日语","Switch back to a translation target");
                automatic.Checked=false;
                Expect(seconds.Enabled,"Custom hold selectable");
                CheckArrowSurface(seconds);
                seconds.Value=2.4M;
                seconds.UpButton();
                Expect(seconds.Value==2.5M,"Increase hold time by one tenth of a second");
                seconds.DownButton();
                Expect(seconds.Value==2.4M,"Decrease hold time by one tenth of a second");
                keep.Checked=false;
                if(args.Length>=2)SavePreview(d,args[1]);
                CheckAppearance(d,args);
                Expect(prefs.SourceFontSize==15 && prefs.TranslationFontSize==25 &&
                    prefs.BackgroundTransparency==4 && prefs.AutoHideBackground,"Appearance changes are private until saved");
                Find<Button>(d,"后台").PerformClick();
                var sleep=Find<CheckBox>(d,"后台自动休眠（60 秒）");
                var hide=Find<CheckBox>(d,"关闭时隐藏到托盘");
                Expect(sleep.Visible && sleep.Checked && hide.Visible && !hide.Checked && !input.Visible &&
                    !Find<Control>(d,"双语效果预览").Visible && !d.Result.CloseToTray,"Background page defaults");
                var visible=d.Controls.OfType<CheckBox>().Where(c=>c.Visible).ToArray();
                Expect(visible.Length==4 && visible.All(c=>c.Left==hide.Left && c.Bottom<save.Top &&
                    !String.IsNullOrEmpty(c.AccessibleDescription)) && save.Bottom<d.ClientSize.Height,
                    "Compact aligned background options with accessible hints");
                Expect(!d.StartAtLogin,"Fresh install does not opt into startup");
                Find<CheckBox>(d,"开机自启动到托盘").Checked=true;
                hide.Checked=true;
                sleep.Checked=false;
                Find<CheckBox>(d,"优先共用 LazyTyper 听写模型").Checked=true;
                Expect(!prefs.CloseToTray && prefs.AutoSleep && !prefs.ShareAsr,"Background edits stay private");
                if(args.Length>=4)SavePreview(d,args[3]);
                save.PerformClick();
                Expect(d.DialogResult==DialogResult.OK && d.StartAtLogin && d.Result.Save(cfg),"Save custom preferences");
            }
            var restored=Preferences.Load(cfg);
            Expect(restored.CloseToTray && !restored.AutoSleep && restored.ShareAsr,"Restore background options");
            Expect(!restored.AlwaysOnTop && !restored.Bilingual,"Saving settings preserves overlay button preferences");
            Expect(restored.Mode=="sentence" && restored.Filter=="strong" && restored.HoldMs==2400 &&
                !restored.KeepLast && restored.Source=="ja" && restored.Target=="ko",
                "Restore all settings");
            Expect(restored.SourceFontSize==18 && restored.TranslationFontSize==31 &&
                restored.SourceColor=="#CAEAFE" && restored.TranslationColor=="#FFE485" &&
                restored.BackgroundTransparency==60 && !restored.AutoHideBackground,"Restore font sizes, colors and background options");
            using(var d=Open(restored,model)){
                Expect(Find<ComboBox>(d,"原声语言").Text=="日语" && Find<ComboBox>(d,"字幕语言").Text=="韩语"
                    && Find<NumericUpDown>(d,"最短停留秒数").Value==2.4M,"Reopen custom language and hold time");
                Find<Button>(d,"平衡").PerformClick();
                Find<Button>(d,"后台").PerformClick();
                Expect(Find<CheckBox>(d,"关闭时隐藏到托盘").Checked &&
                    !Find<CheckBox>(d,"后台自动休眠（60 秒）").Checked,"Reopen background options");
                Find<CheckBox>(d,"关闭时隐藏到托盘").Checked=false;
                Find<CheckBox>(d,"后台自动休眠（60 秒）").Checked=true;
                Find<Button>(d,"外观").PerformClick();
                Expect(Find<NumericUpDown>(d,"原文字号").Value==18 &&
                    Find<NumericUpDown>(d,"译文字号").Value==31 &&
                    Find<NumericUpDown>(d,"背景透明度百分比").Value==60 &&
                    !Find<CheckBox>(d,"鼠标移出时隐藏背景").Checked &&
                    Find<Button>(d,"原文颜色").Text=="#CAEAFE" && Find<Button>(d,"译文颜色").Text=="#FFE485",
                    "Reopen customized appearance");
                Find<Button>(d,"恢复默认外观").PerformClick();
                Find<Button>(d,"取消").PerformClick();
                Expect(restored.Mode=="sentence" && d.DialogResult==DialogResult.Cancel &&
                    restored.SourceFontSize==18 && restored.TranslationColor=="#FFE485" &&
                    restored.BackgroundTransparency==60 && !restored.AutoHideBackground && restored.CloseToTray && !restored.AutoSleep,
                    "Cancel keeps original preferences");
            }
        }finally{File.Delete(path);File.Delete(cfg);Directory.Delete(dir);}
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{MainCore(args);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
