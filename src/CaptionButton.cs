using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

// Vector shapes use the same physical centre in both caption modes. Do not
// align pause, play or close by the font baseline of unrelated Unicode glyphs.
internal sealed class CaptionButton : Button
{
    public enum Part { Model, Settings, Pin, Languages, Pause, Close }
    static readonly Color Mint=Color.FromArgb(107,235,193), Normal=Color.FromArgb(211,221,232);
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
    protected override void OnGotFocus(EventArgs e) {base.OnGotFocus(e);Invalidate();}
    protected override void OnLostFocus(EventArgs e) {base.OnLostFocus(e);Invalidate();}
    protected override void OnPaint(PaintEventArgs e)
    {
        DrawFace(e.Graphics);
    }
    static void Rounded(Graphics g,RectangleF r,float radius,Color fill,Color border)
    {
        using(var shape=new GraphicsPath()){
            float d=2*radius;
            shape.AddArc(r.Left,r.Top,d,d,180,90);
            shape.AddArc(r.Right-d,r.Top,d,d,270,90);
            shape.AddArc(r.Right-d,r.Bottom-d,d,d,0,90);
            shape.AddArc(r.Left,r.Bottom-d,d,d,90,90);
            shape.CloseFigure();
            using(var brush=new SolidBrush(fill))g.FillPath(brush,shape);
            if(border.A!=0)using(var pen=new Pen(border))g.DrawPath(pen,shape);
        }
    }
    internal void DrawFace(Graphics g)
    {
        g.SmoothingMode=SmoothingMode.AntiAlias;
        bool focus=Focused && ShowFocusCues;
        bool hot=Enabled && (over || focus);
        bool selected=Active && (part==Part.Pin || part==Part.Languages);
        float x=(Width-1)*.5f,y=(Height-1)*.5f,u=Height/33f;
        if(hot || selected){
            Color fill=part==Part.Close ? (down?Color.FromArgb(163,46,59):Color.FromArgb(198,62,77)) :
                selected ? (hot?Color.FromArgb(37,92,82):Color.FromArgb(26,67,62)) :
                down?Color.FromArgb(58,73,92):Color.FromArgb(44,55,70);
            float edge=1.5f*u;
            Rounded(g,new RectangleF(edge,edge,Width-1-2*edge,Height-1-2*edge),8*u,fill,
                focus?Mint:Color.Transparent);
        }
        Color ink=!Enabled?Color.FromArgb(96,110,128):selected?Mint:hot?Color.White:Normal;
        using (var pen=new Pen(ink,1.75f*u))
        using (var brush=new SolidBrush(ink))
        {
            pen.StartCap=pen.EndCap=LineCap.Round;
            pen.LineJoin=LineJoin.Round;
            if(part==Part.Close)
            {
                float d=5.25f*u;
                g.DrawLine(pen,x-d,y-d,x+d,y+d);
                g.DrawLine(pen,x-d,y+d,x+d,y-d);
            }
            else if(part==Part.Pin)
            {
                var state=g.Save();
                g.TranslateTransform(x,y);
                g.RotateTransform(38);
                g.DrawLine(pen,-4.6f*u,-7.8f*u,4.6f*u,-7.8f*u);
                g.DrawLines(pen,new[]{new PointF(-3.3f*u,-7.8f*u),new PointF(-3.3f*u,-2*u),
                    new PointF(-6*u,1.4f*u),new PointF(-6*u,2.2f*u),new PointF(6*u,2.2f*u),
                    new PointF(6*u,1.4f*u),new PointF(3.3f*u,-2*u),new PointF(3.3f*u,-7.8f*u)});
                g.DrawLine(pen,0,2.2f*u,0,8.7f*u);
                g.Restore(state);
            }
            else if(part==Part.Languages)
            {
                // Draw both scripts as strokes so fallback fonts cannot shift the icon.
                g.DrawLine(pen,x-8.5f*u,y-5*u,x+1.8f*u,y-5*u);
                g.DrawLine(pen,x-3.6f*u,y-7.8f*u,x-3.6f*u,y-5*u);
                g.DrawBezier(pen,x-.5f*u,y-5*u,x-1.3f*u,y-.6f*u,x-5*u,y+2*u,x-8.1f*u,y+3.5f*u);
                g.DrawBezier(pen,x-6.4f*u,y-2.6f*u,x-5.6f*u,y-.5f*u,x-3.6f*u,y+1.9f*u,x-.8f*u,y+3.1f*u);
                g.DrawLines(pen,new[]{new PointF(x+.2f*u,y+7.6f*u),new PointF(x+4.3f*u,y-2.4f*u),
                    new PointF(x+8.5f*u,y+7.6f*u)});
                g.DrawLine(pen,x+1.6f*u,y+4.3f*u,x+7.1f*u,y+4.3f*u);
            }
            else if(part==Part.Settings)
            {
                for(int i=-1;i<=1;i++)
                {
                    float row=y+5.8f*i*u, knob=x+(i==0?3.2f:-3.1f)*u;
                    g.DrawLine(pen,x-7.4f*u,row,x+7.4f*u,row);
                    g.FillEllipse(brush,knob-2.2f*u,row-2.2f*u,4.4f*u,4.4f*u);
                }
            }
            else if(part==Part.Pause)
            {
                if(Active){
                    brush.Color=Mint;
                    g.FillPolygon(brush,new[]{new PointF(x-4.5f*u,y-7*u),new PointF(x+7*u,y),new PointF(x-4.5f*u,y+7*u)});
                }else{
                    pen.Width=3*u;
                    foreach(int k in new[]{-1,1})g.DrawLine(pen,x+k*3.6f*u,y-5.1f*u,x+k*3.6f*u,y+5.1f*u);
                }
            }
            else
            {
                Rectangle text=ClientRectangle;
                pen.Color=Active?Mint:ink;
                pen.Width=2.3f*u;
                for(int i=0;i<5;i++)
                {
                    float xi=(7+4*i)*u;
                    float amount=(float)Math.Min(1,Math.Sqrt(Math.Max(0,Level))/31);
                    float d=u*(1.4f+(i==2 ? 4.5f : (i%2==1 ? 2.4f : 0))+
                        amount*(float)(1.3+1.2*Math.Cos(i*1.7+Level*.003)));
                    g.DrawLine(pen,xi,y-d,xi,y+d);
                }
                float arrow=Width-u*9;
                pen.Color=ink;
                pen.Width=1.5f*u;
                g.DrawLines(pen,new[]{new PointF(arrow-3.3f*u,y-1.6f*u),new PointF(arrow,y+1.7f*u),new PointF(arrow+3.3f*u,y-1.6f*u)});
                text.X=(int)(26*u); text.Width=Width-text.X-(int)(16*u);
                using(var format=StringFormat.GenericTypographic){
                    format.Alignment=StringAlignment.Center;
                    format.LineAlignment=StringAlignment.Center;
                    format.FormatFlags=StringFormatFlags.NoWrap;
                    format.Trimming=StringTrimming.EllipsisCharacter;
                    float length=g.MeasureString(Text,Font,PointF.Empty,format).Width;
                    if(length>text.Width){
                        using(var fitted=new Font(Font.FontFamily,Math.Max(10*u,Font.Size*(text.Width-1)/length),
                            Font.Style,GraphicsUnit.Pixel))g.DrawString(Text,fitted,brush,text,format);
                    }else g.DrawString(Text,Font,brush,text,format);
                }
            }
        }
    }
}
