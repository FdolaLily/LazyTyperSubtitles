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
    readonly CheckBox automatic=new SettingCheck(),keep=new SettingCheck();
    readonly CheckBox startAtLogin=new SettingCheck(),closeToTray=new SettingCheck(),autoSleep=new SettingCheck(),shareAsr=new SettingCheck();
    readonly ToolTip tips=new ToolTip{InitialDelay=450,ReshowDelay=100,AutoPopDelay=8000};
    readonly Control footer;
    readonly Button save,cancel;
    readonly NumericUpDown seconds=new DurationPicker();
    readonly Label durationHint=new Label();
    readonly float scale;
    readonly Font normal,heading,small;
    readonly int fullHeight;
    const int Header=50;
    readonly PageTab[] tabs={new PageTab{Text="字幕"},new PageTab{Text="外观"},new PageTab{Text="后台"},
        new PageTab{Text="语音输入"}};
    readonly List<Control>[] pages={new List<Control>(),new List<Control>(),new List<Control>(),new List<Control>()};
    static readonly int[] PageHeights={370,420,196,420};
    List<Control> building;
    int currentPage;
    internal Preferences Result { get {return values;} }
    internal bool StartAtLogin { get {return startAtLogin.Checked;} }
    internal static string ModeLabel(string mode){return ModeNames[Math.Max(0,Array.IndexOf(Modes,mode))];}
    internal static string SourceName(string id){return id=="zh"?"中文":CaptionLanguages.Name(id);}

    // Leave the caption body available for dragging, even on the tallest tab.
    internal void AvoidOverlay(Rectangle overlay,Rectangle work)
    {
        var room=new Rectangle(Left,Top,Width,fullHeight);
        int gap=U(12);
        overlay.Inflate(gap,gap);
        if(!room.IntersectsWith(overlay))return;
        if(overlay.Top-room.Height>=work.Top)room.Y=overlay.Top-room.Height;
        else if(overlay.Bottom+room.Height<=work.Bottom)room.Y=overlay.Bottom;
        else if(overlay.Right+room.Width<=work.Right)room.X=overlay.Right;
        else if(overlay.Left-room.Width>=work.Left)room.X=overlay.Left-room.Width;
        else{
            room.X=overlay.Left-work.Left>=work.Right-overlay.Right?work.Left:work.Right-room.Width;
            room.Y=overlay.Top-work.Top>=work.Bottom-overlay.Bottom?work.Top:work.Bottom-room.Height;
        }
        Location=OverlayBounds.Fit(room,work,Size.Empty).Location;
    }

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
    void StylePicker(ComboBox box,string name)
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
                highlighted?Mint:Ink,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|
                TextFormatFlags.SingleLine|TextFormatFlags.EndEllipsis);
        };
    }
    void Picker(ComboBox box,string name,string[] languages,string current,int x)
    {
        StylePicker(box,name);
        foreach(string id in languages)box.Items.Add(box==source?SourceName(id):CaptionLanguages.Name(id));
        box.SelectedIndex=Math.Max(0,Array.IndexOf(languages,current));
        Place(box,x,221,217,36);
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
            values.Mode=="stream"?"换句约 0.8 至 1.4 秒":values.Mode=="balanced"?"平衡约 0.8 至 1.4 秒":"按整句长度调整";
    }
    void Hint(Control control,string text)
    {
        control.AccessibleDescription=text;
        tips.SetToolTip(control,text);
    }
    void BuildBackground(bool? login)
    {
        Check(startAtLogin,"开机自启动到托盘",login==true,24,18,474);
        startAtLogin.Enabled=login.HasValue;
        Hint(startAtLogin,login.HasValue?"登录 Windows 后在托盘待命。点击“开始听写”开启字幕，已启用的语音输入可直接按快捷键使用。":"无法读取当前账户的启动项。");
        Check(closeToTray,"关闭时隐藏到托盘",values.CloseToTray,24,62,474);
        Hint(closeToTray,"取消勾选后，点 × 直接退出。也可从托盘菜单选择“退出字幕”。");
        Check(autoSleep,"后台自动休眠（60 秒）",values.AutoSleep,24,106,474);
        Hint(autoSleep,"字幕隐藏或暂停满 60 秒后停止采集 Chrome 声音并卸载字幕模型。\n语音输入空闲 60 秒后单独卸载听写模型。");
        Check(shareAsr,"优先共用 LazyTyper 听写模型",values.ShareAsr,24,150,474);
        Hint(shareAsr,"同型号时共用听写，流式模式可预览并修订。不可用时自动独立听写。\n翻译模型仍由字幕程序加载。");
    }

    void Page(int index)
    {
        if(index==VoicePage && currentPage!=VoicePage)RefreshMicrophones();
        SuspendLayout();
        currentPage=index;
        for(int i=0;i<tabs.Length;i++){
            foreach(Control item in pages[i])item.Visible=i==index;
            tabs[i].SelectPage(i==index);
        }
        int bottom=Header+PageHeights[index];
        footer.Top=U(bottom);
        save.Top=cancel.Top=U(bottom+15);
        ClientSize=new Size(U(522),U(bottom+66));
        if(Visible && Screen.FromControl(this).WorkingArea.IntersectsWith(Bounds)){
            var area=Screen.FromControl(this).WorkingArea;
            if(Bottom>area.Bottom)Top=Math.Max(area.Top,area.Bottom-Height);
        }
        ResumeLayout(false);
    }

    protected override bool ProcessCmdKey(ref Message msg,Keys keyData)
    {
        if(keyData==(Keys.Control|Keys.Tab) || keyData==(Keys.Control|Keys.Shift|Keys.Tab)){
            int step=(keyData&Keys.Shift)!=0?-1:1;
            tabs[(currentPage+step+tabs.Length)%tabs.Length].PerformClick();
            return true;
        }
        return base.ProcessCmdKey(ref msg,keyData);
    }

    internal CaptionSettings(Preferences initial,TranslationModel model,string asr,bool streaming,Rectangle screen,float dpi,bool canShare=false,bool? login=false)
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
        fullHeight=Height;
        Location=new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
        int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
        SuspendLayout();
        for(int i=0;i<tabs.Length;i++){
            int index=i;
            var tab=tabs[i];
            tab.Font=heading;
            Place(tab,24+54*i,6,i==VoicePage?76:48,42);
            tab.Click+=delegate{Page(index);tab.Focus();};
        }
        var engine=LabelAt((String.IsNullOrWhiteSpace(asr)?"未检测到听写模型":asr.ToUpperInvariant())+
            "   /   "+(model==null?"仅原文":model.Name),270,15,228,true);
        engine.TextAlign=ContentAlignment.MiddleRight;
        Place(new Panel{BackColor=Surface},24,48,474,1);
        building=pages[0];
        LabelAt("显示模式",24,15,118);
        var explanation=LabelAt("",24,84,476,true);
        Action explainMode=delegate{
            explanation.Text=values.ShareAsr && canShare?
                (values.Mode=="stream"?"共用听写先显示预览，随下文修订，停顿后定稿。":"共用听写仅显示分段定稿。选择流式可预览。"):
                !streaming?"分段听写仅显示定稿。":
                values.Mode=="stream"?"同句实时修订。拉高浮窗可同时阅读前几句。":
                values.Mode=="balanced"?"按短语更新。":"仅显示整句定稿。";
            Duration();
        };
        Choices(ModeNames,Modes,values.Mode,43,delegate(string id){values.Mode=id;explainMode();});
        LabelAt("口头语过滤",24,119,220);
        Choices(new[]{"关闭","轻度","标准","强力"},Filters,values.Filter,147,delegate(string id){values.Filter=id;});
        LabelAt("原声语言",24,193,210);
        LabelAt("字幕语言",281,193,210);
        Picker(source,"原声语言",sources,values.Source,24);
        Hint(source,"自动识别会逐段判断原声语言，字幕语言保持不变。");
        LabelAt("→",249,225,27,true).TextAlign=ContentAlignment.MiddleCenter;
        Picker(target,"字幕语言",targets,values.Target,281);
        Place(new Panel{BackColor=Surface},24,263,474,1);
        LabelAt("最短停留",24,282,92);
        Check(automatic,"自动",values.HoldMs==0,135,280,80);
        Hint(automatic,"按句长调整阅读时间。浮窗够高时，上一句会向上滚动，下一句可提前显示。");
        seconds.AccessibleName="最短停留秒数";seconds.DecimalPlaces=1;seconds.Increment=.1M;
        seconds.Minimum=.1M;seconds.Maximum=8M;seconds.Value=values.HoldMs==0?1M:values.HoldMs/1000M;
        seconds.TextAlign=HorizontalAlignment.Center;seconds.BackColor=Surface;seconds.ForeColor=Ink;
        seconds.Font=normal;seconds.BorderStyle=BorderStyle.FixedSingle;
        Place(seconds,230,282,85,28);
        durationHint.Font=small;durationHint.ForeColor=Muted;durationHint.TextAlign=ContentAlignment.MiddleLeft;
        Place(durationHint,326,281,172,26);
        automatic.CheckedChanged+=delegate{Duration();};Duration();
        Check(keep,"静音时保留末句",values.KeepLast,24,324,474);
        Hint(keep,"取消勾选后，静音时会在最短停留时间结束后清空末句。");
        building=pages[1];
        BuildAppearance();
        building=pages[2];
        BuildBackground(login);
        shareAsr.CheckedChanged+=delegate{values.ShareAsr=shareAsr.Checked;explainMode();};
        building=pages[VoicePage];
        BuildVoice();
        building=null;
        footer=Place(new Panel{BackColor=Surface},24,0,474,1);
        save=ActionButton("保存",292,0,100);save.BackColor=Mint;save.ForeColor=Dark;AcceptButton=save;
        cancel=ActionButton("取消",404,0,94);cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        cancel.Click+=delegate{Close();};
        Page(0);
        save.Click+=delegate{
            values.Source=sources[source.SelectedIndex];values.Target=targets[target.SelectedIndex];
            values.HoldMs=automatic.Checked?0:(int)(seconds.Value*1000);
            values.KeepLast=keep.Checked;
            values.AutoSleep=autoSleep.Checked;values.CloseToTray=closeToTray.Checked;
            ReadAppearance();
            DialogResult=DialogResult.OK;
            Close();
        };
        ResumeLayout();
    }
    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if(disposing){tips.Dispose();normal.Dispose();heading.Dispose();small.Dispose();}
    }
}
