using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

// Per-user extraction. No elevation, background services or machine settings.
sealed class Setup : Form
{
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window,int attr,ref int value,int size);
    const string App="LazyTyper中文字幕.exe";
    static readonly string Destination=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "Programs","LazyTyperSubtitles");
    readonly CheckBox desktop=new CheckBox();
    readonly Button install=new Button();
    readonly Label info=new Label();

    internal static void Extract(string root)
    {
        string folder=Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar;
        Directory.CreateDirectory(folder);
        using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip"))
        using(var package=new ZipArchive(input,ZipArchiveMode.Read)){
            foreach(var part in package.Entries){
                string full=Path.GetFullPath(Path.Combine(folder,part.FullName));
                if(!full.StartsWith(folder,StringComparison.OrdinalIgnoreCase) || part.FullName.IndexOf(':')>=0)
                    throw new InvalidDataException("安装包路径无效。");
                if(part.Name.Length==0){Directory.CreateDirectory(full);continue;}
                Directory.CreateDirectory(Path.GetDirectoryName(full));
                // Replace only the shipped files. Preserve downloaded weights and preferences.
                string tmp=full+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var src=part.Open())
                    using(var dst=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write))src.CopyTo(dst);
                    if(new FileInfo(tmp).Length!=part.Length)throw new InvalidDataException("安装包不完整。");
                    if(File.Exists(full))File.Replace(tmp,full,null);else File.Move(tmp,full);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
        }
        if(!File.Exists(Path.Combine(folder,App)))throw new FileNotFoundException("未找到字幕程序。");
    }
    static void Shortcut(string directory)
    {
        string root=Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        dynamic shell=Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell",true));
        dynamic link=shell.CreateShortcut(Path.Combine(root,"LazyTyper 字幕.lnk"));
        link.TargetPath=Path.Combine(directory,App);
        link.WorkingDirectory=directory;
        link.Description="本地语音识别与双语字幕";
        link.Save();
    }
    Setup()
    {
        Text="安装 LazyTyper 字幕";
        AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new SizeF(96,96);
        StartPosition=FormStartPosition.CenterScreen;FormBorderStyle=FormBorderStyle.FixedDialog;
        ShowIcon=false;MinimizeBox=MaximizeBox=false;
        BackColor=Color.FromArgb(17,22,29);ForeColor=Color.White;
        Font=new Font("Microsoft YaHei UI",10f);
        ClientSize=new Size(478,267);
        int dark=1;DwmSetWindowAttribute(Handle,20,ref dark,4);
        var mint=Color.FromArgb(105,229,189);
        Controls.Add(new Label{Text="本地双语字幕",Bounds=new Rectangle(22,17,410,36),
            Font=new Font(Font.FontFamily,15,FontStyle.Bold),ForeColor=mint});
        info.Text="仅为当前用户安装。首次打开可下载推荐模型（约 4.92 GB），也可直接导入已有模型。";
        info.Bounds=new Rectangle(24,62,430,54);Controls.Add(info);
        Controls.Add(new Label{Text=Destination,AutoEllipsis=true,Bounds=new Rectangle(24,120,430,35),
            ForeColor=Color.FromArgb(181,193,208),Font=new Font(Font.FontFamily,9f)});
        desktop.Text="创建桌面快捷方式";desktop.Checked=true;
        desktop.Bounds=new Rectangle(25,155,275,30);Controls.Add(desktop);
        install.Text="安装并打开";install.FlatStyle=FlatStyle.Flat;install.FlatAppearance.BorderSize=0;
        install.BackColor=mint;install.ForeColor=BackColor;install.Cursor=Cursors.Hand;
        install.Bounds=new Rectangle(317,201,138,42);Controls.Add(install);
        AcceptButton=install;
        install.Click+=delegate{
            Mutex existing;
            if(Mutex.TryOpenExisting(@"Local\LTQwenChromeSubtitles_v1",out existing)){
                existing.Dispose();
                info.Text="请先从系统托盘退出正在运行的字幕，然后再点击安装。";return;
            }
            try{
                install.Enabled=false;install.Text="正在安装…";install.Refresh();
                Extract(Destination);
                if(desktop.Checked){
                    try{Shortcut(Destination);}
                    catch(Exception){MessageBox.Show(this,"程序已安装，桌面快捷方式创建失败。启动目录为\n"+Destination);}
                }
                Process.Start(new ProcessStartInfo(Path.Combine(Destination,App)){WorkingDirectory=Destination});
                Close();
            }catch(Exception e){
                MessageBox.Show(this,e.Message,"无法完成安装",MessageBoxButtons.OK,MessageBoxIcon.Error);
                install.Text="重新安装";install.Enabled=true;
            }
        };
    }
    [STAThread] static int Main(string[] args)
    {
        // Exercise the packaged payload without installing or touching a user profile.
        if(args.Length==2 && args[0]=="--test-extract"){
            if(Directory.Exists(args[1]))return 2;
            try{Extract(args[1]);return 0;}catch(Exception){return 1;}
        }
        SetProcessDPIAware();
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new Setup());
        return 0;
    }
}
