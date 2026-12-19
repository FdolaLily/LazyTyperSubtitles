using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Windows.Forms;

// Offline UI checks. No model download action, no file pickers, no ASR,
// and no user preferences. The GGUF headers are synthetic discovery fixtures.
internal static class SetupSmoke
{
    static void Expect(bool ok,string label)
    {
        if(!ok)throw new InvalidOperationException(label);
        Console.WriteLine("OK  "+label);
    }
    static T Find<T>(ModelSetup dialog,string title) where T:Control
    {
        return dialog.Controls.OfType<T>().Single(c=>c.Text==title || c.AccessibleName==title);
    }
    static ModelSetup Open(TranslationModel current,string recognized)
    {
        var dialog=new ModelSetup(current,new Rectangle(0,0,1920,1080),1.1f,recognized);
        dialog.Location=new Point(-15000,-15000);
        dialog.Opacity=0;
        dialog.Show();
        return dialog;
    }
    static void Snapshot(ModelSetup dialog,string file)
    {
        using(var image=new Bitmap(dialog.Width,dialog.Height)){
            dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));
            var offset=dialog.PointToScreen(Point.Empty);
            offset.Offset(-dialog.Left,-dialog.Top);
            using(var client=image.Clone(new Rectangle(offset,dialog.ClientSize),image.PixelFormat))
                client.Save(file,ImageFormat.Png);
        }
    }
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string dir=Path.Combine(Path.GetTempPath(),"caption-setup-"+Guid.NewGuid().ToString("N"));
        string decoder=Path.Combine(dir,"Confucius4-R2T2-Q8_0.gguf"),
            projector=Path.Combine(dir,"mmproj-Confucius4-R2T2-Q8_0.gguf"),
            translator=Path.Combine(dir,"Qwen3.5-4B-Q4_K_M.gguf");
        Directory.CreateDirectory(dir);
        try{
            const string prefix="GGUF";
            string fixture=prefix+new string(' ',1024);
            using(var dialog=Open(null,"")){
                if(args.Length>0)Snapshot(dialog,args[0]);
                var speech=Find<CheckBox>(dialog,"下载听写");
                var text=Find<CheckBox>(dialog,"下载翻译");
                var start=Find<Button>(dialog,"下载并启用");
                Expect(speech.Checked && text.Checked && start.Enabled,"New installation offers both models");
                Expect(dialog.AsrFolder==null && dialog.Translation==null && dialog.DialogResult==DialogResult.None,
                    "No automatic changes or download");
                Expect(Find<Button>(dialog,"选择听写目录").Enabled && Find<Button>(dialog,"选择翻译文件").Enabled,
                    "Both offline choices available");
                Expect(dialog.Controls.OfType<Label>().Any(c=>c.Text.Contains("huggingface.co")) &&
                    dialog.Controls.OfType<LinkLabel>().Count()==2,"Repository host and license links");
                Expect(Find<Label>(dialog,"下载根目录").Text==Path.GetDirectoryName(ModelSources.DefaultAsrFolder),
                    "Default portable model root");
                Expect(!dialog.SetRoot(@"\\server\share") && dialog.SetRoot(dir) &&
                    Find<Label>(dialog,"下载根目录").Text==dir,"Manual local root");
                speech.Checked=false;
                Expect(!start.Enabled,"A fresh machine needs speech recognition");
                speech.Checked=true;text.Checked=false;
                Expect(start.Enabled && start.Text=="下载并启用","ASR-only selection");
                File.WriteAllText(decoder,fixture);
                Expect(!dialog.UseAsr(dir) && !dialog.UseText(decoder),"Reject incomplete ASR and invalid translator");
                File.WriteAllText(projector,fixture);
                Expect(dialog.UseAsr(dir) && dialog.AsrFolder==dir && !speech.Checked &&
                    !text.Checked && start.Enabled && start.Text=="使用现有模型","Offline ASR only");
                File.WriteAllText(translator,fixture);
                text.Checked=true;
                Expect(dialog.UseText(translator) && !text.Checked && dialog.Translation.PathName==translator &&
                    start.Text=="使用现有模型","Offline translator disables its download");
                Expect(!Directory.Exists(Path.Combine(dir,"asr")) && !Directory.Exists(Path.Combine(dir,"translation")),
                    "Browsing and selecting existing models writes no model directories");
                Find<Button>(dialog,"取消").PerformClick();
                Expect(dialog.DialogResult==DialogResult.Cancel,"Cancel leaves changes unapplied");
            }
            using(var dialog=Open(TranslationModel.FromFile(translator),"LazyTyper · R2T2-Q8")){
                var speech=Find<CheckBox>(dialog,"下载听写");
                var text=Find<CheckBox>(dialog,"下载翻译");
                Expect(!speech.Checked && !text.Checked && dialog.Controls.OfType<Label>().Count(c=>c.Text.StartsWith("已就绪"))==2,
                    "Ready models are never selected for download by default");
                speech.Checked=true;
                Expect(Find<Button>(dialog,"下载并启用").Enabled,"Portable copy is optional");
                speech.Checked=false;
                Expect(dialog.AsrFolder==null && dialog.Translation==null,"Keep existing selections");
            }
            return 0;
        }
        catch(Exception e){Console.Error.WriteLine(e);return 1;}
        finally{
            File.Delete(decoder);File.Delete(projector);File.Delete(translator);
            Directory.Delete(dir);
        }
    }
}
