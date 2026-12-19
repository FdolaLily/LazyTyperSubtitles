using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

internal sealed class LexiconDialog : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);
    static readonly Color Ink=Color.FromArgb(239,244,249),Muted=Color.FromArgb(169,185,203),
        Surface=Color.FromArgb(39,48,60),Mint=Color.FromArgb(105,229,189),Dark=Color.FromArgb(17,22,29);
    readonly float scale;
    readonly Font normal,heading,small;
    readonly List<SourceRow> sources=new List<SourceRow>();
    readonly DataGridView grid=new PersonalGrid();
    readonly TextBox query=new TextBox();
    readonly Button lookup,remove,export,save,cancel,updateAll,stop,notices;
    readonly Label count,progress;
    readonly ProgressBar activity=new ProgressBar();
    readonly PersonalLexicon initial;
    readonly Action<PersonalLexicon> apply;
    readonly Catalog catalog;
    CancellationTokenSource operation;
    bool deleting,looking;
    const int W=752,H=688;

    internal sealed class Catalog
    {
        internal Func<string,bool> Installed=LexiconStore.Installed;
        internal Func<string,string> Status=LexiconStore.Status;
        internal Func<bool> Available=()=>LexiconDatabase.Available;
        internal Action<string,Action<string>,CancellationToken> Sync=LexiconStore.Sync;
        internal Action<string> Delete=LexiconStore.Delete;
        internal Func<IWin32Window,string,bool> ConfirmDelete=(owner,name)=>MessageBox.Show(owner,
            "确定删除本机的「"+name+"」词库吗？个人纠错词条会保留，之后可重新添加此词库。",
            "删除词库",MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)==DialogResult.Yes;
    }
    sealed class SourceRow
    {
        internal string Id;
        internal bool Active;
        internal CheckBox Toggle;
        internal Label Status;
        internal Button Sync,Delete;
    }

    internal LexiconDialog(PersonalLexicon initial,Rectangle screen,float dpi,Action<PersonalLexicon> apply,Catalog catalog=null)
    {
        this.initial=initial;
        this.apply=apply;
        this.catalog=catalog??new Catalog();
        AutoScaleMode=AutoScaleMode.None;
        FormBorderStyle=FormBorderStyle.FixedDialog;ShowInTaskbar=false;ShowIcon=false;
        MinimizeBox=MaximizeBox=false;StartPosition=FormStartPosition.Manual;
        Size chrome=SizeFromClientSize(Size.Empty);
        scale=Math.Max(.55f,Math.Min(dpi,Math.Min((screen.Height-chrome.Height-16f)/H,(screen.Width-chrome.Width-16f)/W)));
        normal=new Font("Microsoft YaHei UI",14*scale,FontStyle.Regular,GraphicsUnit.Pixel);
        heading=new Font(normal,FontStyle.Bold);
        small=new Font("Microsoft YaHei UI",12.5f*scale,FontStyle.Regular,GraphicsUnit.Pixel);
        Text="词库管理";
        BackColor=Dark;ForeColor=Ink;Font=normal;
        ClientSize=new Size(U(W),U(H));
        Location=new Point(screen.Left+(screen.Width-Width)/2,screen.Top+(screen.Height-Height)/2);
        int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
        SuspendLayout();

        LabelAt("专业词库",24,21,80,true);
        LabelAt("勾选听写时使用的词库。添加、更新和删除立即生效。",112,21,350,false);
        updateAll=ActionButton("同步已安装",478,16,122,delegate{
            ChangeSources(sources.Where(s=>this.catalog.Installed(s.Id)).ToArray(),false);
        });
        notices=ActionButton("来源与许可",612,16,116,delegate{ShowText("来源与许可",LexiconDatabase.Notices());});
        LabelAt("启用词库",24,53,136,false);
        LabelAt("用途",174,53,116,false);
        LabelAt("本地状态",304,53,222,false);
        Source("wikidata","Wikidata","多语言专名");
        Source("cmudict","CMUdict","英语发音");
        Source("pronounce","Pronounce","技术术语");
        Source("jmnedict","JMnedict","日语专名");
        Source("f1db","F1DB","赛车");
        progress=LabelAt("",24,286,704,false);
        progress.AccessibleName="词库操作进度";
        activity.Style=ProgressBarStyle.Marquee;
        Place(activity,466,293,134,10);
        stop=ActionButton("取消同步",612,281,116,delegate{StopSync();});
        LabelAt("离线查词",24,326,86,false);
        query.BackColor=Surface;query.ForeColor=Ink;query.BorderStyle=BorderStyle.FixedSingle;
        query.AccessibleName="查询已安装词库";query.MaxLength=PersonalEntry.MaxLength;
        Place(query,110,325,490,30);
        lookup=ActionButton("查词",612,320,116,delegate{Lookup();});
        query.TextChanged+=delegate{lookup.Enabled=query.Enabled && !String.IsNullOrWhiteSpace(query.Text);};
        Place(new Panel{BackColor=Surface},24,369,704,1);

        LabelAt("个人纠错",24,390,84,true);
        count=LabelAt("",112,390,190,false);
        ActionButton("新增",356,384,76,delegate{AddRow();});
        remove=ActionButton("删除",440,384,76,delegate{RemoveRows();});
        remove.AccessibleName="删除个人词条";
        ActionButton("导入词条",536,384,92,delegate{Import();});
        export=ActionButton("导出 TSV",636,384,92,delegate{Export();});
        SetupGrid();
        foreach(var entry in initial.Entries)Append(entry);
        RefreshActions();
        Place(new Panel{BackColor=Surface},24,616,704,1);
        LabelAt(initial.ReadError?"无法读取 lexicon.json，当前显示默认值。":"双击可编辑。只填标准原文可添加专名。",
            24,627,464,false);
        LabelAt("词库开关和个人词条保存后从下一语段生效。",24,649,464,false);
        save=ActionButton("保存",522,634,100,delegate{SaveChanges();});
        save.BackColor=Mint;save.ForeColor=Dark;AcceptButton=save;
        query.Enter+=delegate{AcceptButton=lookup;};
        query.Leave+=delegate{AcceptButton=save;};
        cancel=ActionButton("取消",634,634,94,null);
        cancel.DialogResult=DialogResult.Cancel;CancelButton=cancel;
        RefreshSources();
        ResumeLayout();
    }

    int U(int n){return (int)Math.Round(n*scale);}
    void Place(Control c,int x,int y,int w,int h)
    {
        c.Bounds=new Rectangle(U(x),U(y),U(w),U(h));
        Controls.Add(c);
    }
    Label LabelAt(string text,int x,int y,int w,bool title)
    {
        var label=new Label{Text=text,ForeColor=title?Ink:Muted,Font=title?heading:small,
            TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true};
        Place(label,x,y,w,24);
        return label;
    }
    sealed class LexiconButton : Button
    {
        protected override void OnPaint(PaintEventArgs e)
        {
            if(Enabled){base.OnPaint(e);return;}
            e.Graphics.Clear(BackColor);
            TextRenderer.DrawText(e.Graphics,Text,Font,ClientRectangle,Color.FromArgb(136,150,168),
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        }
    }
    Button ActionButton(string name,int x,int y,int w,EventHandler click)
    {
        var button=new LexiconButton{Text=name,Cursor=Cursors.Hand,FlatStyle=FlatStyle.Flat,
            Font=heading,ForeColor=Ink,BackColor=Surface,UseVisualStyleBackColor=false};
        button.FlatAppearance.BorderSize=0;
        if(click!=null)button.Click+=click;
        Place(button,x,y,w,34);
        return button;
    }
    void Source(string id,string name,string caption)
    {
        int y=80+40*sources.Count;
        var row=new SourceRow{Id=id,Active=initial.Enabled(id)};
        row.Toggle=new CaptionSettings.SettingCheck{Text=name,
            AccessibleDescription=caption,Cursor=Cursors.Hand};
        row.Toggle.CheckedChanged+=delegate{if(row.Toggle.Enabled)row.Active=row.Toggle.Checked;};
        Place(row.Toggle,24,y+3,140,28);
        LabelAt(caption,174,y+5,122,false);
        row.Status=LabelAt("",304,y+5,224,false);
        row.Status.AccessibleName=name+" 本地状态";
        row.Sync=ActionButton("",540,y,102,delegate{ChangeSources(new[]{row},false);});
        row.Delete=ActionButton("删除",650,y,78,delegate{ChangeSources(new[]{row},true);});
        row.Delete.AccessibleName="删除 "+name;
        sources.Add(row);
    }
    void RefreshSources()
    {
        bool busy=operation!=null;
        int installed=0;
        foreach(var row in sources){
            bool present=catalog.Installed(row.Id);
            if(present)installed++;
            // A missing dictionary should not erase its activation preference.
            row.Toggle.Enabled=present;
            row.Toggle.Checked=present && row.Active;
            row.Status.Text=catalog.Status(row.Id);
            row.Status.ForeColor=present?Mint:Muted;
            row.Sync.Text=present?"同步更新":"添加";
            row.Sync.AccessibleName=row.Sync.Text+" "+row.Toggle.Text;
            row.Sync.Width=U(present?102:188);
            row.Delete.Visible=present;
            row.Sync.Enabled=row.Delete.Enabled=!busy && !looking;
        }
        updateAll.Enabled=installed>0 && !busy && !looking;
        notices.Enabled=save.Enabled=cancel.Enabled=!busy;
        query.Enabled=!busy && !looking && catalog.Available();
        lookup.Enabled=query.Enabled && !String.IsNullOrWhiteSpace(query.Text);
        stop.Visible=busy && !deleting;
        stop.Enabled=busy && !deleting && !operation.IsCancellationRequested;
        CancelButton=busy && !deleting?stop:cancel;
        stop.DialogResult=DialogResult.None;
        activity.Visible=busy;
        progress.Width=U(busy?430:704);
        if(progress.Text.Length==0)
            progress.Text=installed==0?"尚未安装词库。点击“添加”下载所需词库，个人纠错可独立使用。":
                "已安装 "+installed+" 个词库。查词可检索全部已安装词库。";
    }
    void StopSync()
    {
        if(operation==null || deleting || operation.IsCancellationRequested)return;
        stop.Enabled=false;
        progress.Text="正在取消同步…";
        operation.Cancel();
    }
    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if(operation!=null && e.CloseReason==CloseReason.UserClosing){
            e.Cancel=true;
            DialogResult=DialogResult.None;
            StopSync();
            return;
        }
        base.OnFormClosing(e);
    }
    async void ChangeSources(SourceRow[] rows,bool delete)
    {
        if(operation!=null || looking || rows.Length==0)return;
        if(delete && !catalog.ConfirmDelete(this,rows[0].Toggle.Text))return;
        int completed=0;
        var errors=new List<string>();
        using(var task=new CancellationTokenSource()){
            operation=task;
            deleting=delete;
            RefreshSources();
            try{
                for(int i=0;i<rows.Length && !task.IsCancellationRequested;i++){
                    var row=rows[i];
                    string name=row.Toggle.Text;
                    string prefix=(rows.Length>1?(i+1)+" / "+rows.Length+"　":"")+name+"　";
                    progress.Text=prefix+(delete?"正在删除…":"正在检查更新…");
                    // Ignore queued progress from a preceding download or a closed dialog.
                    int index=i;
                    IProgress<string> feedback=new Progress<string>(message=>{
                        if(operation==task && !task.IsCancellationRequested && i==index && !IsDisposed)
                            progress.Text=prefix+message;
                    });
                    try{
                        if(delete)await Task.Run(()=>catalog.Delete(row.Id));
                        else await Task.Run(()=>catalog.Sync(row.Id,feedback.Report,task.Token),task.Token);
                        completed++;
                    }
                    catch(OperationCanceledException){if(!task.IsCancellationRequested)errors.Add(name+" 同步超时");}
                    catch(Exception e){if(!task.IsCancellationRequested)errors.Add(name+"　"+e.Message);}
                    if(IsDisposed)return;
                    RefreshSources();
                }
            }
            finally{
                operation=null;
                if(!IsDisposed){
                    RefreshSources();
                    bool cancelled=task.IsCancellationRequested && completed<rows.Length;
                    string result=cancelled?"已取消同步":delete?"删除":"同步";
                    if(!cancelled)result+=errors.Count==0?"完成":"未全部完成";
                    progress.Text=result+"　"+(rows.Length==1?rows[0].Toggle.Text:"已完成 "+completed+" / "+rows.Length);
                    if(errors.Count>0)Warn(String.Join(Environment.NewLine,errors));
                }
            }
        }
    }

    sealed class PersonalGrid : DataGridView
    {
        public override DataObject GetClipboardContent()
        {
            if(SelectedRows.Count==0)return null;
            var lines=Rows.Cast<DataGridViewRow>().Where(r=>r.Selected).Select(r=>
                String.Join("\t",r.Cells.Cast<DataGridViewCell>().Select(c=>PersonalLexicon.TsvField(Convert.ToString(c.Value)))));
            var data=new DataObject();
            data.SetText(String.Join(Environment.NewLine,lines));
            return data;
        }
    }
    void SetupGrid()
    {
        grid.AccessibleName="个人纠错";
        grid.BorderStyle=BorderStyle.None;
        grid.BackgroundColor=Color.FromArgb(24,30,39);
        grid.GridColor=Surface;
        grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
        grid.EnableHeadersVisualStyles=false;
        grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None;
        grid.ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing;
        grid.ColumnHeadersHeight=U(36);
        grid.ColumnHeadersDefaultCellStyle=new DataGridViewCellStyle{
            BackColor=Surface,ForeColor=Muted,SelectionBackColor=Surface,SelectionForeColor=Muted,
            Font=small,Padding=new Padding(U(9),0,0,0)};
        grid.DefaultCellStyle=new DataGridViewCellStyle{
            BackColor=grid.BackgroundColor,ForeColor=Ink,SelectionBackColor=Color.FromArgb(29,69,64),
            SelectionForeColor=Mint,Font=normal,Padding=new Padding(U(9),0,U(5),0)};
        grid.RowHeadersVisible=false;
        grid.AllowUserToResizeRows=grid.AllowUserToAddRows=grid.AllowUserToDeleteRows=false;
        grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
        grid.RowTemplate.Height=U(33);
        grid.AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill;
        foreach(string name in new[]{"误识别或别名","标准原文","简体中文译名（选填）"})
            grid.Columns.Add(new DataGridViewTextBoxColumn{HeaderText=name,MaxInputLength=PersonalEntry.MaxLength,
                SortMode=DataGridViewColumnSortMode.NotSortable});
        grid.SelectionChanged+=delegate{RefreshActions();};
        grid.Paint+=delegate(object sender,PaintEventArgs e){
            if(grid.Rows.Count!=0)return;
            var area=grid.ClientRectangle;
            area.Y+=grid.ColumnHeadersHeight;
            area.Height-=grid.ColumnHeadersHeight;
            TextRenderer.DrawText(e.Graphics,"点击“新增”或导入词条，供字幕和语音输入共用",normal,area,Muted,
                TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix);
        };
        Place(grid,24,431,704,168);
    }
    void RefreshActions()
    {
        count.Text=grid.RowCount+" / "+PersonalLexicon.Limit+" 条";
        remove.Enabled=grid.SelectedRows.Count>0;
        export.Enabled=grid.RowCount>0;
    }
    void AddRow()
    {
        if(grid.RowCount>=PersonalLexicon.Limit){Warn("已达到个人词库条数上限。");return;}
        int i=grid.Rows.Add();
        grid.CurrentCell=grid.Rows[i].Cells[0];
        grid.Focus();grid.BeginEdit(true);
        RefreshActions();
    }
    void RemoveRows()
    {
        grid.CancelEdit();
        var selected=grid.SelectedRows.Cast<DataGridViewRow>().ToArray();
        foreach(var row in selected)grid.Rows.Remove(row);
        RefreshActions();
        grid.Invalidate();
    }
    void Append(PersonalEntry entry)
    {
        grid.Rows.Add(entry.Alias,entry.Original,entry.Chinese);
    }
    IEnumerable<PersonalEntry> ReadRows()
    {
        if(!grid.EndEdit())throw new FormatException("请先完成当前词条的编辑。");
        foreach(DataGridViewRow row in grid.Rows){
            var values=row.Cells.Cast<DataGridViewCell>().Select(c=>Convert.ToString(c.Value)).ToArray();
            if(values.All(String.IsNullOrWhiteSpace))continue;
            PersonalEntry entry;
            try{entry=new PersonalEntry(values[0],values[1],values[2]);}
            catch(FormatException e){
                grid.CurrentCell=row.Cells[1];
                throw new FormatException("第 "+(row.Index+1)+" 行有误。"+e.Message);
            }
            yield return entry;
        }
    }
    PersonalLexicon Draft()
    {
        return new PersonalLexicon(ReadRows(),sources.Where(x=>!x.Active).Select(x=>x.Id));
    }
    void SaveChanges()
    {
        try{
            var values=Draft();
            if(initial.ReadError && MessageBox.Show(this,"无法读取现有个人词库。要用当前内容覆盖它吗？",
                Text,MessageBoxButtons.YesNo,MessageBoxIcon.Warning,MessageBoxDefaultButton.Button2)!=DialogResult.Yes)return;
            apply(values);DialogResult=DialogResult.OK;
        }
        catch(Exception e){Warn(e.Message);}
    }
    void Import()
    {
        using(var dialog=new OpenFileDialog{Title="导入字幕和语音输入共用词条（UTF-8）",
            Filter="TSV 词库或 LazyTyper 文本替换|*.tsv;*.txt",RestoreDirectory=true}){
            if(dialog.ShowDialog(this)!=DialogResult.OK)return;
            try{
                var incoming=PersonalLexicon.Import(dialog.FileName);
                // Validate the entire merge before changing a single row.
                var merged=new PersonalLexicon(ReadRows().Concat(incoming),null);
                grid.Rows.Clear();
                foreach(var entry in merged.Entries)Append(entry);
                RefreshActions();
            }
            catch(Exception e){Warn(e.Message);}
        }
    }
    void Export()
    {
        try{
            var values=Draft();
            if(!values.Entries.Any()){Warn("请先添加词条。");return;}
            using(var dialog=new SaveFileDialog{Title="导出个人词库",FileName="个人词库.tsv",
                Filter="制表符分隔文件|*.tsv",DefaultExt="tsv",RestoreDirectory=true}){
                if(dialog.ShowDialog(this)==DialogResult.OK)values.Export(dialog.FileName);
            }
        }
        catch(Exception e){Warn(e.Message);}
    }
    async void Lookup()
    {
        string word=query.Text.Trim();
        if(word.Length==0 || operation!=null || looking)return;
        looking=true;
        RefreshSources();
        try{
            string result=await Task.Run(()=>LexiconDatabase.Describe(word));
            if(IsDisposed || !Visible)return;
            if(String.IsNullOrWhiteSpace(result))Warn("已安装的词库中没有对应词条。");
            else ShowText("本地词条 · "+word,result);
        }
        catch(Exception){if(!IsDisposed && Visible)Warn("无法查询本地词库。");}
        finally{looking=false;if(!IsDisposed)RefreshSources();}
    }
    void Warn(string message){MessageBox.Show(this,message,Text,MessageBoxButtons.OK,MessageBoxIcon.Information);}
    void ShowText(string title,string value)
    {
        using(var dialog=new Form{Text=title,StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false,
            ShowIcon=false,MinimizeBox=false,MaximizeBox=false,AutoScaleMode=AutoScaleMode.None,BackColor=Dark,
            ClientSize=new Size(U(632),U(365)),Padding=new Padding(U(18)),Font=normal}){
            int dark=1;DwmSetWindowAttribute(dialog.Handle,20,ref dark,4);
            var box=new TextBox{Dock=DockStyle.Fill,Multiline=true,ReadOnly=true,ScrollBars=ScrollBars.Vertical,
                BackColor=Dark,ForeColor=Ink,BorderStyle=BorderStyle.None,Text=value.Replace("\r\n","\n").Replace("\n","\r\n")};
            dialog.Controls.Add(box);
            dialog.Shown+=delegate{box.Select(0,0);};
            dialog.KeyPreview=true;
            dialog.KeyDown+=delegate(object sender,KeyEventArgs e){if(e.KeyCode==Keys.Escape)dialog.Close();};
            dialog.ShowDialog(this);
        }
    }
    protected override void Dispose(bool disposing)
    {
        if(disposing && operation!=null)operation.Cancel();
        base.Dispose(disposing);
        if(disposing){small.Dispose();heading.Dispose();normal.Dispose();}
    }
}
