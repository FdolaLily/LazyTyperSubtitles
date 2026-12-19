using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms;

sealed partial class Subtitles
{
    ModelSetup setup;

    void FirstRun()
    {
        if(!LocalQwen.RuntimeReady()){
            OfferRuntime();
            return;
        }
        bool needTranslation=choice==null && preferences.NeedsTranslationSetup;
        if(needTranslation || String.IsNullOrEmpty(CaptionLanguages.CurrentAsrId()))SetupModels();
    }

    void OfferRuntime()
    {
        if(MessageBox.Show(this,"此电脑缺少模型引擎所需的 Visual C++ x64 运行库。安装后请重新打开字幕。\n\n现在打开微软官方下载页？",
            "准备运行环境",MessageBoxButtons.YesNo,MessageBoxIcon.Information)!=DialogResult.Yes)return;
        try{Process.Start(new ProcessStartInfo("https://learn.microsoft.com/zh-cn/cpp/windows/latest-supported-vc-redist/"){
            UseShellExecute=true});}
        catch(System.ComponentModel.Win32Exception){
            MessageBox.Show(this,"请从微软官网下载 Visual C++ v14 x64 运行库。","无法打开浏览器");
        }
    }
    void SetupModels()
    {
        if(setup!=null){setup.Activate();return;}
        if(!LocalQwen.RuntimeReady()){OfferRuntime();return;}
        using(var dialog=new ModelSetup(choice,Screen.FromControl(this).WorkingArea,scale)){
            setup=dialog;
            try{
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;
                if(dialog.AsrFolder!=null)SetAsr(dialog.AsrFolder);
                if(dialog.Translation!=null)Choose(dialog.Translation);
                else if(choice==null){
                    Rescan();
                    if(choice==null){
                        var speechOnly=preferences.Copy();
                        speechOnly.SpeechOnlySetup=true;
                        ApplySettings(speechOnly);
                    }
                }
            }finally{setup=null;}
        }
    }
    void PickAsr()
    {
        using(var dialog=new FolderBrowserDialog{
            Description="选择同时包含 Confucius4-R2T2 和 mmproj 两个 GGUF 文件的文件夹",
            ShowNewFolderButton=false,
            SelectedPath=Directory.Exists(preferences.AsrPath)?preferences.AsrPath:ModelSources.DefaultAsrFolder
        }){
            if(dialog.ShowDialog(this)==DialogResult.OK)SetAsr(dialog.SelectedPath);
        }
    }
    void SetAsr(string folder)
    {
        R2Files files;
        if(!String.IsNullOrEmpty(folder) && !ModelSources.TryFolder(folder,out files)){
            MessageBox.Show(this,"请选择包含 Confucius4-R2T2-*.gguf 和 mmproj-Confucius4-R2T2-*.gguf 的目录。",
                "未找到完整听写模型",MessageBoxButtons.OK,MessageBoxIcon.Information);
            return;
        }
        ModelSources.AsrFolder=folder;preferences.AsrPath=folder;
        RefreshRecognition();Save();
    }
    void Rescan()
    {
        var next=TranslationModel.Preferred(preferences.ModelPath);
        if(next!=null && (choice==null || !choice.IsCurrent))Choose(next);
        RefreshRecognition();
    }
    void RefreshRecognition()
    {
        ConfigureVoice(true);
        captions.Reset();pendingPaint=null;
        if(speaking){shown=original="";speaking=false;LayoutLines();}
        service.RefreshModels();
    }
}
