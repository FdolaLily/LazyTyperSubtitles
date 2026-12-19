using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// Keep recording visible even in tray-only mode. This indicator never takes
// the caret and never displays the dictated words on screen.
internal sealed class VoiceNotice : Form
{
    readonly float scale;
    readonly Font face;
    string message;
    int level;
    bool warning,displayed;
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int w,int h,uint flags);
    int U(int n){return (int)Math.Round(n*scale);}
    protected override bool ShowWithoutActivation {get{return true;}}
    protected override CreateParams CreateParams
    {
        get{var cp=base.CreateParams;cp.ExStyle|=0x08000000|0x80|0x20;return cp;}
    }
    internal VoiceNotice(float scale)
    {
        this.scale=scale;
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.None;
        ShowInTaskbar=false;
        StartPosition=FormStartPosition.Manual;
        DoubleBuffered=true;
        BackColor=Color.FromArgb(24,31,40);
        ForeColor=Color.FromArgb(239,244,249);
        face=new Font("Microsoft YaHei UI",14*scale,FontStyle.Regular,GraphicsUnit.Pixel);
    }
    internal void Display(string text,int peak=0,bool error=false)
    {
        int next=(int)Math.Min(12,Math.Sqrt(peak)/7);
        if(!displayed || text!=message){
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            int width=Math.Min(area.Width-U(16),Math.Max(U(270),TextRenderer.MeasureText(text,face).Width+U(70)));
            int height=U(48);
            AccessibleName=message=text;
            // Form.Show can activate a new top-level form even with
            // ShowWithoutActivation. Show and resize in one nonactivating call.
            const uint NoActivate=0x10,ShowWindow=0x40;
            displayed=SetWindowPos(Handle,new IntPtr(-1),area.X+(area.Width-width)/2,
                area.Bottom-height-U(64),width,height,NoActivate|ShowWindow);
        }else if(warning==error && level==next)return;
        warning=error;level=next;
        Invalidate();
    }
    internal void Dismiss()
    {
        if(!displayed)return;
        const uint HideWindow=0x80,NoActivate=0x10,NoZOrder=4,NoMove=2,NoSize=1;
        SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,HideWindow|NoActivate|NoZOrder|NoMove|NoSize);
        displayed=false;
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        int y=Height/2;
        using(var pen=new Pen(warning?Color.FromArgb(255,180,128):Color.FromArgb(105,229,189),U(3))){
            pen.StartCap=pen.EndCap=LineCap.Round;
            for(int i=-2;i<=2;i++){
                int x=U(29+5*i),h=U(2+(2-Math.Abs(i))*(3+level)/3);
                g.DrawLine(pen,x,y-h,x,y+h);
            }
        }
        TextRenderer.DrawText(g,message,face,new Rectangle(U(51),0,Width-U(60),Height),ForeColor,
            TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing)face.Dispose();
        base.Dispose(disposing);
    }
}
