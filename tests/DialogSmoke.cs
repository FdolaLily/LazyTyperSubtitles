using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Check startup wiring without showing another subtitle window or starting
// audio capture. The dialog tests below save only to a temporary directory.
sealed partial class Subtitles
{
    internal static void CheckTray()
    {
        using(var overlay=new Subtitles()){
            try{
                if(overlay.ShowInTaskbar || !overlay.tray.Visible || overlay.tray.Icon==null ||
                   overlay.TopMost!=overlay.preferences.AlwaysOnTop ||
                   overlay.tray.ContextMenuStrip!=overlay.shortcuts || overlay.modeItem.DropDownItems.Count!=3)
                    throw new InvalidOperationException("Tray or startup flag mismatch");
                if(overlay.ControlsMissing())throw new InvalidOperationException("Missing menu action.");
                Console.WriteLine("OK  Tray icon, mode submenu, commands, pin and taskbar flags");
            }finally{
                overlay.DisposeTray();overlay.help.Dispose();overlay.anim.Dispose();
            }
        }
    }
    bool ControlsMissing()
    {
        return !shortcuts.Items.Contains(showItem) || !shortcuts.Items.Contains(playItem) ||
            !shortcuts.Items.Contains(pinItem) || !Controls.Contains(settings);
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
    static CaptionSettings Open(Preferences p,TranslationModel model)
    {
        var dialog=new CaptionSettings(p,model,"r2t2-q8",true,new Rectangle(0,0,1920,1080),1.1f);
        dialog.Location=new Point(-15000,-15000);
        dialog.Opacity=0;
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
        var preview=Find<Control>(dialog,"双语效果预览");
        var reset=Find<Button>(dialog,"恢复默认外观");
        Expect(!preview.Visible && !reset.Visible && !translated.Visible,"Starts on the subtitles page");
        settings.PerformClick();
        Expect(preview.Visible && reset.Visible && !Find<ComboBox>(dialog,"听写语言").Visible &&
            Find<Button>(dialog,"保存").Visible && Find<Button>(dialog,"取消").Visible,"Appearance page and shared footer");
        Expect(original.Minimum==10 && original.Maximum==64 && translated.Minimum==10 &&
            translated.Maximum==64 && percent.Minimum==0 && percent.Maximum==100,"Appearance ranges");
        Expect(original.Value==15 && translated.Value==25 && sourceColor.Text=="#B5C1D0" &&
            translationColor.Text=="#FFFFFF" && percent.Value==4,"Appearance defaults");
        CheckArrowSurface(original);CheckArrowSurface(translated);CheckArrowSurface(percent);
        if(args.Length>=3)SavePreview(dialog,args[2]);
        // Exercise the same color-change events as OK in the system picker,
        // without opening a native dialog or sampling anything on the desktop.
        original.Value=20;translated.Value=32;
        sourceColor.Text="#39FF62";translationColor.Text="#FF51EA";
        percent.Value=0;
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
            translationColor.Text=="#FFFFFF" && percent.Value==4 && dialog.Result.Mode=="sentence" &&
            dialog.Result.Filter=="strong","Reset affects appearance only");
        original.Value=18;translated.Value=31;percent.Value=60;
        sourceColor.Text="#CAEAFE";translationColor.Text="#FFE485";
        main.PerformClick();
        Expect(!preview.Visible && Find<ComboBox>(dialog,"听写语言").Text=="日语" &&
            Find<NumericUpDown>(dialog,"最短停留秒数").Value==2.4M,"Page changes preserve subtitle edits");
        settings.PerformClick();
        Expect(original.Value==18 && translated.Value==31 && percent.Value==60,"Page changes preserve appearance edits");
    }
    static void MainCore(string[] args)
    {
        Subtitles.CheckTray();
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path=Path.Combine(dir,"qwen3.5-4b-test.gguf"),cfg=Path.Combine(dir,"prefs.json");
        try{
            File.WriteAllText(path,"GGUF"+new string(' ',1024));
            var model=TranslationModel.FromFile(path);
            var prefs=new Preferences();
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
                var input=Find<ComboBox>(d,"听写语言");
                var output=Find<ComboBox>(d,"字幕语言");
                var both=Find<CheckBox>(d,"双语显示");
                var automatic=Find<CheckBox>(d,"自动");
                var seconds=Find<NumericUpDown>(d,"最短停留秒数");
                Expect(automatic.Checked && !seconds.Enabled,"Automatic hold disables manual changes");
                CheckArrowSurface(input);CheckArrowSurface(output);CheckArrowSurface(seconds);
                Expect(input.Text=="英语" && output.Text=="简体中文","Default direction");
                Find<Button>(d,"流式").PerformClick();
                Expect(d.Result.Mode=="stream","Switch to stream");
                Find<Button>(d,"整句").PerformClick();
                Find<Button>(d,"强力").PerformClick();
                output.SelectedItem="日语";
                Expect(output.Text=="日语" && both.Enabled,"Select a different subtitle language");
                input.SelectedItem="日语";
                Expect(input.Text=="日语" && !both.Enabled,"Same transcription and subtitle language disables bilingual");
                output.SelectedItem="仅原文";
                Expect(output.Text=="仅原文" && !both.Enabled,"Original only disables bilingual");
                output.SelectedItem="韩语";
                Expect(output.Text=="韩语" && both.Enabled,"Different languages re-enable bilingual");
                automatic.Checked=false;
                Expect(seconds.Enabled,"Custom hold selectable");
                CheckArrowSurface(seconds);
                seconds.Value=2.4M;
                seconds.UpButton();
                Expect(seconds.Value==2.5M,"Increase hold time by one tenth of a second");
                seconds.DownButton();
                Expect(seconds.Value==2.4M,"Decrease hold time by one tenth of a second");
                Find<CheckBox>(d,"字幕置顶").Checked=false;
                Find<CheckBox>(d,"静音时保留末句").Checked=false;
                if(args.Length>=2)SavePreview(d,args[1]);
                CheckAppearance(d,args);
                Expect(prefs.SourceFontSize==15 && prefs.TranslationFontSize==25 &&
                    prefs.BackgroundTransparency==4,"Appearance changes are private until saved");
                save.PerformClick();
                Expect(d.DialogResult==DialogResult.OK && d.Result.Save(cfg),"Save custom preferences");
            }
            var restored=Preferences.Load(cfg);
            Expect(restored.Mode=="sentence" && restored.Filter=="strong" && restored.HoldMs==2400 &&
                !restored.AlwaysOnTop && !restored.KeepLast && restored.Source=="ja" && restored.Target=="ko",
                "Restore all settings");
            Expect(restored.SourceFontSize==18 && restored.TranslationFontSize==31 &&
                restored.SourceColor=="#CAEAFE" && restored.TranslationColor=="#FFE485" &&
                restored.BackgroundTransparency==60,"Restore font sizes, colors and transparency");
            using(var d=Open(restored,model)){
                Expect(Find<ComboBox>(d,"听写语言").Text=="日语" && Find<ComboBox>(d,"字幕语言").Text=="韩语"
                    && Find<NumericUpDown>(d,"最短停留秒数").Value==2.4M,"Reopen custom language and hold time");
                Find<Button>(d,"平衡").PerformClick();
                Find<Button>(d,"外观").PerformClick();
                Expect(Find<NumericUpDown>(d,"原文字号").Value==18 &&
                    Find<NumericUpDown>(d,"译文字号").Value==31 &&
                    Find<NumericUpDown>(d,"背景透明度百分比").Value==60 &&
                    Find<Button>(d,"原文颜色").Text=="#CAEAFE" && Find<Button>(d,"译文颜色").Text=="#FFE485",
                    "Reopen customized appearance");
                Find<Button>(d,"恢复默认外观").PerformClick();
                Find<Button>(d,"取消").PerformClick();
                Expect(restored.Mode=="sentence" && d.DialogResult==DialogResult.Cancel &&
                    restored.SourceFontSize==18 && restored.TranslationColor=="#FFE485" &&
                    restored.BackgroundTransparency==60,"Cancel keeps original preferences");
            }
        }finally{File.Delete(path);File.Delete(cfg);Directory.Delete(dir);}
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{MainCore(args);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
