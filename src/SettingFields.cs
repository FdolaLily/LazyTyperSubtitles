using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal sealed partial class CaptionSettings
{
    static readonly Color Edge=Color.FromArgb(68,84,102), Hover=Color.FromArgb(53,66,82),
        Disabled=Color.FromArgb(123,139,157);

    static void Chevron(Graphics g,float x,float y,float radius,bool up,Color color)
    {
        var previous=g.SmoothingMode;
        g.SmoothingMode=SmoothingMode.AntiAlias;
        float dy=(up?-1:1)*radius*.35f;
        using(var pen=new Pen(color,Math.Max(1.3f,radius*.38f))){
            pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
            g.DrawLines(pen,new[]{new PointF(x-radius,y-dy),new PointF(x,y+dy),new PointF(x+radius,y-dy)});
        }
        g.SmoothingMode=previous;
    }

    // Keep native selection, keyboard search and accessibility. Draw the
    // closed field as one surface instead of the system's separate button.
    sealed class LanguagePicker : ComboBox
    {
        [StructLayout(LayoutKind.Sequential)]
        struct ComboInfo
        {
            internal int size;
            internal Rectangle itemBounds,buttonBounds;
            internal int buttonState;
            internal IntPtr combo,edit,list;
        }
        [DllImport("user32.dll")] static extern bool GetComboBoxInfo(IntPtr combo,ref ComboInfo info);
        [DllImport("uxtheme.dll",CharSet=CharSet.Unicode)] static extern int SetWindowTheme(IntPtr window,string app,string classes);

        bool hot;
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            // The popup is a separate native window with its own scroll bar.
            var info=new ComboInfo{size=Marshal.SizeOf(typeof(ComboInfo))};
            if(GetComboBoxInfo(Handle,ref info) && info.list!=IntPtr.Zero)
                SetWindowTheme(info.list,"DarkMode_Explorer",null);
        }
        internal LanguagePicker()
        {
            SetStyle(ControlStyles.UserPaint|ControlStyles.ResizeRedraw|
                ControlStyles.OptimizedDoubleBuffer|ControlStyles.AllPaintingInWmPaint,true);
            Cursor=Cursors.Hand;
        }
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnDropDown(EventArgs e){base.OnDropDown(e);Invalidate();}
        protected override void OnDropDownClosed(EventArgs e){base.OnDropDownClosed(e);Invalidate();}
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            bool active=Focused || DroppedDown;
            int h=ClientSize.Height,w=ClientSize.Width;
            g.Clear(hot?Hover:Surface);
            ControlPaint.DrawBorder(g,ClientRectangle,active?Mint:Edge,ButtonBorderStyle.Solid);
            var bounds=new Rectangle(h/3,0,w-h-h/3,h);
            TextRenderer.DrawText(g,Text,Font,bounds,Ink,TextFormatFlags.Left|TextFormatFlags.NoPadding|
                TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis|TextFormatFlags.SingleLine);
            Chevron(g,w-h*.52f,(h-1)*.5f,h*.12f,DroppedDown,active?Mint:Muted);
        }
    }

    sealed class SettingCheck : CheckBox
    {
        bool hot;
        protected override void OnMouseEnter(EventArgs e){hot=true;Invalidate();base.OnMouseEnter(e);}
        protected override void OnMouseLeave(EventArgs e){hot=false;Invalidate();base.OnMouseLeave(e);}
        protected override void OnPaint(PaintEventArgs e)
        {
            var g=e.Graphics;
            g.Clear(Parent.BackColor);
            int size=(int)Math.Round(Height*.50f),top=(Height-size)/2;
            var square=new Rectangle(1,top,size,size);
            bool focus=Focused && ShowFocusCues;
            Color ink=Enabled?Ink:Disabled;
            Color accent=Enabled?Mint:Disabled;
            using(var fill=new SolidBrush(Checked?accent:hot&&Enabled?Hover:Surface))g.FillRectangle(fill,square);
            if(!Checked)ControlPaint.DrawBorder(g,square,(hot||focus)&&Enabled?Mint:Disabled,ButtonBorderStyle.Solid);
            else{
                var prior=g.SmoothingMode;g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var pen=new Pen(Dark,Math.Max(1.5f,size*.13f))){
                    pen.LineJoin=LineJoin.Round;pen.StartCap=pen.EndCap=LineCap.Round;
                    g.DrawLines(pen,new[]{new PointF(1+size*.21f,top+size*.50f),
                        new PointF(1+size*.42f,top+size*.71f),new PointF(1+size*.77f,top+size*.31f)});
                }
                g.SmoothingMode=prior;
            }
            int x=size+Height/3;
            TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Width-x,Height),ink,
                TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding|TextFormatFlags.SingleLine|TextFormatFlags.VerticalCenter);
            if(focus)ControlPaint.DrawFocusRectangle(g,Rectangle.Inflate(square,1,2),Mint,Parent.BackColor);
        }
    }

    sealed class DurationPicker : NumericUpDown
    {
        internal DurationPicker()
        {
            foreach(Control part in Controls){
                if(part is TextBoxBase)continue;
                part.Paint+=PaintArrows;
                part.MouseMove+=delegate{part.Invalidate();};
                part.MouseLeave+=delegate{part.Invalidate();};
                part.EnabledChanged+=delegate{part.Invalidate();};
            }
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            ControlPaint.DrawBorder(e.Graphics,ClientRectangle,ContainsFocus?Mint:Edge,ButtonBorderStyle.Solid);
        }
        void PaintArrows(object sender,PaintEventArgs e)
        {
            var buttons=(Control)sender;
            Point pos=buttons.PointToClient(Cursor.Position);
            bool hot=Enabled && buttons.ClientRectangle.Contains(pos);
            int w=buttons.Width,h=buttons.Height;
            e.Graphics.Clear(Surface);
            for(int i=0;i<2;i++){
                bool selected=hot && (pos.Y<h/2 ? 0:1)==i;
                if(selected)using(var brush=new SolidBrush(Hover))
                    e.Graphics.FillRectangle(brush,0,i*h/2,w,(h+1)/2);
                Chevron(e.Graphics,(w-1)*.5f,h*(.25f+.5f*i)-.5f,Math.Min(w*.22f,h*.155f),
                    i==0,!Enabled?Disabled:selected?Mint:Muted);
            }
        }
    }
}
