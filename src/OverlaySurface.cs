using System;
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
    static int HeightFor(Graphics g,string text,Font font,int width,StringFormat format)
    {
        return Math.Max((int)Math.Ceiling(font.GetHeight(g)),(int)Math.Ceiling(
            g.MeasureString(text,font,new SizeF(width,10000),format).Height));
    }
    void DrawCaptions(Graphics g,CaptionPaint paint)
    {
        bool second=speaking && Bilingual && !String.IsNullOrWhiteSpace(original);
        bool sourceOnly=speaking && !CanTranslate;
        Font main=!speaking?statusFont:sourceOnly?sourceFont:translationFont;
        Color sourceColor=ColorTranslator.FromHtml(preferences.SourceColor);
        Color primary=!speaking?muted:sourceOnly?sourceColor:ColorTranslator.FromHtml(preferences.TranslationColor);
        int inset=U(18),w=Math.Max(1,ClientSize.Width-2*inset);
        int gap=second?U(4):0,allowed=ClientSize.Height-ToolbarHeight-U(8)-gap;
        using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
            Trimming=StringTrimming.EllipsisCharacter,FormatFlags=StringFormatFlags.LineLimit}){
            int first=HeightFor(g,shown,main,w,fmt);
            int sub=second?HeightFor(g,original,sourceFont,w,fmt):0;
            if(first+sub>allowed){
                int minFirst=(int)Math.Ceiling(main.GetHeight(g))+2;
                int minSub=second?(int)Math.Ceiling(sourceFont.GetHeight(g))+2:0;
                sub=Math.Min(sub,Math.Max(minSub,Math.Min(allowed-minFirst,allowed*sub/(first+sub))));
                first=Math.Min(first,Math.Max(minFirst,allowed-sub));
                if(second)sub=Math.Min(allowed-first,HeightFor(g,original,sourceFont,w,fmt));
            }
            int top=ToolbarHeight+(ClientSize.Height-ToolbarHeight-first-sub-gap)/2;
            paint.DrawLine(g,shown,main,primary,new RectangleF(inset,top,w,first),fmt);
            if(second)paint.DrawLine(g,original,sourceFont,sourceColor,new RectangleF(inset,top+first+gap,w,sub),fmt);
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
        if(pendingPaint!=null){LatencyProbe.Paint(pendingPaint,shown);pendingPaint=null;}
    }
}
