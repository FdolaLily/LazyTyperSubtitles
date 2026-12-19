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

sealed partial class Subtitles
{
    OverlaySurface surface;
    Font sourceFont,translationFont,statusFont;
    bool drawPending;
    protected override CreateParams CreateParams
    {
        get{var cp=base.CreateParams;cp.ExStyle|=0x80000;return cp;} // WS_EX_LAYERED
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
    void DrawLine(Graphics g,string text,Font font,Color color,RectangleF bounds,StringFormat format)
    {
        if(String.IsNullOrEmpty(text))return;
        if(preferences.BackgroundTransparency>=40){
            var shadow=bounds;shadow.Offset(1,1);
            using(var ink=new SolidBrush(Color.FromArgb(155,0,0,0)))g.DrawString(text,font,ink,shadow,format);
        }
        using(var ink=new SolidBrush(color))g.DrawString(text,font,ink,bounds,format);
    }
    void DrawCaptions(Graphics g)
    {
        bool second=speaking && Bilingual && !String.IsNullOrWhiteSpace(original);
        bool sourceOnly=speaking && !CanTranslate;
        Font main=!speaking?statusFont:sourceOnly?sourceFont:translationFont;
        Color sourceColor=ColorTranslator.FromHtml(preferences.SourceColor);
        Color primary=!speaking?muted:sourceOnly?sourceColor:ColorTranslator.FromHtml(preferences.TranslationColor);
        int inset=U(159),w=Math.Max(1,Width-inset*2),gap=second?U(5):0,allowed=Height-U(10)-gap;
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
            int top=(Height-first-sub-gap)/2;
            DrawLine(g,shown,main,primary,new RectangleF(inset,top,w,first),fmt);
            if(second)DrawLine(g,original,sourceFont,sourceColor,new RectangleF(inset,top+first+gap,w,sub),fmt);
        }
    }
    void DrawOverlay(Bitmap image)
    {
        using(var g=Graphics.FromImage(image)){
            g.Clear(Color.Transparent);
            g.TextRenderingHint=TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode=SmoothingMode.AntiAlias;
            int alpha=(int)Math.Round(255*(100-preferences.BackgroundTransparency)/100.0);
            // Fully transparent pixels pass mouse input through layered windows.
            // Preserve a one-alpha hit surface so even an empty panel can move.
            using(var bg=new SolidBrush(Color.FromArgb(Math.Max(1,alpha),BackColor)))
                g.FillRectangle(bg,ClientRectangle);
            DrawCaptions(g);
            foreach(var button in new[]{model,settings,bilingual,pause,quit}){
                if(button==bilingual && !CanTranslate)continue;
                var state=g.Save();
                g.TranslateTransform(button.Left,button.Top);
                button.DrawFace(g);g.Restore(state);
            }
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
