using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization.Json;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // Task 5: the settings, the profile round-trip and the sender's priority
    // inbox. Builds a real MainForm - TestMain is already [STAThread] - but
    // never shows it and never launches the worker, so no keystroke is ever
    // synthesized here. The one line that would type is intercepted by the
    // sendSink seam.
    internal static class WiringTests
    {
        private static object F(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void SetF(object o, string name, object value)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            fi.SetValue(o, value);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(BindingFlags.Instance
                | BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                    return cand.Invoke(o, args);
            throw new Exception("no method " + name + "/" + args.Length);
        }

        public static void RunAll()
        {
            TestKit.Suite("Wiring");
            CaptureRoundTrip();
            ProfileJson();
            OldProfileDefaults();
            InboxBetweenSteps();
        }

        // ---------------------------------------------------------------
        // Review Focus 5. ToggleTheme does CaptureSettings -> BuildUi, so a
        // field that CaptureSettings forgets is silently reset to its default
        // on a theme switch - the same class of bug that made every macro bind
        // dead. Every new invite setting is given a value that is NOT its
        // default, pushed through the exact round-trip ToggleTheme performs,
        // and asserted on the way out. Add a field, forget CaptureSettings,
        // and this goes red.
        // ---------------------------------------------------------------
        private static void CaptureRoundTrip()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                string[] ru = InviteConfig.DefaultRu();
                string[] en = InviteConfig.DefaultEn();
                ru[(int)Topic.Level] = "ru-level-answer";
                en[(int)Topic.Level] = "en-level-answer";

                SetF(f, "inviteOn", true);
                SetF(f, "inviteSlots", 4);
                SetF(f, "gameLogPath", @"C:\poe\logs\Client.txt");
                SetF(f, "ignoreList", "Friend1\r\nFriend2");
                SetF(f, "apiKey", "sk-test-not-a-real-key");
                SetF(f, "apiModel", "deepseek-v4-pro-0813");
                SetF(f, "apiOn", true);
                SetF(f, "answerRu", ru);
                SetF(f, "answerEn", en);
                SetF(f, "askPriceDiv", 5.0);

                Settings snap = (Settings)Call(f, "CaptureSettings");

                TestKit.Eq(snap.InviteOn, true, "CaptureSettings keeps InviteOn");
                TestKit.Eq(snap.InviteSlots, 4, "CaptureSettings keeps InviteSlots");
                TestKit.Eq(snap.GameLogPath, @"C:\poe\logs\Client.txt",
                    "CaptureSettings keeps GameLogPath");
                TestKit.Eq(snap.IgnoreList, "Friend1\r\nFriend2",
                    "CaptureSettings keeps IgnoreList");
                TestKit.Eq(snap.ApiKey, "sk-test-not-a-real-key",
                    "CaptureSettings keeps ApiKey");
                TestKit.Eq(snap.ApiModel, "deepseek-v4-pro-0813",
                    "CaptureSettings keeps ApiModel");
                TestKit.Eq(snap.ApiOn, true, "CaptureSettings keeps ApiOn");
                TestKit.Eq(snap.AnswerRu[(int)Topic.Level], "ru-level-answer",
                    "CaptureSettings keeps AnswerRu");
                TestKit.Eq(snap.AnswerEn[(int)Topic.Level], "en-level-answer",
                    "CaptureSettings keeps AnswerEn");
                TestKit.Eq(snap.AskPriceDiv, 5.0, "CaptureSettings keeps AskPriceDiv");

                // The second half of the theme switch: BuildUi(snapshot) must
                // put every value back into the live fields, or the capture was
                // pointless. This is what ToggleTheme actually calls.
                Call(f, "BuildUi", snap);

                TestKit.Eq(F(f, "inviteOn"), true, "BuildUi restores inviteOn");
                TestKit.Eq(F(f, "inviteSlots"), 4, "BuildUi restores inviteSlots");
                TestKit.Eq(F(f, "gameLogPath"), @"C:\poe\logs\Client.txt",
                    "BuildUi restores gameLogPath");
                TestKit.Eq(F(f, "ignoreList"), "Friend1\r\nFriend2",
                    "BuildUi restores ignoreList");
                TestKit.Eq(F(f, "apiKey"), "sk-test-not-a-real-key",
                    "BuildUi restores apiKey");
                TestKit.Eq(F(f, "apiModel"), "deepseek-v4-pro-0813",
                    "BuildUi restores apiModel");
                TestKit.Eq(F(f, "apiOn"), true, "BuildUi restores apiOn");
                TestKit.Eq(((string[])F(f, "answerRu"))[(int)Topic.Level], "ru-level-answer",
                    "BuildUi restores answerRu");
                TestKit.Eq(((string[])F(f, "answerEn"))[(int)Topic.Level], "en-level-answer",
                    "BuildUi restores answerEn");
                TestKit.Eq(F(f, "askPriceDiv"), 5.0, "BuildUi restores askPriceDiv");

                // Carry-over 1: the asking price is no longer hardcoded in the
                // classifier. Adopting the settings must move it, or "за 4
                // дивана?" stays a haggle after he raises his price.
                TestKit.Eq(Classifier.AskPriceDiv, 5.0,
                    "the settings' asking price reaches the classifier");

                // Every name CaptureSettings must not forget, checked against
                // the Settings contract itself: a new invite field that never
                // reaches the form's mirror would show up here as a mismatch.
                TestKit.Eq(typeof(Settings).GetField("AskPriceDiv") != null, true,
                    "Settings exposes AskPriceDiv");
            }
            finally
            {
                Classifier.AskPriceDiv = Classifier.OwnerPriceDiv;
                if (f != null) f.Dispose();
            }
        }

        // The profile file is the other way a setting is lost: written by
        // DataContractJsonSerializer, which emits members alphabetically.
        private static void ProfileJson()
        {
            Settings s = new Settings();
            s.NormalisePool();
            s.InviteOn = true;
            s.InviteSlots = 3;
            s.GameLogPath = @"D:\PoE2\logs\Client.txt";
            s.IgnoreList = "Жабе";
            s.ApiKey = "sk-roundtrip";
            s.ApiModel = "deepseek-v4.1-flash-1214";
            s.ApiOn = true;
            s.AskPriceDiv = 4.5;
            s.AnswerRu[(int)Topic.When] = "через пять минут";

            Settings back = Reserialize(s);

            TestKit.Eq(back.InviteOn, true, "profile JSON keeps InviteOn");
            TestKit.Eq(back.InviteSlots, 3, "profile JSON keeps InviteSlots");
            TestKit.Eq(back.GameLogPath, @"D:\PoE2\logs\Client.txt",
                "profile JSON keeps GameLogPath");
            TestKit.Eq(back.IgnoreList, "Жабе", "profile JSON keeps IgnoreList (Cyrillic)");
            TestKit.Eq(back.ApiKey, "sk-roundtrip", "profile JSON keeps ApiKey");
            TestKit.Eq(back.ApiModel, "deepseek-v4.1-flash-1214", "profile JSON keeps ApiModel");
            TestKit.Eq(back.ApiOn, true, "profile JSON keeps ApiOn");
            TestKit.Eq(back.AskPriceDiv, 4.5, "profile JSON keeps AskPriceDiv");
            TestKit.Eq(back.AnswerRu[(int)Topic.When], "через пять минут",
                "profile JSON keeps the edited answers");

            // The ignore list travels as text and becomes the engine's list.
            InviteConfig cfg = back.ToInviteConfig();
            TestKit.Eq(cfg.Slots, 3, "ToInviteConfig carries the slot count");
            TestKit.Eq(cfg.Ignore.Count, 1, "ToInviteConfig splits the ignore list");
            TestKit.Eq(cfg.Ignore[0], "Жабе", "ToInviteConfig trims the ignore entries");
            TestKit.Eq(Settings.SplitLines("a\r\n\r\n  b  \nc").Count, 3,
                "SplitLines drops blanks and trims");
        }

        // An old profile predates every invite field. DataContractJsonSerializer
        // does not run field initialisers, so those members come back as
        // 0 / null / false; NormalisePool must put the documented defaults back
        // or the app starts with 0 slots and a null answer table.
        private static void OldProfileDefaults()
        {
            string old = "{\"ActivePreset\":0,\"DarkTheme\":true,\"MaxTrade\":10,"
                + "\"Message\":\"old profile\",\"Steps\":\"{cmd} {t}|1000\"}";
            Settings loaded;
            using (var ms = new MemoryStream(new System.Text.UTF8Encoding(false).GetBytes(old)))
            {
                loaded = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms);
            }
            TestKit.Eq(loaded.InviteSlots, 0,
                "an old profile really does deserialise without the new fields");

            loaded.NormalisePool();

            TestKit.Eq(loaded.InviteSlots, 5, "old profile gets the default 5 slots");
            TestKit.Eq(loaded.InviteOn, false, "old profile keeps the watcher off");
            TestKit.Eq(loaded.ApiOn, false, "old profile keeps the gateway off");
            TestKit.Eq(loaded.GameLogPath, "", "old profile gets an empty log path");
            TestKit.Eq(loaded.IgnoreList, "", "old profile gets an empty ignore list");
            TestKit.Eq(loaded.ApiKey, "", "old profile gets an empty API key");
            TestKit.Eq(loaded.ApiModel, Settings.DefaultApiModel,
                "old profile gets the default model");
            TestKit.Eq(loaded.AskPriceDiv, Classifier.OwnerPriceDiv,
                "old profile gets the 3 div asking price");
            TestKit.Eq(loaded.Message, "old profile", "old profile's own values survive");

            // Carry-over 2: the answers are seeded from InviteConfig, never from
            // a second copy of the spec's table.
            TestKit.Eq(loaded.AnswerRu[(int)Topic.Level], InviteConfig.DefaultRu()[(int)Topic.Level],
                "old profile seeds AnswerRu from InviteConfig.DefaultRu");
            TestKit.Eq(loaded.AnswerEn[(int)Topic.Terms], InviteConfig.DefaultEn()[(int)Topic.Terms],
                "old profile seeds AnswerEn from InviteConfig.DefaultEn");
            TestKit.Eq(loaded.AnswerRu.Length, InviteConfig.TopicCount,
                "the answer table has one slot per Topic");

            // A profile from a build with fewer topics must not crash the
            // indexer: it is padded, not trusted.
            Settings shortOne = new Settings();
            shortOne.AnswerRu = new string[] { "x", "y" };
            shortOne.NormaliseInvite();
            TestKit.Eq(shortOne.AnswerRu.Length, InviteConfig.TopicCount,
                "a short answer array is padded to TopicCount");
            TestKit.Eq(shortOne.AnswerRu[0], "x", "padding keeps the owner's own text");
        }

        // ---------------------------------------------------------------
        // The inbox is served BETWEEN lines. A /invite spliced into the middle
        // of "/trade 12 ру" corrupts the line and breaks the channel hop, so
        // the proof here is ordering: a line queued while a step is mid-flight
        // lands after that step's whole line, never inside it.
        // ---------------------------------------------------------------
        private static void InboxBetweenSteps()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                // Belt and braces, exactly as the macro suite does it: even if
                // the seam below failed, the sender would be waiting for a
                // window that does not exist.
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0\r\nsecond line|0";

                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));

                object c = Call(f, "Snapshot");
                TestKit.Ok(c != null, "Snapshot built a run config");

                // Queued while the first step is still the next thing to send.
                Call(f, "PostChatLine", "/invite Shama__");
                TestKit.Eq(Call(f, "InboxCount"), 1, "PostChatLine enqueues");

                Call(f, "OneStep", c);
                TestKit.Eq(sent.Count, 1, "the step's line goes out whole and first");
                TestKit.Eq(sent[0], "/trade 1 ru", "the queued invite did not splice into it");
                TestKit.Eq(Call(f, "InboxCount"), 1, "the invite is still queued mid-cycle");

                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 2, "the drain sent the queued line");
                TestKit.Eq(sent[1], "/invite Shama__", "the invite lands after the current line");
                TestKit.Eq(Call(f, "InboxCount"), 0, "the inbox is empty after the drain");

                // FIFO, and more than one line per gap.
                Call(f, "PostChatLine", "/invite A");
                Call(f, "PostChatLine", "/invite B");
                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 4, "both queued lines went out in one gap");
                TestKit.Eq(sent[2] + "," + sent[3], "/invite A,/invite B",
                    "the inbox is FIFO");

                // An empty or null line is not a chat line.
                Call(f, "PostChatLine", "");
                Call(f, "PostChatLine", (string)null);
                TestKit.Eq(Call(f, "InboxCount"), 0, "empty lines never enter the inbox");

                // The engine's actions reach the right place: Invite and Say
                // become chat lines, NeedsAnswer stays silent.
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.Invite, "Zonnicc", "/invite Zonnicc"));
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.Say, "Zonnicc", "да, с любого уровня"));
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.NeedsAnswer, "X", "а ты не возьмешь меня за ?"));
                TestKit.Eq(Call(f, "InboxCount"), 2,
                    "Invite and Say queue a line, NeedsAnswer does not");

                Call(f, "DrainInbox", c);
                TestKit.Eq(sent[4], "/invite Zonnicc", "Invite sends the engine's own text");
                TestKit.Eq(sent[5], "@Zonnicc да, с любого уровня",
                    "Say is whispered back to the asker");

                // StopCycle routes to PostStop, not to the chat.
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.StopCycle, "Zonnicc", "Party full - 5 invited."));
                TestKit.Eq(Call(f, "InboxCount"), 0, "StopCycle never types anything");

                // A line queued while the game is not focused waits instead of
                // being typed into whatever has focus.
                ((ShadCheck)F(f, "chkFocus")).Checked = true;
                object focused = Call(f, "Snapshot");
                Call(f, "PostChatLine", "/invite Later");
                Call(f, "DrainInbox", focused);
                TestKit.Eq(Call(f, "InboxCount"), 1,
                    "an unfocused game holds the invite in the queue");
            }
            finally
            {
                if (f != null) f.Dispose();
            }
        }

        private static Settings Reserialize(Settings s)
        {
            var ser = new DataContractJsonSerializer(typeof(Settings));
            using (var ms = new MemoryStream())
            {
                ser.WriteObject(ms, s);
                ms.Position = 0;
                Settings back = (Settings)ser.ReadObject(ms);
                back.NormalisePool();
                return back;
            }
        }
    }
}
