using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

// The form edits a private copy. Cancel never changes the active session.
internal sealed partial class CaptionSettings : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);

    static readonly Color Ink=Color.FromArgb(239,244,249), Muted=Color.FromArgb(169,185,203),
        Surface=Color.FromArgb(39,48,60), Mint=Color.FromArgb(105,229,189), Dark=Color.FromArgb(17,22,29);
    internal static readonly string[] Modes={"stream","balanced","sentence"};
    internal static readonly string[] ModeNames={"流式","平衡","整句"};
    static readonly string[] Filters={"off","light","normal","strong"};
    readonly Preferences values;
    readonly string[] sources,targets;
    readonly ComboBox source=new LanguagePicker(),target=new LanguagePicker();
    readonly CheckBox automatic=new SettingCheck(),pin=new SettingCheck(),keep=new SettingCheck(),both=new SettingCheck();
    readonly NumericUpDown seconds=new DurationPicker();
    readonly Label durationHint=new Label();
    readonly float scale;
    readonly Font normal,heading,small;
    const int Header=50;
    readonly List<Control> subtitlesPage=new List<Control>(),appearancePage=new List<Control>();
    List<Control> building;
    readonly PageTab subtitlesTab=new PageTab(),appearanceTab=new PageTab();
    internal Preferences Result { get {return values;} }
    internal static string ModeLabel(string mode){return ModeNames[Math.Max(0,Array.IndexOf(Modes,mode))];}

    int U(int n){return (int)Math.Round(n*scale);}
    Font Face(float px,bool bold){return new Font("Microsoft YaHei UI",px*scale,
        bold?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);}
    T Place<T>(T c,int x,int y,int w,int h) where T:Control
    {
        if(building!=null){building.Add(c);y+=Header;}
        c.Bounds=new Rectangle(U(x),U(y),U(w),U(h));
        Controls.Add(c);
        return c;
    }
    Label LabelAt(string title,int x,int y,int width,bool description=false)
    {
        return Place(new Label{Text=title,Font=description?small:heading,ForeColor=description?Muted:Ink,
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true},x,y,width,24);
    }
    Button ActionButton(string title,int x,int y,int width)
    {
        var button=new Button{Text=title,FlatStyle=FlatStyle.Flat,Cursor=Cursors.Hand,UseVisualStyleBackColor=false,
            Font=heading,BackColor=Surface,ForeColor=Ink};
        button.FlatAppearance.BorderSize=0;
        return Place(button,x,y,width,36);
    }
    void Choices(string[] titles,string[] ids,string current,int top,Action<string> choose)
    {
        var buttons=new Button[titles.Length];
        int width=480/buttons.Length;
        Action<int> select=delegate(int index){
            for(int j=0;j<buttons.Length;j++){
                var button=buttons[j];
                bool active=j==index;
                button.BackColor=active?Color.FromArgb(29,69,64):Surface;
                button.ForeColor=active?Mint:Ink;
                button.FlatAppearance.BorderColor=Mint;
                button.FlatAppearance.BorderSize=active?1:0;
                button.AccessibleDescription=active?"已选中":"未选中";
            }
            choose(ids[index]);
        };
        for(int j=0;j<titles.Length;j++){
            int id=j;
            buttons[j]=ActionButton(titles[j],24+width*j,top,width-6);
            buttons[j].Click+=delegate{select(id);};
        }
        select(Math.Max(0,Array.IndexOf(ids,current)));
    }
    void Picker(ComboBox box,string name,string[] languages,string current,int x)
    {
        box.AccessibleName=name;
        box.DropDownStyle=ComboBoxStyle.DropDownList;
        box.FlatStyle=FlatStyle.Flat;
        box.Font=normal;box.BackColor=Surface;box.ForeColor=Ink;
        box.DrawMode=DrawMode.OwnerDrawFixed;box.ItemHeight=U(29);
        box.MaxDropDownItems=10;box.IntegralHeight=false;box.DropDownHeight=U(290);
        box.DrawItem+=delegate(object o,DrawItemEventArgs e){
            if(e.Index<0)return;
            bool highlighted=(e.State&DrawItemState.Selected)!=0 && (e.State&DrawItemState.ComboBoxEdit)==0;
            using(var bg=new SolidBrush(highlighted?Color.FromArgb(40,83,78):Surface))e.Graphics.FillRectangle(bg,e.Bounds);
            var rect=e.Bounds;rect.X+=U(8);rect.Width-=U(9);
            TextRenderer.DrawText(e.Graphics,box.Items[e.Index].ToString(),normal,rect,
                highlighted?Mint:Ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        };
        foreach(string id in languages)box.Items.Add(id=="zh" && box==source?"中文":CaptionLanguages.Name(id));
        box.SelectedIndex=Math.Max(0,Array.IndexOf(languages,current));
        Place(box,x,261,217,36);
    }
    void Check(CheckBox control,string title,bool value,int x,int y,int width)
    {
        control.Text=title;control.Checked=value;control.Cursor=Cursors.Hand;control.Font=normal;
        Place(control,x,y,width,28);
    }
    void Duration()
    {
        seconds.Enabled=!automatic.Checked;
        durationHint.Text=!automatic.Checked?"秒  ·  0.1 至 8 秒":
            values.Mode=="stream"?"流式约 0.2 秒":values.Mode=="balanced"?"平衡约 0.8 至 1.4 秒":"按整句长度调整";
    }
    void SyncBilingual()
    {
        string to=targets[target.SelectedIndex];
        both.Enabled=to!="original" && sources[source.SelectedIndex]!=to;
    }

    void Page(bool appearance)
    {
        SuspendLayout();
        foreach(Control item in subtitlesPage)item.Visible=!appearance;
        foreach(Control item in appearancePage)item.Visible=appearance;
        subtitlesTab.SelectPage(!appearance);
        appearanceTab.SelectPage(appearance);
        ResumeLayout(false);
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.Tab) || keyData==(Keys.Control|Keys.Shift|Keys.Tab)){
            if(appearanceTab.Selected)subtitlesTab.PerformClick();else appearanceTab.PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }

    internal CaptionSettings(Preferences initial,TranslationModel model,string asr,bool streaming,Rectangle screen,float dpi)
    {
        values=CaptionService.ForModels(initial,model,asr);
        sources=CaptionLanguages.Sources(asr);
        targets=CaptionLanguages.Targets(model);
        scale=Math.Max(.75f,Math.Min(dpi,Math.Min((screen.Height-60)/(486f+Header),(screen.Width-20)/522f)));
        normal=Face(14,false);heading=Face(14,true);small=Face(12.5f,false);
        AutoScaleMode=AutoScaleMode.None;
        Text="字幕设置";
        BackColor=Dark;ForeColor=Ink;Font=normal;
        FormBorderStyle=FormBorderStyle.FixedDialog;ShowInTaskbar=false;ShowIcon=false;
        MinimizeBox=MaximizeBox=false;StartPosition=FormStartPosition.Manual;
        ClientSize=new Size(U(522),U(486+Header));
        Location=new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
        int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
        SuspendLayout();
        subtitlesTab.Text="字幕";appearanceTab.Text="外观";
        subtitlesTab.Font=appearanceTab.Font=heading;
        Place(subtitlesTab,24,6,64,42);
        Place(appearanceTab,96,6,64,42);
        subtitlesTab.Click+=delegate{Page(false);subtitlesTab.Focus();};
        appearanceTab.Click+=delegate{Page(true);appearanceTab.Focus();};
        var engine=LabelAt((String.IsNullOrWhiteSpace(asr)?"LazyTyper":asr.ToUpperInvariant())+
            "   /   "+(model==null?"仅原文":model.Name),170,15,328,true);
        engine.TextAlign=ContentAlignment.MiddleRight;
        Place(new Panel{BackColor=Surface},24,48,474,1);
        building=subtitlesPage;
        LabelAt("显示模式",24,15,118);
        var explanation=LabelAt("",24,84,476,true);
        Choices(ModeNames,Modes,values.Mode,43,delegate(string id){
            values.Mode=id;
            explanation.Text=!streaming?"当前为分段听写，仅显示定稿。切回 R2T2 后按此模式显示。":
                id=="stream"?"识别到新词就更新，后文可能修正前面的内容。":
                id=="balanced"?"按短语更新，合并短时间内的修订。":"在停顿或分段结束后显示定稿，隐藏中间结果。";
            Duration();
        });
        LabelAt("口头语过滤",24,119,220);
        var detail=LabelAt("",24,188,474,true);
        Choices(new[]{"关闭","轻度","标准","强力"},Filters,values.Filter,147,delegate(string id){
            values.Filter=id;
            detail.Text=id=="off"?"保留识别原文中的口头语和重复。":id=="light"?"只去掉明显的犹豫声。":
                id=="normal"?"去掉填充词、多余称呼和重复起句，保留有意义的短答。":
                "进一步压缩重复和口头禅，可能丢失语气或细节。";
        });
        LabelAt("听写语言",24,231,210);
        LabelAt("字幕语言",281,231,210);
        Picker(source,"听写语言",sources,values.Source,24);
        LabelAt("→",249,265,27,true).TextAlign=ContentAlignment.MiddleCenter;
        Picker(target,"字幕语言",targets,values.Target,281);
        Place(new Panel{BackColor=Surface},24,313,474,1);
        LabelAt("最短停留",24,332,92);
        Check(automatic,"自动",values.HoldMs==0,135,330,80);
        seconds.AccessibleName="最短停留秒数";seconds.DecimalPlaces=1;seconds.Increment=.1M;
        seconds.Minimum=.1M;seconds.Maximum=8M;seconds.Value=values.HoldMs==0?1M:values.HoldMs/1000M;
        seconds.TextAlign=HorizontalAlignment.Center;seconds.BackColor=Surface;seconds.ForeColor=Ink;
        seconds.Font=normal;seconds.BorderStyle=BorderStyle.FixedSingle;
        Place(seconds,230,332,85,28);
        durationHint.Font=small;durationHint.ForeColor=Muted;durationHint.TextAlign=ContentAlignment.MiddleLeft;
        Place(durationHint,326,331,172,26);
        automatic.CheckedChanged+=delegate{Duration();};Duration();
        Check(pin,"字幕置顶",values.AlwaysOnTop,24,374,128);
        Check(both,"双语显示",values.Bilingual,183,374,122);
        Check(keep,"静音时保留末句",values.KeepLast,336,374,164);
        source.SelectedIndexChanged+=delegate{SyncBilingual();};
        target.SelectedIndexChanged+=delegate{SyncBilingual();};SyncBilingual();
        building=appearancePage;
        BuildAppearance();
        building=null;
        Page(false);
        Place(new Panel{BackColor=Surface},24,Header+420,474,1);
        var save=ActionButton("保存",292,Header+435,100);save.BackColor=Mint;save.ForeColor=Dark;AcceptButton=save;
        var cancel=ActionButton("取消",404,Header+435,94);cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        save.Click+=delegate{
            values.Source=sources[source.SelectedIndex];values.Target=targets[target.SelectedIndex];
            values.HoldMs=automatic.Checked?0:(int)(seconds.Value*1000);
            values.AlwaysOnTop=pin.Checked;values.KeepLast=keep.Checked;values.Bilingual=both.Checked;
            ReadAppearance();
            DialogResult=DialogResult.OK;
        };
        ResumeLayout();
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if(disposing){normal.Dispose();heading.Dispose();small.Dispose();}
    }
}
