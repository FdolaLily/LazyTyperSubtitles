using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Test the actual rendering path and per-pixel alpha without capturing any
// desktop content, starting audio capture or changing the user's settings.
sealed partial class Subtitles
{
    [DllImport("dwmapi.dll")] static extern int DwmGetWindowAttribute(IntPtr hwnd,int attribute,out int value,int size);
    void CheckWindowFrame()
    {
        // The system frame is composited after DrawOverlay. A clear bitmap
        // alone cannot detect a regression to forced rounded corners.
        int corner;
        if(DwmGetWindowAttribute(Handle,33,out corner,sizeof(int))!=0){
            Console.WriteLine("SKIP  Window corner attribute unavailable");
            return;
        }
        AssertOverlay(corner==1,"Caption window opts out of system rounding");
        RecreateHandle();
        AssertOverlay(DwmGetWindowAttribute(Handle,33,out corner,sizeof(int))==0 && corner==1,
            "Caption window frame policy survives handle recreation");
    }
    void CheckMenuLayout(ToolStripDropDownMenu menu,string[] previews,int index,int labels,int checks,int arrows)
    {
        menu.CreateControl();
        menu.PerformLayout();
        menu.Size=menu.GetPreferredSize(Size.Empty);
        using(var image=new Bitmap(menu.Width,menu.Height)){
            menu.DrawToBitmap(image,new Rectangle(Point.Empty,menu.Size));
            if(previews.Length>index)image.Save(previews[index],ImageFormat.Png);
            foreach(ToolStripItem item in menu.Items){
                var row=item as ToolStripMenuItem;
                if(row==null)continue;
                if(row.Text.EndsWith("…") || row.Text.EndsWith("..."))
                    throw new InvalidOperationException("Unexpected menu ellipsis");
                int left=image.Width,right=0,top=image.Height,bottom=0;
                int tick=0,arrow=0;
                for(int y=row.Bounds.Top;y<row.Bounds.Bottom;y++)
                for(int x=1;x<image.Width-1;x++){
                    var pixel=image.GetPixel(x,y);
                    if(pixel.G<140)continue;
                    if(x<23){if(pixel.G>pixel.R+40)tick++;continue;}
                    if(x>=image.Width-23){if(pixel.B>pixel.R)arrow++;continue;}
                    left=Math.Min(left,x);right=Math.Max(right,x);
                    top=Math.Min(top,y);bottom=Math.Max(bottom,y);
                }
                if(left>=right || Math.Abs(left+right+1-image.Width)>U(5) ||
                    Math.Abs(top+bottom+1-row.Bounds.Top-row.Bounds.Bottom)>U(6))
                    throw new InvalidOperationException("Misaligned menu label: "+row.Text);
                if(row.Checked!=(tick>=3) || row.HasDropDownItems!=(arrow>=3))
                    throw new InvalidOperationException("Missing or unexpected tick or chevron: "+row.Text);
                if(row.Checked)checks--;
                if(row.HasDropDownItems)arrows--;
                labels--;
            }
            if(labels!=0 || checks!=0 || arrows!=0)throw new InvalidOperationException("Unexpected menu content");
        }
    }
    void CheckMenus(string[] previews)
    {
        string prior=mode;
        mode="共用 LazyTyper · R2T2-Q8 分段听写";
        using(var menu=BuildModelMenu(new[]{choice}))CheckMenuLayout(menu,previews,6,8,2,0);
        mode=prior;
        RefreshMenuItems("r2t2-q8");
        CheckMenuLayout(shortcuts,previews,7,12,1,2);
        preferences.VoiceEnabled=true;
        RefreshTray();
        AssertOverlay(voiceItem.Checked && tray.Text.Contains("语音输入已启用"),"Voice input status in tray");
        preferences.VoiceEnabled=false;
        RefreshTray();
        CheckMenuLayout((ToolStripDropDownMenu)modeItem.DropDown,previews,8,3,1,0);
        CheckMenuLayout((ToolStripDropDownMenu)sourceItem.DropDown,previews,9,CaptionLanguages.Sources("r2t2-q8").Length,1,0);
        Console.WriteLine("OK  Centred model, tray, mode and language menus with ticks and light chevrons");
        var work=new Rectangle(-1920,-200,1920,1040);
        var size=shortcuts.Size;
        AssertOverlay(TrayMenuOrigin(new Point(-72,860),size,work,4)==new Point(-72-size.Width,840-size.Height) &&
            TrayMenuOrigin(new Point(-1910,-210),size,work,4)==new Point(-1910,-200) &&
            TrayMenuOrigin(new Point(-230,700),size,work,4)==new Point(-230-size.Width,696-size.Height),
            "Tray placement follows the taskbar or overflow icon on negative-coordinate monitors");
    }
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
    void Snapshot(string[] paths,int index)
    {
        if(index>=paths.Length)return;
        using(var output=new OverlaySurface(ClientSize)){
            DrawOverlay(output.Frame);
            output.Frame.Save(paths[index],ImageFormat.Png);
        }
    }
    void CheckTools()
    {
        int right=0;
        foreach(var item in toolbar){
            if(item.Left<right || item.Top!=pin.Top || item.Height!=pin.Height ||
               item.Width<U(32) || !ClientRectangle.Contains(item.Bounds))
                throw new InvalidOperationException("Overlapping or clipped toolbar button");
            right=item.Right;
        }
        AssertOverlay(model.Left==ClientSize.Width-quit.Right && model.Width==U(134) &&
            pin.Bottom<ToolbarHeight && settings.Right<pin.Left && pin.Right<bilingual.Left &&
            bilingual.Right<pause.Left && pause.Right<quit.Left,"Toolbar alignment at width "+Width);
    }
    void CheckHover(string[] previews)
    {
        var bounds=Bounds;
        int transparency=preferences.BackgroundTransparency;
        var outside=new Point(-1,-1);
        var body=new MouseEventArgs(MouseButtons.None,0,Width/2,ToolbarHeight+5,0);
        var header=new Point(pin.Left+pin.Width/2,pin.Top+pin.Height/2);
        AssertOverlay(!toolbarVisible,"Start with captions only");
        OnMouseMove(body);
        AssertOverlay(toolbarVisible && pin.Visible && pin.Enabled,"Entering captions reveals the toolbar");
        TrackToolbar(outside,100);
        TrackToolbar(header,180);
        TrackToolbar(outside,300);
        AssertOverlay(toolbarVisible,"Crossing toolbar buttons cancels pending hide");
        dragging=true;
        TrackToolbar(outside,600);
        dragging=false;
        TrackToolbar(outside,800);
        AssertOverlay(toolbarVisible,"Dragging outside keeps the toolbar available");
        using(var before=new OverlaySurface(ClientSize))
        using(var after=new OverlaySurface(ClientSize)){
            DrawOverlay(before.Frame);
            TrackToolbar(outside,1000);
            TrackToolbar(header,1100);
            LayoutLines();
            pin.PerformClick();
            AssertOverlay(!toolbarVisible && !pin.Visible && !pin.Enabled && !bilingual.Enabled &&
                preferences.AlwaysOnTop,"Hidden buttons are inert even after a caption redraw");
            DrawOverlay(after.Frame);
            int main=ColorTranslator.FromHtml(preferences.TranslationColor).ToArgb();
            int sub=ColorTranslator.FromHtml(preferences.SourceColor).ToArgb();
            int mainInk=0,subInk=0;
            for(int y=0;y<Height;y++)
            for(int x=0;x<Width;x++){
                var pixel=after.Frame.GetPixel(x,y);
                if(y<ToolbarHeight || x<Width/4 || x>=Width*3/4){
                    if(pixel.A!=0)throw new InvalidOperationException("Toolbar, background or grip remains visible");
                    continue;
                }
                // Only compare solid glyph interiors. The outline and the
                // panel underneath the antialiased edges change on hover.
                int a=before.Frame.GetPixel(x,y).ToArgb(),b=pixel.ToArgb();
                if((a==main || b==main || a==sub || b==sub) && a!=b)
                    throw new InvalidOperationException("Caption fill moved on hover");
                if(b==main)mainInk++;
                if(b==sub)subInk++;
            }
            AssertOverlay(mainInk>0 && subInk>0 && Bounds==bounds && HasInk(after.Frame,Color.Black),
                "Transparent panel with dark outlines and stationary bilingual glyphs");
            Snapshot(previews,4);
            OnMouseMove(body);
            DrawOverlay(after.Frame);
            AssertOverlay(preferences.BackgroundTransparency==transparency &&
                before.Frame.GetPixel(10,10).A>0 && before.Frame.GetPixel(10,ToolbarHeight+5).A>0 &&
                after.Frame.GetPixel(10,10).A==before.Frame.GetPixel(10,10).A &&
                after.Frame.GetPixel(10,ToolbarHeight+5).A==before.Frame.GetPixel(10,ToolbarHeight+5).A,
                "Hover restores the configured background and toolbar");
        }
        AssertOverlay(toolbarVisible && Bounds==bounds && service.Current(0),"Hover restores controls without moving or restarting captions");
    }
    void CheckFixedBackground(string[] previews)
    {
        var bounds=Bounds;
        var saved=preferences.Copy();
        var fixedStyle=saved.Copy();
        fixedStyle.AutoHideBackground=false;
        using(var open=new OverlaySurface(ClientSize))
        using(var closed=new OverlaySurface(ClientSize)){
            foreach(int percent in new[]{0,40,100}){
                fixedStyle.BackgroundTransparency=percent;
                ConfigureSettings(fixedStyle.Copy());
                TrackToolbar(new Point(10,ToolbarHeight+5),100);
                DrawOverlay(open.Frame);
                TrackToolbar(new Point(-10,-10),200);
                TrackToolbar(new Point(-10,-10),400);
                DrawOverlay(closed.Frame);
                int expected=(int)Math.Round(255*(100-percent)/100.0);
                AssertOverlay(!toolbarVisible && !pin.Visible && open.Frame.GetPixel(10,10).A>=220 &&
                    closed.Frame.GetPixel(10,10).A==0 &&
                    closed.Frame.GetPixel(10,ToolbarHeight+5).A==expected &&
                    closed.Frame.GetPixel(Width-6,Height-6).A==expected && Bounds==bounds,
                    "Toolbar hides independently at "+percent+" percent transparency");
                if(percent==40){
                    Snapshot(previews,5);
                    for(int y=ToolbarHeight;y<Height;y++)
                    for(int x=0;x<Width-U(20);x++)
                        if(open.Frame.GetPixel(x,y).ToArgb()!=closed.Frame.GetPixel(x,y).ToArgb())
                            throw new InvalidOperationException("Hover changed a fixed caption panel");
                }
            }
            ConfigureSettings(saved);
            DrawOverlay(closed.Frame);
            AssertOverlay(!toolbarVisible && closed.Frame.GetPixel(10,ToolbarHeight+5).A==0 &&
                service.Current(0) && speaking && original=="He took the lead on lap three.",
                "Re-enabling background auto-hide preserves caption and session");
            TrackToolbar(new Point(10,ToolbarHeight+5),600);
        }
    }
    void TestToolbar(string cfg,string[] previews)
    {
        preferences=new Preferences{BackgroundTransparency=40};
        StyleFonts();
        Bounds=new Rectangle(-12000,-12000,U(1062),U(117));
        UpdateModel();
        shown="他在第三圈取得了领先。";original="He took the lead on lap three.";speaking=true;
        LayoutLines();
        Show();
        CheckWindowFrame();
        ActiveControl=null;
        CheckHover(previews);
        CheckFixedBackground(previews);
        CheckMenus(previews);
        CheckTools();
        AssertOverlay(pin.Active && pinItem.Checked && bilingual.Active && bilingual.Enabled &&
            pin.AccessibleName=="取消置顶" && bilingual.AccessibleName=="关闭双语显示","Both toggles active");
        Snapshot(previews,1);
        pin.PerformClick();
        bilingual.PerformClick();
        var saved=Preferences.Load(cfg);
        AssertOverlay(!TopMost && !pinItem.Checked && !pin.Active && !saved.AlwaysOnTop &&
            !bilingual.Active && !saved.Bilingual && help.GetToolTip(pin)=="置顶字幕" &&
            help.GetToolTip(bilingual)=="开启双语显示","Overlay toggles update the tray and saved preferences");
        Snapshot(previews,2);
        pinItem.PerformClick();
        bilingual.PerformClick();
        AssertOverlay(pin.Active && TopMost && pinItem.Checked && bilingual.Active &&
            original=="He took the lead on lap three." && service.Current(0),"Display changes preserve the active caption session");
        Size=MinimumOverlay();
        LayoutLines();
        CheckTools();
        Snapshot(previews,3);
        var oldPin=pin.Bounds;
        var oldPause=pause.Bounds;
        preferences.Target="original";LayoutLines();
        AssertOverlay(!bilingual.Active && !bilingual.Enabled && pin.Bounds==oldPin && pause.Bounds==oldPause,
            "Original-only disables the icon without moving adjacent commands");
        preferences.Target=preferences.Source="en";LayoutLines();
        AssertOverlay(!bilingual.Enabled,"Same-language mode disables bilingual display");
        preferences.Target="zh";LayoutLines();
        AssertOverlay(bilingual.Active && bilingual.Enabled,"Restore the bilingual choice after a language switch");
        Hide();
    }
    int PaintedLines()
    {
        int top,bottom;
        return PaintedLines(out top,out bottom);
    }
    int PaintedLines(out int top,out int bottom)
    {
        var frame=surface.Frame;
        int lines=0,last=-10;
        top=bottom=-1;
        for(int y=toolbarVisible?ToolbarHeight:0;y<frame.Height;y++){
            for(int x=U(18);x<frame.Width-U(18);x++){
                var c=frame.GetPixel(x,y);
                if(c.A<100 || c.G<120 || c.B<120)continue;
                if(y<ToolbarHeight)throw new InvalidOperationException("Caption ink above the panel");
                if(lines==0)top=y-ToolbarHeight;
                bottom=frame.Height-1-y;
                if(y-last>3)lines++;
                last=y;
                break;
            }
        }
        return lines;
    }
    int CheckMargins(int expected,string label)
    {
        int top,bottom;
        int lines=PaintedLines(out top,out bottom);
        // Glyphs have different ascenders and descenders within a centered line.
        AssertOverlay(lines==expected && top>0 && bottom>0 && Math.Abs(top-bottom)<=U(6),
            label+" ("+lines+" lines, top "+top+", bottom "+bottom+")");
        return top;
    }
    void CheckCaptionMargins(string[] previews)
    {
        float displayScale=scale;
        scale=1;
        ConfigureSettings(new Preferences{Mode="stream",TranslationFontSize=28,SourceFontSize=16,
            BackgroundTransparency=40,Bilingual=false,AutoHideBackground=false});
        Bounds=new Rectangle(-12000,-12000,U(610),U(172));
        Show();
        SetToolbarVisible(true);
        captions.Offer("雨停了。","The rain has stopped.",new SpeechStep{Segment=20,Final=true});
        ShowNextCaption(0);
        CheckMargins(1,"Center a single caption in the panel below the toolbar");
        captions.Offer("我们现在可以出发了。","We can leave now.",new SpeechStep{Segment=21,Final=true});
        ShowNextCaption(1500);
        LayoutLines(); // Measure the settled stack, independent of desktop animations.
        int top=CheckMargins(2,"Center the current and previous captions together");
        Snapshot(previews,11);
        SetToolbarVisible(false);
        LayoutLines();
        AssertOverlay(CheckMargins(2,"Center captions with the toolbar hidden")==top,
            "Toggling the toolbar leaves the caption stack in place");
        preferences.Bilingual=true;
        Height=U(240);
        LayoutLines();
        CheckMargins(4,"Center both complete bilingual pairs after resizing");
        preferences.Bilingual=false;
        captions.Offer("前方有座桥。","There's a bridge ahead.",new SpeechStep{Segment=22,Final=true});
        ShowNextCaption(3000);
        captions.Offer("沿着河边走。","Walk along the river.",new SpeechStep{Segment=23,Final=true});
        ShowNextCaption(4500);
        CheckHeightSweep();
        Height=U(510);
        LayoutLines();
        CheckMargins(4,"Center the stack after expanding beyond all available history");
        CheckWrappedMargins();
        scale=displayScale;
        captions.Reset();
        Hide();
    }
    void CheckHeightSweep()
    {
        int row=CaptionCost(captions.History[0]);
        int low=MinimumOverlay().Height,high=ToolbarHeight+U(8)+4*row;
        int largest=0;
        for(int i=0;i<=2*(high-low);i++){
            Height=high-Math.Abs(high-low-i);
            LayoutLines();
            int above,below;
            int actual=PaintedLines(out above,out below);
            int expected=Math.Max(1,Math.Min(4,(CaptionSpace+RowGap)/row));
            largest=Math.Max(largest,Math.Abs(above-below));
            if(actual!=expected || above<=0 || below<=0 || Math.Abs(above-below)>3)
                throw new InvalidOperationException(String.Format("Height {0}: {1}/{2} rows, margins {3}/{4}",
                    Height,actual,expected,above,below));
        }
        Console.WriteLine("OK  Center captions from {0} to {1} px and back, maximum ink margin difference {2} px",
            low,high,largest);
    }
    void CheckWrappedMargins()
    {
        int row=CaptionCost(captions.History[0]);
        captions.Offer("列车已经到站，请从右侧车门下车，带好随身物品。",
            "The train has arrived. Please take your belongings.",
            new SpeechStep{Segment=24,Final=true});
        ShowNextCaption(6000);
        int wrapped=CaptionCost(new CaptionQueue.Frame{Zh=shown,En=original});
        Height=ToolbarHeight+U(8)+wrapped+row-RowGap;
        LayoutLines();
        CheckMargins(3,"Center a wrapped caption with exactly one previous row");
        Height--;
        LayoutLines();
        CheckMargins(2,"Center the wrapped caption when the previous row no longer fits");
        preferences.Bilingual=true;
        Height=U(245);
        LayoutLines();
        int pair=CaptionCost(new CaptionQueue.Frame{Zh=shown,En=original});
        Height=ToolbarHeight+U(8)+pair+CaptionCost(captions.History[0])-RowGap;
        LayoutLines();
        CheckMargins(5,"Center the wrapped pair with a bilingual history row");
        Height--;
        LayoutLines();
        CheckMargins(3,"Drop the entire previous pair at the one-pixel boundary");
        captions.Offer("周末的列车快到站了，请准备好随身行李和车票，出站以后可以直接换乘公交车。",
            "The weekend train is arriving. Please have your belongings and tickets ready before leaving.",
            new SpeechStep{Segment=25,Final=true});
        ShowNextCaption(7500);
        Height=U(161);
        LayoutLines();
        CheckMargins(3,"Center whole lines when only part of the active bilingual caption fits");
    }
    void CheckScrolling(string[] previews)
    {
        var style=new Preferences{Mode="stream",AutoHideBackground=false,BackgroundTransparency=12};
        ConfigureSettings(style);
        Bounds=new Rectangle(-12000,-12000,U(820),U(280));
        Show();
        SetToolbarVisible(false);
        LayoutLines();
        var first=new SpeechStep{Segment=30,Final=true};
        captions.Offer("雨越下越大了。","The rain is getting heavier.",first.ForPart(0,true));
        ShowNextCaption(0);
        captions.Offer("车队准备","The team is ready",new SpeechStep{Segment=30,Part=1});
        ShowNextCaption(200);
        AssertOverlay(PaintedLines()==4,"A new draft rolls in below the complete bilingual phrase");
        captions.Offer("车队已经准备好换胎了。","The team is ready to change the tires.",first.ForPart(1,false));
        ShowNextCaption(400);
        AssertOverlay(PaintedLines()==4 && captions.History.Count==1 && shown.Contains("换胎"),
            "A stream revision replaces only the active pair");
        captions.Offer("安全车出动了。","The safety car is out.",new SpeechStep{Segment=31,Final=true});
        ShowNextCaption(600);
        AssertOverlay(PaintedLines()==6 && AccessibleName.Contains("安全车"),"Three full pairs fit in a taller window");
        Snapshot(previews,10);
        int full=CaptionCost(captions.History[0]);
        Height=ToolbarHeight+U(8)+2*full-RowGap;
        LayoutLines();
        AssertOverlay(PaintedLines()==4,"Exact two-row height");
        Height--;
        LayoutLines();
        AssertOverlay(PaintedLines()==2,"Do not crop a previous pair to fill leftover pixels");
        preferences.Bilingual=false;
        LayoutLines();
        AssertOverlay(PaintedLines()>=2 && !AccessibleName.Contains("safety car"),
            "Reflow earlier captions immediately when hiding the source");
        preferences.Bilingual=true;
        Height=U(295);
        LayoutLines();
        AssertOverlay(PaintedLines()==6,"Expanding brings the earlier pairs back");
        captions.Offer("进站换胎。",new string('W',110),new SpeechStep{Segment=32,Final=true});
        ShowNextCaption(3000);
        int wrapped=PaintedLines();
        Size=MinimumOverlay();
        LayoutLines();
        AssertOverlay(wrapped>6 && PaintedLines()==2,"Wrapping is measured and the active pair has priority");
        Height=U(400);
        LayoutLines();
        int narrow=CaptionCost(new CaptionQueue.Frame{Zh=shown,En=original});
        Width=U(1100);
        LayoutLines();
        AssertOverlay(CaptionCost(new CaptionQueue.Frame{Zh=shown,En=original})<narrow,
            "The same bilingual row takes less height when widened");
        preferences.KeepLast=false;
        ShowNextCaption(5000);
        AssertOverlay(PaintedLines()==0 && captions.History.Count==0,"Silence clears the display and its history");
        var sourceOnly=preferences.Copy();
        sourceOnly.Target="original";
        ConfigureSettings(sourceOnly);
        for(int i=0;i<3;i++){
            captions.Offer("The race continues "+i,"",new SpeechStep{Segment=40+i,Final=true});
            ShowNextCaption(6000+i*200);
        }
        AssertOverlay(PaintedLines()==3 && !Bilingual,"Original-only rolls one line per phrase");
        RefreshRecognition();
        AssertOverlay(PaintedLines()==0 && captions.History.Count==0 && pendingPaint==null,
            "Refreshing models removes the active and earlier captions");
        SetPaused(true);
        AssertOverlay(captions.History.Count==0 && !speaking && PaintedLines()==1,"Pause leaves just the status");
        Hide();
    }
    internal void TestOverlay(string dir,string[] previews)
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
            SetToolbarVisible(true);
            DrawOverlay(frame);
            canvas.Present(Handle,Location);
            AssertOverlay(Math.Abs(frame.GetPixel(10,ToolbarHeight+5).A-89)<=1,"65 percent background transparency");
            AssertOverlay(HasInk(frame,ColorTranslator.FromHtml(saved.TranslationColor)) &&
                HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)),"Both text colors remain opaque");
            if(previews.Length>0)frame.Save(previews[0],ImageFormat.Png);
            preferences.BackgroundTransparency=100;DrawOverlay(frame);
            AssertOverlay(frame.GetPixel(10,ToolbarHeight+5).A==1 && HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)),
                "Invisible background keeps readable text");
            preferences.Target="original";preferences.BackgroundTransparency=0;shown=original;original="";
            LayoutLines();DrawOverlay(frame);
            AssertOverlay(frame.GetPixel(10,ToolbarHeight+5).A==255 && HasInk(frame,ColorTranslator.FromHtml(saved.SourceColor)) &&
                !HasInk(frame,ColorTranslator.FromHtml(saved.TranslationColor)),"Original-only uses the source style");
            preferences.SourceColor="#14202A";
            SetToolbarVisible(false);
            DrawOverlay(frame);
            AssertOverlay(frame.GetPixel(10,ToolbarHeight+5).A==0 && HasInk(frame,Color.White) &&
                HasInk(frame,ColorTranslator.FromHtml(preferences.SourceColor)),"Dark original text gets a light outline");
            shown="";
            DrawOverlay(frame);
            for(int y=0;y<Height;y++)
            for(int x=0;x<Width;x++)
                if(frame.GetPixel(x,y).A!=0)throw new InvalidOperationException("Empty caption must be entirely transparent");
            TrackToolbar(new Point(10,ToolbarHeight+5),100);
            DrawOverlay(frame);
            AssertOverlay(toolbarVisible && frame.GetPixel(10,ToolbarHeight+5).A==255,
                "Pointer polling restores even an empty caption without MouseMove");
            SetToolbarVisible(false);
        }
        preferences.TranslationFontSize=64;preferences.SourceFontSize=64;
        preferences.Target="zh";StyleFonts();LayoutLines();
        AssertOverlay(Height>=MinimumOverlay().Height,"Large fonts expand the minimum height");
        AssertOverlay(Hit(new Point(Width-2,Height-2))==(Edge.Bottom|Edge.Right) &&
            Hit(new Point(Width/2,1))==Edge.Top && Hit(new Point(Width/2,Height/2))==Edge.Move,
            "Resize edges, corner and drag area");
        TestToolbar(json,previews);
        CheckCaptionMargins(previews);
        CheckScrolling(previews);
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
            using(var window=new Subtitles(new Preferences(),p=>p.Save(Path.Combine(dir,"test.json")))){
                try{window.TestOverlay(dir,args);}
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
