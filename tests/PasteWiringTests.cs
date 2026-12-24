// The two pastes, as the PROGRAM does them (backlog from the field, items 1 and 2), and the key that
// raises the window (item 3).
//
// The point of this suite is the gap this project keeps falling into: code written, compiled, merged
// and released while nothing in the running program can reach it. It happened AGAIN in the very
// thing item 3 was modelled on - RebindCollectHotkey and CollectHotkey were built, saved, shown in
// Settings and had no caller anywhere, so the collect bind did nothing at all. So every check here
// starts at something the owner touches and ends at something the program does, and the two binds
// are pinned by their CALL SITES and not by their existence.
//
// Nothing is shown, typed or clicked, and no hotkey is registered: a suite that took F8 off the
// owner would be worse than no suite. Every phrase below is INVENTED - no real player name and no
// real line of the game is in this file.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class PasteWiringTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 24, 20, 0, 0);

        // An invented bark. The real five are not known (src\Pastes.cs says why), so the suite must
        // not pretend to know them either: what is tested is the MATCHING, on text of our own.
        private const string BossBark = "Болотный Истукан пал - приёмлю тьму";
        private const string BossTrigger = "истукан пал";

        public static void RunAll()
        {
            TestKit.Suite("Pastes - the briefing, the boss and the window key");

            SentencesCutOnEveryLineAndEveryStop();
            ANumberIsNotTheEndOfASentence();
            EverySentenceGoesToThePartyChannel();
            TheCapHoldsAndSaysWhatItDropped();
            MatchingIgnoresCaseYoAndDashes();
            AnEmptyTriggerListMatchesNothing();
            TheRowsReachTheMirrorsAndTheProfile();
            AProfileComesBackIntoTheRows();
            TheFullPartyPasteReachesTheSender();
            TheEngineItselfAsksForTheBriefing();
            TheEngineStaysSilentWhenTheBoxIsClear();
            EveryPaneSaysWhatItIsForWhileEmpty();
            ABossLineFiresThePaste();
            ASpeakingPlayerIsNotTheBoss();
            TheSameBarkTwiceIsOneDeath();
            TheWindowKeyIsBoundAndAskedFor();
            TheCollectKeyIsAskedForToo();
        }

        // ---- the cutting ---------------------------------------------------

        // His own words: "каждое предложение отдельно так же и паста".
        private static void SentencesCutOnEveryLineAndEveryStop()
        {
            List<string> cut = Pastes.Sentences("Привет всем.\r\nИдём за мной! Не умирайте.\nЖдём?");
            TestKit.Eq(cut.Count, 4, "two newlines and four sentences come out as four messages");
            if (cut.Count != 4) return;
            TestKit.Eq(cut[0], "Привет всем.", "the first keeps its full stop");
            TestKit.Eq(cut[1], "Идём за мной!", "a newline breaks, and so does the '!' after it");
            TestKit.Eq(cut[2], "Не умирайте.", "the rest of that line is its own message");
            TestKit.Eq(cut[3], "Ждём?", "a question mark ends one too");

            // A run of stops is one end, not three.
            List<string> run = Pastes.Sentences("Готово!!! Погнали...");
            TestKit.Eq(run.Count, 2, "'!!!' and '...' break once each");
            if (run.Count == 2) TestKit.Eq(run[0], "Готово!!!", "and the run stays on its sentence");

            TestKit.Eq(Pastes.Sentences("").Count, 0, "nothing in, nothing out");
            TestKit.Eq(Pastes.Sentences("   \r\n  \r\n").Count, 0, "blank lines are not messages");
        }

        // The one cut that must NOT happen: a price.
        private static void ANumberIsNotTheEndOfASentence()
        {
            List<string> one = Pastes.Sentences("Цена 3.5 дива с человека.");
            TestKit.Eq(one.Count, 1, "'3.5 дива' is one message, not two");
            if (one.Count == 1)
                TestKit.Eq(one[0], "Цена 3.5 дива с человека.", "and it arrives whole");

            TestKit.Eq(Pastes.Sentences("4. 5 дивов за двоих.").Count, 1,
                "nor does a stop before a digit break it");
            TestKit.Eq(Pastes.Sentences("Жду.Идём.").Count, 1,
                "a stop with no space after it is not an end either");

            // The case that actually exercises the digit guard, and the only one that does: here
            // the sentence before the stop has letters AND there is a space after it, so neither of
            // the other two refusals applies - a mutation that drops the guard splits this in two
            // and nothing else in this suite notices (measured 2026-12-24).
            TestKit.Eq(Pastes.Sentences("Ждём 4. 5 минут и заходим.").Count, 1,
                "a stop between a word and a digit is a number, not an end of sentence");

            // And the third refusal: too little in front of the stop to BE a sentence. An initial
            // or a numbered item is not one, and joining it to what follows is the safe reading.
            TestKit.Eq(Pastes.Sentences("А. Дальше идём вместе.").Count, 1,
                "one letter and a stop is an initial, not a sentence of its own");
        }

        // ---- the channel -----------------------------------------------------

        private static void EverySentenceGoesToThePartyChannel()
        {
            int dropped;
            List<string> lines = Pastes.PartyLines("Первое.\r\nВторое.", out dropped);
            TestKit.Eq(lines.Count, 2, "two sentences, two lines");
            TestKit.Eq(dropped, 0, "and nothing dropped");
            if (lines.Count != 2) return;
            TestKit.Eq(lines[0], "%Первое.", "the party marker is put on for him");
            TestKit.Eq(lines[1], "%Второе.", "on every line, not just the first");

            // His own marker is his own business - the handover's line is stored with one.
            List<string> his = Pastes.PartyLines("%уже с процентом.\r\n/invite Testy_Buyer", out dropped);
            TestKit.Eq(his.Count, 2, "both of his own lines survive");
            if (his.Count != 2) return;
            TestKit.Eq(his[0], "%уже с процентом.", "a line he marked himself is untouched");
            TestKit.Eq(his[1], "/invite Testy_Buyer", "and so is a command");
        }

        private static void TheCapHoldsAndSaysWhatItDropped()
        {
            string wall = "";
            for (int i = 0; i < Pastes.MaxLines + 3; i++) wall += "Строка номер " + (i + 1) + ".\r\n";

            int dropped;
            List<string> lines = Pastes.PartyLines(wall, out dropped);
            TestKit.Eq(lines.Count, Pastes.MaxLines, "the cap holds at MaxLines");
            TestKit.Eq(dropped, 3, "and the three it threw away are counted, not lost in silence");
            TestKit.Ok(Pastes.Detail("party full", lines.Count, dropped).IndexOf("dropped=3",
                StringComparison.Ordinal) >= 0, "the journal is told the count");
            TestKit.Ok(Pastes.Detail("party full", 2, 0).IndexOf("dropped",
                StringComparison.Ordinal) < 0, "and is not told about a cap that did not bite");
        }

        // ---- the matching ----------------------------------------------------

        // The Russian client writes these lines with a real "ё" and an en dash; nobody retyping one
        // into the box will get both right, so neither may decide a match.
        private static void MatchingIgnoresCaseYoAndDashes()
        {
            List<string> t = Pastes.Triggers("СМЕРТЬ – КАК ДВЕРЬ\r\n\r\n  приемлю тьму  ");
            TestKit.Eq(t.Count, 2, "two phrases, and the blank line is not a third");

            TestKit.Ok(Pastes.Hits("Смерть - как дверь. Войди в неё.", t),
                "a hyphen in the box matches an en dash in the log");
            TestKit.Ok(Pastes.Hits("... приёмлю тьму ...", t),
                "and 'приемлю' in the box matches 'приёмлю' in the log");
            TestKit.Ok(!Pastes.Hits("Ничего похожего он не сказал.", t),
                "and something else entirely does not match");

            // A blank line must never become a phrase that matches everything - that is how a paste
            // would fire on every line of the log.
            TestKit.Eq(Pastes.Triggers("\r\n   \r\n").Count, 0, "blank lines make no phrase at all");
        }

        private static void AnEmptyTriggerListMatchesNothing()
        {
            TestKit.Ok(!Pastes.Hits(BossBark, Pastes.Triggers(Pastes.BossLinesDefault)),
                "shipped empty, the list matches nothing - which is why the feature is inert");
            TestKit.Ok(!Pastes.Hits(BossBark, null), "and a null list is not a crash");
        }

        // ---- the rows the owner touches ---------------------------------------

        // Control -> mirror field -> CaptureSettings, on the REAL page: the panes have to be on the
        // Settings section the nav list can actually open, not merely constructed somewhere.
        private static void TheRowsReachTheMirrorsAndTheProfile()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Panel section = TestKit.SettingsSection(f, "Pastes");
                TestKit.Ok(section != null, "Settings has a Pastes section the list can open");

                ShadCheck onFull = (ShadCheck)Get(f, "chkPastePartyFull");
                ShadCheck onDead = (ShadCheck)Get(f, "chkPasteBossDead");
                ShadInput brief = (ShadInput)Get(f, "panePastePartyFull");
                ShadInput dead = (ShadInput)Get(f, "panePasteBossDead");
                ShadInput lines = (ShadInput)Get(f, "paneBossLines");
                TestKit.Ok(onFull != null && onDead != null && brief != null && dead != null
                    && lines != null, "all five controls exist");
                if (section == null || onFull == null || onDead == null || brief == null
                    || dead == null || lines == null) return;

                TestKit.Ok(TestKit.IsDescendant(onFull, section), "the full-party box is on that page");
                TestKit.Ok(TestKit.IsDescendant(brief, section), "and the briefing pane");
                TestKit.Ok(TestKit.IsDescendant(onDead, section), "and the boss box");
                TestKit.Ok(TestKit.IsDescendant(dead, section), "and the boss pane");
                TestKit.Ok(TestKit.IsDescendant(lines, section), "and the trigger list");

                // How it opens out of the box: both off, the texts at their defaults, and NO trigger.
                TestKit.Eq(onFull.Checked, false, "the briefing is off until he asks for it");
                TestKit.Eq(onDead.Checked, false, "and so is the boss paste");
                TestKit.Eq(brief.Text, Pastes.PartyFullDefault, "the briefing opens at the built-in text");
                TestKit.Eq(dead.Text, Pastes.BossDeadDefault, "and the boss line at its own");
                TestKit.Eq(lines.Text, "", "and the trigger list is EMPTY, as shipped");

                // Now drive each control to a value it does not already hold. A change-only handler
                // raises nothing when a test writes back what was already there, and a step that
                // then reads the value back says "correct" while having exercised nothing - which is
                // exactly how a dead setting passed its own test here once.
                TestKit.Eq(Get(f, "pastePartyFullOn"), false, "the mirror starts where the box does");
                onFull.Checked = true;
                onDead.Checked = true;
                brief.Text = "Новая паста. Второе предложение.";
                dead.Text = "Готово, заходите.";
                lines.Text = BossTrigger;

                TestKit.Eq(Get(f, "pastePartyFullOn"), true, "ticking the box writes its mirror");
                TestKit.Eq(Get(f, "pasteBossDeadOn"), true, "and the boss box writes its own");
                TestKit.Eq(Get(f, "pastePartyFullText"), "Новая паста. Второе предложение.",
                    "typing in the briefing pane reaches its mirror");
                TestKit.Eq(Get(f, "pasteBossDeadText"), "Готово, заходите.", "and the boss pane");
                TestKit.Eq(Get(f, "bossLinesText"), BossTrigger, "and the trigger list");

                Settings saved = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(saved.PastePartyFullOn, true, "and the profile saves the switch");
                TestKit.Eq(saved.PasteBossDeadOn, true, "and the other switch");
                TestKit.Eq(saved.PastePartyFull, "Новая паста. Второе предложение.",
                    "and the briefing text");
                TestKit.Eq(saved.PasteBossDead, "Готово, заходите.", "and the boss text");
                TestKit.Eq(saved.BossLines, BossTrigger, "and the phrases");
            }
            finally { f.Dispose(); }
        }

        // The other direction: a loaded profile has to show in the panes, or he edits last profile's
        // text and saves it over this one. AdoptInviteSettings runs before the page is built, so the
        // mirrors are what a rebuild reads.
        private static void AProfileComesBackIntoTheRows()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Settings cfg = new Settings();
                cfg.PastePartyFullOn = true;
                cfg.PastePartyFull = "Из профиля.";
                cfg.PasteBossDeadOn = true;
                cfg.PasteBossDead = "Из профиля, про босса.";
                cfg.BossLines = BossTrigger;
                cfg.ShowKey = (int)Keys.F6;

                Call(f, "AdoptInviteSettings", cfg);

                TestKit.Eq(Get(f, "pastePartyFullOn"), true, "the loaded switch reaches its mirror");
                TestKit.Eq(Get(f, "pastePartyFullText"), "Из профиля.", "and the loaded briefing");
                TestKit.Eq(Get(f, "pasteBossDeadText"), "Из профиля, про босса.", "and the boss text");
                TestKit.Eq(Get(f, "bossLinesText"), BossTrigger, "and the phrases");
                TestKit.Eq(Get(f, "showKey"), Keys.F6, "and the window key");

                // An OLD profile - every one of these absent - must read as off, and the texts must
                // read as the built-in ones and not as empty boxes.
                Settings old = new Settings();
                old.PastePartyFull = null;
                old.PasteBossDead = null;
                old.BossLines = null;
                Call(f, "AdoptInviteSettings", old);
                TestKit.Eq(Get(f, "pastePartyFullOn"), false, "an old profile comes up with it off");
                TestKit.Eq(Pastes.TextOr((string)Get(f, "pastePartyFullText"), Pastes.PartyFullDefault),
                    Pastes.PartyFullDefault, "and a null text reads as the built-in briefing");
                TestKit.Eq(Get(f, "bossLinesText"), "", "and a null trigger list as no trigger");
            }
            finally { f.Dispose(); }
        }

        // ---- what the program actually does -----------------------------------

        // The switch, the text and the sender's inbox, in one go: the paste has to arrive as SEVERAL
        // queued lines, which is the whole of the partner's request.
        private static void TheFullPartyPasteReachesTheSender()
        {
            MainForm f = Quiet();
            try
            {
                Set(f, "pastePartyFullText", "Пати собрана. Идём за мной!\r\nНе умирайте.");

                // Off: the engine must read the field, not the text.
                Set(f, "pastePartyFullOn", false);
                Call(f, "SayPartyFullPaste");
                TestKit.Eq(Queued(f).Count, 0, "with the box clear the party fills in silence");

                Set(f, "pastePartyFullOn", true);
                Call(f, "SayPartyFullPaste");
                List<string> sent = Queued(f);
                TestKit.Eq(sent.Count, 3, "three sentences, three separate chat lines - not one wall");
                if (sent.Count != 3) return;
                TestKit.Eq(sent[0], "%Пати собрана.", "the first sentence, in party chat");
                TestKit.Eq(sent[1], "%Идём за мной!", "the second, on its own line");
                TestKit.Eq(sent[2], "%Не умирайте.", "and the third");

                // An empty box is his own "say nothing", and must not post a bare "%".
                Clear(f);
                Set(f, "pastePartyFullText", "");
                Call(f, "SayPartyFullPaste");
                TestKit.Eq(Queued(f).Count, 0, "an empty briefing says nothing at all");
            }
            finally { Retire(f); }
        }

        // The seam itself: the ENGINE's full-party action, applied the way the watcher applies it.
        // Nothing here calls the paste by name - if ApplyInviteAction stopped asking for it, this is
        // the step that goes red.
        private static void TheEngineItselfAsksForTheBriefing()
        {
            MainForm f = Quiet();
            try
            {
                Set(f, "pastePartyFullOn", true);
                Set(f, "pastePartyFullText", "Собрались. Погнали.");

                InviteAction filled = new InviteAction(ActionKind.PartyFilled, "", "72");
                Call(f, "ApplyInviteAction", filled);

                List<string> sent = Queued(f);
                TestKit.Eq(sent.Count, 2, "the engine's own PartyFilled posted both sentences");
                if (sent.Count == 2)
                    TestKit.Eq(sent[0], "%Собрались.", "in the party channel, sentence by sentence");
            }
            finally { Retire(f); }
        }

        // The same seam with the box CLEAR. Both features ship off, so this is the state every
        // existing profile and every E2E scenario is in, and in it the pastes must put NOTHING in
        // the sender: the full party has to stop the round and say so, not type a briefing nobody
        // asked for. Pinned because the paste is queued AHEAD of the engine's own StopCycle -
        // StopClock adds PartyFilled before the StopCycle line is added (InviteEngine.cs:651) - so a
        // paste that fired unasked would be typed in front of the stop and the owner would read an
        // advert where the stop reason belongs.
        private static void TheEngineStaysSilentWhenTheBoxIsClear()
        {
            MainForm f = Quiet();
            try
            {
                TestKit.Eq(Get(f, "pastePartyFullOn"), false, "a fresh form has the briefing off");
                TestKit.Eq(Get(f, "pasteBossDeadOn"), false, "and the boss paste off");

                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.PartyFilled, "", "72"));
                TestKit.Eq(Queued(f).Count, 0, "a full party queues nothing while the box is clear");

                f.HearLine(Log("Болотный Истукан пал - приёмлю тьму"), T0);
                TestKit.Eq(Queued(f).Count, 0, "and neither does a bark");

                // Control: the same action with the box ticked DOES queue, so the step above is a
                // real silence and not a seam that was never reached.
                Set(f, "pastePartyFullOn", true);
                Set(f, "pastePartyFullText", "Контроль.");
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.PartyFilled, "", "72"));
                TestKit.Eq(Queued(f).Count, 1, "control - with it ticked the same action does queue");
            }
            finally { Retire(f); }
        }

        // docs/REDESIGN.md's own rule, which this section broke on its first run: a pane the owner
        // can empty has to say what being empty MEANS. WiringTests' scale sweep only asks panes over
        // 80 px; all three are asked here, because a blank 56 px box is just as puzzling.
        private static void EveryPaneSaysWhatItIsForWhileEmpty()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                string[] names = { "panePastePartyFull", "panePasteBossDead", "paneBossLines" };
                for (int i = 0; i < names.Length; i++)
                {
                    ShadInput pane = (ShadInput)Get(f, names[i]);
                    TestKit.Ok(pane != null, names[i] + " exists");
                    if (pane == null) continue;
                    TestKit.Ok(pane.Inner.Multiline, names[i] + " is a pane");
                    TestKit.Ok(!string.IsNullOrEmpty(pane.Placeholder),
                        names[i] + " says what it is for while it is empty, got '"
                        + pane.Placeholder + "'");
                    // And the hint must not be mistaken for content the program will send.
                    TestKit.Eq(pane.Placeholder == pane.Text, false,
                        names[i] + "'s hint is not its text");
                }
            }
            finally { f.Dispose(); }
        }

        // One line of the game's log, down the one road a line takes.
        private static void ABossLineFiresThePaste()
        {
            MainForm f = Quiet();
            try
            {
                Set(f, "pasteBossDeadOn", true);
                Set(f, "pasteBossDeadText", "Босс упал. Заходите.");

                // No phrase yet: this is how the feature SHIPS, and it must do nothing.
                Set(f, "bossLinesText", "");
                f.HearLine(Log(BossBark), T0);
                TestKit.Eq(Queued(f).Count, 0, "with no phrase in the box the bark does nothing");

                Set(f, "bossLinesText", BossTrigger);
                f.HearLine(Log(BossBark), T0.AddSeconds(1));
                List<string> sent = Queued(f);
                TestKit.Eq(sent.Count, 2, "the bark posted both sentences");
                if (sent.Count == 2)
                {
                    TestKit.Eq(sent[0], "%Босс упал.", "the first, in party chat");
                    TestKit.Eq(sent[1], "%Заходите.", "and the second on its own line");
                }

                // And the switch is read, not just the phrase.
                Clear(f);
                Set(f, "pasteBossDeadOn", false);
                Set(f, "bossPasteSaid", DateTime.MinValue);
                f.HearLine(Log(BossBark), T0.AddSeconds(2));
                TestKit.Eq(Queued(f).Count, 0, "with the box clear the same bark does nothing");
            }
            finally { Retire(f); }
        }

        // The forgery: somebody types the boss's line in chat. The program must not announce a kill
        // because a stranger wrote the words - the same rule ChatLog.Trusted holds every other notice
        // of the game's to.
        private static void ASpeakingPlayerIsNotTheBoss()
        {
            MainForm f = Quiet();
            try
            {
                Set(f, "pasteBossDeadOn", true);
                Set(f, "bossLinesText", BossTrigger);

                TestKit.Eq(f.HearBossLine(Log("#Testy_Troll: " + BossBark), FeedChannel.Global,
                    "INFO", T0), false, "global chat is not the game speaking");
                TestKit.Eq(f.HearBossLine(Log("@From Testy_Troll: " + BossBark), FeedChannel.WhisperIn,
                    "INFO", T0), false, "nor is a whisper");
                TestKit.Eq(f.HearBossLine(Log("%Testy_Troll: " + BossBark), FeedChannel.Party,
                    "INFO", T0), false, "nor the party channel");
                TestKit.Eq(f.HearBossLine(Log(BossBark), FeedChannel.None, "DEBUG", T0), false,
                    "nor a line outside the client's own INFO header");
                TestKit.Eq(Queued(f).Count, 0, "and none of the four posted anything");

                // Control: the same words, on the channel the client writes its own lines to.
                TestKit.Eq(f.HearBossLine(Log(BossBark), FeedChannel.None, "INFO", T0), true,
                    "control - the game's own line DOES fire it");
                TestKit.Ok(Queued(f).Count > 0, "and that one really posted");
            }
            finally { Retire(f); }
        }

        private static void TheSameBarkTwiceIsOneDeath()
        {
            MainForm f = Quiet();
            try
            {
                Set(f, "pasteBossDeadOn", true);
                Set(f, "bossLinesText", BossTrigger);
                Set(f, "pasteBossDeadText", "Готово.");

                TestKit.Eq(f.HearBossLine(Log(BossBark), FeedChannel.None, "INFO", T0), true,
                    "the first bark fires");
                TestKit.Eq(f.HearBossLine(Log(BossBark), FeedChannel.None, "INFO", T0.AddSeconds(5)),
                    false, "the same bark five seconds later is the same death");
                TestKit.Eq(Queued(f).Count, 1, "so the paste went out once");

                TestKit.Eq(f.HearBossLine(Log(BossBark), FeedChannel.None, "INFO", T0.AddMinutes(5)),
                    true, "five minutes on it is the next run's boss");
            }
            finally { Retire(f); }
        }

        // ---- the two binds ------------------------------------------------------
        //
        // Read, not pressed: registering a global hotkey in a suite would take a key off the owner.
        // What is read is the CALL SITE, because that is the thing that was missing - both of these
        // methods existed and compiled for releases while nothing called either.

        private static void TheWindowKeyIsBoundAndAskedFor()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Panel typing = TestKit.SettingsSection(f, "Typing and window");
                HotkeyBox box = (HotkeyBox)Get(f, "hkShow");
                TestKit.Ok(box != null, "the window key has a box");
                TestKit.Ok(TestKit.IsDescendant(box, typing),
                    "and it is on Typing and window, beside Start and Stop");
                if (box == null) return;
                TestKit.Eq(box.Key, Keys.None, "unbound out of the box");

                box.Key = Keys.F6;
                TestKit.Eq(((Settings)Call(f, "CaptureSettings")).ShowKey, (int)Keys.F6,
                    "and what he puts in it is saved");
                TestKit.Eq(f.ShowKeySaved, (int)Keys.F6, "ShowKeySaved reads the box once it exists");
            }
            finally { f.Dispose(); }

            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's sources", "not next to the suite"); return; }
            TestKit.Ok(Has(src, "RebindShowHotkey()"), "RebindShowHotkey is defined");
            TestKit.Ok(Calls(src, "RebindShowHotkey") >= 1,
                "and RebindHotkeys asks for it - the bind is REGISTERED, not merely saved");
            TestKit.Ok(Has(src, "ShowHotkey(id)"), "and WndProc hands the press to ShowHotkey");
            TestKit.Ok(Has(src, "UnregisterHotKey(Handle, HK_SHOW)"),
                "and a rebind gives the old key back");
        }

        // The regression this whole suite is shaped around: the collect bind was built, saved, shown
        // and never registered. If either call site goes again, this goes red.
        private static void TheCollectKeyIsAskedForToo()
        {
            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's sources", "not next to the suite"); return; }
            TestKit.Ok(Calls(src, "RebindCollectHotkey") >= 1,
                "RebindCollectHotkey has a caller - it had NONE until 2026-12-24");
            TestKit.Ok(Has(src, "CollectHotkey(id)"),
                "and WndProc hands the press to CollectHotkey - it did not");

            // The names are read by reflection too, so a rename breaks the pin loudly instead of
            // leaving it matching a string nothing uses any more.
            TestKit.Ok(Method("RebindCollectHotkey") != null, "and the method is still called that");
            TestKit.Ok(Method("CollectHotkey") != null, "and so is the handler");
            TestKit.Ok(Method("RebindShowHotkey") != null, "and the window key's");
            TestKit.Ok(Method("ShowHotkey") != null, "and its handler");
        }

        // ---- helpers --------------------------------------------------------------

        private static string Log(string body)
        {
            return "2026/12/24 20:00:00 1 x [INFO Client 1] " + body;
        }

        private static bool Has(string src, string text)
        {
            return src.IndexOf(text, StringComparison.Ordinal) >= 0;
        }

        // How many times the name is CALLED, not counting the line that defines it.
        private static int Calls(string src, string name)
        {
            int n = 0, at = 0;
            string needle = name + "()";
            while ((at = src.IndexOf(needle, at, StringComparison.Ordinal)) >= 0)
            {
                int bol = src.LastIndexOf('\n', at) + 1;
                string line = src.Substring(bol, at - bol);
                // A DEFINITION carries an access modifier before the name; a call does not.
                // Filtering on " bool " instead would have thrown away the real call site, which
                // reads "bool collectOk = RebindCollectHotkey();".
                if (line.IndexOf("private ", StringComparison.Ordinal) < 0
                    && line.IndexOf("internal ", StringComparison.Ordinal) < 0
                    && line.IndexOf("public ", StringComparison.Ordinal) < 0) n++;
                at += needle.Length;
            }
            return n;
        }

        private static MethodInfo Method(string name)
        {
            return typeof(MainForm).GetMethod(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        }

        // A form that starts nothing: no watcher, no screen, no phone, no classifier.
        private static MainForm Quiet()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "StopWatcher", (object)null);
                Set(f, "inviteOn", false);
                Set(f, "screenOn", false);
                Set(f, "inviteBackOn", false);
                Set(f, "tgOn", false);
                Set(f, "tgDaily", false);
                Set(f, "tgQuestions", false);
                Set(f, "apiOn", false);
                // The sender must never find a window to type into, whatever else happens.
                ((ShadInput)Get(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
            }
            catch (Exception) { Retire(f); throw; }
            return f;
        }

        private static void Retire(MainForm f)
        {
            try { Call(f, "StopWatcher", (object)null); }
            catch (Exception) { }
            f.Dispose();
        }

        // Every line PostChatLine put in the sender's inbox, in post order. Read off the real
        // ChatSender the form uses, so nothing here is a stand-in for the queue.
        private static List<string> Queued(MainForm f)
        {
            List<string> outp = new List<string>();
            ChatSender s = f.Sender;
            if (s == null) return outp;
            object raw = Get(s, "lines");
            System.Collections.IEnumerable all = raw as System.Collections.IEnumerable;
            if (all == null) return outp;
            lock (Get(s, "lineLock"))
            {
                foreach (object o in all)
                {
                    LineTicket t = o as LineTicket;
                    if (t != null && t.State == TicketState.Queued) outp.Add(t.Text);
                }
            }
            return outp;
        }

        // Everything queued so far, taken back, so the next step counts its own lines only. A null
        // owner is what PostChatLine posts under, and ChatSender never refuses a later null-owner
        // post because of it (Post guards the closed list with `owner != null`).
        private static void Clear(MainForm f)
        {
            if (f.Sender != null) f.Sender.Withdraw((object)null, "the suite");
        }

        private static object Get(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void Set(object o, string name, object value)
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
    }
}
