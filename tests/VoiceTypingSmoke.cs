using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

// Opt-in test. Replace only the microphone with a fixed in-memory voice.
// Require a known transcription before allowing any input in the test form.
internal static class VoiceTypingSmoke
{
    [STAThread] static int Main()
    {
        try{Run();return 0;}
        catch(Exception e){
            Console.Error.WriteLine("VoiceTypingSmoke failed: "+e.GetType().Name+" "+e.Message);
            return 1;
        }
    }
    static void Run()
    {
        Application.EnableVisualStyles();
        var pcm=SpeechSmoke.MakeClip();
        using(var take=new VoiceRecording(new Preferences{VoiceEnabled=true})){
            take.Begin((name,accept,stop)=>{accept(pcm);take.Release();},()=>true);
            string text=Task.Run(delegate{
                using(var model=new VoiceRecognizer(new PersonalLexicon(new PersonalEntry[0],null)))
                    return take.Finish(model.Prepare,model.Recognize);
            }).GetAwaiter().GetResult();
            if(Regex.Replace(text.ToLowerInvariant(),"[^a-z]+"," ").Trim()!=
                "hello everyone today we are playing a new game together")
                throw new InvalidOperationException("Unexpected synthetic transcript.");
            VoiceOutputSmoke.CheckTyping(text);
        }
    }
}
