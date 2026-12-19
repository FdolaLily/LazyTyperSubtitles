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
        Console.WriteLine("Speech cleanup: {0}/{1} passed.", count-failures,count);
        return failures == 0 ? 0 : 1;
    }
}
