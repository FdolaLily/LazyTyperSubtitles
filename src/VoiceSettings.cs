using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

internal sealed partial class CaptionSettings
{
    const int VoicePage=3;
    readonly CheckBox voiceEnabled=new SettingCheck();
    readonly ComboBox microphone=new LanguagePicker();
    readonly List<string> microphoneNames=new List<string>();

    internal void ShowVoicePage()
    {
        Page(VoicePage);
        ActiveControl=voiceEnabled;
    }

    void BuildVoice()
    {
        Check(voiceEnabled,"启用语音输入",values.VoiceEnabled,24,14,180);
        Hint(voiceEnabled,"本机 R2T2 自动识别语言。仅在按住录音快捷键时采集麦克风，每次最长 "+
            VoiceRecording.LimitSeconds+" 秒。");
        voiceEnabled.CheckedChanged+=delegate{values.VoiceEnabled=voiceEnabled.Checked;};
        LabelAt("本地识别  ·  字幕暂停时也可用",218,16,280,true).TextAlign=ContentAlignment.MiddleRight;
        LabelAt("按住快捷键，看到“正在录音”后说话。松开后在光标处输入，按 Esc 取消。",24,45,474,true);

        VoiceShortcut("录音快捷键",24,new[]{"Ctrl + Win","Ctrl + Alt + 空格","F8"},
            Preferences.VoiceHotkeys,values.VoiceHotkey,key=>values.VoiceHotkey=key);
        VoiceShortcut("重输上一条",281,new[]{"Ctrl + Alt + V","Ctrl + Shift + F9","关闭"},
            Preferences.VoiceReplayKeys,values.VoiceReplay,key=>values.VoiceReplay=key);
        LabelAt("若快捷键与 LazyTyper 冲突，请退出 LazyTyper 或更换快捷键。",24,153,474,true);
        Place(new Panel{BackColor=Surface},24,188,474,1);

        LabelAt("麦克风",24,201,474);
        StylePicker(microphone,"麦克风");
        Place(microphone,24,229,378,36);
        microphone.SelectedIndexChanged+=delegate{
            if(microphone.SelectedIndex>=0)values.VoiceDevice=microphoneNames[microphone.SelectedIndex];
        };
        var refresh=ActionButton("刷新",412,228,86);
        refresh.Click+=delegate{RefreshMicrophones();};

        LabelAt("输入方式",24,282,474);
        var explanation=LabelAt("",24,350,474,true);
        Choices(new[]{"自动","键盘输入","优先粘贴"},Preferences.VoiceMethods,values.VoiceMethod,310,delegate(string id){
            values.VoiceMethod=id;
            explanation.Text=id=="auto"?"默认用键盘输入，微信和嵌套编辑框优先粘贴。":
                id=="keyboard"?"模拟键盘输入，不使用剪贴板。":"通过 Ctrl + V 粘贴，剪贴板不可用时改用键盘输入。";
        });
        var ready=new SettingCheck();
        Check(ready,"预加载并常驻听写模型（占用显存或内存）",values.VoiceKeepReady,24,381,474);
        Hint(ready,"语音输入启用后，即使字幕休眠也保留 R2T2。预加载不会打开麦克风。关闭时按需加载，闲置 60 秒后释放。");
        ready.CheckedChanged+=delegate{values.VoiceKeepReady=ready.Checked;};
    }

    void VoiceShortcut(string title,int x,string[] labels,string[] keys,string current,Action<string> choose)
    {
        LabelAt(title,x,83,217);
        var box=new LanguagePicker();
        StylePicker(box,title);
        box.Items.AddRange(labels);
        box.SelectedIndex=Array.IndexOf(keys,current);
        box.SelectedIndexChanged+=delegate{if(box.SelectedIndex>=0)choose(keys[box.SelectedIndex]);};
        Place(box,x,112,217,36);
    }

    // A disconnected microphone remains selected until the user changes it.
    // Silently replacing it with the default could capture the wrong device.
    void RefreshMicrophones()
    {
        string selected=values.VoiceDevice;
        string[] names=MicrophoneAudio.Devices();
        microphone.BeginUpdate();
        try{
            microphone.Items.Clear();
            microphoneNames.Clear();
            microphoneNames.Add("");
            microphoneNames.AddRange(names);
            microphone.Items.Add("跟随系统默认");
            microphone.Items.AddRange(names);
            if(!microphoneNames.Contains(selected)){
                microphoneNames.Add(selected);
                microphone.Items.Add("不可用 · "+selected);
            }
            microphone.SelectedIndex=microphoneNames.IndexOf(selected);
        }
        finally{microphone.EndUpdate();}
    }
}
