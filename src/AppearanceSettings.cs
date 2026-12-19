using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

internal sealed partial class CaptionSettings
{
    readonly DurationPicker translationSize=new DurationPicker(),sourceSize=new DurationPicker(),
        transparency=new DurationPicker();
    readonly ColorChoice translationColor=new ColorChoice(),sourceColor=new ColorChoice();
    readonly CheckBox autoHideBackground=new SettingCheck();
    BilingualSample sample;
    bool initializing;

    void BuildAppearance()
    {
        LabelAt("双语预览",24,15,152);
        sample=Place(new BilingualSample(values,scale){AccessibleName="双语效果预览"},24,45,474,158);
        AppearanceRow("译文",translationSize,translationColor,218);
        AppearanceRow("原文",sourceSize,sourceColor,264);
        Place(new Panel{BackColor=Surface},24,316,474,1);
        LabelAt("背景透明度",24,330,100);
        Number(transparency,"背景透明度百分比",0,100,406,330,72);
        Place(new OpacityTrack(transparency){AccessibleName="背景透明度滑杆"},129,325,256,34);
        LabelAt("%",483,330,22,true);
        LabelAt("不透明",129,354,104,true);
        LabelAt("完全透明",270,354,115,true).TextAlign=ContentAlignment.MiddleRight;
        Check(autoHideBackground,"鼠标移出时隐藏背景",values.AutoHideBackground,24,381,474);
        Hint(autoHideBackground,"取消勾选后，字幕背景保持设定的透明度，工具栏仍会自动隐藏。");
        autoHideBackground.CheckedChanged+=delegate{ReadAppearance();};
        transparency.Enter+=delegate{sample.Adjusting(true);};
        transparency.Leave+=delegate{sample.Adjusting(false);};
        var restore=ActionButton("恢复默认外观",24,435,139);
        restore.Click+=delegate{SetAppearance(new Preferences());};
        SetAppearance(values);
    }

    void Number(DurationPicker field,string name,int min,int max,int x,int y,int width)
    {
        field.AccessibleName=name;
        field.Minimum=min;field.Maximum=max;
        field.Font=normal;field.ForeColor=Ink;field.BackColor=Surface;
        field.BorderStyle=BorderStyle.FixedSingle;
        field.TextAlign=HorizontalAlignment.Center;
        Place(field,x,y,width,28);
        field.ValueChanged+=delegate{ReadAppearance();};
    }

    void AppearanceRow(string name,DurationPicker size,ColorChoice color,int y)
    {
        LabelAt(name,24,y+5,72);
        LabelAt("字号",129,y+5,43,true);
        Number(size,name+"字号",10,64,175,y+5,83);
        LabelAt("颜色",287,y+5,43,true);
        color.AccessibleName=name+"颜色";
        color.Font=normal;
        Place(color,331,y,167,34);
        color.TextChanged+=delegate{color.Invalidate();ReadAppearance();};
        color.Click+=delegate{
            using(var picker=new ColorDialog{Color=ColorTranslator.FromHtml(color.Text),FullOpen=true}){
                if(picker.ShowDialog(this)!=DialogResult.OK)return;
                Color chosen=picker.Color;
                color.Text=String.Format("#{0:X2}{1:X2}{2:X2}",chosen.R,chosen.G,chosen.B);
            }
        };
    }

    void SetAppearance(Preferences style)
    {
        initializing=true;
        try{
            translationSize.Value=style.TranslationFontSize;
            sourceSize.Value=style.SourceFontSize;
            translationColor.Text=style.TranslationColor;
            sourceColor.Text=style.SourceColor;
            transparency.Value=style.BackgroundTransparency;
            autoHideBackground.Checked=style.AutoHideBackground;
        }
        finally{initializing=false;}
        ReadAppearance();
    }

    void ReadAppearance()
    {
        if(initializing || sample==null)return;
        values.TranslationFontSize=(int)translationSize.Value;
        values.SourceFontSize=(int)sourceSize.Value;
        values.TranslationColor=translationColor.Text;
        values.SourceColor=sourceColor.Text;
        values.BackgroundTransparency=(int)transparency.Value;
        values.AutoHideBackground=autoHideBackground.Checked;
        sample.Invalidate();
    }

    // A fixed sample keeps changes to each line visible even in source-only
    // mode. Draw the scenery first and alpha blend only the caption backdrop.
    sealed class BilingualSample : Control
    {
        readonly Preferences style;
        readonly float scale;
        bool hovered,adjusting;
        internal BilingualSample(Preferences style,float scale)
        {
            this.style=style;this.scale=scale;
            DoubleBuffered=true;TabStop=false;AccessibleRole=AccessibleRole.Graphic;
            AccessibleDescription="译文：这局我们赢了！ 原文：We won this round!";
            MouseEnter+=delegate{hovered=true;Invalidate();};
            MouseLeave+=delegate{hovered=false;Invalidate();};
        }
        internal void Adjusting(bool value){adjusting=value;Invalidate();}

        static void Scenery(Graphics g,Rectangle area)
        {
            var state=g.Save();
            g.SmoothingMode=SmoothingMode.AntiAlias;
            using(var sky=new LinearGradientBrush(area,Color.FromArgb(50,76,117),Color.FromArgb(242,152,105),90f))
                g.FillRectangle(sky,area);
            g.ScaleTransform(area.Width/474f,area.Height/158f);
            using(var sun=new SolidBrush(Color.FromArgb(255,216,162)))g.FillEllipse(sun,360,19,34,34);
            using(var ridge=new SolidBrush(Color.FromArgb(71,80,111))){
                g.FillPolygon(ridge,new[]{new Point(0,65),new Point(65,25),new Point(146,82),
                    new Point(220,63),new Point(303,96),new Point(371,74),new Point(439,32),
                    new Point(475,56),new Point(475,159),new Point(0,159)});
                ridge.Color=Color.FromArgb(36,57,80);
                g.FillPolygon(ridge,new[]{new Point(0,70),new Point(80,102),new Point(112,94),
                    new Point(231,131),new Point(351,99),new Point(389,91),new Point(475,63),
                    new Point(475,159),new Point(0,159)});
                ridge.Color=Color.FromArgb(20,38,54);
                g.FillPolygon(ridge,new[]{new Point(0,93),new Point(92,116),new Point(179,145),
                    new Point(275,150),new Point(407,113),new Point(475,86),new Point(475,159),new Point(0,159)});
            }
            g.Restore(state);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            Scenery(g,ClientRectangle);
            // Fit the example uniformly when both sizes are at their maximum.
            float factor=Math.Min(scale,(Height-20*scale)/(1.44f*(style.TranslationFontSize+style.SourceFontSize)));
            using(var translated=new Font("Microsoft YaHei UI",style.TranslationFontSize*factor,FontStyle.Bold,GraphicsUnit.Pixel))
            using(var raw=new Font("Microsoft YaHei UI",style.SourceFontSize*factor,GraphicsUnit.Pixel)){
                int h1=translated.Height,h2=raw.Height,gap=(int)Math.Round(5*scale);
                int total=h1+gap+h2;
                int band=Math.Min(Height,Math.Max((int)(scale*75),total+(int)(scale*18)));
                var box=new Rectangle(0,(Height-band)/2,Width,band);
                var paint=new CaptionPaint(style,hovered || adjusting);
                using(var fill=new SolidBrush(Color.FromArgb(paint.BackgroundAlpha,16,19,24)))g.FillRectangle(fill,box);
                int top=(Height-total)/2;
                string cn=style.TranslationFontSize>54?"我们赢了！":"这局我们赢了！";
                string en=style.SourceFontSize>44?"We won!":"We won this round!";
                g.TextRenderingHint=System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
                using(var fmt=new StringFormat{Alignment=StringAlignment.Center,LineAlignment=StringAlignment.Center,
                    FormatFlags=StringFormatFlags.NoWrap}){
                    paint.DrawLine(g,cn,translated,ColorTranslator.FromHtml(style.TranslationColor),
                        new RectangleF(0,top,Width,h1),fmt);
                    paint.DrawLine(g,en,raw,ColorTranslator.FromHtml(style.SourceColor),
                        new RectangleF(0,top+h1+gap,Width,h2),fmt);
                }
            }
        }
    }
}
