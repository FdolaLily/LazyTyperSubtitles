using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;

// Login belongs to this Windows account and executable. It must not follow
// a copied portable settings.json onto another machine.
internal static class LoginStartup
{
    const string RunKey=@"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Entry="LazyTyperSubtitles";
    internal const string Argument="--startup";

    internal static bool IsLogin(string[] args)
    {
        return args.Length==1 && args[0]==Argument;
    }

    internal static string Command(string exe)
    {
        return "\""+exe+"\" "+Argument;
    }

    internal static bool Matches(object value,string exe)
    {
        return String.Equals(value as string,Command(exe),StringComparison.OrdinalIgnoreCase);
    }

    static object Read(RegistryKey key)
    {
        return key==null?null:key.GetValue(Entry,null,RegistryValueOptions.DoNotExpandEnvironmentNames);
    }

    internal static bool? Enabled()
    {
        try{
            using(var key=Registry.CurrentUser.OpenSubKey(RunKey))
                return Matches(Read(key),Application.ExecutablePath);
        }
        catch(UnauthorizedAccessException){return null;}
        catch(System.Security.SecurityException){return null;}
        catch(IOException){return null;}
    }

    // A portable copy may have moved. An explicit opt-in can retarget our
    // own registration, but disabling never removes another copy's entry.
    internal static bool CanReplace(object value,string exe)
    {
        if(value==null || Matches(value,exe))return true;
        var command=value as string;
        return command!=null && command.StartsWith("\"",StringComparison.Ordinal) &&
            command.EndsWith("\\"+Path.GetFileName(exe)+"\" "+Argument,StringComparison.OrdinalIgnoreCase) &&
            command.IndexOf('"',1)==command.Length-Argument.Length-2;
    }

    internal static bool SetEnabled(bool enable)
    {
        string exe=Application.ExecutablePath;
        try{
            using(var key=enable?Registry.CurrentUser.CreateSubKey(RunKey):Registry.CurrentUser.OpenSubKey(RunKey,true)){
                object current=Read(key);
                if(enable){
                    if(key==null || !CanReplace(current,exe))return false;
                    key.SetValue(Entry,Command(exe),RegistryValueKind.String);
                }else if(Matches(current,exe)){
                    key.DeleteValue(Entry,false);
                }
                return Matches(Read(key),exe)==enable;
            }
        }
        catch(UnauthorizedAccessException){return false;}
        catch(System.Security.SecurityException){return false;}
        catch(IOException){return false;}
    }
}
