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
                if(args.Length==1)using(var img=new Bitmap(d.Width,d.Height)){
                    d.DrawToBitmap(img,new Rectangle(Point.Empty,d.Size));
                    img.Save(args[0]);
                }
                Expect(!d.ShowInTaskbar,"Settings stays off the taskbar");
                var input=Find<ComboBox>(d,"听写语言");
                var output=Find<ComboBox>(d,"字幕语言");
                Expect(input.Text=="英语" && output.Text=="简体中文","Default direction");
                Find<Button>(d,"流式").PerformClick();
                Expect(d.Result.Mode=="stream","Switch to stream");
                Find<Button>(d,"整句").PerformClick();
                Find<Button>(d,"强力").PerformClick();
                input.SelectedItem="日语";output.SelectedItem="仅原文";
                Expect(!Find<CheckBox>(d,"双语显示").Enabled,"Original only hides bilingual option");
                output.SelectedItem="韩语";
                Find<CheckBox>(d,"自动").Checked=false;
                var seconds=Find<NumericUpDown>(d,"最短停留秒数");
                Expect(seconds.Enabled,"Custom hold selectable");
                seconds.Value=2.4M;
                Find<CheckBox>(d,"字幕置顶").Checked=false;
                Find<CheckBox>(d,"静音时保留末句").Checked=false;
                Find<Button>(d,"保存").PerformClick();
                Expect(d.DialogResult==DialogResult.OK && d.Result.Save(cfg),"Save custom preferences");
            }
            var restored=Preferences.Load(cfg);
            Expect(restored.Mode=="sentence" && restored.Filter=="strong" && restored.HoldMs==2400 &&
                !restored.AlwaysOnTop && !restored.KeepLast && restored.Source=="ja" && restored.Target=="ko",
                "Restore all settings");
            using(var d=Open(restored,model)){
                Expect(Find<ComboBox>(d,"听写语言").Text=="日语" && Find<ComboBox>(d,"字幕语言").Text=="韩语"
                    && Find<NumericUpDown>(d,"最短停留秒数").Value==2.4M,"Reopen custom language and hold time");
                Find<Button>(d,"平衡").PerformClick();
                Find<Button>(d,"取消").PerformClick();
                Expect(restored.Mode=="sentence" && d.DialogResult==DialogResult.Cancel,"Cancel keeps original preferences");
            }
        }finally{File.Delete(path);File.Delete(cfg);Directory.Delete(dir);}
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        try{MainCore(args);return 0;}catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
    }
}
