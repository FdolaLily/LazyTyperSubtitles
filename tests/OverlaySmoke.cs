using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Windows.Forms;

// Test the actual rendering path and per-pixel alpha without capturing any
// desktop content, starting audio capture or changing the user's settings.
sealed partial class Subtitles
{
    static void AssertOverlay(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("OK  "+message);
    }
    static bool HasInk(Bitmap frame,Color expected)
    {
        for(int y=0;y<frame.Height;y++)
        for(int x=frame.Width/3;x<frame.Width*2/3;x++){
            var color=frame.GetPixel(x,y);
            if(color.A>=250 && Math.Abs(color.R-expected.R)<4 &&
               Math.Abs(color.G-expected.G)<4 && Math.Abs(color.B-expected.B)<4)return true;
        }
        return false;
    }
    internal void TestOverlay(string dir,string preview)
    {
        string path=Path.Combine(dir,"Qwen3.5-4B-test.gguf");
        File.WriteAllText(path,"GGUF"+new string(' ',1024));
        choice=TranslationModel.FromFile(path);
        preferences=new Preferences{SourceColor="#67E9CC",TranslationColor="#FFD684",BackgroundTransparency=65,
            TranslationFontSize=36,SourceFontSize=23,AsrPath=dir};
        StyleFonts();
        Bounds=new Rectangle(-12000,-12000,U(960),U(154));
        RememberBounds();
        string json=Path.Combine(dir,"test.json");
        AssertOverlay(preferences.Save(json),"Save window geometry");
        var saved=Preferences.Load(json);
        AssertOverlay(saved.WindowTop==Top && saved.WindowLeft==Left && saved.WindowWidth==Width &&
            saved.WindowHeight==Height && saved.AsrPath==dir && saved.SourceColor=="#67E9CC","Read geometry and style");
        var area=new Rectangle(-1920,0,1920,1080);
        var other=new Rectangle(0,0,1600,900);
        var rect=new Rectangle(-1340,555,1010,162);
        OverlayBounds.Remember(saved,rect);
        AssertOverlay(OverlayBounds.Restore(saved,new[]{area,other},other,MinimumOverlay(),Size,44)==rect,
            "Restore exact geometry on a monitor with a negative origin");
        AssertOverlay(other.Contains(OverlayBounds.Restore(saved,new[]{other},other,MinimumOverlay(),Size,44)),
            "Recover after monitor disconnect");
        saved.WindowWidth=Int32.MaxValue;saved.WindowLeft=Int32.MaxValue;
        AssertOverlay(other.Contains(OverlayBounds.Restore(saved,new[]{other},other,MinimumOverlay(),Size,44)),
            "Reject out-of-range saved bounds");
        speaking=true;shown="下一站，我们去海边。";original="Next stop, the coast.";
        LayoutLines();
        using(var canvas=new OverlaySurface(ClientSize)){
            var frame=canvas.Frame;
            DrawOverlay(frame);
            canvas.Present(Handle,Location);
            AssertOverlay(Math.Abs(frame.GetPixel(10,10).A-89)<=1,"65 percent background transparency");
            AssertOverlay(HasInk(frame,ColorTranslator.FromHtml(saved.TranslationColor)) &&
                HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)),"Both text colors remain opaque");
            if(preview!=null)frame.Save(preview,ImageFormat.Png);
            preferences.BackgroundTransparency=100;DrawOverlay(frame);
            AssertOverlay(frame.GetPixel(10,10).A<=1 && HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)),
                "Invisible background keeps readable text");
            preferences.Target="original";preferences.BackgroundTransparency=0;shown=original;original="";
            LayoutLines();DrawOverlay(frame);
            AssertOverlay(frame.GetPixel(10,10).A==255 && HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)) &&
                !HasInk(frame,ColorTranslator.FromHtml(saved.TranslationColor)),"Original-only uses the source style");
        }
        preferences.TranslationFontSize=64;preferences.SourceFontSize=64;
        preferences.Target="zh";StyleFonts();LayoutLines();
        AssertOverlay(Height>=MinimumOverlay().Height,"Large fonts expand the minimum height");
        AssertOverlay(Hit(new Point(Width-2,Height-2))==(Edge.Bottom|Edge.Right) &&
            Hit(new Point(Width/2,1))==Edge.Top && Hit(new Point(Width/2,Height/2))==Edge.Move,
            "Resize edges, corner and drag area");
    }
    internal void TestDispose(){DisposeTray();anim.Dispose();help.Dispose();}
}
internal static class OverlaySmoke
{
    [STAThread] static int Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        string dir=Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try{
            using(var window=new Subtitles()){
                try{window.TestOverlay(dir,args.Length==0?null:args[0]);}
                finally{window.TestDispose();}
            }
            return 0;
        }catch(Exception ex){Console.Error.WriteLine(ex);return 1;}
        finally{
            File.Delete(Path.Combine(dir,"Qwen3.5-4B-test.gguf"));
            File.Delete(Path.Combine(dir,"test.json"));
            Directory.Delete(dir);
        }
    }
}
