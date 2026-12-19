using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// A single premultiplied surface keeps captions and controls opaque even
// when the background is almost invisible. Reuse the DIB between updates.
internal sealed class OverlaySurface : IDisposable
{
    [StructLayout(LayoutKind.Sequential)]
    struct Header
    {
        public int size,width,height;
        public short planes,bitCount;
        public int compression,imageSize,xppm,yppm,used,important;
    }
    [StructLayout(LayoutKind.Sequential,Pack=1)]
    struct Blend {public byte operation,flags,alpha,format;}
    [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr hdc);
    [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
    [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc,IntPtr obj);
    [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
    [DllImport("gdi32.dll",SetLastError=true)] static extern IntPtr CreateDIBSection(IntPtr hdc,ref Header header,
        int usage,out IntPtr data,IntPtr section,int offset);
    [DllImport("user32.dll",SetLastError=true)] static extern bool UpdateLayeredWindow(IntPtr handle,IntPtr destination,
        ref Point position,ref Size size,IntPtr source,ref Point origin,int key,ref Blend blend,int flags);
    IntPtr dc,handle,original;
    internal Bitmap Frame {get;private set;}
    internal OverlaySurface(Size size)
    {
        var h=new Header{size=Marshal.SizeOf(typeof(Header)),width=size.Width,height=-size.Height,planes=1,bitCount=32};
        IntPtr bits;
        handle=CreateDIBSection(IntPtr.Zero,ref h,0,out bits,IntPtr.Zero,0);
        if(handle==IntPtr.Zero)throw new Win32Exception(Marshal.GetLastWin32Error());
        try{
            dc=CreateCompatibleDC(IntPtr.Zero);
            if(dc==IntPtr.Zero)throw new Win32Exception();
            original=SelectObject(dc,handle);
            Frame=new Bitmap(size.Width,size.Height,size.Width*4,PixelFormat.Format32bppPArgb,bits);
        }catch{Dispose();throw;}
    }
    internal void Present(IntPtr window,Point position)
    {
        Point origin=Point.Empty;
        Size size=Frame.Size;
        var blend=new Blend{alpha=255,format=1};
        if(!UpdateLayeredWindow(window,IntPtr.Zero,ref position,ref size,dc,ref origin,0,ref blend,2))
            throw new Win32Exception(Marshal.GetLastWin32Error());
    }
    public void Dispose()
    {
        if(Frame!=null){Frame.Dispose();Frame=null;}
        if(dc!=IntPtr.Zero){SelectObject(dc,original);DeleteDC(dc);dc=IntPtr.Zero;}
        if(handle!=IntPtr.Zero){DeleteObject(handle);handle=IntPtr.Zero;}
    }
}

// Share background and outline decisions between the overlay and its preview.
internal struct CaptionPaint
{
    readonly int transparency;
    internal readonly int BackgroundAlpha;
    internal CaptionPaint(Preferences style,bool hovered)
    {
        transparency=style.AutoHideBackground && !hovered?100:style.BackgroundTransparency;
        BackgroundAlpha=(int)Math.Round(255*(100-transparency)/100.0);
    }
    internal void DrawLine(Graphics g,string text,Font font,Color color,RectangleF bounds,StringFormat format)
    {
        if(String.IsNullOrEmpty(text))return;
        if(transparency>=80){
            // Use the same GDI+ layout and font fallback for outline and fill.
            // Integer offsets keep wrapping and glyph hinting unchanged.
            int radius=Math.Max(1,Math.Min(4,(int)Math.Round(font.Size/16f)));
            bool dark=299*color.R+587*color.G+114*color.B<115000;
            using(var edge=new SolidBrush(Color.FromArgb(225,dark?Color.White:Color.Black))){
                for(int y=-radius;y<=radius;y++)
                for(int x=-radius;x<=radius;x++){
                    int distance=x*x+y*y;
                    if(distance<=radius*radius-radius || distance>radius*radius+radius)continue;
                    var offset=bounds;offset.Offset(x,y);
                    g.DrawString(text,font,edge,offset,format);
                }
            }
        }else if(transparency>=40){
            var shadow=bounds;shadow.Offset(1,1);
            using(var ink=new SolidBrush(Color.FromArgb(155,0,0,0)))g.DrawString(text,font,ink,shadow,format);
        }
        using(var ink=new SolidBrush(color))g.DrawString(text,font,ink,bounds,format);
    }
}

sealed partial class Subtitles
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd,int attribute,ref int value,int size);
    OverlaySurface surface;
    Font sourceFont,translationFont,statusFont;
    bool drawPending;
    protected override CreateParams CreateParams
    {
        get{var cp=base.CreateParams;cp.ExStyle|=0x80000;return cp;} // WS_EX_LAYERED
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        // DWM can outline even fully transparent pixels on a rounded window.
        // Apply only to the caption HWND, including after handle recreation.
        const int DWMWA_WINDOW_CORNER_PREFERENCE=33,DWMWA_BORDER_COLOR=34;
        int square=1,none=unchecked((int)0xFFFFFFFE); // DWMWCP_DONOTROUND, DWMWA_COLOR_NONE
        DwmSetWindowAttribute(Handle,DWMWA_WINDOW_CORNER_PREFERENCE,ref square,sizeof(int));
        DwmSetWindowAttribute(Handle,DWMWA_BORDER_COLOR,ref none,sizeof(int));
    }
    void StyleFonts()
    {
        if(sourceFont!=null){sourceFont.Dispose();translationFont.Dispose();statusFont.Dispose();}
        sourceFont=F(preferences.SourceFontSize,false);
        translationFont=F(preferences.TranslationFontSize,true);
        statusFont=F(18,true);
    }
    void ReleaseSurface()
    {
        if(surface!=null){surface.Dispose();surface=null;}
        if(sourceFont!=null){sourceFont.Dispose();translationFont.Dispose();statusFont.Dispose();sourceFont=null;}
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)ReleaseSurface();
        base.Dispose(disposing);
    }
    static int HeightFor(Graphics g,string text,Font font,int width,StringFormat format,int height=10000)
    {
        return Math.Max((int)Math.Ceiling(font.GetHeight(g)),(int)Math.Ceiling(
            g.MeasureString(text,font,new SizeF(width,height),format).Height));
    }
    int CaptionSpace {get{return ClientSize.Height-ToolbarHeight-U(8);}}
    int CaptionWidth {get{return Math.Max(1,ClientSize.Width-2*U(18));}}
    int RowGap {get{return U(10);}}
    long scrollAt=-1;
    bool entering;
    void StopScroll()
    {
        if(scrollAt<0)return;
        scrollAt=-1;
        anim.Interval=50;
    }
    static StringFormat CaptionFormat()
    {
        return new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit};
    }
    struct CaptionSize
    {
        internal int Main,Sub,Gap;
        internal int Height {get{return Main+Sub+Gap;}}
    }
    readonly List<CaptionSize> historySizes=new List<CaptionSize>();
    CaptionSize MeasureCaption(Graphics g,StringFormat fmt,Font main,string text,string raw)
    {
        var size=new CaptionSize{Main=HeightFor(g,text,main,CaptionWidth,fmt)};
        if(Bilingual && !String.IsNullOrWhiteSpace(raw)){
            size.Sub=HeightFor(g,raw,sourceFont,CaptionWidth,fmt);
            size.Gap=U(4);
        }
        return size;
    }
    // Queue pacing and painting must agree even after a resize, a font
    // change or a bilingual toggle. Count one gap per row, including the last.
    int CaptionCost(CaptionQueue.Frame frame)
    {
        if(surface==null)return CaptionSpace+RowGap;
        using(var g=Graphics.FromImage(surface.Frame))
        using(var fmt=CaptionFormat()){
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            return MeasureCaption(g,fmt,CanTranslate?translationFont:sourceFont,frame.Zh,frame.En).Height+RowGap;
        }
    }
    void DrawCaptions(Graphics g,CaptionPaint paint)
    {
        entering=false;
        if(String.IsNullOrEmpty(shown))return;
        Font main=!speaking?statusFont:CanTranslate?translationFont:sourceFont;
        Color source=ColorTranslator.FromHtml(preferences.SourceColor);
        Color primary=!speaking?muted:CanTranslate?ColorTranslator.FromHtml(preferences.TranslationColor):source;
        int inset=U(18),w=CaptionWidth,space=CaptionSpace;
        using(var fmt=CaptionFormat()){
            var current=MeasureCaption(g,fmt,main,shown,speaking?original:null);
            // Only the active row may be shortened. Always reserve a full
            // line for each language before sharing the remaining height.
            bool clipped=current.Height>space;
            if(clipped){
                int allowed=space-current.Gap;
                int minFirst=(int)Math.Ceiling(main.GetHeight(g))+2;
                int minSub=current.Sub>0?(int)Math.Ceiling(sourceFont.GetHeight(g))+2:0;
                int sub=Math.Max(minSub,allowed*current.Sub/(current.Main+current.Sub));
                int limit=Math.Max(minFirst,allowed-Math.Min(sub,current.Sub));
                // GDI+ draws only whole lines. Use their actual heights so
                // spare pixels don't become extra padding inside one language.
                current.Main=HeightFor(g,shown,main,w,fmt,limit);
                if(current.Sub>0){
                    current.Sub=HeightFor(g,original,sourceFont,w,fmt,allowed-current.Main);
                    if(allowed-current.Sub>limit)
                        current.Main=HeightFor(g,shown,main,w,fmt,allowed-current.Sub);
                }
            }
            // Measure the complete rows that fit before centering the stack.
            // During a scroll keep the outgoing rows for the old layout too.
            historySizes.Clear();
            int used=current.Height,oldHeight=0,visible=0;
            for(int i=0;speaking && !clipped && i<captions.History.Count;i++){
                var previous=captions.History[i];
                var size=MeasureCaption(g,fmt,main,previous.Zh,previous.En);
                int height=oldHeight+(i==0?0:RowGap)+size.Height;
                if(height>space)break;
                if(height+RowGap+current.Height<=space){
                    used=height+RowGap+current.Height;
                    visible++;
                }else if(scrollAt<0 || visible==0)break;
                oldHeight=height;
                historySizes.Add(size);
            }
            int panel=ClientSize.Height-ToolbarHeight;
            int start=ToolbarHeight+(panel-used+1)/2;
            int top=start+used-current.Height;
            var state=g.Save();
            if(scrollAt>=0 && visible>0){
                // Interpolate both edges. When the stack grows, the previous
                // rows start at their old center and move up only half a row.
                double left=Math.Max(0,1-(StreamSegments.Now-scrollAt)/160.0);
                left*=left;
                int oldStart=ToolbarHeight+(panel-oldHeight+1)/2;
                int oldBottom=oldStart+oldHeight;
                int clipTop=start+(int)Math.Round((oldStart-start)*left);
                int clipBottom=start+used+(int)Math.Round((oldBottom-start-used)*left);
                top+=(int)Math.Round((oldBottom+RowGap-top)*left);
                entering=clipBottom-top<main.GetHeight(g)/2;
                g.SetClip(new Rectangle(0,clipTop,ClientSize.Width,clipBottom-clipTop));
                if(left>0)visible=historySizes.Count;
                else StopScroll();
            }else{
                StopScroll();
                g.SetClip(new Rectangle(0,ToolbarHeight,ClientSize.Width,panel));
            }
            int bottom=top-RowGap;
            for(int i=0;i<visible;i++){
                var previous=captions.History[i];
                var size=historySizes[i];
                int y=bottom-size.Height;
                int alpha=i==0?224:196;
                paint.DrawLine(g,previous.Zh,main,Color.FromArgb(alpha,primary),
                    new RectangleF(inset,y,w,size.Main),fmt);
                if(size.Sub>0)paint.DrawLine(g,previous.En,sourceFont,Color.FromArgb(alpha,source),
                    new RectangleF(inset,y+size.Main+size.Gap,w,size.Sub),fmt);
                bottom=y-RowGap;
            }
            paint.DrawLine(g,shown,main,primary,new RectangleF(inset,top,w,current.Main),fmt);
            if(current.Sub>0)paint.DrawLine(g,original,sourceFont,source,
                new RectangleF(inset,top+current.Main+current.Gap,w,current.Sub),fmt);
            g.Restore(state);
        }
    }
    void DrawOverlay(Bitmap image)
    {
        using(var g=Graphics.FromImage(image)){
            g.Clear(Color.Transparent);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            var paint=new CaptionPaint(preferences,toolbarVisible);
            // Only an interactive panel needs a hit surface at 100% transparency.
            int alpha=toolbarVisible?Math.Max(1,paint.BackgroundAlpha):paint.BackgroundAlpha;
            if(alpha>0){
                using(var bg=new SolidBrush(Color.FromArgb(alpha,BackColor)))
                    g.FillRectangle(bg,0,ToolbarHeight,ClientSize.Width,ClientSize.Height-ToolbarHeight);
            }
            DrawCaptions(g,paint);
            if(!toolbarVisible)return;
            // Keep controls legible even when the caption backdrop is clear.
            const int barAlpha=240;
            g.SetClip(new Rectangle(0,0,ClientSize.Width,ToolbarHeight));
            using(var bar=new SolidBrush(Color.FromArgb(barAlpha,23,29,37)))
                g.FillRectangle(bar,0,0,ClientSize.Width,ToolbarHeight);
            using(var border=new Pen(Color.FromArgb(barAlpha/5,134,151,170)))
                g.DrawLine(border,U(12),ToolbarHeight-1,ClientSize.Width-U(12),ToolbarHeight-1);
            using(var divider=new Pen(Color.FromArgb(104,115,134,155),Math.Max(1f,scale))){
                int y=ToolbarHeight/2;
                int left=(model.Right+settings.Left)/2,right=(bilingual.Right+pause.Left)/2;
                g.DrawLine(divider,left,y-U(8),left,y+U(8));
                g.DrawLine(divider,right,y-U(8),right,y+U(8));
            }
            foreach(var button in toolbar){
                var state=g.Save();
                g.TranslateTransform(button.Left,button.Top);
                button.DrawFace(g);g.Restore(state);
            }
            g.ResetClip();
            // A small corner grip makes free resizing discoverable.
            using(var pen=new Pen(Color.FromArgb(150,muted),Math.Max(1f,scale))){
                foreach(int n in new[]{5,9,13})
                    g.DrawLine(pen,Width-U(n+4),Height-U(4),Width-U(4),Height-U(n+4));
            }
        }
    }
    void PaintOverlay()
    {
        if(exiting || !Visible || !IsHandleCreated || Width<=0 || Height<=0)return;
        drawPending=false;
        if(surface==null || surface.Frame.Size!=ClientSize){
            if(surface!=null)surface.Dispose();
            surface=new OverlaySurface(ClientSize);
        }
        DrawOverlay(surface.Frame);
        surface.Present(Handle,Location);
        if(pendingPaint!=null && !entering){LatencyProbe.Paint(pendingPaint,shown);pendingPaint=null;}
    }
}
