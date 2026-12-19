using System;

internal static class CleanupSmoke
{
    static int count, failures;
    static void Check(string src, string want, string actual)
    {
        count++;
        if (actual == want) return;
        Console.Error.WriteLine("Input [{0}] expected [{1}], got [{2}]", src, want, actual);
        failures++;
    }
    static void En(string s, string expected, bool final=true)
    {
        Check(s, expected, SpeechCleanup.English(s, final));
    }
    static void Zh(string s, string expected)
    {
        Check(s, expected, SpeechCleanup.Chinese(s));
    }
    static int Main()
    {
        En(null, ""); En(" ", ""); En("Uh, umm... hmm.", "");
        En("Yo", "Yo"); En("Well, you know, I mean, like, bro...", "");
        En("Uh, dude, chat, I, I, I think we're lost.", "I think we're lost.");
        En("Chat, you know, I mean, we should, we should run.", "We should run.");
        En("I, um, think we should go.", "I think we should go.");
        En("Um... this is, like, really hard, you know.", "This is really hard.");
        En("Dude, it's broken, bro!", "It's broken!");
        En("Well, um, I don't, I don't know.", "I don't know.");
        En("I-I-I can't see the door.", "I can't see the door.");
        En("I, I, I'm fine.", "I'm fine.");
        En("Um like you know I mean bro I think he's right.", "I think he's right.");
        En("We can, you know, like, win this.", "We can win this.");
        En("No, um.", "No.");
        En("The the the door is locked.", "The door is locked.");
        En("Okay, in the story sequence", "In the story sequence");
        En("OK, uh, we can start.", "We can start.");
        En("Okay so we should wait.", "We should wait.");
        En("Okay, so, let's go!", "Let's go!");
        En("Ah, I saw him.", "I saw him.");
        En("Okay", "", false); En("Okay so", "", false);
        En("Is that okay?", "Is that okay?");
        En("Okay!", "Okay!"); En("OK.", "OK.");
        En("I mean", "", false); En("Uh, I", "", false);
        En("I think", "", false); En("I think.", "I think.");
        En("I think it might work", "I think it might work", false);
        En("I don't", "I don't", false);
        foreach (string s in new[] {
            "Yes.", "No!", "Okay.", "Maybe.", "I'm not sure.", "I don't know.",
            "Stop!", "Go go go!", "Don't go.", "Why?", "Wait.", "Thanks.",
            "No, no, no!", "I like it.", "Like this?", "I feel well.",
            "Well done!", "The well is deep.", "The chat is broken.", "Chat is disabled.",
            "Do you know where he is?", "You know what?", "I mean it.", "I mean no harm.",
            "I mean that literally.", "That's what I mean.", "You know I love you.",
            "That was fucking amazing!", "Oh shit!", "Uh-oh!", "Uh-huh.", "Uh huh.", "Mm hmm.", "I had had enough.",
            "Like, subscribe, and share.", "-5 degrees.", ".5 seconds.",
            "He said \"um, um, chat, I mean\".", "Type 'like' in chat.", "Say “I, I, I” again.",
            "We win.", "That works.", "It's over.", "Not yet.", "I can't.", "I disagree."
        }) En(s, s);
        Zh("呃，嗯，那个，我，我觉得能行。", "我觉得能行。");
        Zh("嗯，呃。", ""); Zh("兄弟们，我觉得，我觉得不行。", "我觉得不行。");
        Zh("我，呃，想回去。", "我想回去。");
        Zh("我不确定，兄弟。", "我不确定。");
        foreach (string s in new[] { "不。", "走走走！", "好好看看。", "那个门关了。", "你知道吗？",
            "我的意思是他没有作弊。", "他在弹幕里说“嗯，嗯”。", "我操，真厉害！", "这个。", "那个。" }) Zh(s,s);
        string original="  Um, chat, I, I think it's fine.  ";
        Check("raw source",original,SpeechCleanup.Source(original,false,"en","off"));
        Check("raw result",original,SpeechCleanup.Result(original,"en","off"));
        Check("no text","",SpeechCleanup.Source(null,true,"auto","off"));
        Check("light en","chat, I, I think it's fine.",SpeechCleanup.Source(original,false,"en","light"));
        Check("light disfluency","I think we should go.",SpeechCleanup.Source("I, um, think we should go.",true,"en","light"));
        Check("light quote","Say “um” again.",SpeechCleanup.Result("Say “um” again.","en","light"));
        Check("light incomplete","I think",SpeechCleanup.Source("I think",false,"en","light"));
        Check("normal incomplete","",SpeechCleanup.Source("I think",false,"en","normal"));
        Check("english result","I think",SpeechCleanup.Result("I think","en","normal"));
        Check("auto English","I think it's fine.",SpeechCleanup.Source(original,true,"auto","normal"));
        Check("English region","I think it's fine.",SpeechCleanup.Source(original,true,"en-GB","normal"));
        Check("normal aside","Basically, we won.",SpeechCleanup.Result("Basically, we won.","en","normal"));
        Check("strong aside","We won.",SpeechCleanup.Source("Uh, basically, honestly, we won.",true,"en","strong"));
        Check("strong middle","That was great!",SpeechCleanup.Result("That was, honestly, great!","en","strong"));
        foreach(string s in new[]{"No, no, no!", "I honestly don't know.", "He said 'actually, we lost.'",
            "Like, subscribe, and share.", "Go go go!", "Uh-huh."})
            Check("strong preserves "+s,s,SpeechCleanup.Result(s,"en","strong"));
        string cn="嗯，兄弟们，我，我觉得能行。";
        Check("raw Chinese",cn,SpeechCleanup.Source(cn,true,"zh","off"));
        Check("light Chinese","兄弟们，我，我觉得能行。",SpeechCleanup.Source(cn,true,"zh","light"));
        Check("normal Chinese","我觉得能行。",SpeechCleanup.Source(cn,true,"auto","normal"));
        Check("zh-Hant","我覺得沒問題。",SpeechCleanup.Result("呃，兄弟們，我覺得，我覺得沒問題。","zh-Hant","normal"));
        Check("light zh-Hant","這個我知道。",SpeechCleanup.Source("額，這個我知道。",true,"zh-Hant","light"));
        Check("strong Chinese","我們贏了！",SpeechCleanup.Result("然後，就是說，我們贏了！","zh-Hant","strong"));
        Check("strong meaningful","他其实喜欢这个。",SpeechCleanup.Result("他其实喜欢这个。","zh","strong"));
        Check("strong Chinese quote","他说“然后，呃，啊”。",SpeechCleanup.Result("他说“然后，呃，啊”。","zh","strong"));
        foreach(string lang in new[]{"ja","ko","fr","es","it","de","pt-BR","original"}){
            const string foreign="Chat, il est ici.";
            Check("preserve "+lang,foreign,SpeechCleanup.Source(foreign,false,lang,"strong"));
            Check("preserve translated "+lang,foreign,SpeechCleanup.Result(foreign,lang,"normal"));
        }
        Check("auto Japanese","Chat, こんにちは。",SpeechCleanup.Source("Chat, こんにちは。",false,"auto","normal"));
        Check("auto Korean","Chat, 안녕!",SpeechCleanup.Result("Chat, 안녕!","auto","strong"));
        Console.WriteLine("Speech cleanup: {0}/{1} passed.", count-failures,count);
        return failures == 0 ? 0 : 1;
    }
}
