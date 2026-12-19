using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Vector shapes use the same physical centre in both caption modes. Do not
// align pause, play or close by the font baseline of unrelated Unicode glyphs.
internal sealed class CaptionButton : Button
{
    public enum Part { Model, Languages, Settings, Pause, Close }
    readonly Part part;
    public bool Active;
    public int Level;
    bool over, down;
    public CaptionButton(Part value)
    {
        part=value;
        FlatStyle=FlatStyle.Flat;
        FlatAppearance.BorderSize=0;
        Cursor=Cursors.Hand;
        TabStop=true;
        UseVisualStyleBackColor=false;
        SetStyle(ControlStyles.OptimizedDoubleBuffer|ControlStyles.UserPaint|ControlStyles.ResizeRedraw,true);
    }
    protected override void OnMouseEnter(EventArgs e) {over=true; Invalidate(); base.OnMouseEnter(e);}
    protected override void OnMouseLeave(EventArgs e) {over=down=false; Invalidate(); base.OnMouseLeave(e);}
    protected override void OnMouseDown(MouseEventArgs e) {down=true; Invalidate(); base.OnMouseDown(e);}
    protected override void OnMouseUp(MouseEventArgs e) {down=false; Invalidate(); base.OnMouseUp(e);}
    protected override void OnPaint(PaintEventArgs e)
    {
        DrawFace(e.Graphics);
    }
    internal void DrawFace(Graphics g)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        bool hot=over || (Focused && ShowFocusCues);
        if(hot)using(var fill=new SolidBrush(part==Part.Close?Color.FromArgb(182,57,70):
            down ? Color.FromArgb(60,73,89) : Color.FromArgb(42,51,63)))g.FillRectangle(fill,ClientRectangle);
        float x=(Width-1)*0.5f, y=(Height-1)*0.5f, u=Height/34f;
        Color ink=hot ? Color.White : Active ? Color.FromArgb(97,226,183) : Color.FromArgb(204,214,227);
        using (var pen=new Pen(ink,1.6f*u))
        using (var brush=new SolidBrush(ink))
        {
            pen.StartCap=pen.EndCap=LineCap.Round;
            pen.LineJoin=LineJoin.Round;
            if(part==Part.Close)
            {
                float d=4.6f*u;
                g.DrawLine(pen,x-d,y-d,x+d,y+d);
                g.DrawLine(pen,x-d,y+d,x+d,y-d);
            }
            else if(part==Part.Settings)
            {
                for(int i=-1;i<=1;i++)
                {
                    float row=y+5.4f*i*u, knob=x+(i==0?3.2f:-2.8f)*u;
                    g.DrawLine(pen,x-7.4f*u,row,x+7.4f*u,row);
                    g.FillEllipse(brush,knob-2.2f*u,row-2.2f*u,4.4f*u,4.4f*u);
                }
            }
            else if(part==Part.Pause)
            {
                if(Active)
                    g.FillPolygon(brush,new[]{new PointF(x-4*u,y-6*u),new PointF(x+6*u,y),new PointF(x-4*u,y+6*u)});
                else
                    foreach(int k in new[]{-1,1})
                        g.FillRectangle(brush,x+k*3.3f*u-1.3f*u,y-5.5f*u,2.6f*u,11*u);
            }
            else
            {
                Rectangle text=ClientRectangle;
                if(part==Part.Model)
                {
                    pen.Width=2.3f*u;
                    for(int i=0;i<5;i++)
                    {
                        float xi=(7+4*i)*u;
                        float amount=(float)Math.Min(1,Math.Sqrt(Math.Max(0,Level))/31);
                        float d=u*(1.4f+(i==2 ? 4.5f : (i%2==1 ? 2.4f : 0))+
                            amount*(float)(1.3+1.2*Math.Cos(i*1.7+Level*.003)));
                        g.DrawLine(pen,xi,y-d,xi,y+d);
                    }
                    float arrow=Width-u*10;
                    pen.Width=1.5f*u;
                    g.DrawLines(pen,new[]{new PointF(arrow-3.3f*u,y-1.6f*u),new PointF(arrow,y+1.7f*u),new PointF(arrow+3.3f*u,y-1.6f*u)});
                    text.X=(int)(28*u); text.Width=Width-text.X-(int)(18*u);
                }
                using(var format=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                    FormatFlags=StringFormatFlags.NoWrap,Trimming=StringTrimming.EllipsisCharacter})
                    g.DrawString(Text,Font,brush,text,format);
            }
        }
    }
}
