using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

// The dialog only stages model selections. Its owner applies and persists
// them after OK. Opening this window never starts a download.
internal sealed class ModelSetup : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);
    static readonly Color Dark=Color.FromArgb(17,22,29), Surface=Color.FromArgb(39,48,60),
        Ink=Color.FromArgb(239,244,249), Muted=Color.FromArgb(169,185,203),
        Mint=Color.FromArgb(105,229,189), Warning=Color.FromArgb(255,185,130);
    const string AsrLicense="https://github.com/netease-youdao/Confucius4-R2T2/blob/master/MODEL_LICENSE";
    const string TextLicense="https://huggingface.co/Qwen/Qwen3.5-4B/blob/main/LICENSE";
    readonly ModelAsset[] assets=ModelDownloads.Recommended;
    readonly float scale;
    readonly Font normal,bold,small,title;
    readonly ToolTip hints=new ToolTip{InitialDelay=300,AutoPopDelay=12000};
    readonly CheckBox speech=new DownloadCheck(),text=new DownloadCheck();
    readonly Label speechNote,textNote,path,total,amount,status;
    readonly Button importSpeech,importText,change,start,cancel;
    readonly Panel track,fill;
    string speechReady,textReady,asrFolder=ModelSources.DefaultAsrFolder,textFolder=ModelSources.TranslationFolder;
    CancellationTokenSource stopping;
    bool closeWhenStopped;
    internal string AsrFolder {get;private set;}
    internal TranslationModel Translation {get;private set;}

    static string CurrentSpeech()
    {
        string id;
        var files=ModelSources.Resolve(out id);
        if(files!=null)return (files.Standalone?"本地目录":"LazyTyper")+" · "+files.Id.ToUpperInvariant();
        if(!String.IsNullOrEmpty(id) && !id.StartsWith("r2t2-",StringComparison.OrdinalIgnoreCase)){
            try{LazySpeech.FindMcp();return "LazyTyper · "+id;}
            catch(IOException){}catch(UnauthorizedAccessException){}catch(System.Security.SecurityException){}
        }
        return "";
    }

    internal ModelSetup(TranslationModel current,Rectangle screen,float dpi)
        :this(current,screen,dpi,CurrentSpeech()){}

    // An explicit detection result also lets the offline smoke test simulate
    // a clean installation without reading or editing the user's profile.
    internal ModelSetup(TranslationModel current,Rectangle screen,float dpi,string detectedSpeech)
    {
        speechReady=detectedSpeech??"";
        textReady=current!=null && current.IsCurrent?current.Name:"";
        const int w=576,h=498;
        scale=Math.Max(.75f,Math.Min(dpi,Math.Min((screen.Height-60f)/h,(screen.Width-20f)/w)));
        normal=Face(14,false);bold=Face(14,true);small=Face(12.5f,false);title=Face(20,true);
        AutoScaleMode=AutoScaleMode.None;
        Text="本地模型";BackColor=Dark;ForeColor=Ink;Font=normal;
        FormBorderStyle=FormBorderStyle.FixedDialog;StartPosition=FormStartPosition.Manual;
        ShowInTaskbar=false;ShowIcon=false;MaximizeBox=MinimizeBox=false;
        ClientSize=new Size(U(w),U(h));
        Location=new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
        int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
        SuspendLayout();
        Line("准备本地模型",24,15,528,31,title,Ink);
        Line("音频和字幕都在本机处理。只需原文时，可取消勾选翻译。",24,48,528,24,normal,Muted);
        Rule(86);
        speechNote=ModelRow(speech,"下载听写","R2T2 Q8",false,99);
        importSpeech=Command("选择听写目录",421,108,131);
        importSpeech.Click+=delegate{ChooseFolder(false);};
        Rule(164);
        textNote=ModelRow(text,"下载翻译","Qwen3.5-4B",true,177);
        importText=Command("选择翻译文件",421,186,131);
        importText.Click+=delegate{ChooseText();};
        Rule(242);
        Line("下载位置",24,254,378,24,bold,Ink);
        path=Line("",24,279,384,25,small,Muted);
        path.AccessibleName="下载根目录";
        change=Command("更改位置",421,262,131);
        change.Click+=delegate{ChooseFolder(true);};
        string hosts=String.Join("、",assets.Select(a=>new Uri(a.Url).Host).Distinct());
        Line("来源  "+hosts,24,315,213,24,small,Muted);
        License("网易有道模型使用许可",AsrLicense,238,168);
        License("Qwen · Apache 2.0",TextLicense,415,137);
        Rule(352);
        total=Line("",24,365,355,24,bold,Ink);
        amount=Line("",381,365,171,24,small,Muted);
        amount.TextAlign=ContentAlignment.MiddleRight;
        track=Place(new Panel{BackColor=Surface},24,396,528,5);
        fill=new Panel{BackColor=Mint,Width=0,Dock=DockStyle.Left};
        track.Controls.Add(fill);
        status=Line("",24,409,528,34,small,Muted);
        status.TextAlign=ContentAlignment.TopLeft;
        start=Command("下载并启用",296,448,145);
        cancel=Command("取消",453,448,99);
        start.BackColor=Mint;start.ForeColor=Dark;
        start.FlatAppearance.MouseOverBackColor=Color.FromArgb(137,241,207);
        start.Click+=delegate{BeginSetup();};
        cancel.Click+=delegate{
            if(stopping!=null)StopDownload();
            else DialogResult=DialogResult.Cancel;
        };
        AcceptButton=start;CancelButton=cancel;cancel.DialogResult=DialogResult.None;
        speech.Checked=speechReady.Length==0;text.Checked=textReady.Length==0;
        speech.CheckedChanged+=delegate{RefreshPlan();};
        text.CheckedChanged+=delegate{RefreshPlan();};
        RefreshPlan();
        ResumeLayout(false);
    }

    int U(int n){return (int)Math.Round(n*scale);}
    Font Face(float px,bool strong)
    {
        return new Font("Microsoft YaHei UI",px*scale,strong?FontStyle.Bold:FontStyle.Regular,GraphicsUnit.Pixel);
    }
    T Place<T>(T c,int x,int y,int w,int h) where T:Control
    {
        c.Bounds=new Rectangle(U(x),U(y),U(w),U(h));Controls.Add(c);return c;
    }
    Label Line(string value,int x,int y,int w,int h,Font face,Color ink)
    {
        return Place(new Label{Text=value,Font=face,ForeColor=ink,AutoEllipsis=true,
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false},x,y,w,h);
    }
    void Rule(int y){Place(new Panel{BackColor=Surface},24,y,528,1);}
    Button Command(string label,int x,int y,int width)
    {
        var b=new Button{Text=label,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,Font=bold,
            UseVisualStyleBackColor=false,BackColor=Surface,ForeColor=Ink};
        b.FlatAppearance.BorderSize=0;
        return Place(b,x,y,width,34);
    }
    void License(string label,string url,int x,int w)
    {
        var link=Place(new LinkLabel{Text=label,Font=small,LinkColor=Mint,ActiveLinkColor=Ink,
            VisitedLinkColor=Mint,LinkBehavior=LinkBehavior.HoverUnderline,
            TextAlign=ContentAlignment.MiddleRight},x,315,w,24);
        link.LinkClicked+=delegate{
            try{Process.Start(new ProcessStartInfo(url){UseShellExecute=true});}
            catch(Win32Exception){Message("浏览器无法打开许可页面。"+url,true);}
        };
        hints.SetToolTip(link,url);
    }
    Label ModelRow(CheckBox check,string name,string model,bool translation,int y)
    {
        check.Text=name;check.Font=bold;check.Cursor=Cursors.Hand;
        Place(check,24,y,128,28);
        Line(model,162,y,143,28,normal,Ink);
        long length=assets.Where(a=>a.Translation==translation).Sum(a=>a.Bytes);
        var size=Line(SizeText(length),306,y,89,28,normal,Muted);
        size.TextAlign=ContentAlignment.MiddleRight;
        hints.SetToolTip(size,length.ToString("N0")+" 字节");
        return Line("",49,y+29,356,22,small,Muted);
    }
    static string SizeText(long n)
    {
        return n>=1000000000L?(n/1e9).ToString("0.00")+" GB":(n/1e6).ToString("0.0")+" MB";
    }
    void Message(string message,bool error)
    {
        status.Text=message;status.ForeColor=error?Warning:Muted;hints.SetToolTip(status,message);
    }
    void Note(Label label,string ready,string detail)
    {
        label.Text=ready.Length==0?detail:"已就绪  ·  "+ready;
        label.ForeColor=ready.Length==0?Muted:Mint;
    }
    ModelAsset[] Selected()
    {
        return assets.Where(a=>a.Translation?text.Checked:speech.Checked)
            .OrderBy(a=>a.Translation).ToArray();
    }
    void RefreshPlan()
    {
        if(stopping!=null)return;
        Note(speechNote,speechReady,"含听写模型和音频投影文件，共 2 个 GGUF 文件");
        Note(textNote,textReady,"Q4_K_M 量化版，1 个 GGUF 文件");
        string root=Path.GetDirectoryName(asrFolder);
        path.Text=root;
        hints.SetToolTip(path,"听写   "+asrFolder+"\n翻译   "+textFolder);
        var items=Selected();
        bool download=items.Length>0;
        start.Enabled=speech.Checked || speechReady.Length>0;
        start.Text=download?"下载并启用":"使用现有模型";
        cancel.Text="取消";cancel.Enabled=true;
        total.Text=download?"已选 "+items.Length+" 个文件   ·   "+SizeText(items.Sum(a=>a.Bytes)):
            start.Enabled?"已选择本地模型":"尚未选择模型";
        amount.Text=download?"支持断点续传":"无需下载";
        fill.Width=0;
        if(!start.Enabled)Message("请勾选下载听写，或选择包含 R2T2 和 mmproj 模型的目录。",true);
        else if(!text.Checked && textReady.Length==0)Message("将仅显示原文。以后可从“模型”菜单添加翻译。",false);
        else if(download)Message("下载后会自动校验 SHA-256。取消时保留下载进度。",false);
        else Message("点击“使用现有模型”应用选择，文件保留在原位置。",false);
    }

    void ChooseFolder(bool destination)
    {
        using(var picker=new FolderBrowserDialog{
            Description=destination?"选择本地下载位置。模型将分别保存到 asr 和 translation 子目录。":
                "选择包含 Confucius4-R2T2 和 mmproj 两个 GGUF 文件的听写目录。",
            ShowNewFolderButton=destination}){
            string initial=destination?Path.GetDirectoryName(asrFolder):AsrFolder??asrFolder;
            if(Directory.Exists(initial))picker.SelectedPath=initial;
            if(picker.ShowDialog(this)!=DialogResult.OK)return;
            if(destination)SetRoot(picker.SelectedPath);
            else UseAsr(picker.SelectedPath);
        }
    }
    static bool LocalDisk(string dir)
    {
        if(!ModelSources.LocalPath(dir))return false;
        try{
            var drive=new DriveInfo(Path.GetPathRoot(Path.GetFullPath(dir)));
            return drive.DriveType==DriveType.Fixed || drive.DriveType==DriveType.Removable || drive.DriveType==DriveType.Ram;
        }
        catch(Exception){return false;}
    }
    internal bool SetRoot(string root)
    {
        if(!LocalDisk(root) || !Directory.Exists(root)){
            Message("请选择电脑上可用的本地文件夹。",true);return false;
        }
        root=Path.GetFullPath(root);
        asrFolder=Path.Combine(root,"asr");textFolder=Path.Combine(root,"translation");
        RefreshPlan();return true;
    }
    internal bool UseAsr(string dir)
    {
        R2Files files;
        if(!LocalDisk(dir) || !ModelSources.TryFolder(dir,out files)){
            Message("请选择同时包含 Confucius4-R2T2 和 mmproj 听写模型的本地目录。",true);return false;
        }
        AsrFolder=Path.GetDirectoryName(files.Speech);
        speechReady=files.Id.ToUpperInvariant()+" · "+AsrFolder;
        hints.SetToolTip(speechNote,AsrFolder);
        speech.Checked=false;RefreshPlan();return true;
    }
    void ChooseText()
    {
        using(var picker=new OpenFileDialog{Title="选择本地 Qwen 翻译模型",
            Filter="GGUF 模型 (*.gguf)|*.gguf",RestoreDirectory=true}){
            if(Directory.Exists(textFolder))picker.InitialDirectory=textFolder;
            if(picker.ShowDialog(this)==DialogResult.OK)UseText(picker.FileName);
        }
    }
    internal bool UseText(string file)
    {
        var chosen=LocalDisk(file)?TranslationModel.FromFile(file):null;
        if(chosen==null){
            Message("请选用文件名以 Qwen3.5、Qwen3 或 Qwen2.5 开头的完整文本 GGUF 模型。",true);return false;
        }
        Translation=chosen;
        textReady=chosen.Name+" · "+Path.GetFileName(chosen.PathName);
        hints.SetToolTip(textNote,chosen.PathName);
        text.Checked=false;RefreshPlan();return true;
    }

    // Check the combined remaining size before writing anything. The
    // downloader validates the contents of existing files and checks each
    // target volume again when resuming or restarting individual transfers.
    static void CheckSpace(ModelAsset[] items,string asr,string translation)
    {
        if(!LocalDisk(asr) || !LocalDisk(translation))
            throw new IOException("请选择本地下载位置。");
        long needed=0;
        foreach(var item in items){
            var full=new FileInfo(Path.Combine(item.Translation?translation:asr,item.Name));
            if(full.Exists && full.Length==item.Bytes)continue;
            var part=new FileInfo(full.FullName+".partial");
            long already=part.Exists && part.Length<=item.Bytes?part.Length:0;
            needed+=item.Bytes-already;
        }
        var drive=new DriveInfo(Path.GetPathRoot(asr));
        long free=drive.AvailableFreeSpace;
        if(free<needed)throw new IOException("空间不足。还需写入 "+SizeText(needed)+"，可用 "+SizeText(free)+"。请更改位置。");
    }
    void Working(bool busy)
    {
        importSpeech.Enabled=importText.Enabled=change.Enabled=speech.Enabled=text.Enabled=!busy;
        start.Enabled=!busy;
        if(busy){
            start.Text="准备中…";cancel.Text="取消下载";
            total.Text="正在检查可用空间…";amount.Text="";fill.Width=0;
            Message("取消可保留已下载的数据，之后可在同一目录继续。",false);
        }
    }
    void ProgressFor(CancellationTokenSource owner,ModelAsset item,int index,int count,long bytes,long sum,long fileBytes)
    {
        if(stopping!=owner || owner.IsCancellationRequested)return;
        bool verify=fileBytes>=item.Bytes;
        string stage=verify?"校验": "下载";
        total.Text=String.Format("正在{0} {1}  ·  {2}/{3}",stage,item.Translation?"Qwen3.5-4B":
            item.Name.StartsWith("mmproj",StringComparison.OrdinalIgnoreCase)?"音频投影":"R2T2 Q8",index+1,count);
        double part=Math.Max(0,Math.Min(1,bytes/(double)sum));
        fill.Width=(int)Math.Round(track.ClientSize.Width*part);
        amount.Text=String.Format("{0:0}%   {1} / {2}",part*100,SizeText(bytes),SizeText(sum));
    }
    async void BeginSetup()
    {
        if(stopping!=null || !start.Enabled)return;
        var items=Selected();
        if(items.Length==0){DialogResult=DialogResult.OK;return;}
        var owner=stopping=new CancellationTokenSource();
        var token=owner.Token;
        string dir=asrFolder,translation=textFolder;
        long sum=items.Sum(a=>a.Bytes);
        string completedAsr=null,completedText=null;
        string error=null;
        Working(true);
        try{
            await Task.Run(delegate{
                CheckSpace(items,dir,translation);
                long done=0;
                var timer=Stopwatch.StartNew();
                for(int i=0;i<items.Length;i++){
                    token.ThrowIfCancellationRequested();
                    var item=items[i];
                    int index=i;
                    string folder=item.Translation?translation:dir;
                    long before=done;
                    Action<long> report=delegate(long n){
                        if(n>0 && n<item.Bytes && timer.ElapsedMilliseconds<100)return;
                        timer.Restart();
                        if(IsDisposed || Disposing)return;
                        BeginInvoke((Action)delegate{ProgressFor(owner,item,index,items.Length,before+n,sum,n);});
                    };
                    report(0);
                    ModelDownloads.Download(item,folder,report,token);
                    done+=item.Bytes;
                    if(item.Translation)completedText=Path.Combine(folder,item.Name);
                    else if(i==items.Length-1 || items[i+1].Translation)completedAsr=folder;
                }
            },token);
        }
        catch(OperationCanceledException){error="已取消。保留现有文件，重试可继续下载。";}
        catch(UnauthorizedAccessException){error="无法写入所选位置。请更改到可写的目录后重试。";}
        catch(Exception ex){error=ex.Message;}
        bool cancelled=owner.IsCancellationRequested;
        stopping=null;owner.Dispose();
        if(IsDisposed || Disposing)return;
        if(closeWhenStopped){DialogResult=DialogResult.Cancel;Close();return;}
        Working(false);
        if(completedAsr!=null && !UseAsr(completedAsr))error="听写文件无法识别，请更换目录后重试。";
        if(completedText!=null && !UseText(completedText))error="翻译模型无法识别，请更换目录后重试。";
        RefreshPlan();
        if(cancelled)error="已取消。保留现有文件，重试可继续下载。";
        if(error!=null){
            Message(error,true);
            if(speech.Checked || text.Checked)start.Text="重试下载";
            return;
        }
        DialogResult=DialogResult.OK;
    }
    void StopDownload()
    {
        if(stopping==null || stopping.IsCancellationRequested)return;
        cancel.Enabled=false;total.Text="正在停止下载…";
        stopping.Cancel();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(stopping!=null && e.CloseReason==CloseReason.UserClosing){
            e.Cancel=true;closeWhenStopped=true;StopDownload();
        }
        base.OnFormClosing(e);
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing && stopping!=null)StopDownload();
        base.Dispose(disposing);
        if(disposing){
            hints.Dispose();normal.Dispose();small.Dispose();bold.Dispose();title.Dispose();
        }
    }

    sealed class DownloadCheck : CheckBox
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g=e.Graphics;
            g.Clear(Dark);
            int side=Height/2,top=(Height-side)/2;
            var box=new Rectangle(1,top,side,side);
            using(var b=new SolidBrush(Checked?(Enabled?Mint:Muted):Surface))g.FillRectangle(b,box);
            if(Checked){
                g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var p=new Pen(Dark,Math.Max(1.5f,side*.14f))){
                    p.LineJoin=LineJoin.Round;
                    g.DrawLines(p,new[]{new PointF(1+side*.19f,top+side*.48f),new PointF(1+side*.41f,top+side*.71f),
                        new PointF(1+side*.80f,top+side*.28f)});
                }
            }else ControlPaint.DrawBorder(g,box,Muted,ButtonBorderStyle.Solid);
            int x=side+Height/3;
            TextRenderer.DrawText(g,Text,Font,new Rectangle(x,0,Width-x,Height),Enabled?Ink:Muted,
                TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine);
            if(Focused && ShowFocusCues)ControlPaint.DrawFocusRectangle(g,ClientRectangle,Mint,Dark);
        }
    }
}
