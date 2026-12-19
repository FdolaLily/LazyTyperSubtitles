using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

internal static class LexiconDialogSmoke
{
    static void Check(bool ok,string message)
    {
        if(!ok)throw new InvalidOperationException(message);
        Console.WriteLine("OK  "+message);
    }
    static Button ActionAt(Form dialog,string name)
    {
        return dialog.Controls.OfType<Button>().Single(b=>b.Text==name || b.AccessibleName==name);
    }
    static void Await(Func<bool> done)
    {
        var timer=Stopwatch.StartNew();
        while(!done()){
            if(timer.ElapsedMilliseconds>5000)throw new TimeoutException("The source operation did not finish");
            Application.DoEvents();
            Thread.Sleep(5);
        }
    }
    static void Run(Form dialog,string action)
    {
        ActionAt(dialog,action).PerformClick();
        Await(()=>ActionAt(dialog,"保存").Enabled);
    }
    static void Show(Form dialog)
    {
        dialog.Location=new Point(-15000,-15000);
        dialog.Show();
        Application.DoEvents();
    }
    static void Preview(Form dialog,string[] files,int index)
    {
        if(index>=files.Length)return;
        using(var image=new Bitmap(dialog.Width,dialog.Height)){
            dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));
            image.Save(files[index],System.Drawing.Imaging.ImageFormat.Png);
        }
    }
    [STAThread]
    static void Main(string[] args)
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Control.CheckForIllegalCrossThreadCalls=true;
        // Keep the WinForms synchronization context alive across all awaits,
        // as it would be when opened from the running overlay.
        using(var host=new Control()){
            host.CreateControl();
            host.BeginInvoke((MethodInvoker)delegate{
                try{RunDialog(args);}
                catch(Exception e){Console.Error.WriteLine(e);Environment.ExitCode=1;}
                finally{Application.ExitThread();}
            });
            Application.Run();
        }
    }
    static void RunDialog(string[] args)
    {
        var area=new Rectangle(0,0,1920,1080);
        var original=new PersonalLexicon(new PersonalEntry[0],null);
        // Simulate the store in memory. Never download or touch a user's dictionaries.
        var installed=new HashSet<string>();
        var calls=new List<string>();
        bool stall=false,confirmed=false,onUi=false;
        int ui=Thread.CurrentThread.ManagedThreadId;
        var catalog=new LexiconDialog.Catalog{
            Installed=installed.Contains,
            Status=id=>installed.Contains(id)?"已安装　2026-06-30":"未安装",
            Available=()=>installed.Count>0,
            ConfirmDelete=(owner,name)=>confirmed && name=="CMUdict",
            Delete=id=>{onUi|=Thread.CurrentThread.ManagedThreadId==ui;installed.Remove(id);},
            Sync=(id,report,token)=>{
                onUi|=Thread.CurrentThread.ManagedThreadId==ui;
                if(stall){
                    report("模拟下载");
                    token.WaitHandle.WaitOne(8000);
                    token.ThrowIfCancellationRequested();
                }
                calls.Add(id);
                installed.Add(id);
            }
        };
        PersonalLexicon saved=null;
        using(var dialog=new LexiconDialog(original,area,1,v=>saved=v,catalog)){
            Show(dialog);
            Preview(dialog,args,0);
            var grid=dialog.Controls.OfType<DataGridView>().Single();
            Check(dialog.Controls.OfType<CheckBox>().Count()==5 && grid.ColumnCount==3 && grid.RowCount==0 &&
                !ActionAt(dialog,"删除个人词条").Enabled && !ActionAt(dialog,"导出 TSV").Enabled,
                "Empty personal editor and no accidental deletion");
            var search=dialog.Controls.OfType<TextBox>().Single();
            search.Text="Local term";
            Check(dialog.Controls.OfType<Button>().Count(b=>b.Text=="添加" && b.Enabled)==5 &&
                dialog.Controls.OfType<CheckBox>().All(c=>!c.Enabled && !c.Checked) &&
                !ActionAt(dialog,"同步已安装").Enabled && !ActionAt(dialog,"查词").Enabled &&
                ActionAt(dialog,"来源与许可").Enabled,"No preinstalled data or automatic downloads are required");
            Run(dialog,"添加 F1DB");
            Run(dialog,"添加 CMUdict");
            var cmu=dialog.Controls.OfType<CheckBox>().Single(c=>c.Text=="CMUdict");
            Check(ActionAt(dialog,"查词").Enabled && ActionAt(dialog,"同步更新 F1DB").Visible &&
                ActionAt(dialog,"删除 CMUdict").Visible && cmu.Enabled && cmu.Checked && saved==null,
                "Installation shows the default activation state without saving preferences");
            search.Focus();
            Check(dialog.AcceptButton==ActionAt(dialog,"查词"),"Enter in the search box looks up a term without saving");
            dialog.Controls.OfType<CheckBox>().Single(c=>c.Text=="F1DB").Checked=false;
            calls.Clear();
            Run(dialog,"同步已安装");
            Check(calls.SequenceEqual(new[]{"cmudict","f1db"}) && saved==null,"Batch update includes only installed dictionaries");
            Run(dialog,"删除 CMUdict");
            Check(installed.Contains("cmudict"),"A declined deletion keeps the installed dictionary");
            confirmed=true;
            cmu.Checked=false;
            Run(dialog,"删除 CMUdict");
            Check(!installed.Contains("cmudict") && !cmu.Checked && !cmu.Enabled && ActionAt(dialog,"添加 CMUdict").Enabled && !onUi,
                "Installation and confirmed removal run outside the UI thread");
            Run(dialog,"添加 CMUdict");
            Check(cmu.Enabled && !cmu.Checked,"Reinstallation keeps a deliberate deactivation");
            cmu.Checked=true;
            Run(dialog,"删除 CMUdict");
            stall=true;
            ActionAt(dialog,"添加 Wikidata").PerformClick();
            Await(()=>dialog.Controls.OfType<Label>().Any(label=>label.Text.Contains("模拟下载")));
            Check(ActionAt(dialog,"取消同步").Visible && !ActionAt(dialog,"保存").Enabled &&
                !ActionAt(dialog,"同步已安装").Enabled,"Show progress and prevent concurrent updates");
            Run(dialog,"取消同步");
            Check(dialog.Visible && !installed.Contains("wikidata") && installed.Contains("f1db") && saved==null,
                "Cancel stops a download without closing the editor or publishing drafts");
            ActionAt(dialog,"新增").PerformClick();
            Check(grid.RowCount==1 && grid.IsCurrentCellInEditMode,"Adding a term starts editing it");
            ((TextBox)grid.EditingControl).Text="River Seven";
            grid.EndEdit();
            grid.Rows[0].Cells[1].Value="River7";
            grid.CurrentCell=grid.Rows[0].Cells[2];
            grid.BeginEdit(true);
            ((TextBox)grid.EditingControl).Text="河流七号";
            ActionAt(dialog,"保存").PerformClick();
            Check(saved!=null && !saved.Enabled("f1db") && saved.Enabled("cmudict") && saved.Enabled("wikidata") &&
                saved.Entries.Single().Alias=="River Seven" &&
                saved.Entries.Single().Chinese=="河流七号" && original.Enabled("f1db") && !original.Entries.Any(),
                "Save commits the active cell and only publishes a fresh snapshot");
        }
        bool applied=false;
        using(var dialog=new LexiconDialog(saved,area,1.5f,v=>applied=true,catalog)){
            Show(dialog);
            Preview(dialog,args,1);
            var grid=dialog.Controls.OfType<DataGridView>().Single();
            Check(dialog.Controls.Cast<Control>().All(c=>dialog.ClientRectangle.Contains(c.Bounds)) &&
                ActionAt(dialog,"保存").Top==ActionAt(dialog,"取消").Top &&
                grid.RowCount==1 && !dialog.Controls.OfType<CheckBox>().Single(c=>c.Text=="F1DB").Checked,
                "Reopened editor shows saved entries and switches at increased DPI");
            grid.Rows[0].Selected=true;
            grid.Rows[0].Cells[0].Value="=1+1";
            Check(grid.GetClipboardContent().GetText()=="'=1+1\tRiver7\t河流七号",
                "Copying a row produces plain text with spreadsheet formula prefixes escaped");
            ActionAt(dialog,"删除个人词条").PerformClick();
            Check(grid.RowCount==0 && !ActionAt(dialog,"删除个人词条").Enabled,"Delete selection without saving");
            ActionAt(dialog,"取消").PerformClick();
            Check(!applied && saved.Entries.Count()==1,"Cancelling a deletion does not publish changes");
        }
        var small=new Rectangle(-800,-15,800,525);
        using(var dialog=new LexiconDialog(saved,small,2,v=>applied=true,catalog)){
            Check(small.Contains(dialog.Bounds) && dialog.Controls.Cast<Control>().All(c=>dialog.ClientRectangle.Contains(c.Bounds)),
                "High DPI on a small secondary monitor keeps the entire dialog in the work area");
        }
    }
}
