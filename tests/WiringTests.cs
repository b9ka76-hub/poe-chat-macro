using System;
using System.Collections;
using System.Net;
using System.Text;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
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
            PriceIsOneNumber();
            PartyPlaceholderTypesTheScreenCount();
            CaptureRoundTrip();
            ProfileJson();
            OldProfileDefaults();
            InboxBetweenSteps();
            PendingStopWaitsForTheInbox();
            StaleLinesAgeOut();
            ANewRoundDropsTheOldQueue();
            ClipboardSafety();
            StopKeepsTheWatcherSwitch();
            DecisionColumns();
            DecisionGapAcrossAMinute();
            DecisionCapAt200();
            DecisionHealthStates();
            DecisionFileSurvivesABadFolder();
            DecisionActionText();
            UpdateButtonIsWired();
            AutoScrollSurvives();
            ClassificationSeam();
            ClassifyingDoesNotFreezeTheUi();
            RunClockIsWired();
            GameFullSwitchIsWired();
            TelegramIsWired();
            PartyFullReachesTelegram();
            TwoMessagesAtMost();
            TheLastWordWins();
            NeverASecondRoundMessage();
            APushFromAFinishedRoundIsTakenAway();
            ProfileIdsDoNotClobberLiveOnes();
            AFailedEditIsTriedAgain();
            A429IsWaitedOut();
            ScreenSettingsSurvive();
            ScreenButtonsWaitForTheGame();
            PartyCounterReachesTheRail();
            PagesAreBuiltToTheScale();
            EveryControlLivesWhereTheContractSaysIt();
            TenBuyersAtOnce();
            OnePersonStaysInOrder();
            RowsDoNotCrossOver();
            TheWatcherThreadKeepsOffTheUi();
            ASecondRoundHearsFromTheScreen();
            ThePanelShapeIsOnlyReadUnderItsLock();
            AFailingCaptureDoesNotPinTheBar();
            APinnedLineSurvivesTheRebuild();
            TheStopReasonStandsBeforeAnythingThatCanBlock();
            OldProfilesStayOff();
            TheSequenceIsWired();
            TheCursorAlwaysGoesBack();
            NothingIsClickedBlind();
            AMissedStepStopsAndSaysSo();
            ScrollingPagesMeasureTheirOwnContent();
            NothingClipsTheWindow();
            CollapseNeverEnablesStart();
            HotkeysIgnoreTheCollapse();
            AClearedHotkeyIsNotAFault();
            AManualLapIsNotRewound();
            NothingIsLitWhileStopped();
            TheRailSaysWhatTheSenderIsDoing();
            TheSenderIsTheOneWriter();
            TheActiveVersionIsNotLit();
            JournalShapesSurviveTheSummary();
            PicturesAreCappedAndTheCapSaysSo();
            QuestionsOldProfileAndCheckbox();
            QuestionsAPressInvitesOnce();
            QuestionsAFullPartyInvitesNobody();
            QuestionsTheSweep();
            QuestionsTheTypedAnswer();
            QuestionsAreSentWithButtons();
            DeclinedWordsSurvive();
            TheRussianChannelCodeIsLatin();
            AnOldProfileHandsNothingOver();
            EveryCancelIsKeyedOnTheRunItself();
            StopStaysPressableWhileAHandoverRuns();
            TheRailHasItsOwnHandoverWords();
            AHandoverSaysWhatIsMissing();
            TheHandoverButtonDoesTheWholeThing();
            TheButtonWithTheBoxClearPromotesAndNoMore();
            ThePhoneAsksTheRunNotTheThread();
        }


        // ---------------------------------------------------------------
        // Task 3 of questions-to-telegram: the poller's handlers, driven
        // synchronously against a local fake Telegram. HandleTgUpdate and
        // TgSweep are exactly what the poller thread calls.
        // ---------------------------------------------------------------
        private sealed class FakeTg
        {
            public HttpListener L;
            public readonly List<string> Seen = new List<string>();
            public string FailDeleteOf = "";
            private int _next = 500;

            public static FakeTg Start(string prefix)
            {
                FakeTg t = new FakeTg();
                t.L = new HttpListener();
                t.L.Prefixes.Add(prefix);
                t.L.Start();
                Thread serve = new Thread(delegate()
                {
                    while (true)
                    {
                        HttpListenerContext ctx;
                        try { ctx = t.L.GetContext(); }
                        catch (Exception) { return; }
                        string one;
                        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                            one = ctx.Request.Url.AbsolutePath + "|" + r.ReadToEnd();
                        string reply;
                        if (one.IndexOf("/deleteMessage") >= 0 && t.FailDeleteOf.Length > 0
                            && one.IndexOf("message_id=" + t.FailDeleteOf) >= 0)
                            reply = "{\"ok\":false,\"description\":\"Bad Request: message can't be deleted\"}";
                        else
                            reply = "{\"ok\":true,\"result\":{\"message_id\":" + (++t._next) + "}}";
                        lock (t.Seen) t.Seen.Add(one);
                        byte[] data = Encoding.UTF8.GetBytes(reply);
                        try
                        {
                            ctx.Response.ContentLength64 = data.Length;
                            ctx.Response.OutputStream.Write(data, 0, data.Length);
                            ctx.Response.OutputStream.Close();
                        }
                        catch (Exception) { }
                    }
                });
                serve.IsBackground = true;
                serve.Start();
                return t;
            }

            public void Stop()
            {
                try { L.Stop(); } catch (Exception) { }
                try { L.Close(); } catch (Exception) { }
            }

            public int Count(string path, string contains)
            {
                int n = 0;
                lock (Seen)
                    for (int i = 0; i < Seen.Count; i++)
                        if (Seen[i].StartsWith("/123:ABC/" + path) && Seen[i].IndexOf(contains) >= 0) n++;
                return n;
            }

            public bool WaitFor(string path, string contains)
            {
                for (int i = 0; i < 80; i++)
                {
                    if (Count(path, contains) > 0) return true;
                    Thread.Sleep(100);
                }
                return false;
            }
        }

        private static Form QuestionForm(int slots, FakeTg fake, out InviteEngine e)
        {
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            SetF(f, "tgOn", true);
            SetF(f, "tgQuestions", true);
            SetF(f, "tgToken", "123:ABC");
            SetF(f, "tgChat", "424242");
            SetF(f, "tgTypeProbe", new Func<string>(delegate { return ""; }));
            Vocabulary v = Vocabulary.Default();
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = slots;
            cfg.Voc = v;
            e = new InviteEngine(cfg,
                delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
            e.NewRound(DateTime.UtcNow);
            SetF(f, "engine", e);
            return f;
        }

        private static TgUpdate Press(string id, char act)
        {
            TgUpdate u = new TgUpdate();
            u.UpdateId = 1; u.CallbackId = "cb" + id + act; u.Data = Questions.CallbackFor(id, act);
            u.Text = ""; u.ChatId = "424242";
            return u;
        }

        private static TgUpdate Typed(string text)
        {
            TgUpdate u = new TgUpdate();
            u.UpdateId = 2; u.CallbackId = ""; u.Data = ""; u.Text = text; u.ChatId = "424242";
            return u;
        }

        private static int Lines(Form f)
        {
            return ((ICollection)F(f, "tgLines")).Count;
        }

        private static void QuestionsOldProfileAndCheckbox()
        {
            TestKit.Suite("Questions: the switch");
            Settings s = new Settings();
            TestKit.Eq(s.TgQuestions, false, "TgQuestions is off at its zero value, so an old profile reads it as off");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadCheck box = (ShadCheck)F(f, "chkTgQuestions");
                TestKit.Ok(box != null && !box.Checked, "the checkbox exists and is off");
                TestKit.Eq(box.Text, "Questions to Telegram", "its caption is English, as the control rule says");
                TestKit.Ok(TestKit.IsDescendant(box, TestKit.SettingsSection(f, "Telegram")),
                    "it sits in Settings, in the Telegram section, found in " + TestKit.WhereIs(f, box));
                Click(box);
                TestKit.Ok((bool)F(f, "tgQuestions"), "clicking it turns the feature on");
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.TgQuestions, true, "CaptureSettings keeps it");
                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "tgQuestions"), true, "and BuildUi restores it");
            }
            finally { f.Dispose(); }
        }

        private static void QuestionsAPressInvitesOnce()
        {
            TestKit.Suite("Questions: a press that arrives twice invites once");
            FakeTg fake;
            try { fake = FakeTg.Start("http://127.0.0.1:8790/"); }
            catch (Exception ex) { TestKit.Ok(false, "no local listener: " + ex.Message); return; }
            string was = Tg.Api;
            Tg.Api = "http://127.0.0.1:8790/";
            InviteEngine e;
            Form f = QuestionForm(5, fake, out e);
            try
            {
                Questions q = (Questions)F(f, "questions");
                string id = q.Add("Bob", "за 3 дива сделаешь?", DateTime.UtcNow);
                q.SetMessageId(id, 41);

                Call(f, "HandleTgUpdate", Press(id, Questions.ActInvite), 0);
                Call(f, "HandleTgUpdate", Press(id, Questions.ActInvite), 0);

                TestKit.Eq(Call(f, "InboxCount"), 1, "one /invite is queued, not two");
                TestKit.Eq(e.InvitesSent, 1, "the engine spent one slot");
                TestKit.Eq(fake.Count("answerCallbackQuery", "callback_query_id"), 2,
                    "both deliveries were acknowledged, so no phone spins");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=41"), 1, "the question is deleted once");
                TestKit.Ok(q.Find(id) == null, "and the record is gone");
                TestKit.Eq(fake.Count("sendMessage", Uri.EscapeDataString("Позвал Bob")), 1,
                    "one short line says what happened");
                TestKit.Eq(Lines(f), 1, "and that line is queued to delete itself");

                // A press for a question this run never asked (a button left
                // from yesterday) is acknowledged and dropped, never routed.
                int before = e.InvitesSent;
                Call(f, "HandleTgUpdate", Press("zz9", Questions.ActInvite), 0);
                TestKit.Eq(e.InvitesSent, before, "a stale press invites nobody");
                TestKit.Eq(Call(f, "InboxCount"), 1, "and queues nothing");
                TestKit.Eq(fake.Count("answerCallbackQuery", "callback_query_id"), 3,
                    "but it is still acknowledged");

                // Another chat's press is not his.
                string id2 = q.Add("Eve", "x?", DateTime.UtcNow);
                TgUpdate foreign = Press(id2, Questions.ActInvite);
                foreign.ChatId = "999";
                Call(f, "HandleTgUpdate", foreign, 0);
                TestKit.Ok(q.Find(id2) != null && e.InvitesSent == before,
                    "a press from a stranger's chat does nothing");

                // Ignore: deleted, no line, no invite.
                string id3 = q.Add("Zed", "?", DateTime.UtcNow);
                q.SetMessageId(id3, 43);
                Call(f, "HandleTgUpdate", Press(id3, Questions.ActIgnore), 0);
                TestKit.Eq(fake.Count("deleteMessage", "message_id=43"), 1, "Игнор deletes the message");
                TestKit.Eq(e.InvitesSent, before, "and invites nobody");
            }
            finally { Tg.Api = was; f.Dispose(); fake.Stop(); }
        }

        private static void QuestionsAFullPartyInvitesNobody()
        {
            TestKit.Suite("Questions: a full party");
            FakeTg fake;
            try { fake = FakeTg.Start("http://127.0.0.1:8791/"); }
            catch (Exception ex) { TestKit.Ok(false, "no local listener: " + ex.Message); return; }
            string was = Tg.Api;
            Tg.Api = "http://127.0.0.1:8791/";
            InviteEngine e;
            Form f = QuestionForm(1, fake, out e);
            try
            {
                // One slot, spent by somebody else while the question sat there.
                e.Feed(ChatLog.Parse("@From A: +"), DateTime.UtcNow);
                TestKit.Eq(e.InvitesSent, 1, "the party's only slot is taken");

                Questions q = (Questions)F(f, "questions");
                string id = q.Add("Bob", "?", DateTime.UtcNow);
                q.SetMessageId(id, 51);
                Call(f, "HandleTgUpdate", Press(id, Questions.ActInvite), 0);

                TestKit.Eq(e.InvitesSent, 1, "nobody is invited into a full party");
                TestKit.Eq(Call(f, "InboxCount"), 0, "nothing is queued for the game");
                TestKit.Eq(fake.Count("sendMessage", Uri.EscapeDataString("пати уже полная")), 1,
                    "he is told «пати уже полная»");
                TestKit.Eq(Lines(f), 1, "and that failure line fades like the rest - his call, 2026-12-22");

                // The same, through the typed answer: nothing whispered either,
                // and his own reply is left in the chat.
                string id2 = q.Add("Cy", "?", DateTime.UtcNow);
                q.SetMessageId(id2, 52);
                Call(f, "HandleTgUpdate", Press(id2, Questions.ActAnswer), 0);
                Call(f, "HandleTgUpdate", Typed("да, заходи"), 77);
                TestKit.Eq(Call(f, "InboxCount"), 0, "a full party takes no whisper either");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=77"), 0,
                    "his typed reply stays when it could not be used");
                TestKit.Eq(Lines(f), 2, "and this one is queued to fade too");

                // No game window: the same promise, in words.
                SetF(f, "tgTypeProbe", new Func<string>(delegate { return "окно игры не найдено"; }));
                e.NewRound(DateTime.UtcNow);
                string id3 = q.Add("Di", "?", DateTime.UtcNow);
                Call(f, "HandleTgUpdate", Press(id3, Questions.ActInvite), 0);
                TestKit.Eq(Call(f, "InboxCount"), 0, "with no game window nothing is queued");
                TestKit.Eq(e.InvitesSent, 0, "and no slot is spent");
                TestKit.Eq(fake.Count("sendMessage", Uri.EscapeDataString("окно игры не найдено")), 1,
                    "he is told why");
                TestKit.Eq(Lines(f), 3, "and so is this one: the chat empties itself, the journal keeps the record");
            }
            finally { Tg.Api = was; f.Dispose(); fake.Stop(); }
        }

        private static void QuestionsTheSweep()
        {
            TestKit.Suite("Questions: the sweep");
            FakeTg fake;
            try { fake = FakeTg.Start("http://127.0.0.1:8792/"); }
            catch (Exception ex) { TestKit.Ok(false, "no local listener: " + ex.Message); return; }
            string was = Tg.Api;
            Tg.Api = "http://127.0.0.1:8792/";
            InviteEngine e;
            Form f = QuestionForm(5, fake, out e);
            try
            {
                fake.FailDeleteOf = "63";
                DateTime now = DateTime.UtcNow;
                Questions q = (Questions)F(f, "questions");
                string old = q.Add("Old", "?", now.AddSeconds(-301));
                q.SetMessageId(old, 61);
                string waiting = q.Add("Typing", "?", now.AddSeconds(-301));
                q.SetMessageId(waiting, 62);
                q.BeginWaiting(waiting, now.AddSeconds(-10));
                string stuck = q.Add("Stuck", "?", now.AddSeconds(-400));
                q.SetMessageId(stuck, 63);
                string fresh = q.Add("Fresh", "?", now.AddSeconds(-5));
                q.SetMessageId(fresh, 64);

                Call(f, "TgSweep", now);

                TestKit.Eq(fake.Count("deleteMessage", "message_id=61"), 1, "the five-minute-old question is deleted");
                TestKit.Ok(q.Find(old) == null, "and forgotten");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=62"), 0, "a waiting one, pressed 10 s ago, is left alone");
                TestKit.Ok(q.Find(waiting) != null, "and kept");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=63"), 1, "a delete that Telegram refuses was still tried");
                TestKit.Ok(q.Find(stuck) == null, "and the record goes anyway, or it would be immortal");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=64"), 0, "a fresh question is untouched");

                // The self-deleting line goes after 60 s, not before.
                Call(f, "HandleTgUpdate", Press(fresh, Questions.ActInvite), 0);
                TestKit.Eq(Lines(f), 1, "a done line is waiting to go");
                Call(f, "TgSweep", now.AddSeconds(30));
                TestKit.Eq(Lines(f), 1, "it stays at 30 s");
                Call(f, "TgSweep", now.AddSeconds(61));
                TestKit.Eq(Lines(f), 0, "it is gone after a minute");
                TestKit.Ok(fake.Count("deleteMessage", "message_id=5") >= 1, "and was deleted in the chat");
            }
            finally { Tg.Api = was; f.Dispose(); fake.Stop(); }
        }

        private static void QuestionsTheTypedAnswer()
        {
            TestKit.Suite("Questions: the typed answer");
            FakeTg fake;
            try { fake = FakeTg.Start("http://127.0.0.1:8793/"); }
            catch (Exception ex) { TestKit.Ok(false, "no local listener: " + ex.Message); return; }
            string was = Tg.Api;
            Tg.Api = "http://127.0.0.1:8793/";
            InviteEngine e;
            Form f = QuestionForm(5, fake, out e);
            try
            {
                Questions q = (Questions)F(f, "questions");

                // Nothing waiting: ignored, never routed to some other question.
                string other = q.Add("Other", "?", DateTime.UtcNow);
                q.SetMessageId(other, 70);
                Call(f, "HandleTgUpdate", Typed("привет"), 90);
                TestKit.Eq(Call(f, "InboxCount"), 0, "a reply with nothing waiting queues nothing");
                TestKit.Ok(q.Find(other) != null, "and does not touch a question that is not waiting");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=90"), 0, "and his message is left alone");

                // Press «Ответить и позвать»: buttons give way to a waiting line.
                Call(f, "HandleTgUpdate", Press(other, Questions.ActAnswer), 0);
                TestKit.Eq(fake.Count("editMessageText", "message_id=70"), 1, "the question becomes a waiting line");
                TestKit.Ok(q.Find(other).Waiting, "and the five minutes restart from the press");
                TestKit.Eq(Call(f, "InboxCount"), 0, "nothing is typed yet");

                // A second press of the same button changes nothing.
                Call(f, "HandleTgUpdate", Press(other, Questions.ActAnswer), 0);
                TestKit.Eq(fake.Count("editMessageText", "message_id=70"), 1, "a repeated press edits nothing again");

                // He types the answer.
                Call(f, "HandleTgUpdate", Typed("да, с любого уровня"), 91);
                TestKit.Eq(Call(f, "InboxCount"), 2, "a whisper and an invite are queued");
                TestKit.Eq(e.InvitesSent, 1, "one slot is spent");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=70"), 1, "the bot deletes its question");
                TestKit.Eq(fake.Count("deleteMessage", "message_id=91"), 1, "and his typed reply");
                TestKit.Eq(fake.Count("sendMessage", Uri.EscapeDataString("Ответил и позвал Other")), 1,
                    "and posts one line");
                TestKit.Eq(Lines(f), 1, "that deletes itself");
                TestKit.Ok(q.Find(other) == null, "the question is closed");

                // The same message arriving a second time finds nothing waiting.
                Call(f, "HandleTgUpdate", Typed("да, с любого уровня"), 91);
                TestKit.Eq(Call(f, "InboxCount"), 2, "a double-delivered reply answers nobody twice");

                // Order in the inbox: the whisper first, then the invite.
                object c = Call(f, "Snapshot");
                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                c = Call(f, "Snapshot");
                Call(f, "DrainInbox", c);
                TestKit.Eq(string.Join("|", sent.ToArray()), "@Other да, с любого уровня|/invite Other",
                    "the player is told, then invited");
            }
            finally { Tg.Api = was; f.Dispose(); fake.Stop(); }
        }

        private static void QuestionsAreSentWithButtons()
        {
            TestKit.Suite("Questions: sending");
            FakeTg fake;
            try { fake = FakeTg.Start("http://127.0.0.1:8794/"); }
            catch (Exception ex) { TestKit.Ok(false, "no local listener: " + ex.Message); return; }
            string was = Tg.Api;
            Tg.Api = "http://127.0.0.1:8794/";
            InviteEngine e;
            Form f = QuestionForm(5, fake, out e);
            try
            {
                SetF(f, "tgQuestions", false);
                SetF(f, "roundOpen", true);
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.NeedsAnswer, "Bob", "за 3 дива?"));
                Thread.Sleep(300);
                TestKit.Eq(fake.Count("sendMessage", ""), 0, "with the switch off nothing leaves the PC");

                SetF(f, "tgQuestions", true);
                SetF(f, "roundOpen", false);
                e.StopRound(DateTime.UtcNow);   // the clock is part of the gate too
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.NeedsAnswer, "Bob", "за 3 дива?"));
                Thread.Sleep(300);
                TestKit.Eq(fake.Count("sendMessage", ""), 0, "with the macro not running nothing leaves either");

                SetF(f, "roundOpen", true);
                Call(f, "ApplyInviteAction", new InviteAction(ActionKind.NeedsAnswer, "Bob", "за 3 дива?"));
                TestKit.Ok(fake.WaitFor("sendMessage", Uri.EscapeDataString("за 3 дива?")),
                    "switched on and running, the question is sent");
                TestKit.Ok(fake.Count("sendMessage", "reply_markup") == 1
                    && fake.Count("sendMessage", Uri.EscapeDataString("Ответить и позвать")) == 1,
                    "with its three buttons");
                TestKit.Eq(fake.Count("sendMessage", "Bob"), 0, "and without the nickname");
                TestKit.Eq(((Questions)F(f, "questions")).Expired(DateTime.MaxValue).Length, 1,
                    "one question is pending");
            }
            finally
            {
                try { Call(f, "StopTgPoller"); } catch (Exception) { }
                Tg.Api = was; f.Dispose(); fake.Stop();
            }
        }

        // ---------------------------------------------------------------
        // Task 4 of the journal plan. The call sites write details that
        // Journal.Summarize PARSES; a site that writes another shape makes its
        // count read zero with no error anywhere. So the shapes are built by
        // the same helpers the call sites use, and read back by the real
        // summary here.
        private static string Summed(string kind, string detail)
        {
            return Journal.Summarize(new string[] { Journal.Line(DateTime.Now, kind, detail) });
        }

        private static void JournalShapesSurviveTheSummary()
        {
            TestKit.Suite("Journal call sites: details the summary can read");

            string gw = Summed(Journal.Decide, MainForm.DecideDetail("QUESTION:PRICE", "gw", false, 1.26, "answer ru"));
            TestKit.Ok(gw.IndexOf("QUESTION:PRICE: 1") >= 0, "a verdict is counted by its label: " + gw);
            TestKit.Ok(gw.IndexOf("шлюз: 1") >= 0, "a gateway answer counts as gateway: " + gw);
            TestKit.Ok(gw.IndexOf("ср. 1.3 с") >= 0, "and its seconds are averaged: " + gw);

            string wl = Summed(Journal.Decide, MainForm.DecideDetail("JUNK", "wl", false, -1.0, "ignore"));
            TestKit.Ok(wl.IndexOf("словарь: 1") >= 0, "a word-list answer counts as the word list: " + wl);
            TestKit.Ok(wl.IndexOf("шлюз: 0") >= 0, "and not as the gateway: " + wl);

            string none = MainForm.DecideDetail("JUNK", "gw", false, -1.0, "ignore");
            TestKit.Ok(none.IndexOf("sec=-1") >= 0, "nothing measured is sec=-1: " + none);
            TestKit.Ok(Summed(Journal.Decide, none).IndexOf("(ср.") < 0,
                "and -1 is left out of the average");

            string game = Summed(Journal.Decide, MainForm.DecideDetail("GAME", "-", false, -1.0, "stop"));
            TestKit.Ok(game.IndexOf("шлюз: 0, словарь: 0") >= 0,
                "a decision the game made is neither source: " + game);

            string filled = Summed(Journal.Party, MainForm.PartyFilledDetail("42"));
            TestKit.Ok(filled.IndexOf("Групп собрано: 1 (ср. 42 с)") >= 0, "a filled party: " + filled);
            string unknown = MainForm.PartyFilledDetail("");
            TestKit.Ok(Summed(Journal.Party, unknown).IndexOf("Групп собрано: 1") >= 0,
                "a party filled with no span is still a filled party: " + unknown);

            string agree = Summed(Journal.Screen, MainForm.ScreenDetail(120, 56, 3, 3, 2.0, true));
            TestKit.Ok(agree.IndexOf("расходился с приходами: 0") >= 0, "agreeing is not counted: " + agree);
            string differ = MainForm.ScreenDetail(120, 56, 4, 2, 2.0, true);
            TestKit.Ok(Summed(Journal.Screen, differ).IndexOf("расходился с приходами: 1") >= 0,
                "disagreeing is counted: " + differ);
            TestKit.Ok(differ.IndexOf("row=120") >= 0 && differ.IndexOf("pitch=56") >= 0
                && differ.IndexOf("count=4") >= 0 && differ.IndexOf("arrived=2") >= 0
                && differ.IndexOf("fresh=yes") >= 0,
                "and the reading carries row, pitch, count, arrivals and freshness: " + differ);

            string ok = Summed(Journal.Tg, MainForm.TgDetail("edit", true, ""));
            TestKit.Ok(ok.IndexOf("Сбоев телеграма: 0") >= 0, "a send that went through is not a failure: " + ok);
            string bad = MainForm.TgDetail("send", false, "timeout");
            TestKit.Ok(Summed(Journal.Tg, bad).IndexOf("Сбоев телеграма: 1") >= 0,
                "a send that did not is: " + bad);
            TestKit.Ok(MainForm.TgDetail("delete", true, "").IndexOf("fail") < 0,
                "no success line contains the word fail");

            TestKit.Ok(Summed(Journal.Invite, MainForm.InviteDetail(true, "Bob")).IndexOf("Приглашений отправлено: 1, отказов: 0") >= 0,
                "an invite sent starts with sent");
            TestKit.Ok(Summed(Journal.Invite, MainForm.InviteDetail(false, "party full")).IndexOf("Приглашений отправлено: 0, отказов: 1") >= 0,
                "an invite refused starts with refused");
        }

        private static byte[] Strip(int w, int h)
        {
            byte[] g = new byte[w * h];
            for (int i = 0; i < g.Length; i++) g[i] = (byte)(i % 251);
            return g;
        }

        private static void PicturesAreCappedAndTheCapSaysSo()
        {
            TestKit.Suite("Pictures: twenty a day, and the refusal is journaled");

            string dir = Path.Combine(Path.GetTempPath(), "poe-shots-" + Guid.NewGuid().ToString("N"));
            try
            {
                ShotBudget budget = new ShotBudget();
                DateTime day = new DateTime(2026, 12, 22, 20, 0, 0);
                byte[] grey = Strip(160, 90);

                // Written against ShotBudget.PerDay, not against a number typed
                // here: the owner raised the day's allowance from 20 to 120 on
                // 2026-12-22, and a test that pins the old number would fail
                // for the setting rather than for the behaviour.
                int cap = ShotBudget.PerDay;
                int kept = 0, refused = 0;
                for (int i = 0; i < cap + 5; i++)
                {
                    bool k = MainForm.KeepShotTo(dir, budget, day.AddSeconds(i), "reading disagrees", grey, 160, 90);
                    if (k) kept++; else refused++;
                    if (i == cap - 1) TestKit.Eq(kept, cap, "the whole day's allowance is kept");
                    if (i == cap) TestKit.Ok(!k, "and the one past it is refused");
                }
                TestKit.Eq(kept, cap, "the allowance, kept in all");
                TestKit.Eq(refused, 5, "five refused");

                string[] files = Directory.GetFiles(Journal.ShotDir(dir), "shot-2026-12-22-*.png");
                TestKit.Eq(files.Length, cap, "a picture on disk each, named the way ZipShots matches them");
                TestKit.Ok(new FileInfo(files[0]).Length > 100, "and they are real PNGs, not empty files");

                string[] lines = File.ReadAllLines(Journal.FileFor(dir, day));
                int shotLines = 0, capLines = 0;
                for (int i = 0; i < lines.Length; i++)
                {
                    if (lines[i].IndexOf(" SHOT    | ") >= 0) shotLines++;
                    if (lines[i].IndexOf("cap") >= 0
                        && lines[i].IndexOf(cap.ToString(System.Globalization.CultureInfo.InvariantCulture)) >= 0)
                        capLines++;
                }
                TestKit.Eq(shotLines, cap, "one SHOT line per kept picture");
                TestKit.Eq(capLines, 5, "and a line each time the cap bit - never a silent refusal");
                TestKit.Ok(Journal.Summarize(lines).IndexOf("снимков: "
                        + cap.ToString(System.Globalization.CultureInfo.InvariantCulture)) >= 0,
                    "a refusal is not counted as a picture in the summary");

                string err;
                string zip = Journal.ZipShots(dir, day, out err);
                TestKit.Ok(zip.Length > 0, "ZipShots finds what KeepShotTo wrote: " + err);

                // The next day starts again from zero.
                DateTime next = day.AddDays(1);
                TestKit.Ok(MainForm.KeepShotTo(dir, budget, next, "calibrate", grey, 160, 90),
                    "the counter resets on a new day");
                TestKit.Eq(Directory.GetFiles(Journal.ShotDir(dir), "shot-2026-12-23-*.png").Length, 1,
                    "and the new day's picture carries the new day");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }

            // A picture that cannot be written is not kept and does not use up
            // the day's allowance, and nothing is thrown at the watcher.
            string blocker = Path.Combine(Path.GetTempPath(), "poe-shots-file-" + Guid.NewGuid().ToString("N"));
            File.WriteAllText(blocker, "x");
            try
            {
                ShotBudget b = new ShotBudget();
                DateTime d = new DateTime(2026, 12, 22, 21, 0, 0);
                bool threw = false, got = true;
                try { got = MainForm.KeepShotTo(blocker, b, d, "calibrate", Strip(4, 4), 4, 4); }
                catch (Exception) { threw = true; }
                TestKit.Ok(!threw, "a folder that cannot be made does not throw");
                TestKit.Ok(!got, "and says the picture was not kept");

                bool threw2 = false, got2 = true;
                try { got2 = MainForm.KeepShotTo(blocker, b, d, "calibrate", null, 0, 0); }
                catch (Exception) { threw2 = true; }
                TestKit.Ok(!threw2 && !got2, "a missing capture is refused, not thrown");
            }
            finally { try { File.Delete(blocker); } catch (Exception) { } }
        }

        // Clicking a ShadCheck is the only thing that raises CheckedChanged -
        // assigning Checked does not - so the suite clicks it the way a hand
        // does, through the protected handler.
        // ---------------------------------------------------------------
        // a66cd00. Three buttons have to look at the SCREEN: Calibrate,
        // Calibrate invites, Hand over the party. Clicking a button makes this
        // window the foreground one, so each of them must go through
        // AfterSwitchToGame - wait for the game to come forward - and must
        // NOT run its work on the spot: run on the spot, Calibrate measures
        // whatever window is in front (it once measured an editor) or, with
        // its guard, can never pass at all.
        //
        // The wiring lives in the body of BuildAdvanced, which is exactly what
        // a redesign rewrites. Wire a button straight to its handler again and
        // this goes red: the work would have run, or refused, immediately.
        // ---------------------------------------------------------------
        // The LIVE button first. While the redesign is built, the legacy
        // builders still run and park their pages, so the first match in the
        // form can be a parked twin wired by the old code - green, and proving
        // nothing about the button he presses. The shell's pages are searched
        // first; the whole form is the fallback, so the three are found
        // wherever they live.
        private static ShadButton FindButton(Form f, string caption)
        {
            foreach (Panel page in TestKit.ShellPagePanels(f))
            {
                ShadButton b = TestKit.ButtonUnder(page, caption);
                if (b != null) return b;
            }
            return TestKit.ButtonUnder(f, caption);
        }

        private static void ScreenButtonsWaitForTheGame()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                // A window that cannot exist: whatever is really in front of
                // the person running the suite, it is not "the game".
                SetF(f, "wantedTitle", "no-such-window-7f3a91");

                string[] captions = { "Calibrate the party panel", "Calibrate invites", "Hand over the party" };
                string[] says = { "калибровка:", "калибровка приглашений:", "передача лидерства:" };
                for (int i = 0; i < captions.Length; i++)
                {
                    ShadButton b = FindButton(f, captions[i]);
                    TestKit.Ok(b != null, "the \"" + captions[i] + "\" button exists");
                    if (b == null) continue;

                    SetF(f, "screenNote", "");
                    Call(b, "OnClick", EventArgs.Empty);
                    string note = (string)F(f, "screenNote");
                    TestKit.Check(note.StartsWith(says[i], StringComparison.Ordinal)
                                  && note.IndexOf("переключись", StringComparison.Ordinal) >= 0,
                                  "\"" + captions[i] + "\" waits for the game instead of running at once", note);
                }

                TestKit.Eq(F(f, "calPresses"), 0, "Calibrate did not measure the window that was in front");
                TestKit.Eq(F(f, "invCalPresses"), 0, "Calibrate invites did not memorise it either");
                TestKit.Eq(F(f, "promoteBusy"), false, "and the handover did not start");
            }
            finally { if (f != null) f.Dispose(); }
        }

        private static void Click(ShadCheck box)
        {
            MethodInfo mi = typeof(ShadCheck).GetMethod("OnClick",
                BindingFlags.Instance | BindingFlags.NonPublic);
            mi.Invoke(box, new object[] { EventArgs.Empty });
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

                Vocabulary voc = Vocabulary.Default();
                voc.Find("level").Ru = "ru-level-answer";
                voc.Find("level").En = "en-level-answer";

                SetF(f, "inviteOn", true);
                SetF(f, "inviteSlots", 4);
                SetF(f, "gameLogPath", @"C:\poe\logs\Client.txt");
                SetF(f, "characterName", "Seller_One");
                SetF(f, "ignoreList", "Friend1\r\nFriend2");
                SetF(f, "apiKey", "sk-test-not-a-real-key");
                SetF(f, "apiModel", "deepseek-v4-pro-0813");
                SetF(f, "apiOn", true);
                SetF(f, "vocab", voc);
                SetF(f, "askPriceDiv", 5.0);
                SetF(f, "onlyGameFull", true);
                SetF(f, "screenOn", true);
                SetF(f, "resumeOnLeave", true);
                SetF(f, "promoteOn", true);
                SetF(f, "runnerNick", "TheRunner");
                SetF(f, "promoteDy", 95);
                // The automatic handover's five (handover design v5, section 9).
                SetF(f, "autoHandover", true);
                SetF(f, "runnerChar", "RunnerChar");
                SetF(f, "handoverSay", "%платит {runner}");
                SetF(f, "autoNextRound", true);
                SetF(f, "nextRoundMinutes", 4);
                SetF(f, "overlayOn", true);
                SetF(f, "overlayBounds", new Rectangle(40, 500, 800, 300));

                Settings snap = (Settings)Call(f, "CaptureSettings");

                TestKit.Eq(snap.InviteOn, true, "CaptureSettings keeps InviteOn");
                TestKit.Eq(snap.InviteSlots, 4, "CaptureSettings keeps InviteSlots");
                TestKit.Eq(snap.GameLogPath, @"C:\poe\logs\Client.txt",
                    "CaptureSettings keeps GameLogPath");
                TestKit.Eq(snap.CharacterName, "Seller_One", "CaptureSettings keeps CharacterName");
                TestKit.Eq(snap.IgnoreList, "Friend1\r\nFriend2",
                    "CaptureSettings keeps IgnoreList");
                TestKit.Eq(snap.ApiKey, "sk-test-not-a-real-key",
                    "CaptureSettings keeps ApiKey");
                TestKit.Eq(snap.ApiModel, "deepseek-v4-pro-0813",
                    "CaptureSettings keeps ApiModel");
                TestKit.Eq(snap.ApiOn, true, "CaptureSettings keeps ApiOn");
                TestKit.Eq(snap.Words.Find("level").Ru, "ru-level-answer",
                    "CaptureSettings keeps the Russian answer");
                TestKit.Eq(snap.Words.Find("level").En, "en-level-answer",
                    "CaptureSettings keeps the English answer");
                TestKit.Eq(snap.AskPriceDiv, 5.0, "CaptureSettings keeps AskPriceDiv");
                TestKit.Eq(snap.InviteOnlyGameFull, true,
                    "CaptureSettings keeps InviteOnlyGameFull");
                TestKit.Eq(snap.ScreenOn, true, "CaptureSettings keeps ScreenOn");
                TestKit.Eq(snap.ResumeOnLeave, true, "CaptureSettings keeps ResumeOnLeave");
                TestKit.Eq(snap.PromoteOn, true, "CaptureSettings keeps PromoteOn");
                TestKit.Eq(snap.RunnerNick, "TheRunner", "CaptureSettings keeps RunnerNick");
                TestKit.Eq(snap.PromoteOffsetKnown, true, "CaptureSettings keeps that the offset is known");
                TestKit.Eq(snap.PromoteDy, 95, "CaptureSettings keeps the learned menu offset");
                TestKit.Eq(snap.AutoHandover, true, "CaptureSettings keeps AutoHandover");
                TestKit.Eq(snap.RunnerChar, "RunnerChar", "CaptureSettings keeps the runner's character");
                TestKit.Eq(snap.HandoverSay, "%платит {runner}", "CaptureSettings keeps the party line");
                TestKit.Eq(snap.AutoNextRound, true, "CaptureSettings keeps AutoNextRound");
                TestKit.Eq(snap.NextRoundMinutes, 4, "CaptureSettings keeps his minutes");
                TestKit.Eq(snap.OverlayOn, true, "CaptureSettings keeps OverlayOn");
                TestKit.Eq(new Rectangle(snap.OverlayX, snap.OverlayY, snap.OverlayW, snap.OverlayH),
                    new Rectangle(40, 500, 800, 300), "CaptureSettings keeps where he put the overlay");

                // The second half of the theme switch: BuildUi(snapshot) must
                // put every value back into the live fields, or the capture was
                // pointless. This is what ToggleTheme actually calls.
                Call(f, "BuildUi", snap);

                TestKit.Eq(F(f, "inviteOn"), true, "BuildUi restores inviteOn");
                TestKit.Eq(F(f, "inviteSlots"), 4, "BuildUi restores inviteSlots");
                TestKit.Eq(F(f, "gameLogPath"), @"C:\poe\logs\Client.txt",
                    "BuildUi restores gameLogPath");
                TestKit.Eq(F(f, "characterName"), "Seller_One", "BuildUi restores characterName");
                TestKit.Eq(F(f, "ignoreList"), "Friend1\r\nFriend2",
                    "BuildUi restores ignoreList");
                TestKit.Eq(F(f, "apiKey"), "sk-test-not-a-real-key",
                    "BuildUi restores apiKey");
                TestKit.Eq(F(f, "apiModel"), "deepseek-v4-pro-0813",
                    "BuildUi restores apiModel");
                TestKit.Eq(F(f, "apiOn"), true, "BuildUi restores apiOn");
                TestKit.Eq(((Vocabulary)F(f, "vocab")).Find("level").Ru, "ru-level-answer",
                    "BuildUi restores the Russian answer");
                TestKit.Eq(((Vocabulary)F(f, "vocab")).Find("level").En, "en-level-answer",
                    "BuildUi restores the English answer");
                TestKit.Eq(F(f, "askPriceDiv"), 5.0, "BuildUi restores askPriceDiv");
                TestKit.Eq(F(f, "onlyGameFull"), true, "BuildUi restores onlyGameFull");
                TestKit.Eq(F(f, "screenOn"), true, "BuildUi restores screenOn");
                TestKit.Eq(F(f, "resumeOnLeave"), true, "BuildUi restores resumeOnLeave");
                TestKit.Eq(F(f, "promoteOn"), true, "BuildUi restores promoteOn");
                TestKit.Eq(F(f, "runnerNick"), "TheRunner", "BuildUi restores runnerNick");
                TestKit.Eq(F(f, "promoteDy"), 95,
                    "BuildUi restores the learned menu offset - a theme switch does not forget it");
                TestKit.Eq(F(f, "autoHandover"), true, "BuildUi restores autoHandover");
                TestKit.Eq(F(f, "runnerChar"), "RunnerChar", "BuildUi restores the runner's character");
                TestKit.Eq(F(f, "handoverSay"), "%платит {runner}", "BuildUi restores the party line");
                TestKit.Eq(F(f, "autoNextRound"), true, "BuildUi restores autoNextRound");
                TestKit.Eq(F(f, "nextRoundMinutes"), 4, "BuildUi restores his minutes");
                TestKit.Eq(F(f, "overlayOn"), true, "BuildUi restores the overlay switch");
                TestKit.Eq(F(f, "overlayBounds"), new Rectangle(40, 500, 800, 300),
                    "BuildUi restores where the overlay was - a theme switch does not move it");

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

                // ------------------------------------------------------
                // Task 6. The round-trip above only proves the mirrors. A
                // control wired to nothing still looks alive, so every control
                // the Invites tab adds is driven here the way a hand drives it,
                // and the mirror is read back. Forget one binding and this
                // goes red instead of dying quietly on the next theme switch.
                // ------------------------------------------------------
                ((ShadInput)F(f, "inpLogPath")).Inner.Text = @"C:\poe\logs\Other.txt";
                TestKit.Eq(F(f, "gameLogPath"), @"C:\poe\logs\Other.txt",
                    "the log path box writes into gameLogPath");

                ((ShadNumeric)F(f, "numSlots")).Value = 6;
                TestKit.Eq(F(f, "inviteSlots"), 6, "the slot box writes into inviteSlots");

                // The handover's own five controls, driven the way a hand drives them. A box wired to
                // nothing looks exactly as alive as a box that works, which is the whole point of this half.
                ((ShadInput)F(f, "inpRunnerChar")).Inner.Text = "OtherChar";
                TestKit.Eq(F(f, "runnerChar"), "OtherChar", "the character box writes into runnerChar");
                ((ShadInput)F(f, "inpHandoverSay")).Inner.Text = "%готово";
                TestKit.Eq(F(f, "handoverSay"), "%готово", "the party-line box writes into handoverSay");
                ((ShadNumeric)F(f, "numNextRoundMinutes")).Value = 7;
                TestKit.Eq(F(f, "nextRoundMinutes"), 7, "the minutes box writes into nextRoundMinutes");
                // The two boxes are CLICKED, not assigned: writing Checked does not raise CheckedChanged,
                // so an assignment would prove nothing about the wiring (Click is what the owner's finger
                // reaches).
                ShadCheck nextBox = (ShadCheck)F(f, "chkAutoNextRound");
                Click(nextBox);
                TestKit.Eq(F(f, "autoNextRound"), false, "the next-round box writes into autoNextRound");
                TestKit.Eq(((ShadNumeric)F(f, "numNextRoundMinutes")).Enabled, false,
                    "and the minutes box means nothing while it is clear, so it is not pressable");
                Click(nextBox);
                TestKit.Eq(F(f, "autoNextRound"), true, "and back on again");
                TestKit.Eq(((ShadNumeric)F(f, "numNextRoundMinutes")).Enabled, true,
                    "ticked again, the minutes are his to set");
                ShadCheck autoBox = (ShadCheck)F(f, "chkAutoHandover");
                Click(autoBox);
                TestKit.Eq(F(f, "autoHandover"), false, "the automatic-handover box writes into autoHandover");
                TestKit.Eq(Call(f, "HandoverRunning"), false,
                    "and clearing it leaves no run behind");

                ((ShadInput)F(f, "inpIgnore")).Inner.Text = "Торн\r\nTaleron";
                TestKit.Eq(F(f, "ignoreList"), "Торн\r\nTaleron",
                    "the ignore box writes into ignoreList");

                ((ShadInput)F(f, "inpApiKey")).Inner.Text = "sk-typed-by-hand";
                TestKit.Eq(F(f, "apiKey"), "sk-typed-by-hand",
                    "the key box writes into apiKey");

                ((ShadSelect)F(f, "selModel")).SelectedItem = "deepseek-v4-pro-0813";
                TestKit.Eq(F(f, "apiModel"), "deepseek-v4-pro-0813",
                    "the model picker writes into apiModel");

                ((ShadInput)F(f, "inpAskPrice")).Inner.Text = "6.5";
                TestKit.Eq(F(f, "askPriceDiv"), 6.5, "the price box writes into askPriceDiv");
                TestKit.Eq(Classifier.AskPriceDiv, 6.5,
                    "and reaches the classifier without a restart");

                // A price that is not a number must not wipe the one he set.
                ((ShadInput)F(f, "inpAskPrice")).Inner.Text = "six";
                TestKit.Eq(F(f, "askPriceDiv"), 6.5, "garbage in the price box is ignored");

                // The answers live in the editor now; what the main form owes
                // them is to carry whatever the editor handed back.
                Vocabulary edited = ((Vocabulary)F(f, "vocab")).Copy();
                edited.Find("level").Ru = "с любого, даже 1 лвл";
                edited.Find("terms").En = "scam me and the guild reports you";
                SetF(f, "vocab", edited);

                // The two switches. InviteOn came in as true, so the first
                // click turns it off; the second puts it back.
                var chkInvite = (ShadCheck)F(f, "chkInvite");
                Click(chkInvite);
                TestKit.Eq(F(f, "inviteOn"), false, "the watcher switch writes into inviteOn");
                Click(chkInvite);
                TestKit.Eq(F(f, "inviteOn"), true, "the watcher switch turns back on");

                var chkApi = (ShadCheck)F(f, "chkApi");
                Click(chkApi);
                TestKit.Eq(F(f, "apiOn"), false, "the gateway switch writes into apiOn");

                // And all of it survives the capture half of a theme switch.
                Settings again = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(again.GameLogPath, @"C:\poe\logs\Other.txt",
                    "the typed log path survives a capture");
                TestKit.Eq(again.InviteSlots, 6, "the typed slot count survives a capture");
                TestKit.Eq(again.IgnoreList, "Торн\r\nTaleron",
                    "the typed ignore list survives a capture");
                TestKit.Eq(again.ApiKey, "sk-typed-by-hand", "the typed key survives a capture");
                TestKit.Eq(again.ApiModel, "deepseek-v4-pro-0813",
                    "the picked model survives a capture");
                TestKit.Eq(again.AskPriceDiv, 6.5, "the typed price survives a capture");
                TestKit.Eq(again.Words.Find("level").Ru, "с любого, даже 1 лвл",
                    "the edited Russian answer survives a capture");
                TestKit.Eq(again.Words.Find("terms").En, "scam me and the guild reports you",
                    "the edited English answer survives a capture");
                TestKit.Eq(again.InviteOn, true, "the watcher switch survives a capture");
                TestKit.Eq(again.ApiOn, false, "the gateway switch survives a capture");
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
            s.IgnoreList = "Торн";
            s.ApiKey = "sk-roundtrip";
            s.ApiModel = "deepseek-v4.1-flash-1214";
            s.ApiOn = true;
            s.AskPriceDiv = 4.5;
            s.Words = Vocabulary.Default();
            s.Words.Find("when").Ru = "через пять минут";
            s.Words.Topics.Add(new TopicDef("discount",
                new string[] { "скидк", "дешевл" }, "скидок нет", "no discounts"));

            Settings back = Reserialize(s);

            TestKit.Eq(back.InviteOn, true, "profile JSON keeps InviteOn");
            TestKit.Eq(back.InviteSlots, 3, "profile JSON keeps InviteSlots");
            TestKit.Eq(back.GameLogPath, @"D:\PoE2\logs\Client.txt",
                "profile JSON keeps GameLogPath");
            TestKit.Eq(back.IgnoreList, "Торн", "profile JSON keeps IgnoreList (Cyrillic)");
            TestKit.Eq(back.ApiKey, "sk-roundtrip", "profile JSON keeps ApiKey");
            TestKit.Eq(back.ApiModel, "deepseek-v4.1-flash-1214", "profile JSON keeps ApiModel");
            TestKit.Eq(back.ApiOn, true, "profile JSON keeps ApiOn");
            TestKit.Eq(back.AskPriceDiv, 4.5, "profile JSON keeps AskPriceDiv");
            TestKit.Eq(back.Words.Find("when").Ru, "через пять минут",
                "profile JSON keeps the edited answers");
            TestKit.Ok(back.Words.Find("discount") != null,
                "profile JSON keeps a topic he invented");
            TestKit.Eq(back.Words.Find("discount").Words.Length, 2,
                "and its keywords with it");

            // The ignore list travels as text and becomes the engine's list.
            InviteConfig cfg = back.ToInviteConfig();
            TestKit.Eq(cfg.Slots, 3, "ToInviteConfig carries the slot count");
            TestKit.Eq(cfg.Ignore.Count, 1, "ToInviteConfig splits the ignore list");
            TestKit.Eq(cfg.Ignore[0], "Торн", "ToInviteConfig trims the ignore entries");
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
            TestKit.Eq(loaded.TgDaily, false, "old profile: the daily summary is off");
            TestKit.Eq(loaded.TgSummaryDay, "", "old profile: no day sent, never null");
            TestKit.Eq(Journal.DueDay(loaded.TgSummaryDay, new DateTime(2026, 12, 22)), "",
                "and that is not owed anything");
            TestKit.Eq(loaded.Message, "old profile", "old profile's own values survive");

            // A profile with no vocabulary at all gets the shipped one.
            TestKit.Ok(loaded.Words != null, "old profile gets a vocabulary");
            TestKit.Eq(loaded.Words.Topics.Count, Vocabulary.Default().Topics.Count,
                "with every shipped topic");
            TestKit.Eq(loaded.Words.Find("level").Ru, Vocabulary.Default().Find("level").Ru,
                "and the shipped answers");

            // His friend is running a profile whose answers are an array in the
            // old enum's order. Losing those on upgrade would be the program
            // quietly forgetting the words he typed.
            Settings legacy = new Settings();
            legacy.AnswerRu = new string[] { "", "с любого лвл", "", "", "", "", "", "" };
            legacy.AnswerEn = new string[] { "", "any level", "", "", "", "", "scam = report", "" };
            legacy.NormaliseInvite();
            TestKit.Eq(legacy.Words.Find("level").Ru, "с любого лвл",
                "an old profile's Russian answer moves onto its topic");
            TestKit.Eq(legacy.Words.Find("level").En, "any level",
                "and its English one");
            TestKit.Eq(legacy.Words.Find("terms").En, "scam = report",
                "including the last topic in the old order");
            TestKit.Eq(legacy.Words.Find("when").Ru, Vocabulary.Default().Find("when").Ru,
                "a topic he never edited keeps the shipped answer");

            // A short array from an even older build must not throw.
            Settings shortOne = new Settings();
            shortOne.AnswerRu = new string[] { "x", "y" };
            shortOne.NormaliseInvite();
            TestKit.Eq(shortOne.Words.Find("level").Ru, "y",
                "a short array still lands on the topic it names");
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
                Call(f, "PostChatLine", "/invite Taleron");
                TestKit.Eq(Call(f, "InboxCount"), 1, "PostChatLine enqueues");

                Call(f, "OneStep", c);
                TestKit.Eq(sent.Count, 1, "the step's line goes out whole and first");
                TestKit.Eq(sent[0], "/trade 1 ru", "the queued invite did not splice into it");
                TestKit.Eq(Call(f, "InboxCount"), 1, "the invite is still queued mid-cycle");

                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 2, "the drain sent the queued line");
                TestKit.Eq(sent[1], "/invite Taleron", "the invite lands after the current line");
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
                    new InviteAction(ActionKind.Invite, "Quibbly", "/invite Quibbly"));
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.Say, "Quibbly", "да, с любого уровня"));
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.NeedsAnswer, "X", "а ты не возьмешь меня за ?"));
                TestKit.Eq(Call(f, "InboxCount"), 2,
                    "Invite and Say queue a line, NeedsAnswer does not");

                Call(f, "DrainInbox", c);
                TestKit.Eq(sent[4], "/invite Quibbly", "Invite sends the engine's own text");
                TestKit.Eq(sent[5], "@Quibbly да, с любого уровня",
                    "Say is whispered back to the asker");

                // StopCycle routes to PostStop, not to the chat.
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.StopCycle, "Quibbly", "Party full - 5 invited."));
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

        // ---------------------------------------------------------------
        // The bug Task 5 handed over. The engine emits Invite and StopCycle in
        // ONE batch for the fifth invite. Routing StopCycle straight to
        // PostStop killed the sender before DrainInbox typed that invite: the
        // owner read "invited 5" and the fifth buyer was never invited. The
        // stop now waits for an empty inbox, and the proof is the order.
        // ---------------------------------------------------------------
        private static void PendingStopWaitsForTheInbox()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";

                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));

                // A sender that is alive and running a cycle, with no real
                // thread behind it: the pending stop only means something while
                // a job is DESIRED (design v5, 5.3), and no test may start a
                // sender of its own. FakeAlive first, so the start below finds
                // one alive and launches nothing.
                ChatSender snd = (ChatSender)F(f, "sender");
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                SetF(f, "workerRunning", true);

                object c = Call(f, "Snapshot");

                // Exactly what the engine returns on the fifth invite.
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.Invite, "Quibbly", "/invite Quibbly"));
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.StopCycle, "Quibbly", "Party full - 5 invited."));

                TestKit.Eq(F(f, "stopPending"), true, "StopCycle asks for a stop");
                TestKit.Eq(Call(f, "InboxCount"), 1, "the fifth invite is still queued");
                TestKit.Eq(sent.Count, 0, "nothing has been typed yet");

                Call(f, "OneStep", c);
                TestKit.Eq(sent.Count, 1, "the step's own line went out");
                TestKit.Eq(F(f, "stopPending"), true,
                    "the stop is still waiting - the invite has not gone out");

                object stopped = Call(f, "ServeInbox", c);
                TestKit.Eq(sent.Count, 2, "the drain typed the queued invite");
                TestKit.Eq(sent[1], "/invite Quibbly",
                    "the fifth /invite is typed BEFORE the cycle stops");
                TestKit.Eq(stopped, true, "and only then does ServeInbox stop the cycle");
                TestKit.Eq(F(f, "stopPending"), false, "the pending stop is spent");
                TestKit.Eq(Call(f, "InboxCount"), 0, "the inbox is empty");

                // The other half: while the game is unfocused nothing can be
                // typed, so the stop must not fire either - it would strand the
                // invite in a queue nobody will ever drain.
                snd.StartCycle(new SenderCursor(0, 1, 1));   // the cycle runs again
                ((ShadCheck)F(f, "chkFocus")).Checked = true;
                object focused = Call(f, "Snapshot");
                Call(f, "PostChatLine", "/invite Later");
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.StopCycle, "Later", "Party full - 5 invited."));
                TestKit.Eq(F(f, "stopPending"), true, "the stop waits behind the cycle's own lines");
                TestKit.Eq(Call(f, "ServeInbox", focused), false,
                    "an unfocused game defers the stop with the invite");
                TestKit.Eq(Call(f, "InboxCount"), 1, "and the invite is still there");

                // With no sender running there is nothing to wait for, so the
                // stop must not be swallowed.
                snd.StopJob();
                SetF(f, "workerRunning", false);
                SetF(f, "stopPending", false);
                Call(f, "ApplyInviteAction",
                    new InviteAction(ActionKind.StopCycle, "X", "Party full - 5 invited."));
                TestKit.Eq(F(f, "stopPending"), false,
                    "with no cycle running the stop is applied at once");
            }
            finally
            {
                if (f != null) f.Dispose();
            }
        }

        // Carry-over 4: DrainInbox holds the queue while the game is unfocused,
        // so a long alt-tab would grow it without bound and then type a
        // ten-minute-old /invite at a buyer who has long given up.
        private static void StaleLinesAgeOut()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";

                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));
                object c = Call(f, "Snapshot");

                Call(f, "PostChatLine", "/invite Stale", DateTime.UtcNow.AddMinutes(-10));
                TestKit.Eq(Call(f, "InboxCount"), 0, "a ten-minute-old invite is dropped");

                Call(f, "PostChatLine", "/invite Fresh", DateTime.UtcNow);
                TestKit.Eq(Call(f, "InboxCount"), 1, "a fresh one is kept");

                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 1, "only the fresh line was typed");
                TestKit.Eq(sent[0], "/invite Fresh", "and it is the fresh one");
            }
            finally
            {
                if (f != null) f.Dispose();
            }
        }

        // ---------------------------------------------------------------
        // A round types only what that round decided. The watcher goes on
        // reading while the cycle is stopped, so an /invite the engine decided
        // after Stop waits in the queue - and ninety seconds is a long time to
        // go and press Start. That next round used to type it ahead of its own
        // first advert, at a buyer who asked a round ago, and uncounted:
        // NewRound had just put InvitesSent back to 0 and cleared the invited
        // list, so five more could still go out (a sixth man) and the same
        // buyer's next '+' invited him twice. Start drops it instead.
        // ---------------------------------------------------------------
        private static void ANewRoundDropsTheOldQueue()
        {
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";

                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));
                object c = Call(f, "Snapshot");

                // What a stopped round leaves behind: an invite and an answer.
                Call(f, "PostChatLine", "/invite Runner2");
                Call(f, "PostChatLine", "@Runner2 да, с любого уровня");
                TestKit.Eq(Call(f, "InboxCount"), 2, "the stopped round left two lines behind");

                Call(f, "DropQueuedLines");
                TestKit.Eq(Call(f, "InboxCount"), 0, "the new round starts with an empty queue");
                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 0, "so there is nothing left to type at anybody");

                // And the queue still works: it was emptied, not shut.
                Call(f, "PostChatLine", "/invite Buyer_Now");
                Call(f, "DrainInbox", c);
                TestKit.Eq(sent.Count, 1, "a line the NEW round decides on is typed");
                TestKit.Eq(sent[0], "/invite Buyer_Now", "and it is that line");

                // Which round drops it: pressing Start, where the engine's own
                // bookkeeping is cleared, and before the sender is launched.
                string src = TestKit.FormSource();
                if (src == null)
                {
                    TestKit.Skip("where StartMacro drops it", "no source tree beside the tests");
                    return;
                }
                string start = CodeOnly(Body(src, "private void StartMacro(") ?? "");
                int drop = start.IndexOf("DropQueuedLines()");
                int round = start.IndexOf("NewRound(");
                int launch = start.IndexOf("LaunchWorker(");
                TestKit.Ok(drop >= 0, "StartMacro is what drops the old queue");
                TestKit.Ok(round >= 0 && round < drop, "after the engine's own new round");
                TestKit.Ok(launch > drop, "and before the sender that would have typed it");
            }
            finally
            {
                if (f != null) f.Dispose();
            }
        }

        // ---------------------------------------------------------------
        // The words he was offered and refused. Off at its zero value: an old
        // profile deserialises WordsDeclined as null, and null must read as
        // "nothing declined" everywhere it is used.
        // ---------------------------------------------------------------
        private static void DeclinedWordsSurvive()
        {
            string old = "{\"ActivePreset\":0,\"DarkTheme\":true,\"MaxTrade\":10,"
                + "\"Message\":\"old profile\",\"Steps\":\"{cmd} {t}|1000\"}";
            Settings loaded;
            using (var ms = new MemoryStream(new System.Text.UTF8Encoding(false).GetBytes(old)))
            {
                loaded = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms);
            }
            TestKit.Ok(loaded.WordsDeclined == null,
                "an old profile really does deserialise with no declined list");
            loaded.NormalisePool();
            TestKit.Eq(Vocabulary.Clean(loaded.WordsDeclined).Length, 0,
                "and it reads as declining nothing");
            TestKit.Eq(Vocabulary.MissingCount(loaded.Words, Vocabulary.Default(),
                    loaded.WordsDeclined), 0,
                "a profile carrying the shipped words is owed nothing either");

            Settings s = new Settings();
            s.NormalisePool();
            s.WordsDeclined = new string[] { "своди", "jxe" };
            Settings back = Reserialize(s);
            TestKit.Eq(Vocabulary.Clean(back.WordsDeclined).Length, 2,
                "profile JSON keeps the declined words");
            TestKit.Eq(back.WordsDeclined[0], "своди",
                "including the Cyrillic one");

            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                SetF(f, "wordsDeclined", new string[] { "своди" });
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(Vocabulary.Clean(snap.WordsDeclined).Length, 1,
                    "CaptureSettings keeps WordsDeclined");
                Call(f, "BuildUi", Reserialize(snap));
                TestKit.Eq(Vocabulary.Clean((string[])F(f, "wordsDeclined")).Length, 1,
                    "and a save/load round trip puts it back");
            }
            finally { if (f != null) f.Dispose(); }
        }

        // The channel code the owner types every day. It shipped as Cyrillic
        // "ру", which the game answers with "That realm does not exist", and
        // a profile saved before 2026-12-22 still carries it: the fixed default
        // only reaches a profile that was never filled in.
        private static void TheRussianChannelCodeIsLatin()
        {
            Settings s = new Settings();
            s.NormalisePool();
            s.Presets[0].Language = "ру";
            s.Presets[1].Language = "en";
            s.NormalisePool();
            TestKit.Eq(s.Presets[0].Language, "ru",
                "an existing profile's Cyrillic channel code becomes latin ru");
            TestKit.Eq(s.Presets[1].Language, "en", "and English is left alone");

            Settings typed = new Settings();
            typed.NormalisePool();
            typed.Presets[2].Language = " РУ ";
            typed.NormalisePool();
            TestKit.Eq(typed.Presets[2].Language, "ru",
                "however he capitalised or padded it");

            Settings fresh = new Settings();
            fresh.NormalisePool();
            TestKit.Eq(fresh.Presets[0].Language, "ru", "a fresh install ships latin ru");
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

        // A stuttering client reads the clipboard late. If we restore the old
        // contents before that read, the game pastes whatever was there before -
        // which once put a Path of Building code into public trade chat. The
        // guard is: never press Ctrl+V unless our own text is verifiably there.
        private static void ClipboardSafety()
        {
            TestKit.Suite("Clipboard safety");

            Clipboard.SetText("someone else's private thing");
            TestKit.Ok(!MainForm.ClipboardHolds("/trade 1 ru"),
                "a foreign clipboard is not mistaken for ours");

            TestKit.Ok(MainForm.TrySetClipboard("/trade 1 ru"),
                "our text goes on the clipboard");
            TestKit.Ok(MainForm.ClipboardHolds("/trade 1 ru"),
                "and is verified by reading it back");

            TestKit.Ok(MainForm.TrySetClipboard("$WTS Испытания схемы 4 этаж"),
                "Cyrillic survives the round trip");
            TestKit.Ok(MainForm.ClipboardHolds("$WTS Испытания схемы 4 этаж"),
                "Cyrillic verified back");

            TestKit.Ok(!MainForm.TrySetClipboard(null),
                "a null line never pastes");
            TestKit.Ok(!MainForm.ClipboardHolds(null),
                "null never matches the clipboard");

            // Borrowed for the run, not per line: the per-line restore used to add
            // 250 ms to every message, and racing it was what leaked a clipboard.
            Form form = (Form)Activator.CreateInstance(typeof(MainForm), true);
            Clipboard.SetText("the owner's own clipboard");
            Call(form, "StashClipboard");
            MainForm.TrySetClipboard("/trade 7 ru");
            TestKit.Ok(MainForm.ClipboardHolds("/trade 7 ru"),
                "during a run the clipboard holds our line");
            Call(form, "RestoreClipboard");
            TestKit.Ok(MainForm.ClipboardHolds("the owner's own clipboard"),
                "stopping gives the owner's clipboard back");
            Call(form, "RestoreClipboard");
            TestKit.Ok(MainForm.ClipboardHolds("the owner's own clipboard"),
                "a second restore is harmless");
            form.Dispose();

            try { Clipboard.Clear(); } catch { }
        }

        // Stop and F9 used to untick "Watch the game log", which read as the
        // checkbox turning itself off while buyers were writing. Stop means
        // "stop typing", not "forget what I set".
        // The update button is a control that must reach a handler: a button
        // built but never wired looks perfectly fine on screen and does
        // nothing when pressed.
        private static void UpdateButtonIsWired()
        {
            TestKit.Suite("Update button");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);

            ShadButton btn = (ShadButton)F(f, "btnUpdate");
            Label lbl = (Label)F(f, "lblUpdate");
            TestKit.Ok(btn != null, "the button exists");
            TestKit.Ok(lbl != null, "the status label exists");

            TestKit.Ok(TestKit.IsDescendant(btn, TestKit.SettingsSection(f, "Updates")),
                "it sits in Settings, in the Updates section, found in " + TestKit.WhereIs(f, btn));
            TestKit.Ok(btn != null && btn.Text == "Check for updates", "and says so");

            // Pressing it mid-run must decline instead of restarting.
            SetF(f, "running", true);
            Call(btn, "OnClick", EventArgs.Empty);
            TestKit.Ok(lbl.Text.IndexOf("останови") >= 0,
                "pressed while the macro runs, it declines");
            TestKit.Ok(btn.Enabled, "and stays pressable");

            // With nothing running it must actually start the check, which is
            // the proof the click reaches the handler at all.
            SetF(f, "running", false);
            SetF(f, "updateBusy", false);
            lbl.Text = "";
            Call(btn, "OnClick", EventArgs.Empty);
            TestKit.Ok(lbl.Text.Length > 0, "pressed when idle, it starts asking GitHub");
            TestKit.Ok(!btn.Enabled, "and locks itself while it asks");

            // The version the app reports is the one the release tag is
            // compared against, so an empty one would make every release look
            // like an update.
            TestKit.Ok(Updater.Version.Length > 0 && Updater.Compare(Updater.Version, "0.0.0") > 0,
                "the build carries a real version");

            f.Dispose();
        }

        // A new control that CaptureSettings does not read is lost silently on
        // the next theme toggle, which rebuilds the whole form from it.
        // The switch that says what counts as a full party. It is useless
        // unless the click reaches the engine's config: the engine is built
        // when the watcher starts, so the switch has to reach a live one too.
        private static void GameFullSwitchIsWired()
        {
            TestKit.Suite("Full-party switch");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadCheck box = (ShadCheck)F(f, "chkGameFull");
                TestKit.Ok(box != null, "the switch exists");
                TestKit.Ok(!box.Checked, "and the invite count still stops the round by default");

                // It says what it does (the owner, 2026-12-23). It never handed
                // the decision to the game alone: with the screen counting, the
                // screen sees the last man join before the game refuses anyone,
                // and the players who really joined count too.
                TestKit.Eq(box.Text, "Keep inviting until the party is full",
                    "its caption says what it does");
                TestKit.Ok(box.Text.IndexOf("only the game", StringComparison.OrdinalIgnoreCase) < 0,
                    "and no longer says the game alone decides");
                // Its bubble stated the same false rule. It has to name the
                // switch that decides first by that switch's own caption, and
                // the Session field that stops the round when it is off.
                HelpBadge memo = TestKit.BadgeBeside(box);
                ShadCheck screen = (ShadCheck)F(f, "chkScreen");
                TestKit.Ok(memo != null, "the switch carries a help badge");
                TestKit.Ok(memo != null && screen != null
                        && memo.Help.IndexOf(screen.Text, StringComparison.Ordinal) >= 0,
                    "whose bubble says the screen count decides first");
                TestKit.Ok(memo != null && memo.Help.IndexOf("Party slots", StringComparison.Ordinal) >= 0,
                    "and names Party slots as what stops the round while it is off");
                TestKit.Ok(memo != null
                        && memo.Help.IndexOf("только это и считается", StringComparison.Ordinal) < 0
                        && memo.Help.IndexOf("ждут слова игры", StringComparison.Ordinal) < 0,
                    "and no longer says only the game's word counts");

                Panel sec = TestKit.SettingsSection(f, "Party and screen");
                TestKit.Ok(TestKit.IsDescendant(box, sec),
                    "it sits in Settings, in the Party and screen section, found in "
                        + TestKit.WhereIs(f, box));

                // It must fit the section it sits in: a control under the
                // bottom edge is simply not there for the owner. The window is
                // one fixed size now, so the section is exactly what he sees.
                if (TestKit.IsDescendant(box, sec))
                {
                    Rectangle at = TestKit.BoundsIn(box, sec);
                    TestKit.Ok(at.Bottom <= sec.ClientSize.Height,
                        "the switch is on screen without scrolling, bottom " + at.Bottom
                            + " of " + sec.ClientSize.Height);
                    // What is below the fold has to be reachable by scrolling,
                    // on the section's own themed bar - never the whole page.
                    int lowest = LowestChild(sec);
                    TestKit.Ok(lowest <= sec.ClientSize.Height || ScrollOf(sec) != null,
                        "and the rest of the section is reachable, lowest " + lowest);
                    TestKit.Ok(!sec.AutoScroll,
                        "and no native scrollbar is created to paint a white column");

                    // Nothing may sit on top of it.
                    Control onTop = null;
                    foreach (Control c in box.Parent.Controls)
                        if (c != box && !(c is ShadScroll) && TestKit.OwnVisible(c)
                            && c.Bounds.IntersectsWith(box.Bounds)) onTop = c;
                    TestKit.Ok(onTop == null, "nothing sits on top of it"
                        + (onTop == null ? "" : ", but " + Who(f, onTop) + " does"));
                }

                // The click has to reach both the mirror field and a live engine.
                InviteConfig live = new InviteConfig();
                SetF(f, "engineCfg", live);
                Click(box);
                TestKit.Ok((bool)F(f, "onlyGameFull"), "clicking it sets the setting");
                TestKit.Ok(live.OnlyGameFull, "and reaches the running engine's config");

                Click(box);
                TestKit.Ok(!(bool)F(f, "onlyGameFull"), "clicking again turns it off");
                TestKit.Ok(!live.OnlyGameFull, "and that reaches the engine too");
            }
            finally { f.Dispose(); }
        }

        // The Telegram notice: the switch, the token box and the chat the
        // program found have to survive a theme switch, and the button must
        // refuse politely with no token rather than calling Telegram with one
        // that is empty.
        // The whole chain, for real: a buyer writes "+", the party fills, the
        // engine announces it, the form sends - and a socket on this machine
        // receives the line that would have gone to his phone. The only link
        // this cannot cover is Telegram's own authorization, which his token
        // exercises the first time he presses the button.
        private static void PartyFullReachesTelegram()
        {
            TestKit.Suite("A full party reaches Telegram");

            string prefix = "http://127.0.0.1:8782/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            // The round message is rewritten first and the push follows, so
            // the listener has to take more than one request and the test
            // looks for the one that matters.
            string got = null;
            var arrived = new ManualResetEvent(false);
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    string one;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        one = ctx.Request.Url.AbsolutePath + "|" + r.ReadToEnd();
                    byte[] data = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":1}}");
                    ctx.Response.ContentLength64 = data.Length;
                    ctx.Response.OutputStream.Write(data, 0, data.Length);
                    ctx.Response.OutputStream.Close();
                    if (one.IndexOf(Uri.EscapeDataString("Пати собрана за")) >= 0)
                    {
                        got = one;
                        arrived.Set();
                    }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");

                // The engine decides the party is full, exactly as it does in a run.
                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 2;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                DateTime t0 = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
                e.NewRound(t0);
                e.Feed(ChatLog.Parse("@From A: +"), t0.AddSeconds(5));
                List<InviteAction> acts = e.Feed(ChatLog.Parse("@From B: +"), t0.AddSeconds(72));

                bool announced = false;
                for (int i = 0; i < acts.Count; i++)
                {
                    if (acts[i].Kind != ActionKind.PartyFilled) continue;
                    announced = true;
                    Call(f, "AnnouncePartyFull", acts[i].Text);
                }
                TestKit.Ok(announced, "the engine announced the full party");

                TestKit.Ok(arrived.WaitOne(8000), "and a message reached the wire");
                TestKit.Ok(got != null && got.StartsWith("/123:ABC/sendMessage"),
                    "addressed with his token, got " + got);
                TestKit.Ok(got != null && got.IndexOf("chat_id=424242") >= 0,
                    "to the chat the button found");
                TestKit.Ok(got != null
                        && got.IndexOf(Uri.EscapeDataString("Пати собрана за 1:12")) >= 0,
                    "saying how long it took, got " + got);
                // He said no names: the two buyers who filled the party are A
                // and B, and neither may appear in what went out.
                string sent = got == null ? "" : got.Substring(got.IndexOf("text=") + 5);
                TestKit.Ok(sent.IndexOf("%40") < 0, "no @ in the message");
                TestKit.Eq(Uri.UnescapeDataString(sent.Replace("&disable_notification=false", "")),
                    "Пати собрана за 1:12", "and the message is that line and nothing else");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // The whole point of the scheme: never more than two messages in that
        // chat. A new round takes the last push away and rewrites the round
        // message in place - it must not send a third.
        private static void TwoMessagesAtMost()
        {
            TestKit.Suite("Telegram: two messages at most");

            string prefix = "http://127.0.0.1:8783/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    string one;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        one = ctx.Request.Url.AbsolutePath + "|" + r.ReadToEnd();
                    lock (seen) seen.Add(one);
                    byte[] data = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":77}}");
                    try
                    {
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 10);
                SetF(f, "tgFullId", 20);

                Call(f, "TgNewRound");

                // Both calls are made on their own threads; wait for them to
                // show up rather than for a fixed time.
                bool deleted = false, edited = false;
                for (int i = 0; i < 80 && !(deleted && edited); i++)
                {
                    lock (seen)
                        for (int k = 0; k < seen.Count; k++)
                        {
                            if (seen[k].StartsWith("/123:ABC/deleteMessage")
                                && seen[k].IndexOf("message_id=20") >= 0) deleted = true;
                            if (seen[k].StartsWith("/123:ABC/editMessageText")
                                && seen[k].IndexOf("message_id=10") >= 0) edited = true;
                        }
                    if (!(deleted && edited)) Thread.Sleep(100);
                }

                TestKit.Ok(deleted, "the last round's push is deleted");
                TestKit.Ok(edited, "and the round message is rewritten, not re-sent");

                int sends = 0;
                lock (seen)
                    for (int k = 0; k < seen.Count; k++)
                        if (seen[k].StartsWith("/123:ABC/sendMessage")) sends++;
                TestKit.Eq(sends, 0, "nothing new is sent, so the chat still holds two");
                TestKit.Eq(F(f, "tgFullId"), 0, "and the push is forgotten once taken away");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // The round message must end up saying the last thing that happened,
        // whatever the network was doing at the time. The dangerous moment is
        // the party filling while an edit from the ticker is still in flight:
        // if that push is simply dropped, the message he reads is frozen on
        // "Круг идёт" until the next round and the whole feature lies to him.
        private static void TheLastWordWins()
        {
            TestKit.Suite("Telegram: the last word wins");

            string prefix = "http://127.0.0.1:8784/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    string one;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        one = Uri.UnescapeDataString(r.ReadToEnd());
                    lock (seen) seen.Add(one);
                    // Slow, like a phone network on a bad evening.
                    Thread.Sleep(700);
                    byte[] data = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":31}}");
                    try
                    {
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 31);

                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 2;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow.AddSeconds(-30));
                SetF(f, "engine", e);

                // The ticker rewrites the round message; the request is now in
                // flight and the listener is sitting on it.
                Call(f, "TgPushRound", false);
                Thread.Sleep(150);

                // The party fills right then.
                e.Feed(ChatLog.Parse("@From A: +"), DateTime.UtcNow);
                e.Feed(ChatLog.Parse("@From B: +"), DateTime.UtcNow);
                Call(f, "TgPushRound", true);

                // Whatever the order, the last thing on the wire must be the
                // full party.
                string last = "";
                for (int i = 0; i < 60; i++)
                {
                    lock (seen) if (seen.Count > 0) last = seen[seen.Count - 1];
                    if (last.IndexOf("Пати собрана") >= 0) break;
                    Thread.Sleep(100);
                }
                TestKit.Ok(last.IndexOf("Пати собрана") >= 0,
                    "the full party is what the message ends up saying, got '" + last + "'");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // Review finding: the id of a round message the program has just
        // created only reaches tgStatusId through BeginInvoke. If the sender
        // needs to write again before the UI thread has run, it reads 0 and
        // sends a SECOND round message - which nothing can ever edit or
        // delete, and the chat is three messages deep for good.
        private static void NeverASecondRoundMessage()
        {
            TestKit.Suite("Telegram: never a second round message");

            string prefix = "http://127.0.0.1:8785/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    string one;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        one = ctx.Request.Url.AbsolutePath + "|" + Uri.UnescapeDataString(r.ReadToEnd());
                    lock (seen) seen.Add(one);
                    Thread.Sleep(300);
                    byte[] data = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":55}}");
                    // The client can go away while the answer is being written
                    // - a disposed form, a timeout - and that is not a failure
                    // of what is under test.
                    try
                    {
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            // No handle, so BeginInvoke cannot run - which is exactly the state
            // the race leaves the program in for a moment.
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 0);

                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 2;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow.AddSeconds(-20));
                SetF(f, "engine", e);

                Call(f, "TgPushRound", true);         // creates it
                Thread.Sleep(120);
                e.Feed(ChatLog.Parse("@From A: +"), DateTime.UtcNow);
                e.Feed(ChatLog.Parse("@From B: +"), DateTime.UtcNow);
                Call(f, "TgPushRound", true);         // must EDIT, not send again

                int sends = 0, edits = 0;
                for (int i = 0; i < 60; i++)
                {
                    sends = 0; edits = 0;
                    lock (seen)
                        for (int k = 0; k < seen.Count; k++)
                        {
                            if (seen[k].StartsWith("/123:ABC/sendMessage")) sends++;
                            if (seen[k].StartsWith("/123:ABC/editMessageText")) edits++;
                        }
                    if (edits > 0) break;
                    Thread.Sleep(100);
                }

                TestKit.Eq(sends, 1, "the round message is created exactly once");
                TestKit.Ok(edits >= 1, "and everything after it is an edit, edits=" + edits);
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // Review finding: a push that was still in flight when the next round
        // started used to be remembered as THIS round's push, so the previous
        // "Пати собрана" stayed in the chat and the next full party made three.
        private static void APushFromAFinishedRoundIsTakenAway()
        {
            TestKit.Suite("Telegram: a push from a finished round");

            string prefix = "http://127.0.0.1:8786/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    string one;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                        one = ctx.Request.Url.AbsolutePath + "|" + Uri.UnescapeDataString(r.ReadToEnd());
                    lock (seen) seen.Add(one);
                    // Slow enough that the owner can press START meanwhile.
                    if (one.IndexOf("Пати собрана") >= 0) Thread.Sleep(900);
                    byte[] data = Encoding.UTF8.GetBytes("{\"ok\":true,\"result\":{\"message_id\":91}}");
                    try
                    {
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 31);
                SetF(f, "tgFullId", 0);

                Call(f, "AnnouncePartyFull", "72");   // the push starts, and stalls
                Thread.Sleep(200);
                Call(f, "TgNewRound");                // he starts the next round

                bool deleted = false;
                for (int i = 0; i < 60 && !deleted; i++)
                {
                    lock (seen)
                        for (int k = 0; k < seen.Count; k++)
                            if (seen[k].StartsWith("/123:ABC/deleteMessage")
                                && seen[k].IndexOf("message_id=91") >= 0) deleted = true;
                    if (!deleted) Thread.Sleep(100);
                }
                TestKit.Ok(deleted,
                    "the push that landed after the round ended is taken away anyway");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // Review finding: the two message ids are saved with the settings, so
        // loading a profile used to hand the program ids from another evening
        // - or another chat - and it would then edit a message that is not
        // there, or somebody else's.
        private static void ProfileIdsDoNotClobberLiveOnes()
        {
            TestKit.Suite("Telegram: profile ids");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 55);
                SetF(f, "tgFullId", 66);

                // Same bot, same chat: the live ids are the fresher truth.
                Settings same = new Settings();
                same.TgOn = true;
                same.TgToken = "123:ABC";
                same.TgChat = "424242";
                same.TgStatusId = 1;
                same.TgFullId = 2;
                Call(f, "AdoptInviteSettings", same);
                TestKit.Eq(F(f, "tgStatusId"), 55, "a stale profile does not move the round message");
                TestKit.Eq(F(f, "tgFullId"), 66, "nor the push");

                // Another chat: those ids mean nothing here, the profile's do.
                Settings other = new Settings();
                other.TgOn = true;
                other.TgToken = "999:XYZ";
                other.TgChat = "777";
                other.TgStatusId = 11;
                other.TgFullId = 12;
                Call(f, "AdoptInviteSettings", other);
                TestKit.Eq(F(f, "tgStatusId"), 11, "a different chat brings its own ids");
                TestKit.Eq(F(f, "tgFullId"), 12, "both of them");

                // A fresh profile with no ids at all leaves nothing to edit.
                Settings fresh = new Settings();
                fresh.TgToken = "555:QQQ";
                fresh.TgChat = "888";
                Call(f, "AdoptInviteSettings", fresh);
                TestKit.Eq(F(f, "tgStatusId"), 0, "and a chat with no messages starts clean");
            }
            finally { f.Dispose(); }
        }

        // Measured on the owner's own evening: three "edit failed: Время
        // ожидания операции истекло" in a row in the decision feed. A timeout
        // is transient - the same link answers in 0.18 s a minute later - so
        // one must not cost him the state of the message. Two things were
        // wrong: nothing retried, and the throttle compared against the text
        // it WANTED to send, so a failed edit latched and the same text was
        // never attempted again.
        private static void AFailedEditIsTriedAgain()
        {
            TestKit.Suite("Telegram: a failed edit is tried again");

            string prefix = "http://127.0.0.1:8787/";
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            var seen = new List<string>();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    int n;
                    using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8))
                    {
                        lock (seen) { seen.Add(Uri.UnescapeDataString(r.ReadToEnd())); n = seen.Count; }
                    }
                    // The first attempt fails the way his did.
                    string answer = n == 1
                        ? "{\"ok\":false,\"error_code\":502,\"description\":\"Bad Gateway\"}"
                        : "{\"ok\":true,\"result\":{\"message_id\":41}}";
                    byte[] data = Encoding.UTF8.GetBytes(answer);
                    try
                    {
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", "123:ABC");
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 41);

                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 5;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow.AddSeconds(-30));
                SetF(f, "engine", e);

                Call(f, "TgPushRound", true);

                int tries = 0;
                for (int i = 0; i < 80; i++)
                {
                    lock (seen) tries = seen.Count;
                    if (tries >= 2) break;
                    Thread.Sleep(100);
                }
                TestKit.Ok(tries >= 2, "a failed edit is attempted again, tries=" + tries);

                // And the same text must not be latched out afterwards.
                lock (seen) seen.Clear();
                Call(f, "TgPushRound", true);
                int more = 0;
                for (int i = 0; i < 40; i++)
                {
                    lock (seen) more = seen.Count;
                    if (more > 0) break;
                    Thread.Sleep(100);
                }
                TestKit.Ok(more > 0, "and a later push is not swallowed by the failed one");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // The other half of a refusal: Telegram saying "Too Many Requests:
        // retry after 5" means do not ask for five seconds. The clock tick
        // pushes the round message every 500 ms and nothing remembered the
        // wait, so a refused send was re-asked about twice a second for as
        // long as Telegram kept refusing - which is what makes Telegram hold
        // the chat longer (E2E TG2, tests\E2ETelegramScenarios2.cs). The ticks
        // are made here by hand, because the tick is all the clock does.
        private static void A429IsWaitedOut()
        {
            TestKit.Suite("Telegram: a 429 is waited out");

            string prefix = "http://127.0.0.1:8780/";        // 8781 up are the other fakes'
            var listener = new HttpListener();
            listener.Prefixes.Add(prefix);
            try { listener.Start(); }
            catch (Exception ex)
            {
                TestKit.Ok(false, "could not open a local listener: " + ex.Message);
                return;
            }

            // Counted by path, not by request: a form from a test before this
            // one can still have a Telegram worker of its own on the way out,
            // and Tg.Api is one field for all of them - its edits landed here
            // and read as this form asking again (measured 2026-12-23). This
            // token is nobody else's.
            const string Token = "429:WAIT";
            string mine = "/" + Token + "/sendMessage";
            int asked = 0;
            object gate = new object();
            var serve = new Thread(delegate()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    try
                    {
                        string path = ctx.Request.Url.AbsolutePath;
                        using (var r = new StreamReader(ctx.Request.InputStream, Encoding.UTF8)) r.ReadToEnd();
                        if (string.Equals(path, mine, StringComparison.Ordinal)) lock (gate) asked++;
                        // Telegram's own 429: the seconds in the description
                        // and in parameters, and no Retry-After header.
                        byte[] data = Encoding.UTF8.GetBytes(
                            "{\"ok\":false,\"error_code\":429,\"description\":\"Too Many Requests: retry after 5\""
                            + ",\"parameters\":{\"retry_after\":5}}");
                        ctx.Response.StatusCode = 429;
                        ctx.Response.StatusDescription = "Too Many Requests";
                        ctx.Response.ContentLength64 = data.Length;
                        ctx.Response.OutputStream.Write(data, 0, data.Length);
                        ctx.Response.OutputStream.Close();
                    }
                    catch (Exception) { }
                }
            });
            serve.IsBackground = true;
            serve.Start();

            string was = Tg.Api;
            Tg.Api = prefix;
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                SetF(f, "tgOn", true);
                SetF(f, "tgToken", Token);
                SetF(f, "tgChat", "424242");
                SetF(f, "tgStatusId", 0);          // no round message yet: this is a send

                Call(f, "TgPushRound", true);
                int one = 0;
                for (int i = 0; i < 80 && one < 1; i++)
                {
                    lock (gate) one = asked;
                    if (one < 1) Thread.Sleep(50);
                }
                TestKit.Eq(one, 1, "the round message is sent once and Telegram refuses it");

                // A second of clock ticks, and a round starting or stopping on
                // top of them: Telegram asked for five seconds and gets them.
                for (int i = 0; i < 20; i++)
                {
                    Call(f, "TgPushRound", false);
                    if (i == 10) Call(f, "TgPushRound", true);
                    Thread.Sleep(50);
                }
                int still;
                lock (gate) still = asked;
                TestKit.Eq(still, 1, "twenty ticks and a force later it has still been asked once");

                // The wait runs out: the very next tick asks again, once - the
                // message must not stop updating for the rest of the round.
                SetF(f, "tgQuietUntil", DateTime.UtcNow.AddMilliseconds(-1));
                int two = 0;
                for (int i = 0; i < 80 && two < 2; i++)
                {
                    Call(f, "TgPushRound", false);        // the tick, as the clock would bring it
                    lock (gate) two = asked;
                    if (two < 2) Thread.Sleep(50);
                }
                TestKit.Eq(two, 2, "the first tick after the wait tries again");

                for (int i = 0; i < 10; i++) { Call(f, "TgPushRound", false); Thread.Sleep(50); }
                int after;
                lock (gate) after = asked;
                TestKit.Eq(after, 2, "and the refusal it got for that one buys another wait");
            }
            finally
            {
                Tg.Api = was;
                f.Dispose();
                try { listener.Stop(); } catch (Exception) { }
                try { listener.Close(); } catch (Exception) { }
            }
        }

        // The calibrated geometry is worthless if it does not survive a theme
        // switch or a restart: without it the program would quietly go back to
        // measuring a panel it has never seen.
        private static void ScreenSettingsSurvive()
        {
            TestKit.Suite("Screen: the calibration survives");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadCheck box = (ShadCheck)F(f, "chkScreen");
                ShadCheck res = (ShadCheck)F(f, "chkResume");
                TestKit.Ok(box != null && res != null, "both switches exist");
                TestKit.Ok(!box.Checked, "reading the screen is off until he turns it on");
                TestKit.Ok(!res.Checked, "and so is carrying on after somebody leaves");

                PanelShape shape = new PanelShape();
                shape.Y0 = 204; shape.Pitch = 70; shape.X0 = 0; shape.X1 = 120; shape.Edge = 2300;
                SetF(f, "panel", shape);
                SetF(f, "screenOn", true);

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.ScreenY0, 204, "the first row is saved");
                TestKit.Eq(snap.ScreenPitch, 70, "the pitch is saved");
                TestKit.Eq(snap.ScreenEdge, 2300, "and the threshold with it");

                Call(f, "BuildUi", snap);
                PanelShape back = (PanelShape)F(f, "panel");
                TestKit.Eq(back.Pitch, 70, "BuildUi puts the pitch back");
                TestKit.Eq(back.Y0, 204, "and the first row");
                TestKit.Eq(back.Edge, 2300, "and the threshold");
                TestKit.Ok(((Label)F(f, "lblScreen")).Text.IndexOf("70") >= 0,
                    "the status line says what it is calibrated to");

                // Resuming a round must not start a new one: the clock, the
                // counters and the Telegram message belong to the round that
                // is still running.
                // A run is on, and a sender is faked alive so that no real
                // one is launched: this test used to start a real sender with
                // the built-in window title and no sink, which could type into
                // the game if it happened to be in front.
                SetF(f, "runOn", true);
                ChatSender snd = (ChatSender)F(f, "sender");
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                snd.EngineStop("3 of 5 on screen");
                SetF(f, "workerRunning", true);
                TestKit.Ok((bool)F(f, "stopPending"), "a stop is waiting for the cycle's own lines");
                Call(f, "ResumeMacro", "3 of 5 on screen");
                TestKit.Ok(!(bool)F(f, "stopPending"), "resuming clears the pending stop");
            }
            finally { f.Dispose(); }
        }

        // He asked for the count where he actually looks - next to the clock,
        // on the rail now (docs/REDESIGN.md section 6) - and for it to say
        // FULL PARTY when the round is done.
        private static void PartyCounterReachesTheRail()
        {
            TestKit.Suite("The party counter reaches the rail");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Label lbl = (Label)F(f, "lblParty");
                TestKit.Ok(lbl != null, "the counter exists");
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(lbl.Text, "", "with no engine it says nothing at all");
                RailView rail = (RailView)F(f, "rail");
                TestKit.Ok(rail.Model.InParty < 0,
                    "and the rail shows no party block, got " + rail.Model.InParty);

                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 5;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow);
                SetF(f, "engine", e);

                Call(f, "RefreshDecisionPane");
                // Nothing has reported yet: no reading off the screen and
                // nobody through the door. "party 0/5" here would be a claim
                // about the party, and the program does not have one - it
                // would read 0/5 with five people standing in the hideout.
                TestKit.Eq(lbl.Text, "", "a round that has heard nothing claims nothing");
                TestKit.Ok(rail.Model.InParty < 0, "nor does the rail, got " + rail.Model.InParty);

                // The screen reports three.
                e.SeeParty(3, DateTime.UtcNow);
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(lbl.Text, "пати 3/5", "three on screen is three on his screen");
                TestKit.Eq(rail.Model.InParty, 3, "the rail counts the same three");
                TestKit.Eq(rail.Model.Slots, 5, "of five slots");
                TestKit.Ok(!rail.Model.PartyFull, "and does not call three of five full");

                // The clock on the rail says what the engine wrote into lblFill:
                // ReadRail words it the same way and splits off the digits. The
                // readings go in the detail, not the name, as the digits move.
                string clockText = ((Label)F(f, "lblFill")).Text;
                TestKit.Check(clockText.Length > 0 && rail.Model.ClockWord != null && rail.Model.ClockDigits != null
                              && clockText == rail.Model.ClockWord + " " + rail.Model.ClockDigits,
                    "the rail shows the clock the engine wrote into lblFill",
                    "lblFill '" + clockText + "', rail '" + rail.Model.ClockWord + "' '" + rail.Model.ClockDigits + "'");

                // And the fifth.
                e.SeeParty(5, DateTime.UtcNow);
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(lbl.Text, "ПАТИ ПОЛНАЯ", "the fifth says it in words");
                TestKit.Ok(rail.Model.PartyFull, "and the rail calls it full, which is what lights it");

                // With no screen watching it falls back to the arrivals count,
                // which is what everybody who has not calibrated will see.
                InviteEngine o = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                o.NewRound(DateTime.UtcNow);
                o.Feed(ChatLog.Parse("@From A: +"), DateTime.UtcNow);
                o.Feed(ChatLog.Parse(": A has joined the area."), DateTime.UtcNow);
                SetF(f, "engine", o);
                Call(f, "RefreshDecisionPane");
                // Arrived is not the party: it only grows, it misses anyone
                // invited by hand and anyone who joined while he was in
                // another zone. So it gets its own word.
                TestKit.Eq(lbl.Text, "зашло 1", "without a screen it says what it knows");

                // And a reading that has gone stale must not freeze on screen
                // as though the party were still being watched. Fifteen
                // seconds after the last frame the label hands over to the
                // same honest word.
                InviteEngine q = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                DateTime longAgo = DateTime.UtcNow.AddSeconds(
                    -(InviteEngine.ScreenTrustSeconds + 10.0));
                q.NewRound(longAgo);
                q.SeeParty(3, longAgo);
                q.Feed(ChatLog.Parse("@From A: +"), longAgo);
                q.Feed(ChatLog.Parse(": A has joined the area."), longAgo);
                SetF(f, "engine", q);
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(lbl.Text, "зашло 1",
                    "a stale reading does not keep standing there as the party");

                // The status card is gone (docs/REDESIGN.md section 6). The
                // five labels stay fields the engine writes - everything above
                // reads them - but none of them is a thing on a page any more:
                // the rail paints the party and the clock, the status bar the
                // last message and the gateway health.
                Call(f, "LayoutPages");
                string[] names = { "lblState", "lblParty", "lblFill", "lblDetail", "lblHealth" };
                List<Panel> pages = TestKit.ShellPagePanels(f);
                foreach (string name in names)
                {
                    Control one = (Control)F(f, name);
                    bool onPage = false;
                    foreach (Panel p in pages) if (TestKit.IsDescendant(one, p)) onPage = true;
                    TestKit.Ok(!onPage, name + " is not a label on a page any more, found in "
                        + TestKit.WhereIs(f, one));
                }
                Label health = (Label)F(f, "lblHealth");
                StatusBarView bar = (StatusBarView)F(f, "statusBar");
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(bar.Health, health.Text,
                    "the status bar shows the gateway health the engine wrote");

                // And the last status line, which lblDetail used to show in the
                // card, is what the status bar shows now.
                Call(f, "UpdateStatus", "the last status line");
                TestKit.Eq(bar.Shown, "the last status line", "the status bar shows the last status line");

                // The auto-scroll switch is the Decisions head's trailing
                // control, on Session, flush right to the content edge.
                ShadCheck follow = (ShadCheck)F(f, "chkFollow");
                Panel session = TestKit.ShellPage(f, "Session");
                TestKit.Ok(TestKit.IsDescendant(follow, session),
                    "the auto-scroll switch is on Session, found in " + TestKit.WhereIs(f, follow));
                if (TestKit.IsDescendant(follow, session))
                    TestKit.Ok(TestKit.BoundsIn(follow, session).Right <= Kit.ClientW - Kit.PadX,
                        "flush right to the content edge, ends at "
                            + TestKit.BoundsIn(follow, session).Right + " of " + (Kit.ClientW - Kit.PadX));
            }
            finally { f.Dispose(); }
        }

        // docs/REDESIGN.md section 4.4 is the scale. What is worth pinning is
        // what drifts back silently, each one a complaint made out loud: a
        // row control off the 28 px row, a check box too small to hit, a
        // caption wider than its own box, a sized pane that is an empty black
        // rectangle, a native scrollbar. The old Basic-only rules (one accent,
        // a fill pane, a left-edge whitelist) went with the accent, the fill
        // pane and the label-above layout; these walk every page instead.
        private static void PagesAreBuiltToTheScale()
        {
            TestKit.Suite("The pages are built to the scale");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "LayoutPages");
                foreach (KeyValuePair<string, Panel> kv in TestKit.ShellPageTable(f))
                {
                    TestKit.Eq(kv.Value.Bounds, new Rectangle(0, Kit.PageTop, Kit.ClientW, Kit.PageH),
                        kv.Key + " is exactly the page band, 560 x 398 under the rail");
                    TestKit.Ok(!kv.Value.AutoScroll, kv.Key + " does not scroll as a page");

                    var off = new List<string>();
                    int seen = 0;
                    foreach (Control c in TestKit.Parts(kv.Value))
                    {
                        seen++;
                        string bad = OffScale(c);
                        if (bad != null) off.Add(Who(f, c) + " " + bad);
                    }
                    TestKit.Check(off.Count == 0, kv.Key + ": every control is on the scale",
                        string.Join("; ", off.ToArray()));
                    TestKit.Walked(seen, PartsFloor(kv.Key), kv.Key);
                }

                // The one big pane says what will appear in it, and names the
                // button that makes it appear.
                FeedList feed = F(f, "decisionFeed") as FeedList;
                TestKit.Ok(feed != null, "the decision feed exists");
                if (feed != null)
                {
                    TestKit.Ok(!string.IsNullOrEmpty(feed.EmptyText),
                        "the empty decision feed says what will appear there");
                    TestKit.Ok(feed.EmptyText != null && feed.EmptyText.IndexOf("Start") >= 0,
                        "and names the button that makes it appear, got '" + feed.EmptyText + "'");
                }

                // The empty pool explains its two placeholders. The pane is 72 px,
                // under the 80 px from which OffScale wants a pane to say anything,
                // so the walk above does not ask it.
                ShadInput pool = F(f, "inpMessage") as ShadInput;
                string hint = pool == null ? "" : EmptyText(pool);
                TestKit.Ok(hint.IndexOf("{t}") >= 0 && hint.IndexOf("{n}") >= 0,
                    "the empty pool explains the placeholders {t} and {n}, got '" + hint + "'");
            }
            finally { f.Dispose(); }
        }

        // What is off the scale about one control, or null when nothing is.
        private static string OffScale(Control c)
        {
            ShadInput inp = c as ShadInput;
            bool row = c is ShadButton || c is ShadNumeric || c is ShadSelect || c is HotkeyBox
                       || c is ShadSegmented || (inp != null && !inp.Inner.Multiline);
            if (row && c.Height != Kit.RowH)
                return "is " + c.Height + " px tall, not the " + Kit.RowH + " px row";
            ShadCheck chk = c as ShadCheck;
            if (chk != null && chk.Height < Kit.CheckH)
                return "is a " + chk.Height + " px hit target, under " + Kit.CheckH;
            if (chk != null && Kit.CheckGlyphW + Kit.TextW(chk.Text, Theme.FontBody) > chk.Width)
                return "cuts its caption: " + (Kit.CheckGlyphW + Kit.TextW(chk.Text, Theme.FontBody))
                       + " px in " + chk.Width;
            ShadButton b = c as ShadButton;
            if (b != null && b.Glyph == ButtonGlyph.None && string.IsNullOrEmpty(b.Hint)
                && Kit.TextW(b.Text, Theme.FontBodyMedium) + 8 > b.Width)
                return "cuts its caption: " + Kit.TextW(b.Text, Theme.FontBodyMedium) + " px of text in " + b.Width;
            if (inp != null && inp.Inner.Multiline && c.Height > 80 && EmptyText(inp).Length == 0)
                return "is a " + c.Height + " px pane that says nothing while it is empty";
            FeedList list = c as FeedList;
            if (list != null && c.Height > 80 && string.IsNullOrEmpty(list.EmptyText))
                return "is a " + c.Height + " px list that says nothing while it is empty";
            Panel box = c as Panel;
            if (box != null && box.AutoScroll) return "creates a native scrollbar";
            return null;
        }

        // How many controls a walk of each page must at least see. Well under
        // what docs/REDESIGN.md section 8 puts there (Session about 20,
        // Messages about 40 with Macros, Settings well over 60): enough to
        // prove the walk entered the rows instead of stopping at a container.
        private static int PartsFloor(string page)
        {
            if (page == "Session") return 12;
            if (page == "Messages") return 15;
            if (page == "Settings") return 40;
            return 1;
        }

        // ---------------------------------------------------------------
        // docs/REDESIGN.md section 8: where every control goes. Field names
        // never change, so a control a page builder forgot to re-create does
        // not vanish - it stays alive and wired on a parked, hidden legacy
        // page, and nothing but this test notices that he cannot see it.
        // `inpCommand` / `inpLang` are left out on purpose: section 8 puts them
        // on Messages, the approved mockup in Settings > Chat and timing.
        // ---------------------------------------------------------------
        private static readonly string[,] Homes =
        {
            { "chkInvite", "Session" }, { "numSlots", "Session" }, { "inpAskPrice", "Session" },
            { "btnReset", "Session" }, { "helpDecisions", "Session" }, { "chkFollow", "Session" },
            { "decisionFeed", "Session" }, { "inpQueue", "Session" }, { "inpPending", "Session" },
            { "selTopic", "Session" },

            { "inpName", "Messages" }, { "btnDup", "Messages" }, { "btnCopy", "Messages" },
            { "btnClear", "Messages" }, { "inpMessage", "Messages" }, { "numTradeStart", "Messages" },
            { "numMaxTrade", "Messages" }, { "chkRotate", "Messages" }, { "chkManual", "Messages" },
            { "inpMacroName", "Messages" }, { "hkMacro", "Messages" }, { "inpMacroSteps", "Messages" },
            { "btnSave", "Messages" },

            { "selProfile", "Settings > Profile" }, { "inpProfileName", "Settings > Profile" },

            { "inpTag", "Settings > Chat and timing" }, { "numCycle", "Settings > Chat and timing" },
            { "numOpenDelay", "Settings > Chat and timing" }, { "numPreSend", "Settings > Chat and timing" },
            { "numJitter", "Settings > Chat and timing" }, { "numCharDelay", "Settings > Chat and timing" },
            { "numCounter", "Settings > Chat and timing" }, { "numCounterStep", "Settings > Chat and timing" },
            { "inpSteps", "Settings > Chat and timing" },

            { "chkClipboard", "Settings > Typing and window" }, { "chkClear", "Settings > Typing and window" },
            { "chkClose", "Settings > Typing and window" }, { "chkFocus", "Settings > Typing and window" },
            { "inpWindow", "Settings > Typing and window" }, { "hkStart", "Settings > Typing and window" },
            { "hkStop", "Settings > Typing and window" }, { "chkTop", "Settings > Typing and window" },

            { "chkGameFull", "Settings > Party and screen" }, { "chkScreen", "Settings > Party and screen" },
            { "lblScreen", "Settings > Party and screen" }, { "chkResume", "Settings > Party and screen" },
            { "chkInviteBack", "Settings > Party and screen" }, { "inpSocialKey", "Settings > Party and screen" },
            { "chkPromote", "Settings > Party and screen" }, { "inpRunner", "Settings > Party and screen" },

            { "inpLogPath", "Settings > Auto-invite" }, { "selModel", "Settings > Auto-invite" },
            { "inpApiKey", "Settings > Auto-invite" }, { "chkApi", "Settings > Auto-invite" },
            { "inpIgnore", "Settings > Auto-invite" }, { "lblVocab", "Settings > Auto-invite" },
            { "btnVocab", "Settings > Auto-invite" },

            { "chkTg", "Settings > Telegram" }, { "inpTgToken", "Settings > Telegram" },
            { "chkTgDaily", "Settings > Telegram" }, { "chkTgQuestions", "Settings > Telegram" },
            { "btnTgUpload", "Settings > Telegram" }, { "lblTg", "Settings > Telegram" },

            { "btnUpdate", "Settings > Updates" }, { "lblUpdate", "Settings > Updates" },

            // The Widgets page took the Settings page's shape on 2026-12-23: a section list on the left, one
            // section at a time. `chkOverlay` is the SAME box as chkOverlayWidgets (one switch, not two), so
            // its home is the overlay section of this page and no longer Settings > Party and screen.
            { "chkOverlay", "Widgets > Оверлей" }, { "chkOverlayWidgets", "Widgets > Оверлей" },

            { "chkFeedMine", "Widgets > Лента" }, { "chkFeedOut", "Widgets > Лента" },
            { "chkFeedIn", "Widgets > Лента" }, { "chkFeedOthers", "Widgets > Лента" },
            { "selFeedChannel", "Widgets > Лента" },

            // numScale is gone: the free percent box became three named steps (segFeedSize).
            { "numGlass", "Widgets > Окно" }, { "segFeedSize", "Widgets > Окно" },
            { "inpCharName", "Widgets > Окно" }
        };

        // The buttons a builder keeps in locals: found by caption, on the pages only.
        private static readonly string[,] ButtonHomes =
        {
            { "Hand over the party", "Session" }, { "Make a topic", "Session" },
            { "Run now", "Messages" }, { "Base template", "Messages" },
            { "Save as", "Settings > Profile" }, { "Delete", "Settings > Profile" },
            // Two Calibrate buttons on one page: each gets its own row, by its full
            // caption, so a rename of one can never be read as the other going missing.
            { "Calibrate the party panel", "Settings > Party and screen" },
            { "Calibrate invites", "Settings > Party and screen" },
            { "Browse", "Settings > Auto-invite" }, { "Show", "Settings > Auto-invite" },
            { "Find my chat", "Settings > Telegram" }, { "How to set up", "Settings > Telegram" },
            { "Показать пример", "Widgets > Оверлей" },
            { "All on", "Widgets > Лента" }, { "All off", "Widgets > Лента" },
            { "Reset position", "Widgets > Окно" }
        };

        private static void EveryControlLivesWhereTheContractSaysIt()
        {
            TestKit.Suite("Every control lives where the contract says it");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                for (int i = 0; i < Homes.GetLength(0); i++)
                {
                    // A renamed field is a red line here, not an exception that
                    // ends the whole run.
                    string where;
                    try { where = TestKit.WhereIs(f, F(f, Homes[i, 0]) as Control); }
                    catch (Exception ex) { where = ex.Message; }
                    TestKit.Eq(where, Homes[i, 1], Homes[i, 0] + " lives in " + Homes[i, 1]);
                }

                // The slot chips, the macro chips and the RU / EN template pair.
                string[] sets = { "chips", "macroChips", "variantButtons" };
                foreach (string name in sets)
                {
                    Control[] set = F(f, name) as Control[];
                    TestKit.Ok(set != null && set.Length > 0, name + " exist");
                    if (set == null) continue;
                    var away = new List<string>();
                    foreach (Control c in set)
                    {
                        string where = TestKit.WhereIs(f, c);
                        if (where != "Messages") away.Add(OneLine(c == null ? "null" : c.Text) + " in " + where);
                    }
                    TestKit.Check(away.Count == 0, "every one of " + name + " lives in Messages",
                        string.Join("; ", away.ToArray()));
                }

                List<Panel> pages = TestKit.ShellPagePanels(f);
                for (int i = 0; i < ButtonHomes.GetLength(0); i++)
                {
                    ShadButton b = null;
                    foreach (Panel p in pages) if (b == null) b = TestKit.ButtonUnder(p, ButtonHomes[i, 0]);
                    TestKit.Eq(b == null ? "on no page" : TestKit.WhereIs(f, b), ButtonHomes[i, 1],
                        "the \"" + ButtonHomes[i, 0] + "\" button lives in " + ButtonHomes[i, 1]);
                }

                // Settings has a Save of its own, a local of BuildSettingsPage. It
                // shares its caption with btnSave, so the caption walk above would
                // stop at Messages: it is looked for on Settings itself.
                ShadButton settingsSave = TestKit.ButtonUnder(TestKit.ShellPage(f, "Settings"), "Save");
                TestKit.Eq(settingsSave == null ? "on no page" : TestKit.WhereIs(f, settingsSave), "Settings",
                    "Settings has a \"Save\" button of its own, on the page and not inside one section");

                // A field has to show what is IN it. "Say in party chat" carries a whole sentence -
                // its own default - and at 144 px it showed "%лидер пати теперь {г" and stopped: he
                // cannot check a line he cannot read. Measured against the box's own face and its own
                // 8 px insets, so a longer default moves this test and not just the look.
                ShadInput say = (ShadInput)F(f, "inpHandoverSay");
                TestKit.Ok(say != null, "the party-line field exists");
                if (say != null)
                {
                    int ink = Kit.TextW(MainForm.HandoverSayDefault, say.Inner.Font);
                    int room = say.Width - 16;
                    TestKit.Check(ink <= room, "the party-line field shows its whole default: "
                        + ink + " px of text in " + room + " px of box (field " + say.Width + ")",
                        ink <= room ? "" : "CUT: " + Kit.Fit(MainForm.HandoverSayDefault, say.Inner.Font, room));
                    TestKit.Eq(say.Text, MainForm.HandoverSayDefault, "and that default is what is in it");
                    Control caption = null;
                    foreach (Control c in say.Parent.Controls)
                    {
                        Label l = c as Label;
                        if (l != null && l.Text == "Say in party chat") caption = l;
                    }
                    TestKit.Ok(caption != null, "its caption is on the same panel");
                    if (caption != null)
                    {
                        // A sentence that wide has no room on the caption's own row, so it has a row
                        // of its own UNDER it - and the two may not lie on top of each other.
                        TestKit.Ok(caption.Bottom <= say.Top, "the caption sits above the field (caption "
                            + caption.Top + ".." + caption.Bottom + ", field from " + say.Top + ")");
                        TestKit.Ok(!caption.Bounds.IntersectsWith(say.Bounds),
                            "and nothing of one is over the other");
                    }
                }
            }
            finally { f.Dispose(); }
        }

        private static string EmptyText(ShadInput pane)
        {
            foreach (Control c in pane.Controls)
            {
                Label l = c as Label;
                if (l != null) return l.Text;
            }
            // The redesign's kit paints the hint itself (ShadInput.Placeholder, multi-line included).
            return pane.Placeholder ?? "";
        }

        private static void TelegramIsWired()
        {
            TestKit.Suite("Telegram notice");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadCheck box = (ShadCheck)F(f, "chkTg");
                ShadInput token = (ShadInput)F(f, "inpTgToken");
                Label status = (Label)F(f, "lblTg");
                TestKit.Ok(box != null && token != null && status != null,
                    "switch, token box and status line exist");
                TestKit.Ok(!box.Checked, "and it is off until he turns it on");
                // The memo must be a button in the section, not only a bubble.
                Panel tgSection = TestKit.SettingsSection(f, "Telegram");
                TestKit.Ok(TestKit.ButtonUnder(tgSection, "How to set up") != null,
                    "the how-to button is in the Telegram section");

                TestKit.Ok(status.Text.IndexOf("токен") >= 0,
                    "the status says the token is missing, got '" + status.Text + "'");

                TestKit.Ok(TestKit.IsDescendant(box, tgSection),
                    "it sits in Settings, in the Telegram section, found in " + TestKit.WhereIs(f, box));
                TestKit.Ok(tgSection != null
                        && (LowestChild(tgSection) <= tgSection.ClientSize.Height || ScrollOf(tgSection) != null),
                    "and all of the section is reachable: it fits, or scrolls on its own themed bar");

                // No token: the button says so and never touches the network.
                Call(f, "FindTgChat");
                TestKit.Ok(status.Text.IndexOf("вставь токен") >= 0,
                    "with no token the button asks for one, got '" + status.Text + "'");

                // Typing a token reaches the field CaptureSettings reads.
                token.Text = "8123456789:AAH-test";
                TestKit.Eq(F(f, "tgToken"), "8123456789:AAH-test", "the typed token is kept");

                Click(box);
                TestKit.Ok((bool)F(f, "tgOn"), "clicking the switch turns the notice on");

                SetF(f, "tgChat", "777");
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.TgOn, true, "CaptureSettings keeps TgOn");
                TestKit.Eq(snap.TgToken, "8123456789:AAH-test", "CaptureSettings keeps the token");
                TestKit.Eq(snap.TgChat, "777", "CaptureSettings keeps the chat");
                SetF(f, "tgDaily", true);
                SetF(f, "tgSummaryDay", "2026-12-21");
                Settings snap2 = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap2.TgDaily, true, "CaptureSettings keeps the daily switch");
                TestKit.Eq(snap2.TgSummaryDay, "2026-12-21", "and the day it last ran");
                SetF(f, "tgDaily", false);
                SetF(f, "tgSummaryDay", "");

                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "tgOn"), true, "BuildUi restores tgOn");
                TestKit.Eq(F(f, "tgToken"), "8123456789:AAH-test", "BuildUi restores the token");
                TestKit.Eq(F(f, "tgChat"), "777", "BuildUi restores the chat");
                TestKit.Ok(((Label)F(f, "lblTg")).Text.IndexOf("777") >= 0,
                    "and the status line says which chat it will write to");

                // The party filling with the notice off must not try to send:
                // no token, no chat, and nothing in the feed about telegram.
                SetF(f, "tgOn", false);
                Call(f, "AnnouncePartyFull", "72");
                TestKit.Ok(true, "announcing with the notice off does not throw");
            }
            finally { f.Dispose(); }
        }

        // The clock is only useful if Start sets it going and Stop freezes it.
        // Engine-level tests cannot see that wiring: the form owns the ticker
        // and the Stop path, and a clock nobody starts reads as a dead label.
        private static void RunClockIsWired()
        {
            TestKit.Suite("The run clock is wired");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                System.Windows.Forms.Timer t =
                    (System.Windows.Forms.Timer)F(f, "clockTimer");
                TestKit.Ok(t != null, "the ticker exists");
                TestKit.Ok(!t.Enabled, "and is not running before Start");

                Label lbl = (Label)F(f, "lblFill");
                TestKit.Ok(lbl != null, "the clock label exists");

                // Put a started engine in place, the way Start leaves one, and
                // let the form render it.
                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 3;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string tx) { return Classifier.ByWords(v, h, tx); });
                e.NewRound(DateTime.UtcNow.AddSeconds(-65));
                SetF(f, "engine", e);

                Call(f, "RefreshDecisionPane");
                TestKit.Ok(lbl.Text.StartsWith("идёт 1:0"),
                    "a started run reads as a running clock, got '" + lbl.Text + "'");

                // Stop freezes it and puts the ticker away.
                t.Start();
                typeof(MainForm).GetMethod("StopMacro",
                    BindingFlags.Instance | BindingFlags.NonPublic,
                    null, new Type[] { typeof(string) }, null)
                    .Invoke(f, new object[] { "Stopped." });
                TestKit.Ok(!t.Enabled, "Stop stops the ticker");
                TestKit.Ok(lbl.Text.StartsWith("остановлен 1:0"),
                    "and the number freezes where it stood, got '" + lbl.Text + "'");

                string frozen = lbl.Text;
                Call(f, "RefreshDecisionPane");
                TestKit.Eq(lbl.Text, frozen, "a later redraw does not move it");
            }
            finally { f.Dispose(); }
        }

        private static void AutoScrollSurvives()
        {
            TestKit.Suite("Auto-scroll switch");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadCheck box = (ShadCheck)F(f, "chkFollow");
                TestKit.Ok(box != null, "the switch exists");
                TestKit.Ok(box.Checked, "and follows the newest line by default");

                box.Checked = false;

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.DecisionsNoFollow, true, "CaptureSettings carries it");

                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "followDecisions"), false, "a rebuilt form keeps it off");
                TestKit.Eq(((ShadCheck)F(f, "chkFollow")).Checked, false, "and the box shows it");

                // Through the profile file, where an old profile has no such
                // member at all and must come back following.
                Settings back = Reserialize(snap);
                back.NormaliseInvite();
                TestKit.Eq(back.DecisionsNoFollow, true, "the profile keeps it off");

                Settings old = Reserialize(new Settings());
                old.NormaliseInvite();
                TestKit.Eq(old.DecisionsNoFollow, false,
                    "a profile that predates the switch follows, as it always did");
            }
            finally { f.Dispose(); }
        }

        // The gateway call must not be made while the engine lock is held:
        // the UI thread takes the same lock to refresh its panes and to save
        // an edited vocabulary, so holding it across a network call froze the
        // window for as long as the gateway took. Measured before the fix:
        // a 3 s call froze the UI for 2612 ms. After: 0 ms.
        private static void ClassifyingDoesNotFreezeTheUi()
        {
            TestKit.Suite("The gateway call is off the lock");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Settings cfg = (Settings)Call(f, "CaptureSettings");
                InviteConfig ic = cfg.ToInviteConfig();

                const int CallMs = 1000;

                // The stub SAYS it was entered, and the main thread waits on that - it does not sleep 200 ms
                // and hope. The sleep was a race whose failure direction was a false PASS: on a loaded
                // machine the watcher may not have reached the gateway call by the mark, and the main thread
                // then takes an uncontended lock, measures ~0 ms and passes whether or not the call is back
                // under the engine lock. `inside` is the one instant that discriminates - the call has begun
                // and has not returned, which is exactly when a lock held across it would be held.
                ManualResetEvent entered = new ManualResetEvent(false);
                int inside = 0;
                ThreadStart began = delegate { Interlocked.Increment(ref inside); entered.Set(); };
                ThreadStart done = delegate { Interlocked.Decrement(ref inside); };

                InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
                {
                    began();
                    try { Thread.Sleep(CallMs); }
                    finally { done(); }
                    return new Verdict(ChatLabel.Buy, TopicId.None);
                });
                SetF(f, "engineCfg", ic);
                SetF(f, "engine", e);
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    began();
                    try { Thread.Sleep(CallMs); }
                    finally { done(); }
                    return "BUY";
                }));

                object engineLock = F(f, "engineLock");
                ChatLine line = ChatLog.Parse("@From Somebody: +");

                Thread watcher = new Thread(delegate()
                {
                    Call(f, "ProcessLine", line, DateTime.UtcNow);
                });
                watcher.IsBackground = true;
                watcher.Start();

                // Wait on the condition, not on a clock: the gateway call has begun.
                bool begun = entered.WaitOne(CallMs * 10, false);
                Stopwatch sw = Stopwatch.StartNew();
                bool stillIn = Interlocked.CompareExchange(ref inside, 0, 0) > 0;
                lock (engineLock) { }               // what every UI refresh does
                sw.Stop();
                watcher.Join(10000);

                // These two are the check, and without them the measurement below means nothing: a pass
                // taken before the call began, or after it returned, is a pass taken against no contention
                // at all. They are what the 200 ms sleep could not say.
                TestKit.Ok(begun, "the gateway call really was entered");
                TestKit.Ok(stillIn, "and it was still in flight when the UI asked for the lock");
                TestKit.Ok(sw.ElapsedMilliseconds < CallMs / 2,
                    "the UI gets the lock while the gateway is still thinking ("
                    + sw.ElapsedMilliseconds + " ms)");
                TestKit.Eq(e.InvitesSent, 1, "and the whisper was still acted on");
                entered.Close();
            }
            finally { f.Dispose(); }
        }

        // His words: "если прямо сейчас напишет 2 человека, 1ого человека
        // иишка пропустит". Classifying on the watcher thread means the second
        // buyer waits out the first one's gateway call - and buyers who are
        // kept waiting go with somebody else. Ten at once must take about as
        // long as one.
        private static void TenBuyersAtOnce()
        {
            TestKit.Suite("Ten buyers at once");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Settings cfg = (Settings)Call(f, "CaptureSettings");
                InviteConfig ic = cfg.ToInviteConfig();
                ic.Slots = 10;

                const int CallMs = 1000;
                int calls = 0;
                InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
                {
                    return new Verdict(ChatLabel.Buy, TopicId.None);
                });
                SetF(f, "engineCfg", ic);
                SetF(f, "engine", e);
                // The slow part is the gateway, so that is what is stubbed -
                // the form reads through its own model, not the engine's.
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    Thread.Sleep(CallMs);
                    Interlocked.Increment(ref calls);
                    return "BUY";
                }));

                Stopwatch sw = Stopwatch.StartNew();
                for (int i = 0; i < 10; i++)
                    Call(f, "OfferLine", ChatLog.Parse("@From Buyer" + i + ": +"), DateTime.UtcNow);

                for (int i = 0; i < 200 && e.InvitesSent < 10; i++) Thread.Sleep(50);
                sw.Stop();

                TestKit.Eq(e.InvitesSent, 10, "all ten were read and invited");
                TestKit.Eq(calls, 10, "each of them cost exactly one gateway call");
                TestKit.Ok(sw.ElapsedMilliseconds < CallMs * 4,
                    "and ten at once take about as long as one ("
                    + sw.ElapsedMilliseconds + " ms, one call is " + CallMs + " ms)");
            }
            finally { f.Dispose(); }
        }

        // The one thing parallel reading must not break: a person writing
        // three times in a row is one conversation. Two of his lines read at
        // the same time would hand the model half a conversation and could
        // invite him twice.
        private static void OnePersonStaysInOrder()
        {
            TestKit.Suite("One person stays in order");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Settings cfg = (Settings)Call(f, "CaptureSettings");
                InviteConfig ic = cfg.ToInviteConfig();

                int inside = 0, most = 0;
                var said = new List<string>();
                InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
                {
                    return new Verdict(ChatLabel.Junk, TopicId.None);
                });
                SetF(f, "engineCfg", ic);
                SetF(f, "engine", e);
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    int now = Interlocked.Increment(ref inside);
                    lock (said) { said.Add(t); if (now > most) most = now; }
                    Thread.Sleep(200);
                    Interlocked.Decrement(ref inside);
                    return "JUNK";
                }));

                Call(f, "OfferLine", ChatLog.Parse("@From Один: привет"), DateTime.UtcNow);
                Call(f, "OfferLine", ChatLog.Parse("@From Один: а сколько"), DateTime.UtcNow);
                Call(f, "OfferLine", ChatLog.Parse("@From Один: стоит"), DateTime.UtcNow);

                for (int i = 0; i < 100; i++)
                {
                    lock (said) if (said.Count >= 3) break;
                    Thread.Sleep(50);
                }

                lock (said)
                {
                    TestKit.Eq(said.Count, 3, "all three lines were read");
                    TestKit.Eq(most, 1, "but never two of his at the same time");
                    string order = said.Count == 3 ? said[0] + "|" + said[1] + "|" + said[2] : "(short)";
                    TestKit.Eq(order, "привет|а сколько|стоит",
                        "and in the order he wrote them");
                }
            }
            finally { f.Dispose(); }
        }

        // Reading ten at once put a shared scratchpad under the decision feed:
        // how long the call took, whether the gateway answered, what it
        // decided. With two buyers in flight, one man's words could end up on
        // screen next to the other man's verdict - and that feed is the only
        // thing he has to tell whether the thing is working.
        private static void RowsDoNotCrossOver()
        {
            TestKit.Suite("Rows do not cross over");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Settings cfg = (Settings)Call(f, "CaptureSettings");
                InviteConfig ic = cfg.ToInviteConfig();
                InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
                {
                    return new Verdict(ChatLabel.Junk, TopicId.None);
                });
                SetF(f, "engineCfg", ic);
                SetF(f, "engine", e);

                // The slow one is a buyer, the fast one is nonsense. If the
                // facts are shared, the slow man's row takes the fast man's.
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    if (t.IndexOf("слоу") >= 0) { Thread.Sleep(600); return "BUY"; }
                    return "JUNK";
                }));

                Call(f, "OfferLine", ChatLog.Parse("@From Слоупок: слоу +"), DateTime.UtcNow);
                Thread.Sleep(100);
                Call(f, "OfferLine", ChatLog.Parse("@From Балабол: ляляля"), DateTime.UtcNow);

                for (int i = 0; i < 100; i++)
                {
                    if (((DecisionLog)F(f, "decisions")).Count >= 2) break;
                    Thread.Sleep(50);
                }

                string feed = ((DecisionLog)F(f, "decisions")).Text;
                string[] rows = feed.Split('\n');
                string slow = "", fast = "";
                for (int i = 0; i < rows.Length; i++)
                {
                    if (rows[i].IndexOf("Слоупок") >= 0) slow = rows[i];
                    if (rows[i].IndexOf("Балабол") >= 0) fast = rows[i];
                }

                TestKit.Ok(slow.Length > 0 && fast.Length > 0,
                    "both buyers have a row of their own");
                TestKit.Ok(slow.IndexOf("BUY") >= 0,
                    "the one who asked to be let in reads as BUY: " + slow.Trim());
                TestKit.Ok(fast.IndexOf("JUNK") >= 0,
                    "and the one talking nonsense reads as JUNK: " + fast.Trim());
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------
        // Three fixes that live in the shape of Program.cs rather than in any
        // value a test can read back: what the watcher thread is allowed to
        // touch. A MainForm built here has no handle and no watcher, so the
        // cross-thread throw cannot be staged - the only honest pin is the
        // source itself. Put ResumeMacro, inpWindow.Text or a bare "panel"
        // back on the watcher's path and these go red.
        // ---------------------------------------------------------------
        private static string TestsDir([CallerFilePath] string here = "")
        {
            return Path.GetDirectoryName(here);
        }

        // MainForm is partial since the redesign and code moves between its
        // files, so the form's source - "Program.cs" - is every src file that
        // declares partial class MainForm (FormSrc), not that one file.
        private static string Src(string name)
        {
            if (name == "Program.cs") return FormSrc();
            string path = Path.Combine(Path.Combine(TestsDir(), ".." + Path.DirectorySeparatorChar + "src"), name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        // Every file of the form, one after another: MainForm is partial
        // (Program.cs, the MainForm.*.cs parts, Shell.cs, Page.*.cs). The one
        // list the suites share is TestKit.FormFiles. Null without a tree.
        private static string FormSrc()
        {
            return TestKit.FormSource();
        }

        // The text of one method body, from its signature to the brace that
        // closes it. Good enough for this file: no method here nests a type.
        private static string Body(string src, string signature)
        {
            int at = src.IndexOf(signature);
            if (at < 0) return null;
            int open = src.IndexOf('{', at);
            if (open < 0) return null;
            int depth = 0;
            for (int i = open; i < src.Length; i++)
            {
                if (src[i] == '{') depth++;
                else if (src[i] == '}')
                {
                    depth--;
                    if (depth == 0) return src.Substring(open, i - open + 1);
                }
            }
            return null;
        }

        // Comments and string literals blanked out, so a word in prose is not
        // mistaken for code. Crude on purpose - it only has to be right about
        // this one file, and it is checked against a line it must find.
        private static string CodeOnly(string src)
        {
            StringBuilder sb = new StringBuilder(src.Length);
            bool inStr = false, inChar = false, inLineComment = false;
            for (int i = 0; i < src.Length; i++)
            {
                char c = src[i];
                if (inLineComment)
                {
                    if (c == '\n') { inLineComment = false; sb.Append(c); }
                    else sb.Append(' ');
                    continue;
                }
                if (inStr || inChar)
                {
                    sb.Append(' ');
                    if (c == '\\') { if (i + 1 < src.Length) { sb.Append(' '); i++; } continue; }
                    if (inStr && c == '"') inStr = false;
                    if (inChar && c == '\'') inChar = false;
                    continue;
                }
                if (c == '/' && i + 1 < src.Length && src[i + 1] == '/')
                { inLineComment = true; sb.Append("  "); i++; continue; }
                if (c == '"') { inStr = true; sb.Append(' '); continue; }
                if (c == '\'') { inChar = true; sb.Append(' '); continue; }
                sb.Append(c);
            }
            return sb.ToString();
        }

        private static bool IsWordChar(char c)
        {
            return char.IsLetterOrDigit(c) || c == '_';
        }

        // Every line of code that uses the bare identifier, as a whole word.
        private static List<string> LinesUsing(string code, string word)
        {
            var hits = new List<string>();
            string[] lines = code.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                int from = 0;
                while (true)
                {
                    int at = line.IndexOf(word, from);
                    if (at < 0) break;
                    bool before = at > 0 && IsWordChar(line[at - 1]);
                    int after = at + word.Length;
                    bool behind = after < line.Length && IsWordChar(line[after]);
                    if (!before && !behind) { hits.Add(line.Trim()); break; }
                    from = at + 1;
                }
            }
            return hits;
        }

        // Whether a line of code belongs to one of the named methods. Matched
        // on the line's text inside that method's body, which is enough here:
        // the lines in question are distinct across the file.
        private static bool InAnyOf(string src, string[] methods, string line)
        {
            for (int i = 0; i < methods.Length; i++)
            {
                int at = src.IndexOf(methods[i] + "(");
                while (at >= 0)
                {
                    int open = src.IndexOf('{', at);
                    if (open < 0) break;
                    int depth = 0, end = -1;
                    for (int k = open; k < src.Length; k++)
                    {
                        if (src[k] == '{') depth++;
                        else if (src[k] == '}') { depth--; if (depth == 0) { end = k; break; } }
                    }
                    if (end > open
                        && CodeOnly(src.Substring(open, end - open + 1)).IndexOf(line) >= 0)
                        return true;
                    at = src.IndexOf(methods[i] + "(", at + 1);
                }
            }
            return false;
        }

        private static void TheWatcherThreadKeepsOffTheUi()
        {
            TestKit.Suite("The watcher thread keeps off the UI");

            // The box he types into is the one that is wired. The redesign
            // re-creates inpWindow on a page of its own, and a handler left on
            // the parked twin would keep the source line below alive while the
            // visible box remembered nothing.
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "Path of Exile 2";
                TestKit.Eq(F(f, "wantedTitle"), "Path of Exile 2",
                    "typing in the live box remembers the new title");
            }
            finally { f.Dispose(); }

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            // --- 1. resuming hops to the UI thread, the way stopping does ---
            string apply = Body(src, "private void ApplyInviteAction(");
            TestKit.Ok(apply != null, "ApplyInviteAction is in the source");
            if (apply != null)
            {
                int at = apply.IndexOf("case ActionKind.ResumeCycle:");
                TestKit.Ok(at >= 0, "and it handles ResumeCycle");
                if (at >= 0)
                {
                    int end = apply.IndexOf("break;", at);
                    string branch = end < 0 ? apply.Substring(at) : apply.Substring(at, end - at);
                    TestKit.Ok(branch.IndexOf("PostResume") >= 0,
                        "the ResumeCycle branch posts the resume: " + branch.Trim());
                    TestKit.Ok(branch.IndexOf("ResumeMacro") < 0,
                        "and never calls ResumeMacro on the watcher thread");
                }
            }

            string post = Body(src, "private void PostResume(");
            TestKit.Ok(post != null, "PostResume exists");
            if (post != null)
            {
                TestKit.Ok(post.IndexOf("BeginInvoke") >= 0,
                    "and it hops with BeginInvoke");
                TestKit.Ok(post.IndexOf("ResumeMacro") >= 0,
                    "to ResumeMacro itself");
                // Its twin: the same guards, or a disposed form throws instead.
                TestKit.Ok(post.IndexOf("IsHandleCreated") >= 0,
                    "and it refuses a form with no handle, like PostStop");
            }

            // --- 2. the wanted title is a field, not a text box -------------
            string wanted = Body(src, "private string WindowTitleWanted(");
            TestKit.Ok(wanted != null, "WindowTitleWanted is in the source");
            if (wanted != null)
            {
                TestKit.Ok(wanted.IndexOf("inpWindow") < 0,
                    "it does not touch the text box from the watcher thread: "
                        + wanted.Replace("\r\n", " ").Trim());
                TestKit.Ok(wanted.IndexOf("wantedTitle") >= 0,
                    "it reads the remembered title instead");
            }
            TestKit.Ok(src.IndexOf("volatile string wantedTitle") >= 0,
                "and that field is volatile, so the watcher sees the new one");
            // A page builder wires its box in its own file now (MainForm is
            // partial: Shell.cs, Page.*.cs), so every file of the form counts.
            string form = FormSrc() ?? src;
            TestKit.Ok(form.IndexOf("inpWindow.Inner.TextChanged") >= 0,
                "typing in the box remembers the new title");
            string remember = Body(src, "private void RememberWantedTitle(");
            TestKit.Ok(remember != null, "RememberWantedTitle exists");
            if (remember != null)
                TestKit.Ok(remember.IndexOf("inpWindow") >= 0,
                    "and it is the one that reads the box, on the UI thread");
        }

        // The poll reports only when the count CHANGES. Start a second round
        // with the same five people still standing in the hideout and the
        // screen reads five, compares it with the five it remembers, says
        // nothing - and the round runs to its end advertising a full party.
        // Behaviour here would need a real screen grab and a real handle, so
        // this pins the one line that fixes it, in the one place it belongs.
        private static void ASecondRoundHearsFromTheScreen()
        {
            TestKit.Suite("A second round hears from the screen");

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string start = Body(src, "private void StartMacro(");
            TestKit.Ok(start != null, "StartMacro is in the source");
            if (start == null) return;

            TestKit.Ok(start.IndexOf("NewRound(") >= 0, "it starts a new round on the engine");
            TestKit.Ok(CodeOnly(start).IndexOf("screenSeen = -1") >= 0,
                "and forgets the count the screen last reported");

            // The forgetting has to happen before anything reads the engine,
            // or the first poll of the round is still compared with the old
            // count.
            string code = CodeOnly(start);
            int forget = code.IndexOf("screenSeen = -1");
            int drain = code.IndexOf("DrainEngine(");
            TestKit.Ok(forget >= 0 && drain >= 0 && forget < drain,
                "before the round's first work is drained");

            // And the early return it defeats is still the thing it defeats:
            // if PollPanel stops short-circuiting, this pin stops meaning
            // anything and should be revisited rather than quietly kept.
            string poll = CodeOnly(Body(src, "private void PollPanel(") ?? "");
            TestKit.Ok(poll.IndexOf("count == screenSeen") >= 0,
                "because the poll still reports only a changed count");
        }

        // A five-field struct is not assigned atomically. The watcher reading
        // it while a calibration writes it can take Y0 from one shape and
        // Pitch from the next, and count a party that is not there - with
        // readable = true, so nothing downstream doubts it.
        private static void ThePanelShapeIsOnlyReadUnderItsLock()
        {
            TestKit.Suite("The panel shape is only read under its lock");

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string code = CodeOnly(src);

            // The blanking is checked against a line it must still find and a
            // comment word it must no longer find, so a broken scanner cannot
            // pass this suite by seeing nothing at all.
            TestKit.Ok(code.IndexOf("private PanelShape panel;") >= 0,
                "the scanner still sees real code");
            TestKit.Ok(code.IndexOf("exclusive fullscreen") < 0,
                "and no longer sees the prose around it");

            List<string> uses = LinesUsing(code, "panel");
            string joined = string.Join(" / ", uses.ToArray());
            TestKit.Ok(uses.Count >= 3, "the field is declared and used: " + joined);

            // The race is the watcher reading a half-written shape, so the
            // bar is: nothing the WATCHER runs may read the field bare. Two
            // UI-thread-only readers still do, and they are safe - the UI
            // thread is the only writer, so it can never see its own write
            // half done. They are named here rather than waved through, so a
            // third one has to be argued for instead of appearing.
            string[] uiOnly = new string[]
            {
                "ScreenStatus",      // the label under the Screen box
                "CaptureSettings"    // the settings snapshot, taken on a click
            };
            int stray = 0;
            string strays = "";
            for (int i = 0; i < uses.Count; i++)
            {
                string line = uses[i];
                bool allowed =
                    line == "private PanelShape panel;"
                    || line.IndexOf("lock (panelLock)") >= 0
                    || InAnyOf(src, uiOnly, line);
                if (!allowed) { stray++; strays += "\n      " + line; }
            }
            TestKit.Eq(stray, 0,
                "every other use goes through PanelNow/SetPanel" + strays);

            // And the two the watcher thread actually runs carry none at all.
            string[] watcher = new string[] { "PanelReady", "PollPanel" };
            for (int i = 0; i < watcher.Length; i++)
            {
                string m = CodeOnly(Body(src, "private " + (watcher[i] == "PanelReady"
                    ? "bool PanelReady(" : "void PollPanel(")) ?? "");
                TestKit.Eq(LinesUsing(m, "panel").Count, 0,
                    watcher[i] + " never reads the field bare");
            }

            // Those two, and that they are what the helpers are made of.
            string now = Body(src, "private PanelShape PanelNow(");
            string set = Body(src, "private void SetPanel(");
            TestKit.Ok(now != null && now.IndexOf("lock (panelLock)") >= 0,
                "PanelNow reads it under the lock");
            TestKit.Ok(set != null && set.IndexOf("lock (panelLock)") >= 0,
                "SetPanel writes it under the lock");

            // And the readers the watcher actually runs ask the helper.
            string ready = Body(src, "private bool PanelReady(");
            TestKit.Ok(ready != null && ready.IndexOf("PanelNow()") >= 0,
                "PanelReady asks for a whole shape");
            string poll = Body(src, "private void PollPanel(");
            TestKit.Ok(poll != null && poll.IndexOf("PanelNow()") >= 0,
                "and so does the poll that counts the party");
        }

        // A capture that keeps failing is polled every two seconds, and
        // SayScreen pins its note to the status bar for twelve. Said on every
        // failed frame, the pin is renewed for as long as the capture fails,
        // and "Waiting for...", the typed line and "Stopped" can never be seen
        // again. So the note is said once per stretch of failures, like the
        // journal line beside it (docs/REDESIGN.md 5.2).
        private static void AFailingCaptureDoesNotPinTheBar()
        {
            TestKit.Suite("A failing capture does not keep the bar pinned");

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("MainForm's source beside the suite", "source tree not next to the tests");
                return;
            }

            string poll = Body(src, "private void PollPanel(");
            TestKit.Ok(poll != null, "PollPanel is in the source");
            if (poll == null) return;

            string code = CodeOnly(poll);
            int fail = code.IndexOf("grey == null");
            TestKit.Ok(fail >= 0, "it still has the branch for a capture that failed");
            if (fail < 0) return;
            int say = code.IndexOf("SayScreen(", fail);
            TestKit.Ok(say >= 0, "and still says what went wrong");
            if (say < 0) return;

            // The guard goes on the same line as the call, as it does on the
            // journal line under it, so this reads one statement and not the
            // whole branch.
            int bol = code.LastIndexOf('\n', say) + 1;
            string guard = code.Substring(bol, say - bol);
            TestKit.Ok(guard.IndexOf("if (!screenQuiet)") >= 0,
                "said once per stretch of failures, not every two seconds: " + guard.Trim() + "SayScreen(...)");

            // And a screen note is pinned in one place only, so nothing renews
            // a pin behind the other's back.
            string mirror = CodeOnly(Body(src, "private void MirrorScreenNotes(") ?? "");
            TestKit.Ok(mirror.IndexOf("SayPinned") < 0,
                "the mirror of the screen note does not pin a second time");
            string said = CodeOnly(Body(src, "private void SayScreen(") ?? "");
            TestKit.Ok(said.IndexOf("SayPinned") >= 0,
                "SayScreen is the one place that pins it");

            // The mechanism the guard protects, on a real bar: a pinned note
            // hides every routine line for as long as it lasts.
            StatusBarView bar = new StatusBarView();
            try
            {
                bar.SayPinned("Экран: экран не читается", 12000);
                bar.Say("Waiting for a slot");
                TestKit.Eq(bar.Shown, "Экран: экран не читается",
                    "a pinned note hides routine lines while it is up");
            }
            finally { bar.Dispose(); }
        }

        // The order inside StopMacro, pinned in the source, because that is where the defect lived and
        // no behaviour test can see it: every path through the method ends with the right reason
        // standing, and the bug was only ever about WHEN.
        //
        // Measured 2026-12-24: 52 stops across ten suite runs took 100 ms or more to get from the top of
        // StopMacro to PinStatus, and every one of them spent it inside GiveBackTheClipboard - 1013-1017 ms
        // when the sender's gate timed out, 2447 ms and 4026 ms when RestoreClipboard met a clipboard
        // another process owned. For all of that time the status still showed the line last TYPED, and the
        // E2E scenarios that read it within 2000 ms failed with the typed line in their message - which
        // looked exactly like the old echo bug and is not it.
        //
        // So: the reason goes up beside the journal line, before the engine lock, the pane, the phone and
        // the clipboard. If any of those is ever moved back above it, this goes red.
        private static void TheStopReasonStandsBeforeAnythingThatCanBlock()
        {
            TestKit.Suite("The stop reason is written before anything in StopMacro that can block");

            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's sources", "not next to the suite"); return; }

            int at = src.IndexOf("private void StopMacro(string reason)", StringComparison.Ordinal);
            TestKit.Ok(at >= 0, "StopMacro(string) is still called that");
            if (at < 0) return;
            // As far as the next method of the form: enough to hold this one whole.
            int end = src.IndexOf("\n        private ", at + 10);
            string body = end > at ? src.Substring(at, end - at) : src.Substring(at);

            int pin = body.IndexOf("PinStatus(reason);", StringComparison.Ordinal);
            TestKit.Ok(pin >= 0, "and it still pins the reason");
            if (pin < 0) return;

            // Each of these can hold the UI thread: the clipboard for seconds (measured), the engine lock
            // behind the watcher thread that raised the stop, the pane and the phone behind whatever they
            // touch. None of them may stand between the stop and the reason.
            string[] slow =
            {
                "GiveBackTheClipboard()",
                "TgPushRound(true)",
                "RefreshDecisionPane()",
                "engine.StopRound("
            };
            for (int i = 0; i < slow.Length; i++)
            {
                int k = body.IndexOf(slow[i], StringComparison.Ordinal);
                TestKit.Ok(k >= 0, "StopMacro still calls " + slow[i]);
                if (k < 0) continue;
                TestKit.Ok(pin < k, "the reason is pinned BEFORE " + slow[i]
                    + (pin < k ? "" : " - it is written after it, so the status lies for as long as that call takes"));
            }

            // And the journal line still goes first of all: it is the one record of the stop that does not
            // depend on the UI thread getting anywhere.
            int j = body.IndexOf("J(Journal.Cycle, \"stop: \"", StringComparison.Ordinal);
            TestKit.Ok(j >= 0 && j < pin, "the journal line is written first, before the pin");
        }

        // ---------------------------------------------------------------
        // A pinned line has to outlive the bar it was written to. BuildUi
        // clears the window and BuildShell makes a NEW StatusBarView whose
        // pinned text is empty, so a pin written before that rebuild reached a
        // bar nobody would ever see again. The one that matters is the
        // auto-invite sentence: AdoptInviteSettings pins it at the TOP of
        // BuildUi, where a profile load begins, and the owner then read only
        // 'Profile "X" loaded.' - the silence the pin exists to prevent (E2E
        // settings S4, profile-notice-lost-on-rebuild).
        // ---------------------------------------------------------------
        private static void APinnedLineSurvivesTheRebuild()
        {
            TestKit.Suite("A pinned line survives the rebuild a profile load does");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                StatusBarView first = (StatusBarView)F(f, "statusBar");
                TestKit.Ok(first != null, "the window has a status bar");
                if (first == null) return;

                // The load he complained about: a profile with the auto-invite
                // off, adopted and the window rebuilt, all inside one BuildUi.
                SetF(f, "inviteOn", true);
                Settings off = (Settings)Call(f, "CaptureSettings");
                off.InviteOn = false;
                Call(f, "BuildUi", off);

                StatusBarView now = (StatusBarView)F(f, "statusBar");
                TestKit.Ok(!ReferenceEquals(now, first), "the rebuild really did throw the old bar away");
                TestKit.Eq(now.Shown, MainForm.AutoInviteOffByProfile, "and his sentence is on the new one");

                // The routine line LoadProfile writes straight after it cannot
                // push the pin out - that is what pinning is for.
                Call(f, "UpdateStatus", "Profile \"e2e-quiet\" loaded.");
                TestKit.Eq(now.Shown, MainForm.AutoInviteOffByProfile,
                    "the line the load writes next does not push it out");
                TestKit.Eq(F(now, "routine"), "Profile \"e2e-quiet\" loaded.",
                    "which is still underneath it, as the routine line");

                // And a pin whose time is up is NOT brought back: the bar must
                // not put an old evening's note back on a window he rebuilt.
                Call(f, "SayPinned", "Экран: откалибровано", 0);
                Call(f, "BuildUi", off);
                TestKit.Eq(((StatusBarView)F(f, "statusBar")).Shown, "Profile \"e2e-quiet\" loaded.",
                    "a pin whose time is up is not restored by the next rebuild");
            }
            finally { f.Dispose(); }
        }

        // The seam itself, without threads.
        private static void ClassificationSeam()
        {
            TestKit.Suite("Classify once, outside the lock");

            InviteConfig cfg = new InviteConfig();
            cfg.Ignore = new List<string>();
            cfg.Ignore.Add("Торн");

            bool called = false;
            InviteEngine e = new InviteEngine(cfg, delegate(string[] h, string t)
            {
                called = true;
                return new Verdict(ChatLabel.Junk, TopicId.None);
            });

            DateTime now = new DateTime(2026, 12, 18, 21, 0, 0, DateTimeKind.Utc);
            List<InviteAction> acts = e.FeedClassified(ChatLog.Parse("@From Ivan: бубубу"),
                now, new Verdict(ChatLabel.Buy, TopicId.None));
            TestKit.Ok(!called, "a verdict handed in is not computed again");
            int invites = 0;
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Invite) invites++;
            TestKit.Eq(invites, 1, "and it is the one that is acted on");

            // Inviting him wipes his context on purpose, so read it on
            // somebody who was not invited.
            TestKit.Eq(e.ContextFor("Ivan", now).Length, 0,
                "an invited player starts a fresh conversation");

            e.FeedClassified(ChatLog.Parse("@From Pavel: спс"), now,
                new Verdict(ChatLabel.Thanks, TopicId.None));
            TestKit.Eq(e.ContextFor("Nobody", now).Length, 0, "a stranger has no context");
            TestKit.Eq(e.ContextFor("Pavel", now).Length, 1, "his line is remembered");
            TestKit.Eq(e.ContextFor("Pavel", now).Length, 1,
                "and reading it twice does not add to it");

            TestKit.Ok(e.IsIgnored("торн"), "the ignore list is readable before classifying");
            TestKit.Ok(!e.IsIgnored("Ivan"), "and says no for everybody else");
        }

        private static void StopKeepsTheWatcherSwitch()
        {
            TestKit.Suite("Stop keeps the watcher switch");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            FieldInfo fi = typeof(MainForm).GetField("inviteOn",
                BindingFlags.Instance | BindingFlags.NonPublic);
            fi.SetValue(f, true);

            Call(f, "StopAll");

            TestKit.Eq(fi.GetValue(f), true, "Stop leaves auto-invite armed");

            Settings after = (Settings)Call(f, "CaptureSettings");
            TestKit.Eq(after.InviteOn, true, "and the setting still says so");

            f.Dispose();
        }

        // ---- the decision log (the live pane on the Basic tab) ----

        // The columns are the feature: he reads them at a glance while spamming,
        // so a shifted column is a broken feature.
        private static void DecisionColumns()
        {
            TestKit.Suite("Decision log columns");

            DateTime t = new DateTime(2026, 12, 18, 14, 37, 12);
            string line = DecisionLog.Format(t, 28, 1.3, true, "BUY", "Taleron", "го", "invite 3/5");
            TestKit.Eq(line,
                "14:37:12  +28s  1.3s  gw  BUY             Taleron   \"го\"                 -> invite 3/5",
                "a gateway BUY renders column for column");

            string q = DecisionLog.Format(t, 28, 0.9, true, "QUESTION:LEVEL", "Quibbly",
                "44 уровнем можно?", "answer ru");
            TestKit.Eq(q,
                "14:37:12  +28s  0.9s  gw  QUESTION:LEVEL  Quibbly   \"44 уровнем можно?\"  -> answer ru",
                "a Cyrillic question renders column for column");

            string w = DecisionLog.Format(t, 22, -1, false, "JUNK", "talmoura",
                "иди спать сучара", "ignore");
            TestKit.Eq(w,
                "14:37:12  +22s   --   wl  JUNK            talmoura  \"иди спать сучара\"   -> ignore",
                "a word-list decision has no duration to show");

            TestKit.Eq(DecisionLog.Truncate("пойду я на сехем с вами если возьмёте", 24),
                "пойду я на сехем с ва...",
                "a long Cyrillic whisper is cut to 24 with an ellipsis");
            TestKit.Eq(DecisionLog.Truncate("го", 24), "го", "a short one is left alone");
            TestKit.Eq(DecisionLog.Truncate("two\r\nlines", 24), "two lines",
                "a newline inside a whisper cannot break the column");
            TestKit.Eq(DecisionLog.LabelText(ChatLabel.Question, "level"), "QUESTION:LEVEL",
                "the topic rides in the label column");
            TestKit.Eq(DecisionLog.LabelText(ChatLabel.Buy, TopicId.None), "BUY",
                "a label with no topic stays bare");
        }

        // The gap is a duration, not a subtraction of clock fields: 13:59:50 to
        // 14:00:12 is 22 seconds, not minus 38 minutes.
        private static void DecisionGapAcrossAMinute()
        {
            TestKit.Suite("Decision log gap");

            DecisionLog log = new DecisionLog();
            string first = log.Add(new DateTime(2026, 12, 18, 13, 59, 50), 1.0, true, false,
                "BUY", "a", "+", "invite 1/5");
            TestKit.Ok(first.Contains("13:59:50   --  "), "the first decision has no gap to show");

            string second = log.Add(new DateTime(2026, 12, 18, 14, 0, 12), 1.0, true, false,
                "BUY", "b", "+", "invite 2/5");
            TestKit.Ok(second.Contains("14:00:12  +22s"),
                "a gap across the minute boundary is 22 s");

            string third = log.Add(new DateTime(2026, 12, 18, 14, 3, 12), 1.0, true, false,
                "BUY", "c", "+", "invite 3/5");
            TestKit.Ok(third.Contains("14:03:12  +3m"),
                "a gap too wide for the column is shown in minutes");
        }

        private static void DecisionCapAt200()
        {
            TestKit.Suite("Decision log cap");

            DecisionLog log = new DecisionLog();
            DateTime t = new DateTime(2026, 12, 18, 14, 0, 0);
            for (int i = 0; i < 250; i++)
                log.Add(t.AddSeconds(i), 1.0, true, false, "BUY", "p" + i, "+", "invite 1/5");

            TestKit.Eq(log.Count, 200, "the log stops growing at 200 entries");
            string[] lines = log.Lines;
            TestKit.Ok(lines[0].Contains("p50"), "the oldest kept line is the 51st written");
            TestKit.Ok(lines[lines.Length - 1].Contains("p249"), "the newest line is last");
            TestKit.Ok(!log.Text.Contains("\"p49\""), "the oldest ones are gone");
        }

        // The whole point of the pane: a silent fallback must stop being silent.
        private static void DecisionHealthStates()
        {
            TestKit.Suite("Decision log health line");

            DateTime t = new DateTime(2026, 12, 18, 14, 0, 0);

            DecisionLog off = new DecisionLog();
            off.Add(t, -1, false, false, "BUY", "a", "+", "invite 1/5");
            TestKit.Eq(off.Health(false, false), "word list (gateway off)",
                "the owner turned the gateway off");

            DecisionLog ok = new DecisionLog();
            ok.Add(t, 1.2, true, false, "BUY", "a", "+", "invite 1/5");
            ok.Add(t.AddSeconds(5), 1.4, true, false, "BUY", "b", "+", "invite 2/5");
            TestKit.Eq(ok.Health(true, false), "gateway ok - 1.3s avg - 0 errors",
                "a healthy gateway shows its average");

            DecisionLog down = new DecisionLog();
            for (int i = 0; i < 3; i++)
                down.Add(t.AddSeconds(i), -1, false, true, "BUY", "c" + i, "+", "invite 1/5");
            TestKit.Eq(down.Health(true, false), "gateway unreachable - using the word list",
                "nothing but failures reads as unreachable");

            // One timeout among good answers is a count, not a verdict.
            down.Add(t.AddSeconds(9), 2.0, true, false, "BUY", "d", "+", "invite 2/5");
            TestKit.Eq(down.Health(true, false), "gateway ok - 2.0s avg - 3 errors",
                "one good answer back and the errors are counted, not fatal");

            // Only the last 20 decisions count, so an old outage ages out.
            for (int i = 0; i < 20; i++)
                down.Add(t.AddSeconds(20 + i), 1.0, true, false, "BUY", "e" + i, "+", "invite 1/5");
            TestKit.Eq(down.Health(true, false), "gateway ok - 1.0s avg - 0 errors",
                "an outage older than 20 decisions is gone from the health line");

            TestKit.Eq(new DecisionLog().Health(true, false), "gateway on - no decisions yet",
                "an empty log claims nothing");

            // A shut-out gateway leaves no mark in the decisions on purpose, so
            // counting alone forgets the outage: these are the exact windows the
            // owner's gateway sat dead in while the line said otherwise (E2E G5).
            DecisionLog gated = new DecisionLog();
            TestKit.Eq(gated.Health(true, true), "gateway unreachable - using the word list",
                "a gateway shut out before a single decision is unreachable, not \"no decisions yet\"");
            for (int i = 0; i < DecisionLog.HealthWindow; i++)
                gated.Add(t.AddSeconds(i), -1, false, false, "BUY", "q" + i, "zzz", "invite 1/5");
            TestKit.Eq(gated.Health(true, true), "gateway unreachable - using the word list",
                "and twenty word-list decisions later it still is: the gate is still shut");
            TestKit.Eq(gated.Health(true, false), "gateway on - no decisions yet",
                "the counts on their own are what forgot it - which is why the gate is asked");

            // And the moment the gate opens again the counts decide once more.
            DecisionLog back = new DecisionLog();
            back.Add(t, 1.0, true, false, "BUY", "r", "+", "invite 1/5");
            TestKit.Eq(back.Health(true, true), "gateway unreachable - using the word list",
                "an answer that landed while the gate was shut does not reopen the line");
            TestKit.Eq(back.Health(true, false), "gateway ok - 1.0s avg - 0 errors",
                "with the gate open it is the average again");
        }

        // A log that cannot be written must never interrupt a run.
        private static void DecisionFileSurvivesABadFolder()
        {
            TestKit.Suite("Decision log file");

            DateTime t = new DateTime(2026, 12, 18, 14, 0, 0);
            string root = Path.Combine(Path.GetTempPath(), "poe-dec-" + Guid.NewGuid().ToString("N"));
            string dir = Path.Combine(root, "logs");

            TestKit.Ok(DecisionLog.Append(dir, t, "first"), "a missing folder is created on demand");
            TestKit.Ok(DecisionLog.Append(dir, t, "second"), "the second line appends");
            string file = DecisionLog.FileFor(dir, t);
            TestKit.Eq(Path.GetFileName(file), "decisions-2026-12-18.txt", "one file per day");
            TestKit.Eq(File.ReadAllText(file), "first\r\nsecond\r\n", "both lines are on disk");

            // A file where the folder should be is the cheapest read-only folder
            // there is: the create fails and Append has to swallow it.
            string blocked = Path.Combine(root, "blocked");
            File.WriteAllText(blocked, "not a folder");
            TestKit.Ok(!DecisionLog.Append(Path.Combine(blocked, "logs"), t, "x"),
                "an unwritable folder returns false instead of throwing");

            // A file opened for exclusive writing is the read-only file case.
            string locked = Path.Combine(root, "locked");
            Directory.CreateDirectory(locked);
            using (File.Open(DecisionLog.FileFor(locked, t), FileMode.Create, FileAccess.Write, FileShare.None))
                TestKit.Ok(!DecisionLog.Append(locked, t, "x"),
                    "a locked day file returns false instead of throwing");

            TestKit.Ok(!DecisionLog.Append("", t, "x"), "an empty folder name is refused quietly");

            try { Directory.Delete(root, true); } catch { }
        }

        // The action column, from the actions the engine actually returned.
        private static void DecisionActionText()
        {
            TestKit.Suite("Decision log action column");

            ChatLine w = new ChatLine();
            w.Kind = ChatKind.Whisper;
            w.Name = "Taleron";
            w.Text = "го";

            List<InviteAction> invite = new List<InviteAction>();
            invite.Add(new InviteAction(ActionKind.Invite, "Taleron", "/invite Taleron"));
            TestKit.Eq(MainForm.DescribeActions(w, invite, 3, 5, false), "invite 3/5",
                "an invite shows how many of the slots are spent");

            List<InviteAction> fifth = new List<InviteAction>();
            fifth.Add(new InviteAction(ActionKind.Invite, "Taleron", "/invite Taleron"));
            fifth.Add(new InviteAction(ActionKind.StopCycle, "Taleron", "Party full - 5 invited."));
            TestKit.Eq(MainForm.DescribeActions(w, fifth, 5, 5, false),
                "invite 5/5, stop - party full", "the fifth invite also stops the cycle");

            List<InviteAction> say = new List<InviteAction>();
            say.Add(new InviteAction(ActionKind.Say, "Taleron", "да, с любого уровня"));
            TestKit.Eq(MainForm.DescribeActions(w, say, 0, 5, false), "answer ru",
                "a Cyrillic whisper is answered in Russian");

            ChatLine en = new ChatLine();
            en.Kind = ChatKind.Whisper;
            en.Name = "Varnhol";
            en.Text = "what level?";
            List<InviteAction> sayEn = new List<InviteAction>();
            sayEn.Add(new InviteAction(ActionKind.Say, "Varnhol", "yes, any level"));
            TestKit.Eq(MainForm.DescribeActions(en, sayEn, 0, 5, false), "answer en",
                "an English whisper is answered in English");

            List<InviteAction> needs = new List<InviteAction>();
            needs.Add(new InviteAction(ActionKind.NeedsAnswer, "Taleron", "го"));
            TestKit.Eq(MainForm.DescribeActions(w, needs, 0, 5, false), "needs answer",
                "a question with no answer written is his to handle");

            TestKit.Eq(MainForm.DescribeActions(w, new List<InviteAction>(), 5, 5, true), "queued",
                "no action plus a place in the queue reads as queued");
            TestKit.Eq(MainForm.DescribeActions(w, new List<InviteAction>(), 5, 5, false), "ignore",
                "no action and no queue is silence");

            // A drained invite for somebody else rides in the same batch and must
            // not be reported as this sender's decision.
            List<InviteAction> other = new List<InviteAction>();
            other.Add(new InviteAction(ActionKind.Invite, "Quibbly", "/invite Quibbly"));
            TestKit.Eq(MainForm.DescribeActions(w, other, 2, 5, false), "ignore",
                "somebody else's invite is not this whisper's action");
        }
    

        // ---------------------------------------------------------------
        // Task 4. The first time the program will move his mouse, so the
        // switch that allows it has to be OFF on every profile that predates
        // it, and the key it presses has to be the one the game ships with
        // when he has never typed one. Both are zero values on purpose.
        // ---------------------------------------------------------------
        private static void OldProfilesStayOff()
        {
            TestKit.Suite("Invite back: an old profile stays off");

            string old = "{\"ActivePreset\":0,\"DarkTheme\":true,\"MaxTrade\":10,"
                + "\"Message\":\"old profile\",\"Steps\":\"{cmd} {t}|1000\"}";
            Settings loaded;
            using (var ms = new MemoryStream(new System.Text.UTF8Encoding(false).GetBytes(old)))
            {
                loaded = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms);
            }

            TestKit.Eq(loaded.InviteBackOn, false, "inviting back is off before he turns it on");
            TestKit.Eq(loaded.SocialKey, null, "and no Social key was ever written");
            TestKit.Eq(loaded.StencilNotice, null, "and no notice was ever harvested");

            loaded.NormalisePool();

            TestKit.Eq(loaded.InviteBackOn, false, "normalising does not switch it on");
            TestKit.Eq(loaded.SocialKey, "", "the Social key normalises to empty");
            TestKit.Eq(loaded.StencilNotice, "", "and so does the notice");

            // Empty is read as J - the program never has to store the default,
            // which is what makes "" a safe zero value in the first place.
            TestKit.Eq(InviteBack.ScanForKey(loaded.SocialKey), 0x24,
                "and the program reads an empty key as J");

            // A fresh install is in exactly the same place.
            Settings fresh = new Settings();
            fresh.NormalisePool();
            TestKit.Eq(fresh.InviteBackOn, false, "a fresh install is off too");
            TestKit.Eq(InviteBack.ScanForKey(fresh.SocialKey), 0x24, "and reads J");

            // And the switch round-trips through the theme switch like every
            // other setting, or it would silently reset itself.
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                ShadCheck box = (ShadCheck)F(f, "chkInviteBack");
                TestKit.Ok(box != null, "the switch exists");
                TestKit.Ok(TestKit.IsDescendant(box, TestKit.SettingsSection(f, "Party and screen")),
                    "the switch is in Settings, in the Party and screen section, found in "
                        + TestKit.WhereIs(f, box));
                TestKit.Ok(box != null && !box.Checked, "and it is off when he opens it");

                ShadInput key = (ShadInput)F(f, "inpSocialKey");
                TestKit.Ok(key != null, "the Social key box is next to it");

                // The memo. He reads these before he trusts a switch, and this
                // is the one switch that moves his mouse.
                // Found by ownership - the badge on the switch's own row - not
                // by a page and a position that the next layout moves.
                HelpBadge memo = TestKit.BadgeBeside(box);
                TestKit.Ok(memo != null, "the switch carries a help badge");
                TestKit.Ok(memo != null && memo.Help.IndexOf("\u043c\u044b\u0448\u044c") >= 0,
                    "which says the program moves the mouse");
                TestKit.Ok(memo != null && memo.Help.IndexOf("Calibrate invites") >= 0,
                    "and names the one button he may have to press");

                SetF(f, "inviteBackOn", true);
                SetF(f, "socialKey", "k");
                SetF(f, "stencilNotice", "9x1:AAAAAAAAAA==");

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.InviteBackOn, true, "CaptureSettings keeps InviteBackOn");
                TestKit.Eq(snap.SocialKey, "k", "CaptureSettings keeps SocialKey");
                TestKit.Eq(snap.StencilNotice, "9x1:AAAAAAAAAA==",
                    "CaptureSettings keeps the harvested notice");

                Call(f, "BuildUi", snap);
                TestKit.Eq(F(f, "inviteBackOn"), true, "BuildUi restores inviteBackOn");
                TestKit.Eq(F(f, "socialKey"), "k", "BuildUi restores socialKey");
                TestKit.Eq(F(f, "stencilNotice"), "9x1:AAAAAAAAAA==",
                    "BuildUi restores the notice");
                TestKit.Ok(((ShadCheck)F(f, "chkInviteBack")).Checked,
                    "and the rebuilt switch shows it on");
            }
            finally { if (f != null) f.Dispose(); }
        }
    

        // ---------------------------------------------------------------
        // Task 5, the anti-goals. This is the first feature in the program
        // that moves the owner's mouse, on his own machine, while he is
        // playing for money. None of the four can be staged without the game
        // running - a MainForm built here has no watcher, no screen to grab
        // and no cursor worth moving - so the honest pin is the shape of the
        // source. Each of these goes red the moment the sequence grows a
        // blind click, a missing restore or a second path out.
        // ---------------------------------------------------------------

        // Every identifier that a method fills in through an `out` parameter
        // of one of the named calls. This is how "the number came from a Find"
        // is checked: a coordinate is trusted only if some Find-shaped call
        // produced it.
        private static List<string> OutParamsOf(string code, string[] calls)
        {
            var names = new List<string>();
            for (int c = 0; c < calls.Length; c++)
            {
                int at = 0;
                while (true)
                {
                    at = code.IndexOf(calls[c], at);
                    if (at < 0) break;
                    int open = code.IndexOf('(', at);
                    int close = open < 0 ? -1 : code.IndexOf(')', open);
                    at += calls[c].Length;
                    if (open < 0 || close < 0) continue;
                    string[] args = code.Substring(open + 1, close - open - 1).Split(',');
                    for (int i = 0; i < args.Length; i++)
                    {
                        string a = args[i].Trim();
                        if (!a.StartsWith("out ")) continue;
                        string n = a.Substring(4).Trim();
                        if (n.Length > 0 && !names.Contains(n)) names.Add(n);
                    }
                }
            }
            return names;
        }

        private static string InviteSrc()
        {
            string src = Src("Program.cs");
            return src == null ? null : src;
        }

        // The sequence runs on the watcher thread next to the party count, and
        // the decision to invite is taken TWICE: once before the panel opens
        // and once in the instant before the click that sends the invite. The
        // party can fill while the menu is opening, and a sixth invite is a
        // wasted slot he paid for.
        private static void TheSequenceIsWired()
        {
            TestKit.Suite("Invite back: the sequence is wired");

            string src = InviteSrc();
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }
            string code = CodeOnly(src);
            TestKit.Ok(code.IndexOf("private void PollInvites(") >= 0,
                "the scanner still sees real code");

            string watcher = CodeOnly(Body(src, "private void WatcherLoop(") ?? "");
            TestKit.Ok(watcher.IndexOf("PollInvites(") >= 0,
                "the watcher loop calls PollInvites");
            TestKit.Ok(watcher.IndexOf("PollPanel(") >= 0,
                "next to the party count it already polls");

            string poll = CodeOnly(Body(src, "private void PollInvites(") ?? "");
            TestKit.Ok(poll.IndexOf("InviteBack.MayRun(") >= 0,
                "the poll asks the gate before it does anything");
            TestKit.Ok(poll.IndexOf("lastInviteTry = now") >= 0,
                "and stamps the attempt, so a failure waits out the interval");

            string seq = CodeOnly(Body(src, "private void InviteBackSequence(") ?? "");
            TestKit.Ok(seq.Length > 0, "the sequence is a method of its own");

            // The second gate, in the same method, before the click that
            // invites. Both halves are asserted: that it is there, and that
            // the invite click comes after it.
            int second = seq.IndexOf("InviteBack.MayRun(");
            TestKit.Ok(second >= 0, "the sequence re-checks the gate itself");
            int inviteClick = seq.IndexOf("ClickAt(inviteX");
            TestKit.Ok(inviteClick >= 0, "and clicks INVITE TO PARTY where it found it");
            TestKit.Ok(second >= 0 && inviteClick > second,
                "the re-check comes BEFORE the click that sends the invite");

            // Every outcome reaches the feed he reads when he asks why it did
            // nothing.
            TestKit.Ok(seq.IndexOf("SayInviteBack(") >= 0,
                "and every outcome is written down");
            string say = CodeOnly(Body(src, "private void SayInviteBack(") ?? "");
            TestKit.Ok(say.IndexOf("LogGameSaid(") >= 0,
                "which goes to the decision feed");
        }

        // The cursor is his. Every way out of the sequence puts it back, and
        // the single exception - he alt-tabbed, so the cursor is already
        // somewhere he put it - is the only path that skips the restore.
        private static void TheCursorAlwaysGoesBack()
        {
            TestKit.Suite("Invite back: the cursor always goes back");

            string src = InviteSrc();
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string seq = CodeOnly(Body(src, "private void InviteBackSequence(") ?? "");
            TestKit.Ok(seq.Length > 0, "the sequence is there to read");

            // Where it was, before anything moved.
            TestKit.Ok(seq.IndexOf("PoeMouse.Where(out backX, out backY)") >= 0,
                "it remembers where the cursor was first");

            // A finally block, so a throw on any step still restores. Without
            // it, an exception mid-sequence leaves the cursor on the menu.
            int fin = seq.IndexOf("finally");
            TestKit.Ok(fin > 0, "the restore hangs off a finally, not off the happy path");
            string tail = seq.Substring(fin);
            TestKit.Ok(tail.IndexOf("PoeMouse.MoveTo(backX, backY") >= 0,
                "and the finally is what moves it back");

            // Exactly one place moves the cursor without clicking, so there is
            // exactly one restore to get right - and it is inside the finally.
            int moves = 0, from = 0;
            while (true)
            {
                int at = seq.IndexOf("PoeMouse.MoveTo(", from);
                if (at < 0) break;
                moves++;
                from = at + 1;
            }
            TestKit.Eq(moves, 1, "one restore, in one place");
            TestKit.Ok(seq.IndexOf("PoeMouse.MoveTo(") > fin,
                "and it is the one in the finally");

            // The single exception: the game stopped being in front, so the
            // cursor is his again. It is a condition ON the restore rather
            // than a branch somewhere up the sequence, which is what keeps it
            // to one path instead of one per step.
            TestKit.Ok(tail.IndexOf("StillTheGame()") >= 0,
                "the restore is skipped when the game is no longer in front");
            TestKit.Ok(tail.IndexOf("haveCursor") >= 0,
                "and when there was no cursor to remember");

            // Same rule for the key that closes the panel: pressed into the
            // game or not at all, never into whatever he alt-tabbed to.
            string close = CodeOnly(Body(src, "private void ClosePanel(") ?? "");
            TestKit.Ok(close.IndexOf("StillTheGame()") >= 0,
                "and the closing keypress is held back the same way");

            // The foreground check is a real check and not a constant.
            string still = CodeOnly(Body(src, "private bool StillTheGame(") ?? "");
            TestKit.Ok(still.IndexOf("ForegroundTitle()") >= 0,
                "StillTheGame asks the desktop who is in front");
            TestKit.Ok(still.IndexOf("WindowTitleWanted()") >= 0,
                "and compares it with the title he configured");
        }

        // Nothing is clicked at a number somebody typed. Every coordinate the
        // program clicks was produced by a match on the frame it is looking at
        // right now - and the two offsets that are measured rather than found
        // are applied to a found point, never used on their own.
        private static void NothingIsClickedBlind()
        {
            TestKit.Suite("Invite back: nothing is clicked blind");

            string src = InviteSrc();
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string seq = CodeOnly(Body(src, "private void InviteBackSequence(") ?? "");
            TestKit.Ok(seq.Length > 0, "the sequence is there to read");

            // Everything a match handed back, plus the row point, which is the
            // measured offset applied to a matched header.
            string[] producers = new string[]
            {
                "WaitForText(", "Stencil.Find(", "Stencil.RowBelowHeader("
            };
            List<string> trusted = OutParamsOf(seq, producers);
            TestKit.Ok(trusted.Count >= 4,
                "the matches hand back coordinates: " + string.Join(", ", trusted.ToArray()));

            // And the waiter's numbers really do come from a match, or the
            // whole chain above rests on nothing.
            string wait = CodeOnly(Body(src, "private bool WaitForText(") ?? "");
            TestKit.Ok(wait.IndexOf("Stencil.Find(") >= 0,
                "WaitForText is a Find in a loop");
            TestKit.Ok(wait.IndexOf("GreyStrip(") >= 0,
                "that re-grabs the screen each time round");

            // Now every click in the sequence.
            int clicks = 0, blind = 0;
            string offenders = "";
            int from = 0;
            while (true)
            {
                int at = seq.IndexOf("PoeMouse.ClickAt(", from);
                if (at < 0) break;
                from = at + 1;
                clicks++;
                int open = seq.IndexOf('(', at);
                int close = seq.IndexOf(')', open);
                if (open < 0 || close < 0) continue;
                string[] args = seq.Substring(open + 1, close - open - 1).Split(',');
                for (int i = 0; i < 2 && i < args.Length; i++)
                {
                    string a = args[i].Trim();
                    if (!trusted.Contains(a))
                    {
                        blind++;
                        offenders += "\n      " + a + "  in  " + seq.Substring(at, Math.Min(60, seq.Length - at));
                    }
                }
            }

            TestKit.Ok(clicks >= 3, "the sequence clicks three times: " + clicks);
            TestKit.Eq(blind, 0, "and every one of them at a point a match produced" + offenders);

            // The row offsets are measured, so they must not be a literal in
            // the sequence - they belong to Stencil, next to the stencils
            // they are measured against.
            TestKit.Ok(seq.IndexOf("Stencil.RowBelowHeader(") >= 0,
                "the row point comes from RowBelowHeader");
            TestKit.Ok(seq.IndexOf("RowDownAt1080") < 0 && seq.IndexOf("RowLeftAt1080") < 0,
                "and the sequence does not do that arithmetic itself");
        }

        // A step that does not find what it expects does not carry on and does
        // not leave the panel open: it closes it, says what was missing, and
        // the interval keeps it from trying again straight away.
        private static void AMissedStepStopsAndSaysSo()
        {
            TestKit.Suite("Invite back: a missed step stops and says so");

            string src = InviteSrc();
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string seq = CodeOnly(Body(src, "private void InviteBackSequence(") ?? "");
            string poll = CodeOnly(Body(src, "private void PollInvites(") ?? "");
            TestKit.Ok(seq.Length > 0 && poll.Length > 0, "both halves are there to read");

            // Every failing step says something. Count the "not found" exits
            // and check each one closes the panel on the way out.
            int gaveUp = 0, closed = 0, told = 0, from = 0;
            while (true)
            {
                int at = seq.IndexOf("GiveUp(", from);
                if (at < 0) break;
                from = at + 1;
                gaveUp++;
            }
            TestKit.Ok(gaveUp >= 3, "the steps that can miss all go out the same door: " + gaveUp);

            string give = CodeOnly(Body(src, "private void GiveUp(") ?? "");
            if (give.IndexOf("ClosePanel(") >= 0) closed++;
            if (give.IndexOf("SayInviteBack(") >= 0) told++;
            TestKit.Eq(closed, 1, "giving up closes the panel");
            TestKit.Eq(told, 1, "and writes what was not found");

            // The waiter is a deadline, not a nap: no fixed wait stands in
            // for an observation.
            string wait = CodeOnly(Body(src, "private bool WaitForText(") ?? "");
            TestKit.Ok(wait.IndexOf("while") >= 0 || wait.IndexOf("for") >= 0,
                "the waiter loops");
            TestKit.Ok(wait.IndexOf("Environment.TickCount") >= 0 || wait.IndexOf("DateTime") >= 0,
                "against a clock, so it gives up rather than hanging the watcher");

            // And the sequence itself never sleeps instead of looking.
            TestKit.Eq(seq.IndexOf("Thread.Sleep("), -1,
                "the sequence waits on what it sees, never on a fixed sleep");

            // The interval is stamped before the work, so a sequence that
            // throws still waits its turn.
            int stamp = poll.IndexOf("lastInviteTry = now");
            int run = poll.IndexOf("InviteBackSequence(");
            TestKit.Ok(stamp >= 0 && run > stamp,
                "the attempt is stamped before the sequence runs, not after");
        }

        private static string OneLine(string s)
        {
            if (s == null) return "";
            return s.Replace("\r", " ").Replace("\n", " ");
        }

        // The lowest child of a page, in the page's own unscrolled coordinates.
        // The scrollbar itself is full page height and is not content.
        private static int LowestChild(Panel page)
        {
            int lowest = 0;
            foreach (Control c in page.Controls)
            {
                if (c is ShadScroll) continue;
                if (c.Bottom > lowest) lowest = c.Bottom;
            }
            return lowest;
        }

        // ---------------------------------------------------------------
        // A scrolling page's content height was a const that nobody bumped
        // when a row was added, so the bar clamped the offset short of the
        // page and the last sections were simply unreachable. The height has
        // to be MEASURED off the children every time they are laid out.
        // ---------------------------------------------------------------
        private static void ScrollingPagesMeasureTheirOwnContent()
        {
            TestKit.Suite("Scrolling sections measure their own content");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "LayoutPages");
                int walked = 0, bars = 0;
                foreach (KeyValuePair<string, Panel> kv in TestKit.ShellPageTable(f))
                {
                    // A page never scrolls as a whole (docs/REDESIGN.md section
                    // 5): a section that cannot fit scrolls inside itself.
                    TestKit.Ok(ScrollOf(kv.Value) == null && !kv.Value.AutoScroll,
                        kv.Key + " does not scroll as a page");
                    foreach (Control c in TestKit.Parts(kv.Value))
                    {
                        walked++;
                        ShadScroll bar = c as ShadScroll;
                        Panel owner = bar == null ? null : bar.Parent as Panel;
                        if (owner == null) continue;
                        bars++;
                        string name = TestKit.WhereIs(f, bar);
                        int lowest = LowestChild(owner);

                        TestKit.Ok(bar.ContentHeight >= lowest && bar.ContentHeight <= lowest + Kit.Gap16,
                            name + " reports the height it really has: " + bar.ContentHeight
                                + " for a lowest child at " + lowest + ", a bottom gutter of at most " + Kit.Gap16);

                        // And that height is enough to bring the lowest child into
                        // view: content - view is how far the bar will ever travel.
                        int reach = owner.Height + ShadScroll.MaxOffset(bar.ContentHeight, owner.Height);
                        TestKit.Ok(reach >= lowest,
                            name + " scrolls all the way to its lowest child, reach " + reach + " of " + lowest);

                        // And with the themed bar only: Invites once turned
                        // AutoScroll back on at the end of its own build, which is
                        // the native white column down the right edge.
                        TestKit.Ok(!owner.AutoScroll, name + " creates no native scrollbar");
                    }
                }
                TestKit.Walked(walked, 60, "the pages, for their scrolling sections");
                if (bars == 0)
                    TestKit.Skip("a section that scrolls", "every page and section fits its 398 px: no bar to measure");
            }
            finally { f.Dispose(); }
        }

        // The themed bar a box scrolls on (Ui.Scroll puts it among the box's
        // own children), or null when the box does not scroll.
        private static ShadScroll ScrollOf(Control box)
        {
            if (box == null) return null;
            foreach (Control c in box.Controls)
            {
                ShadScroll bar = c as ShadScroll;
                if (bar != null) return bar;
            }
            return null;
        }

        // A control in words for a message: its field name when it has one,
        // else its class and caption.
        private static string Who(Form f, Control c)
        {
            if (c == null) return "null";
            foreach (FieldInfo fi in typeof(MainForm).GetFields(BindingFlags.Instance
                | BindingFlags.NonPublic | BindingFlags.Public))
                if (typeof(Control).IsAssignableFrom(fi.FieldType) && ReferenceEquals(fi.GetValue(f), c))
                    return fi.Name;
            return c.GetType().Name + " '" + OneLine(c.Text) + "'";
        }

        private static string Span(Rectangle r)
        {
            return "x " + r.Left + ".." + r.Right + ", y " + r.Top + ".." + r.Bottom;
        }

        // ---------------------------------------------------------------
        // The window is one size now (docs/REDESIGN.md section 5): 560 x 518,
        // the chrome 36, the rail 60, a page 398, the status bar 24 - and it
        // never grows to make room. So every control has to lie inside the
        // box it is drawn in at the one size there is, and no two controls in
        // a box may overlap: a help badge laid over its own heading was a
        // shipped defect (section 13.4), and a panel lying over a control
        // swallows its clicks. The width sweep went with the resizable
        // window; the rule it guarded (FRONTEND.md rule 13) is checked here.
        // ---------------------------------------------------------------
        private static void NothingClipsTheWindow()
        {
            TestKit.Suite("Nothing clips the window");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "LayoutPages");
                TestKit.Eq(f.ClientSize, new Size(Kit.ClientW, Kit.ClientH),
                    "the window is the one fixed size, 560 x 518");

                // The bands: the same on every tab, siblings of the pages.
                RailView rail = (RailView)F(f, "rail");
                StatusBarView status = (StatusBarView)F(f, "statusBar");
                TestKit.Eq(rail.Bounds, new Rectangle(0, Kit.ChromeH, Kit.ClientW, Kit.RailH),
                    "the rail sits under the chrome");
                TestKit.Eq(status.Bounds, new Rectangle(0, Kit.ClientH - Kit.StatusH, Kit.ClientW, Kit.StatusH),
                    "the status bar is the bottom line");
                string[] levers = { "btnStart", "btnStop" };
                Rectangle[] spots = { RailView.StartRect, RailView.StopRect };
                for (int i = 0; i < levers.Length; i++)
                {
                    Control b = (Control)F(f, levers[i]);
                    TestKit.Ok(b.Parent == rail, levers[i] + " is the rail's own button, found in "
                        + (b.Parent == null ? "nothing" : b.Parent.GetType().Name));
                    TestKit.Eq(b.Bounds, spots[i], levers[i] + " sits where the rail paints around it");
                }

                // The pages, every box in them, hidden views included.
                foreach (KeyValuePair<string, Panel> kv in TestKit.ShellPageTable(f))
                {
                    TestKit.Eq(kv.Value.Bounds, new Rectangle(0, Kit.PageTop, Kit.ClientW, Kit.PageH),
                        kv.Key + " fills the page band and no more");
                    int seen = CheckBox(f, kv.Value, Kit.ClientW - Kit.PadX, kv.Key);
                    TestKit.Walked(seen, PartsFloor(kv.Key), kv.Key + ", into its rows");
                }

                // The chrome: the name, the tabs, then the window buttons, in
                // one 36 px row. The strip is found by its field, not by type.
                Control tabs = F(f, "shellTabs") as Control;
                TestKit.Ok(tabs is ShadTabs && tabs.Parent == f,
                    "the tab strip is a ShadTabs and a direct child of the form");
                if (tabs == null) return;
                Rectangle t = TestKit.BoundsIn(tabs, f);
                TestKit.Ok(t.Left >= 0 && t.Top >= 0 && t.Right <= Kit.ClientW && t.Bottom <= Kit.ChromeH,
                    "the tab strip stays in the chrome row, " + Span(t));
                Rectangle l = TestKit.BoundsIn((Control)F(f, "btnLock"), f);
                TestKit.Ok(l.Left >= t.Right + Kit.Gap8,
                    "the collapse button clears the tab strip, " + l.Left + " after " + t.Right);
                int chrome = 0;
                foreach (ShadButton b in ChromeButtons(f))
                {
                    chrome++;
                    Rectangle r = TestKit.BoundsIn(b, f);
                    TestKit.Ok(r.Left >= 0 && r.Top >= 0 && r.Right <= Kit.ClientW && r.Bottom <= Kit.ChromeH
                               && !r.IntersectsWith(t),
                        "chrome button " + Who(f, b) + " stays in the chrome row, clear of the tabs, " + Span(r));
                }
                // Minimise and close are painted cells of ShadTitleBar, not controls: the only chrome
                // button is btnLock, and it must sit exactly in the free cell the title bar leaves for it.
                TestKit.Walked(chrome, 1, "the chrome's collapse button");
                var bar = F(f, "titleBar") as ShadTitleBar;
                if (bar != null)
                {
                    Rectangle cell = bar.CollapseCell;
                    cell.Offset(TestKit.BoundsIn(bar, f).Location);
                    TestKit.Ok(cell.Contains(l), "the collapse button sits in the title bar's free cell, " + Span(l) + " in " + Span(cell));
                }
            }
            finally { f.Dispose(); }
        }

        // Everything in box lies inside it - across from 0 to right, down from
        // 0 to its height unless it scrolls on its own themed bar - and no two
        // of its shown controls overlap. A plain container is a box of its own
        // and is entered, its edge carried over; a composite control (a
        // ShadInput and its TextBox) is not. Hidden controls are held too: a
        // switched-off view (the other Settings sections, Macros behind Pool)
        // is still a view. Returns how many controls it looked at.
        private static int CheckBox(Form f, Control box, int right, string where)
        {
            ShadScroll bar = ScrollOf(box);
            bool scrolls = bar != null && ShadScroll.Needed(bar.ContentHeight, bar.ViewHeight);
            if (scrolls) right = Math.Min(right, bar.Left);
            int bottom = box.ClientSize.Height;
            var outside = new List<string>();
            var shown = new List<Control>();
            int direct = 0, seen = 0;
            foreach (Control c in box.Controls)
            {
                if (c is ShadScroll) continue;
                direct++;
                seen++;
                int edge = TestKit.IsBox(c) ? box.ClientSize.Width : right;
                bool across = c.Left >= 0 && c.Right <= edge;
                bool down = c.Top >= 0 && (scrolls || c.Bottom <= bottom);
                if (!across || !down) outside.Add(Who(f, c) + " at " + Span(c.Bounds));
                if (TestKit.OwnVisible(c)) shown.Add(c);
                if (TestKit.IsBox(c))
                    seen += CheckBox(f, c, Math.Min(c.ClientSize.Width, right - c.Left), where + " > " + Who(f, c));
            }
            TestKit.Check(outside.Count == 0,
                where + ": its " + direct + " controls lie inside x 0.." + right + ", y 0.."
                    + (scrolls ? "its scroll" : bottom.ToString()),
                string.Join("; ", outside.ToArray()));

            var overlaps = new List<string>();
            for (int i = 0; i < shown.Count; i++)
                for (int j = i + 1; j < shown.Count; j++)
                    if (shown[i].Bounds.IntersectsWith(shown[j].Bounds))
                        overlaps.Add(Who(f, shown[i]) + " and " + Who(f, shown[j]));
            TestKit.Check(overlaps.Count == 0,
                where + ": no two of its " + shown.Count + " shown controls overlap",
                string.Join("; ", overlaps.ToArray()));
            return seen;
        }

        // The window buttons: whatever the title bar holds, and the collapse
        // button wherever the shell put it.
        private static List<ShadButton> ChromeButtons(Form f)
        {
            var list = new List<ShadButton>();
            foreach (Control c in TestKit.Descendants(F(f, "titleBar") as Control))
            {
                ShadButton b = c as ShadButton;
                if (b != null && TestKit.OwnVisible(b)) list.Add(b);
            }
            ShadButton lockBtn = F(f, "btnLock") as ShadButton;
            if (lockBtn != null && !list.Contains(lockBtn)) list.Add(lockBtn);
            return list;
        }

        // A click on the chevron. A handler that throws (one that needs a
        // window handle, say) is a red line, not the end of the whole run.
        private static bool Press(ShadButton b, string what)
        {
            try
            {
                Call(b, "OnClick", EventArgs.Empty);
                return true;
            }
            catch (Exception ex)
            {
                Exception why = ex.InnerException ?? ex;
                TestKit.Ok(false, what + " threw " + why.GetType().Name + ": " + why.Message);
                return false;
            }
        }

        private static void StopNow(Form f)
        {
            typeof(MainForm).GetMethod("StopMacro",
                BindingFlags.Instance | BindingFlags.NonPublic,
                null, new Type[] { typeof(string) }, null)
                .Invoke(f, new object[] { "Stopped." });
        }

        // ---------------------------------------------------------------
        // docs/REDESIGN.md section 7: Lock became "collapse to the rail".
        // Toggling the old Lock during a run re-enabled Start, and a click on
        // it then reset the round (section 13.1). Hidden controls cannot be
        // mis-clicked, so collapsing disables nothing: Start and Stop follow
        // `running` alone, collapsed or not.
        // ---------------------------------------------------------------
        private static void CollapseNeverEnablesStart()
        {
            TestKit.Suite("Collapsing to the rail never enables Start");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadButton fold = (ShadButton)F(f, "btnLock");
                ShadButton start = (ShadButton)F(f, "btnStart");
                ShadButton stop = (ShadButton)F(f, "btnStop");
                Control rail = (Control)F(f, "rail");
                Control status = (Control)F(f, "statusBar");
                Control tabs = F(f, "shellTabs") as Control;
                List<Panel> pages = TestKit.ShellPagePanels(f);
                Point corner = f.Location;

                // A round in progress, left exactly as StartMacro leaves it.
                SetF(f, "running", true);
                start.Enabled = false;
                stop.Enabled = true;

                if (!Press(fold, "collapsing")) return;
                TestKit.Ok((bool)F(f, "uiLocked"), "the chevron collapses the window");
                TestKit.Eq(f.ClientSize, new Size(Kit.ClientW, Kit.CollapsedH), "to the chrome and the rail, 560 x 96");
                TestKit.Eq(f.Location, corner, "and its top-left corner does not move");
                int open = 0;
                foreach (Panel p in pages) if (TestKit.OwnVisible(p)) open++;
                TestKit.Eq(open, 0, "no page is left showing");
                TestKit.Ok(!TestKit.OwnVisible(status), "the status bar is hidden");
                TestKit.Ok(tabs == null || !TestKit.OwnVisible(tabs), "the tabs give way to the last typed line");
                TestKit.Ok(TestKit.OwnVisible(rail) && TestKit.OwnVisible(start) && TestKit.OwnVisible(stop),
                    "the rail stays, with Start and Stop on it");
                TestKit.Ok(!start.Enabled, "collapsing during a run does not enable Start");
                TestKit.Ok(stop.Enabled, "and Stop stays pressable");

                if (!Press(fold, "expanding")) return;
                TestKit.Ok(!(bool)F(f, "uiLocked"), "the chevron expands it again");
                TestKit.Eq(f.ClientSize, new Size(Kit.ClientW, Kit.ClientH), "back to 560 x 518");
                TestKit.Eq(f.Location, corner, "from the same corner");
                open = 0;
                foreach (Panel p in pages) if (TestKit.OwnVisible(p)) open++;
                TestKit.Eq(open, 1, "exactly one page is back");
                TestKit.Ok(TestKit.OwnVisible(status), "and so is the status bar");
                TestKit.Ok(!start.Enabled,
                    "expanding during a run does not enable Start either - its click would reset the round");
                TestKit.Ok(stop.Enabled, "and Stop is still pressable");

                // Stopped, the other way round: a collapse there and back
                // leaves Start pressable and does not wake Stop.
                StopNow(f);
                TestKit.Ok(start.Enabled && !stop.Enabled, "Stop enables Start and puts Stop to sleep");
                if (!Press(fold, "collapsing while stopped") || !Press(fold, "expanding while stopped")) return;
                TestKit.Ok(start.Enabled, "a collapse there and back leaves Start pressable");
                TestKit.Ok(!stop.Enabled, "and does not wake Stop");
            }
            finally { f.Dispose(); }
        }

        // The global hotkeys keep working while the window is collapsed
        // (docs/REDESIGN.md section 7). The form is never shown here, so the
        // honest pin is the shape of the source: the WM_HOTKEY branch reads
        // neither the collapse nor whether a control is shown or enabled.
        private static void HotkeysIgnoreTheCollapse()
        {
            TestKit.Suite("The hotkeys ignore the collapse");

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }
            string proc = Body(src, "protected override void WndProc(");
            TestKit.Ok(proc != null, "WndProc is in the source");
            if (proc == null) return;
            int at = proc.IndexOf("if (m.Msg == WM_HOTKEY)");
            TestKit.Ok(at >= 0, "and it handles WM_HOTKEY");
            if (at < 0) return;
            string branch = CodeOnly(proc.Substring(at));
            TestKit.Ok(branch.IndexOf("uiLocked") < 0, "the hotkey branch never reads the collapse");
            TestKit.Ok(branch.IndexOf(".Visible") < 0 && branch.IndexOf(".Enabled") < 0,
                "nor whether a control is shown or enabled");
            TestKit.Ok(branch.IndexOf("StartMacro()") >= 0 && branch.IndexOf("StopAll()") >= 0,
                "and F8 still starts a run, F9 still stops everything");
        }

        // ---------------------------------------------------------------
        // A key the owner CLEARED is not a fault. RegisterHotKey is never
        // called for Keys.None, so nothing can be holding it and nothing
        // refused it: the rail's fault lever must stay dark and the status bar
        // must say it is not set. The check used to read
        // "ks != Keys.None && RegisterHotKey(...)", which short-circuits to
        // false, so an emptied key came back as refused and the window told him
        // another program had taken the key he had just cleared (E2E settings
        // S7, hotkey-none-is-a-fault).
        //
        // Safe wherever this suite is run, the owner's own desktop included:
        // with both keys cleared RebindHotkeys registers NOTHING, so no key of
        // his is taken from him here.
        // ---------------------------------------------------------------
        private static void AClearedHotkeyIsNotAFault()
        {
            TestKit.Suite("A hotkey the owner cleared is not a fault");

            // The sentence on its own: every answer a rebind can give.
            TestKit.Eq(MainForm.HotkeyLine(Keys.None, true, Keys.None, true, ""),
                "горячие клавиши не назначены",
                "both cleared: not set, and not a word about another program");
            TestKit.Eq(MainForm.HotkeyLine(Keys.F8, true, Keys.F9, true, ""),
                "горячие клавиши F8 / F9 работают", "both registered: they work");
            TestKit.Eq(MainForm.HotkeyLine(Keys.None, true, Keys.F9, true, ""),
                "горячие клавиши F9 работают",
                "a cleared key is not named among the ones that work");
            TestKit.Eq(MainForm.HotkeyLine(Keys.F8, false, Keys.None, true, ""),
                "F8 занята другой программой — выбери другую клавишу: Settings -> Typing and window",
                "one taken, one cleared: only the taken one is named, and in the singular");
            TestKit.Eq(MainForm.HotkeyLine(Keys.F8, false, Keys.F9, false, "  · макросов 2"),
                "F8 / F9 заняты другой программой — выбери другие клавиши: Settings -> Typing and window"
                + "  · макросов 2",
                "both taken: both named, and what the macros did is still on the end");

            // And on the window itself, through the real RebindHotkeys. The
            // handle is made AFTER both keys are cleared, so the rebind
            // OnHandleCreated does registers nothing either.
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ((HotkeyBox)F(f, "hkStart")).Key = Keys.None;
                ((HotkeyBox)F(f, "hkStop")).Key = Keys.None;
                foreach (object m in (Array)F(f, "macros")) SetF(m, "Key", 0);
                TestKit.Ok(!f.IsHandleCreated, "no handle yet, so nothing has been registered");
                TestKit.Ok(f.Handle != IntPtr.Zero, "the window has a handle now");   // -> RebindHotkeys
                Call(f, "RebindHotkeys");

                TestKit.Ok((bool)F(f, "hotkeyStartOk") && (bool)F(f, "hotkeyStopOk"),
                    "neither cleared key is stored as refused");
                TestKit.Eq(((StatusBarView)F(f, "statusBar")).Shown, "горячие клавиши не назначены",
                    "and the status bar says they are not set");

                Call(f, "RailChanged");
                RailModel m2 = ((RailView)F(f, "rail")).Model;
                TestKit.Ok(m2.Run != RailRun.Fault, "the rail's lever is not lit as broken, it says " + m2.Run);
                TestKit.Ok(string.IsNullOrEmpty(m2.FaultText),
                    "and it has no fault sentence to paint: \"" + m2.FaultText + "\"");
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------
        // F8 in manual mode is the Start lever's twin, and the lever has
        // refused a click while the sender runs since the redesign (Shell.cs
        // BuildRunButtons: "if (running) return;"). F8 did not: ManualCycle
        // wrote stepIndex = 0 and LaunchWorker then returned at "the worker is
        // alive" without undoing it, so the lap in flight carried on from step
        // 0 and the advert went into the SAME trade channel twice (E2E sender
        // S2b, manual-f8-rewinds-the-lap).
        //
        // The refusal is what is checked here; no sender is started, as
        // nowhere in this suite is. That one press really does send one lap is
        // the E2E's job - it has a window with a sink to type into.
        // ---------------------------------------------------------------
        private static void AManualLapIsNotRewound()
        {
            TestKit.Suite("A manual lap is not rewound by a second press");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                // Belt and braces, as the inbox suite does it: even if a line
                // escaped, it would wait for a window that does not exist.
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = true;
                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));
                ((ShadCheck)F(f, "chkManual")).Checked = true;

                // In the middle of a lap: the channel is joined, the advert is
                // the step still being typed, and the sender is running.
                SetF(f, "stepIndex", 1);
                SetF(f, "running", true);
                Call(f, "ManualCycle");
                TestKit.Eq(F(f, "stepIndex"), 1, "a press during a lap leaves the lap where it stands");
                TestKit.Eq(sent.Count, 0, "and types nothing of its own");

                // The other half of the same state: the stop has been posted
                // (running is false already) but the sender's thread has not
                // left yet, so LaunchWorker would refuse - and the rewind would
                // be all that the press did.
                SetF(f, "running", false);
                Thread alive = new Thread(delegate() { Thread.Sleep(1500); });
                alive.IsBackground = true;
                alive.Start();
                SetF(f, "worker", alive);
                try
                {
                    Call(f, "ManualCycle");
                    TestKit.Eq(F(f, "stepIndex"), 1, "a press behind a sender that has not left yet is refused too");
                    TestKit.Eq(F(f, "running"), false, "and starts nothing");
                    TestKit.Eq(sent.Count, 0, "and still types nothing");
                }
                finally { SetF(f, "worker", null); }

                // Which end of ManualCycle the guard is at, pinned in the text:
                // the bug was that the rewind was written FIRST and refused
                // afterwards, by a LaunchWorker that could not undo it.
                string body = CodeOnly(Body(Src("Program.cs"), "private void ManualCycle(") ?? "");
                int asks = body.IndexOf("running");
                int rewind = body.IndexOf("stepIndex = 0");
                TestKit.Ok(asks >= 0 && rewind > asks,
                    "ManualCycle asks whether something is already running BEFORE it rewinds the lap");
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------
        // The colour law (docs/REDESIGN.md section 4.2): Live means "happening
        // right now", so a stopped window holds no Live at all, and Await is
        // painted only by the rail, never by a control. This is the control
        // half of "zero Live pixels when stopped": the lit lever is
        // ShadVariant.Primary from now on, so a button made with a bare
        // `new ShadButton()` - whose variant still defaults to Primary - would
        // glow on a stopped window.
        // ---------------------------------------------------------------
        private static void NothingIsLitWhileStopped()
        {
            TestKit.Suite("Nothing is lit while stopped");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                RailView rail = (RailView)F(f, "rail");
                Call(f, "RefreshDecisionPane");
                TestKit.Ok(!rail.Model.IsLive, "a window that never ran is not live, got " + rail.Model.Run);
                CheckDark(f, "before any run");

                StopNow(f);
                TestKit.Ok(!rail.Model.IsLive, "after Stop the rail is dark, got " + rail.Model.Run);
                CheckDark(f, "after Stop");
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------
        // The rail's state word (docs/REDESIGN.md section 6; ReadRail in
        // src\Shell.cs). The only check on it was "not live while stopped"
        // above, so a word that went missing or a branch that was never
        // reached again stayed green. Each state is set on its own here, the
        // rail re-read, and the state and its word are checked together.
        // ---------------------------------------------------------------
        private static void TheRailSaysWhatTheSenderIsDoing()
        {
            TestKit.Suite("The rail says what the sender is doing");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                RailView rail = (RailView)F(f, "rail");
                ShadCheck manual = (ShadCheck)F(f, "chkManual");

                // The ground every state starts from and goes back to: stopped,
                // Manual off, both keys registered, no engine and so no party.
                SetF(f, "running", false);
                manual.Checked = false;
                SetF(f, "hotkeyStartOk", true);
                SetF(f, "hotkeyStopOk", true);
                SetF(f, "engine", null);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Idle, "Ожидание", "stopped, nothing else going on");

                SetF(f, "running", true);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Running, "Работает", "a running sender");
                SetF(f, "running", false);

                manual.Checked = true;
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Manual, "По кнопке", "Manual mode, stopped");
                manual.Checked = false;

                // Five of five on the screen, as in PartyCounterReachesTheRail.
                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 5;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow);
                e.SeeParty(5, DateTime.UtcNow);
                SetF(f, "engine", e);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.PartyFull, "Пати полная", "a full party, stopped");
                SetF(f, "engine", null);

                // A Start key another program holds. The fault names the key that
                // was refused - and only that one: the Stop key registered, so it
                // is not in the sentence (MainForm.HotkeyTaken, which RebindHotkeys'
                // own status line is built from too).
                Keys ks = ((HotkeyBox)F(f, "hkStart")).Key;
                string fault = HotkeyBox.KeyName(ks) + " занята другой программой";
                SetF(f, "hotkeyStartOk", false);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Fault, fault, "a Start key that could not be registered");
                SetF(f, "hotkeyStartOk", true);

                // "Ждёт окно игры" and "the last send failed" are the sender's own
                // two words, and until the typing went through ChatSender nothing
                // published either: a run blocked at the focus gate read as
                // Running, and a line that threw read as nothing at all. Both are
                // set here by a real pass, on this thread, with no sender thread
                // started and nothing typed into any window.
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = true;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";
                ChatSender snd = (ChatSender)F(f, "sender");
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                snd.RunOnePass();
                TestKit.Ok(snd.Now().WaitingForGame,
                    "a pass that met no game in front says so in the writer's snapshot");
                SetF(f, "running", true);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.WaitingForGame, "Ждёт окно игры", "a run that cannot see the game");

                // The other fault: the line itself threw. The sink is what throws,
                // so nothing reaches a keyboard either way.
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                SetF(f, "sendSink", new Action<string>(delegate { throw new InvalidOperationException("e2e"); }));
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                snd.RunOnePass();
                TestKit.Ok(!string.IsNullOrEmpty(snd.Now().LastFailed),
                    "a send that threw is remembered as the last failure");
                SetF(f, "running", false);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Fault, "Строка не ушла", "a line the game never took");

                // And it answers itself: a failure older than the last line that
                // really went out is not a fault any more. Without this the rail
                // would carry that word for the rest of the session.
                SetF(f, "sendSink", new Action<string>(delegate { }));
                snd.FakeAlive(SenderJob.Cycle);
                snd.StartCycle(new SenderCursor(0, 1, 1));
                snd.RunOnePass();
                WriterView w = snd.Now();
                // Both stamps come from one clock (ISenderHost.Now -> DateTime.UtcNow) and two
                // passes can fall inside a single tick, so a tie is expected and is NOT a fault:
                // the product's own test (Shell.cs, LastFailedAt > LastTypedAt) reads equal
                // stamps as "no fault", which is the harmless side. Assert what the rail needs.
                TestKit.Ok(w.LastTypedAt >= w.LastFailedAt,
                    "the line that went out is not older than the failure");
                snd.StopJob();
                SetF(f, "running", false);
                Call(f, "RailChanged");
                RailSays(rail, RailRun.Idle, "Ожидание", "a failure older than the last line out");
                SetF(f, "sendSink", null);
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------
        // The one sender, and the one box that changes what it may do with the
        // spam stopped (handover design v5, sections 5.2-5.4 and Q2).
        //
        // Two claims, each with the reading that tells it from its opposite:
        //
        //   1. a Stop stops the QUEUE. With the box clear and no run desired, an
        //      /invite the engine decided on is not something the sender may
        //      type at all: it counts as queued, it is not counted as servable,
        //      and the pass ENDS the sender instead of typing it. Ticking the box
        //      makes the same line servable - that difference, and not a timing,
        //      is what the box does.
        //
        //   2. nothing is typed into a window that is not the game, in any state.
        //      The loose test - the owner's "only while the game is in front" box
        //      - says yes here, because he turned it OFF; the strict one says no,
        //      because the window in front is not the game's. A line with no run
        //      behind it is refused on the strict test, and the control is that
        //      the loose test would have let it through.
        // ---------------------------------------------------------------
        private static void TheSenderIsTheOneWriter()
        {
            TestKit.Suite("One sender, and the box for a stopped spam");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                // Belt and braces, as the inbox suite does it: even if a line
                // escaped, it would wait for a window that does not exist.
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";
                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));

                ChatSender snd = (ChatSender)F(f, "sender");
                ShadCheck box = (ShadCheck)F(f, "chkTypeStopped");

                // ---- the box, where he finds it and what it says ----------
                TestKit.Ok(box != null, "the box exists");
                if (box == null) return;
                TestKit.Ok(!box.Checked, "and it is clear when he opens the window: a Stop means stop");
                TestKit.Ok(TestKit.IsDescendant(box, TestKit.SettingsSection(f, "Party and screen")),
                    "it is in Settings, in the Party and screen section, found in " + TestKit.WhereIs(f, box));
                HelpBadge memo = TestKit.BadgeBeside(box);
                TestKit.Ok(memo != null, "the box carries a help badge");
                TestKit.Ok(memo != null && memo.Help.IndexOf("\u0441\u0442\u043e\u043f") >= 0,
                    "which says what the default does");

                // ---- claim 1: a Stop stops the queue ----------------------
                // A sender that is alive with nothing desired - what a Stop
                // leaves behind - and no thread of its own.
                snd.FakeAlive(SenderJob.None);
                Call(f, "PostChatLine", "/invite Buyer_One");
                TestKit.Eq(Call(f, "InboxCount"), 1, "the engine's line is queued after the stop");
                TestKit.Eq(snd.Now().Queued, 0,
                    "with the box clear it is not a line the sender may type");
                TestKit.Eq(snd.RunOnePass(), SenderPass.Exited,
                    "so the pass ends the sender instead of typing it");
                TestKit.Eq(sent.Count, 0, "and nothing was typed after the press");

                snd.FakeAlive(SenderJob.None);
                Call(box, "OnClick", EventArgs.Empty);           // what ticking it does
                TestKit.Eq(box.Checked, true, "the box ticks");
                TestKit.Eq(F(f, "typeWhenStopped"), true, "ticking the box reaches the setting");
                TestKit.Eq(snd.Now().Queued, 1,
                    "and the very same line becomes one the sender may type");

                // ---- claim 2: never into a window that is not the game -----
                object c = Call(f, "Snapshot");
                TestKit.Eq(Call(f, "GameFocused", c), true,
                    "the loose test says yes: his \"only while the game is in front\" box is off");
                TestKit.Eq(Call(f, "StrictlyTheGame", c), false,
                    "the strict one says no: the window in front is not the game's");
                TestKit.Eq(snd.RunOnePass(), SenderPass.NotNow,
                    "so the line waits instead of being typed");
                TestKit.Eq(snd.LastNotNow, NotNow.NoGame, "refused by the window test and nothing else");
                TestKit.Eq(sent.Count, 0, "and still nothing was typed");
                WriterView w = snd.Now();
                TestKit.Ok(w.WaitingForGame, "the writer says it is waiting for the game window");
                TestKit.Ok(w.WaitingWhy != null && w.WaitingWhy.IndexOf("window") >= 0,
                    "and why, got '" + (w.WaitingWhy ?? "nothing") + "'");

                Call(box, "OnClick", EventArgs.Empty);
                TestKit.Eq(F(f, "typeWhenStopped"), false, "unticking it reaches the setting too");
                TestKit.Eq(snd.Now().Queued, 0, "and puts the line back out of reach");

                // ---- what the writer publishes once a line really goes -----
                Call(f, "OneStep", c);
                TestKit.Eq(sent.Count, 1, "a step of his own run is typed");
                WriterView after = snd.Now();
                TestKit.Eq(after.LastTyped, "/trade 1 ru", "and the writer names the line it typed");
                TestKit.Ok(after.LastTypedAt > DateTime.MinValue, "with the moment it left");
                TestKit.Ok(!after.WaitingForGame, "and it is no longer waiting for a window");

                // ---- and the box round-trips like every other setting ------
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.TypeWhenStopped, false, "a clear box is saved clear");
                SetF(f, "typeWhenStopped", true);
                snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.TypeWhenStopped, true, "CaptureSettings keeps TypeWhenStopped");
                Call(f, "BuildUi", Reserialize(snap));
                TestKit.Eq(F(f, "typeWhenStopped"), true, "and a save/load round trip puts it back");
                TestKit.Eq(((ShadCheck)F(f, "chkTypeStopped")).Checked, true, "with the box ticked again");
            }
            finally { f.Dispose(); }
        }

        // One check per state: the state and its word together. In Fault the
        // rail paints FaultText instead of the word, so that must say it too.
        private static void RailSays(RailView rail, RailRun run, string word, string when)
        {
            RailModel m = rail.Model;
            bool ok = m.Run == run && m.Word == word && (run != RailRun.Fault || m.FaultText == word);
            TestKit.Check(ok, when + ": the rail says " + run + " '" + word + "'",
                ok ? "" : "got " + m.Run + " '" + m.Word + "', fault text '" + m.FaultText + "'");
        }

        // The RU / EN versions of a macro are chips: the active one is Secondary,
        // like every active chip. Primary is the lit lever, and
        // RefreshVariantButtons runs on its own (SelectVariant, a typed step)
        // before the row is repainted, so it must not light the version up even
        // for that moment (docs/REDESIGN.md 4.2).
        private static void TheActiveVersionIsNotLit()
        {
            TestKit.Suite("The active macro version is not lit");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "RefreshVariantButtons");
                ShadButton[] versions = (ShadButton[])F(f, "variantButtons");
                TestKit.Ok(versions != null && versions.Length >= 2,
                    "the versions exist, got " + (versions == null ? "none" : versions.Length.ToString()));
                if (versions == null) return;
                int active = 0;
                foreach (ShadButton b in versions)
                {
                    TestKit.Ok(b.Variant != ShadVariant.Primary,
                        "'" + b.Text + "' is not the lit lever, got " + b.Variant);
                    if (b.Variant == ShadVariant.Secondary) active++;
                }
                TestKit.Eq(active, 1, "exactly one version is the active chip");
            }
            finally { f.Dispose(); }
        }

        // Every control of the window he sees: the pages, the rail, the status
        // bar and the chrome. Parked legacy pages are not part of it.
        private static List<Control> LiveWindow(Form f)
        {
            var all = new List<Control>();
            foreach (Panel p in TestKit.ShellPagePanels(f))
            {
                all.Add(p);
                all.AddRange(TestKit.Parts(p));
            }
            string[] bands = { "rail", "statusBar", "titleBar", "shellTabs", "btnLock" };
            foreach (string name in bands)
            {
                Control c = F(f, name) as Control;
                if (c == null || all.Contains(c)) continue;
                all.Add(c);
                foreach (Control d in TestKit.Descendants(c)) if (!all.Contains(d)) all.Add(d);
            }
            return all;
        }

        private static void CheckDark(Form f, string when)
        {
            int live = Theme.P.Live.ToArgb(), wait = Theme.P.Await.ToArgb();
            var lit = new List<string>();
            List<Control> all = LiveWindow(f);
            foreach (Control c in all)
            {
                ShadButton b = c as ShadButton;
                if (b != null && b.Variant == ShadVariant.Primary) lit.Add(Who(f, c) + " is the lit lever");
                Color caption = b != null ? b.TextColor : Color.Empty;   // a copy: TextColor is a field of a Control
                if (caption.ToArgb() == live) lit.Add(Who(f, c) + " has a Live caption");
                if (c.ForeColor.ToArgb() == live || c.BackColor.ToArgb() == live)
                    lit.Add(Who(f, c) + " is painted Live");
                if (c.ForeColor.ToArgb() == wait || c.BackColor.ToArgb() == wait)
                    lit.Add(Who(f, c) + " is painted Await, which only the rail paints");
            }
            TestKit.Check(lit.Count == 0, when + ": nothing in the window is lit",
                string.Join("; ", lit.ToArray()));
            TestKit.Walked(all.Count, 60, when + ": the window he sees");
        }
        // {party} types the party panel's own count, "3/5", while the screen
        // is still the party's witness, and nothing at all when it is not -
        // an empty placeholder must leave no literal and no stray space.
        // Never the arrivals counter: it only grows, so it would advertise
        // people who have since walked out.
        private static void PartyPlaceholderTypesTheScreenCount()
        {
            TestKit.Suite("{party}: the screen's count, or nothing");

            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                // Belt and braces, exactly as the inbox suite does it: even if
                // the sendSink seam failed, the sender waits for a window that
                // does not exist, so nothing is ever typed into the game.
                ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
                ((ShadCheck)F(f, "chkFocus")).Checked = false;
                ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} {party}|0";

                var sent = new List<string>();
                SetF(f, "sendSink", new Action<string>(sent.Add));

                Vocabulary v = Vocabulary.Default();
                InviteConfig cfg = new InviteConfig();
                cfg.Slots = 5;
                cfg.Voc = v;
                InviteEngine e = new InviteEngine(cfg,
                    delegate(string[] h, string t) { return Classifier.ByWords(v, h, t); });
                e.NewRound(DateTime.UtcNow);
                SetF(f, "engine", e);

                // A fresh reading of three on screen out of five slots.
                e.SeeParty(3, DateTime.UtcNow);

                object c = Call(f, "Snapshot");
                TestKit.Ok(c != null, "Snapshot built a run config");

                Call(f, "OneStep", c);
                TestKit.Eq(sent.Count, 1, "the step went out");
                TestKit.Eq(sent[0], "/trade 1 3/5",
                    "the line he types carries the screen's count");

                // The advert too: {party} is expanded after {msg}, so a
                // placeholder inside the message is not left as a literal.
                MessagePreset[] presets = (MessagePreset[])F(f, "presets");
                presets[(int)F(f, "activePreset")].Text = "WTS carry {party}";
                object withAdvert = Call(f, "Snapshot");
                TestKit.Eq(Call(f, "Expand", "{msg}", withAdvert), "WTS carry 3/5",
                    "a {party} inside the advert is expanded as well");

                // A reading older than the trust window: the screen has gone
                // quiet, so the placeholder says nothing - and leaves nothing.
                e.SeeParty(3, DateTime.UtcNow.AddSeconds(-20));
                TestKit.Eq(Call(f, "Expand", "/trade {party} ru", c), "/trade ru",
                    "a stale reading types no number, no literal and no double space");

                // Arrivals alone are not a party count.
                e.NewRound(DateTime.UtcNow);
                e.Arrived = 4;
                TestKit.Eq(Call(f, "Expand", "{party}", c), "",
                    "the arrivals counter never speaks for {party}");

                // And with no engine at all nothing is typed either.
                SetF(f, "engine", null);
                TestKit.Eq(Call(f, "Expand", "{party}", c), "",
                    "no engine, no number");
            }
            finally
            {
                if (f != null) f.Dispose();
            }
        }

        // The price lives in one place or it drifts. Written after the owner
        // said on 2026-12-22 that he charges 4, while the program's field
        // still said 3 and the haggle check believed it.
        public static void PriceIsOneNumber()
        {
            TestKit.Suite("Price: the advert and the field cannot drift apart");

            TestKit.Eq(MainForm.PriceText(4.0), "4", "a whole price prints whole");
            TestKit.Eq(MainForm.PriceText(3.5), "3.5", "and a half price keeps its half");

            TestKit.Eq(MainForm.AdvertPrice("$WTS Sekhemas 4 floor / 8 points / 4div"), 4.0,
                "the advert's price is read the way a buyer's is");
            TestKit.Eq(MainForm.AdvertPrice("\u0438\u0441\u043f\u044b\u0442\u0430\u043d\u0438\u044f 4 \u044d\u0442\u0430\u0436 / 6 \u0434\u0438\u0432\u0430"), 6.0,
                "a floor number is not a price: only a number with a div unit counts");
            TestKit.Eq(MainForm.AdvertPrice("\u0438\u0441\u043f\u044b\u0442\u0430\u043d\u0438\u044f 4 \u044d\u0442\u0430\u0436, 8 \u043e\u0447\u043a\u043e\u0432"), -1.0,
                "an advert with no price at all says so");

            TestKit.Eq(MainForm.PriceWarning("Sekhemas 4div", 4.0), "",
                "agreeing numbers say nothing");
            TestKit.Ok(MainForm.PriceWarning("Sekhemas 3div", 4.0).Length > 0,
                "disagreeing numbers are reported - this is the silent bug he hit");
            TestKit.Eq(MainForm.PriceWarning("Sekhemas {price}div", 4.0), "",
                "and a placeholder cannot disagree with itself");
            TestKit.Eq(MainForm.PriceWarning("Sekhemas 4 floor", 4.0), "",
                "no price in the advert, nothing to compare");
        }

        // ===============================================================
        // The automatic party handover (handover design v5, sections 7, 9 and 11: W6 and W7). The flow
        // itself is driven end to end in tests\E2EHandoverScenarios.cs, through the real window; what is
        // here is what a scenario cannot see - the zero values, the predicate every cancel path hangs on,
        // and the readiness list the owner reads.
        // ===============================================================

        // An old profile has none of these fields, and the serializer does not run field initialisers - so
        // what an old file reads as IS the off state. Said out loud here, because the whole feature clicks
        // and leaves parties: a zero value that read as "on" would hand somebody's party away unasked.
        private static void AnOldProfileHandsNothingOver()
        {
            TestKit.Suite("The handover: an old profile hands nothing over");

            string old = "{\"ActivePreset\":0,\"DarkTheme\":true,\"MaxTrade\":10,"
                + "\"Message\":\"old profile\",\"Steps\":\"{cmd} {t}|1000\"}";
            Settings loaded;
            using (var ms = new MemoryStream(new System.Text.UTF8Encoding(false).GetBytes(old)))
                loaded = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms);

            TestKit.Eq(loaded.AutoHandover, false, "the automatic handover is off before he asks for it");
            TestKit.Eq(loaded.PromoteOn, false, "and so is the master switch it needs");
            TestKit.Eq(loaded.RunnerChar, null, "no runner character was ever written");
            TestKit.Eq(loaded.HandoverSay, null, "nor a party line");
            TestKit.Eq(loaded.AutoNextRound, false, "no next round");
            TestKit.Eq(loaded.NextRoundMinutes, 0, "and no minutes for one");

            loaded.NormaliseInvite();

            TestKit.Eq(loaded.AutoHandover, false, "normalising does not switch it on");
            TestKit.Eq(loaded.RunnerChar, "", "the character normalises to empty");
            TestKit.Eq(loaded.HandoverSay, MainForm.HandoverSayDefault,
                "and the missing line becomes the built-in one, so the box shows what would be typed (K#12)");
            TestKit.Eq(loaded.AutoNextRound, false, "the next round stays off");

            // "" is his OWN answer - say nothing - and must survive untouched. Only null is "never written".
            Settings quiet = new Settings();
            quiet.HandoverSay = "";
            quiet.NormaliseInvite();
            TestKit.Eq(quiet.HandoverSay, "", "an empty line he typed himself means 'say nothing' and is kept");

            // A fresh install is in the same place, and the settings core refuses it for a named reason.
            Settings fresh = new Settings();
            fresh.NormaliseInvite();
            TestKit.Eq(fresh.AutoHandover, false, "a fresh install is off too");
            HandoverSettings none = new HandoverSettings();
            TestKit.Ok(HandoverSettings.Ready(none).Length > 0,
                "and with nothing filled in the handover is not ready: " + HandoverSettings.Ready(none));
        }

        // The bug this is here for, in one sentence: Ended(Done) clears the committed flag BEFORE the
        // next-round countdown starts, so every cancel path keyed on "committed" is dead while it ticks -
        // handover done, four minutes counting, the owner presses F8, and four minutes later a round opens
        // with the sender relaunched and adverts typing. So the rule is: the cancel sites read the RUN.
        private static void EveryCancelIsKeyedOnTheRunItself()
        {
            TestKit.Suite("The handover: every cancel is keyed on the run, not on the commit");

            string src = TestKit.FormSource();
            if (src == null)
            {
                TestKit.Skip("the cancel predicate", "no source tree beside the tests");
                return;
            }
            string code = CodeOnly(src);

            // The scanner can see real code and not prose: without this a broken sweep passes by seeing
            // nothing at all.
            TestKit.Ok(code.IndexOf("private void CancelHandover(string why)") >= 0,
                "the scanner still sees real code");

            // There is ONE cancel and no withdraw flag to get wrong. It was an overload with
            // `withdraw: false` as the default, and every caller but the window closing took it - so a Stop
            // over a queued /invite withdrew nothing and the sender typed it after the press.
            TestKit.Eq(code.IndexOf("CancelHandover(string why, bool withdraw)"), -1,
                "no second overload: whether the lines come back is the rule's to decide, not a caller's");
            TestKit.Eq(LinesUsing(code, "CancelHandover(why, false)").Count, 0,
                "and nothing asks for a cancel that withdraws nothing");
            string cancel = CodeOnly(Body(src, "private void CancelHandover(string why)") ?? "");
            TestKit.Ok(cancel.IndexOf("HandoverWithdraws(") >= 0,
                "the one cancel asks the M5 rule whether to take the queued lines back");
            TestKit.Ok(cancel.IndexOf("sender.Withdraw(r.Token") >= 0,
                "and withdraws BY TOKEN, because the run is let go in the same method");

            // What the two predicates ARE. HandoverRunning must not read the committed flag, or it is the
            // committed flag under another name.
            string running = CodeOnly(Body(src, "internal bool HandoverRunning(") ?? "");
            TestKit.Ok(running.IndexOf("handoverRun") >= 0 && running.IndexOf("Finished") >= 0,
                "HandoverRunning asks the run itself: a run exists and has not finished");
            TestKit.Eq(LinesUsing(running, "handoverCommitted").Count, 0,
                "and never the committed flag, which Ended clears before the countdown starts");
            string active = CodeOnly(Body(src, "internal bool HandoverActive(") ?? "");
            TestKit.Ok(active.IndexOf("handoverCommitted") >= 0,
                "HandoverActive is the committed window and says so");

            // Every call of CancelHandover is guarded by HandoverRunning() on its own line. CodeOnly blanks
            // string literals, so "CancelHandover(" is all that is left of a call and the sweep reads it as
            // that.
            List<string> calls = LinesUsing(code, "CancelHandover");
            int guardless = 0;
            string bad = "", every = "";
            for (int i = 0; i < calls.Count; i++)
            {
                string line = calls[i].Trim();
                every += "\n      " + line;
                if (line.IndexOf("private void CancelHandover(") >= 0) continue;   // the declaration
                if (line.IndexOf("HandoverRunning()") >= 0) continue;
                guardless++;
                bad += "\n      " + line;
            }
            TestKit.Eq(guardless, 0, "every cancel site asks HandoverRunning() first" + bad);

            // EXACTLY twelve: one declaration and eleven call sites - ten owner actions (the box, Stop, the
            // owner's Start, the owner's stop of a watch, a manual lap, a MACRO press, the panic's UI part,
            // F8, a profile load, the window closing) and the UI half of an untick the handover THREAD saw
            // first (PostHandoverBoxCleared: the thread cancels the run on its own thread so nothing more is
            // typed, and posts the window's half - the withdraw, the rail, the strip - here, where every
            // other cancel of it runs). A floor of ">= 8" left two whole paths inside the slack - proven by
            // deleting the box's cancel and the profile load's and running the suite: 8931 / 3, every failure
            // unrelated, and this sweep still PASS at "owner actions: 8". A deleted site now has to be
            // re-argued here, and the two that the floor was hiding are driven end to end in
            // E2EHandoverScenarios (H8, H9).
            TestKit.Eq(calls.Count, 12,
                "exactly one declaration and eleven cancel sites reach the cancel: " + calls.Count + every);

            // The two sites the old floor was hiding, by the reason each names. Read off the RAW source:
            // CodeOnly blanks string literals, so in `code` the reason is gone and only the count above can
            // speak for them. Both are also driven end to end, in E2EHandoverScenarios H8 and H9.
            TestKit.Ok(src.IndexOf("CancelHandover(\"the box was cleared\")") >= 0,
                "unticking the box mid-run still cancels the run it is about");
            TestKit.Ok(src.IndexOf("CancelHandover(\"profile load\")") >= 0,
                "and loading a profile still cancels the run that was armed from the old one");

            // The panic key is one of them. It used to reach the run only through StopMacro's last line,
            // which cancels a WATCHING run alone - so a panic over a committed run or over the countdown
            // cancelled nothing and waited for the controller to notice the key by itself (7.4 lists the
            // panic among the cancel paths).
            string shown = CodeOnly(Body(src, "private void ShowStop(string reason, int seq, int origin)") ?? "");
            TestKit.Ok(shown.IndexOf("StopOrigin.Panic") >= 0, "ShowStop knows a panic when it sees one");
            int panicCancel = shown.IndexOf("CancelHandover(");
            int visibleStop = shown.IndexOf("StopMacro(");
            TestKit.Ok(panicCancel >= 0,
                "and the panic's UI part cancels the run itself, whatever step it had reached");
            TestKit.Ok(visibleStop > panicCancel,
                "before the visible stop, so the run's lines are withdrawn before the queue is touched");

            // M5, read back as the rule itself. Before the click every cancel takes the queued lines; after
            // it only the panic key and the window closing do.
            TestKit.Eq(MainForm.HandoverWithdraws(HandoverPhase.BeforeClick, HandoverWhy.StoppedByOwner), true,
                "before the click a Stop withdraws what the run had queued");
            TestKit.Eq(MainForm.HandoverWithdraws(HandoverPhase.BeforeClick, HandoverWhy.Panic), true,
                "and so does the panic key");
            TestKit.Eq(MainForm.HandoverWithdraws(HandoverPhase.AfterClick, HandoverWhy.StoppedByOwner), false,
                "after the click a Stop leaves the % line and the /leave alone: withdrawing them would "
                + "leave him a plain member of the runner's party");
            TestKit.Eq(MainForm.HandoverWithdraws(HandoverPhase.AfterClick, HandoverWhy.Panic), true,
                "the panic is one of the two that withdraw even then");
            TestKit.Eq(MainForm.HandoverWithdraws(HandoverPhase.AfterClick, HandoverWhy.Closing), true,
                "and the window closing is the other - nothing is left to type them");

            // The one site that is an if/else chain rather than a plain handler. Both halves are pinned:
            // keyed on HandoverActive() it is dead in the countdown (B-2), and without the watching test
            // F8 over a merely watching run would cancel the watch instead of stopping the spam. Read off
            // the RAW source, because the arm names its reason in a string.
            string hot = Body(src, "protected override void WndProc(") ?? "";
            int arm = hot.IndexOf("else if (HandoverRunning() && !HandoverOnlyWatching()) CancelHandover(\"F8\")");
            int manual = hot.IndexOf("if (chkManual.Checked) ManualCycle()");
            int stop = hot.IndexOf("else if (running) { runOn = false; StopMacro(); }");
            TestKit.Ok(arm >= 0, "F8 has an arm of its own for a handover that has committed something");
            TestKit.Ok(manual >= 0 && manual < arm, "after the Manual branch");
            TestKit.Ok(stop > arm, "and BEFORE today's stop, which it must not fall through to");
            TestKit.Eq(CodeOnly(hot).IndexOf("HandoverActive()"), -1,
                "and it does not ask the committed flag, which is dead during the countdown");

            // The watch's own death: an OWNER stop clears runOn, and that - not the call being made - is
            // what ends a watch. The engine's own stop at the fifth invite leaves runOn alone, which is the
            // very moment the party is full and the watch matters most.
            string stopMacro = CodeOnly(Body(src, "private void StopMacro(string reason)") ?? "");
            TestKit.Ok(stopMacro.IndexOf("!runOn && HandoverRunning() && HandoverOnlyWatching()") >= 0,
                "StopMacro ends a WATCH only when the owner's run has been taken away");

            // And the committed window is opened before the stop it causes, or the commit would cancel the
            // very run that asked for it through the line above.
            string commit = CodeOnly(Body(src, "private void HandoverCommit(object token)") ?? "");
            int flag = commit.IndexOf("handoverCommitted = true");
            int visible = commit.IndexOf("StopMacro(");
            TestKit.Ok(flag >= 0 && visible > flag,
                "the commit marks itself committed before it stops the spam");

            // The give-up BEFORE the click hands the round back, and the round it hands back is the one he
            // started - not a new one. NewRound rebases the whole round (the clock, the fill span and the
            // «Пати собрана» latch with it), and the party here is still FULL: the next readable frame then
            // re-announced the fill with a span measured from the give-up. What the give-back needs is only
            // the panel reading forgotten, which ForgetPartyReading is and NewRound was being asked for.
            // The engine's own side of this is EngineTests.TheGiveBackDoesNotRebaseTheRound.
            string back = CodeOnly(Body(src, "private void HandoverGiveTheRoundBack(HandoverWhy why)") ?? "");
            TestKit.Ok(back.Length > 0, "the give-back is there to read");
            TestKit.Ok(back.IndexOf("engine.ForgetPartyReading()") >= 0,
                "the give-back forgets the panel reading, which is all B1 asks of the engine");
            TestKit.Eq(LinesUsing(back, "NewRound").Count, 0,
                "and does not begin a new round over a party that is still full");

            // I7: "silence typing until Start" was a journal word with nothing behind it - ChatSender.Silence
            // had no caller in the whole of src\. After the click, on the three reasons a dialog may be
            // sitting over the chat box, the typing is really silenced now, and the list of reasons is asked
            // of the run rather than copied here.
            string ended = CodeOnly(Body(src, "private void HandoverEnded(object token, HandoverView end)") ?? "");
            TestKit.Ok(ended.Length > 0, "HandoverEnded is there to read");
            TestKit.Ok(ended.IndexOf("HandoverRun.Silences(why)") >= 0,
                "it asks the run which reasons silence the typing");
            TestKit.Ok(ended.IndexOf("sender.Silence(") >= 0, "and really silences it");
            TestKit.Eq(LinesUsing(CodeOnly(src), "sender.Silence(").Count, 1,
                "exactly one caller: the owner's own Start is what undoes it");
            TestKit.Ok(HandoverRun.Silences(HandoverWhy.LeaderNotConfirmed),
                "no leader notice silences the typing");
            TestKit.Ok(HandoverRun.Silences(HandoverWhy.WrongLeader), "a leader notice naming somebody else too");
            TestKit.Ok(HandoverRun.Silences(HandoverWhy.DidNotLeave), "and a /leave the game never confirmed");
            TestKit.Ok(!HandoverRun.Silences(HandoverWhy.StoppedByOwnerAfterClick),
                "but his own stop after the click does not: he stopped it himself");
            TestKit.Ok(!HandoverRun.Silences(HandoverWhy.NotAnnounced),
                "and neither does a party line that went unechoed - nothing is over the chat box there");

            // Every line the run says is posted under the run's OWN token, as every withdraw already was.
            // Keyed on `handoverRun` instead, a line decided by a run the window had let go went out under
            // the NEW run's owner - typed in the round he had just opened and out of reach of the old run's
            // Withdraw(token).
            string say = CodeOnly(Body(src, "LineTicket IHandoverWorld.Say(object token, string line)") ?? "");
            TestKit.Ok(say.Length > 0, "Say takes the token it is to post under");
            TestKit.Ok(say.IndexOf("ReferenceEquals(r.Token, token)") >= 0,
                "and refuses a token that is not the run the window holds");
            TestKit.Ok(say.IndexOf("LineSource.Handover, token") >= 0,
                "posting under that same token and never under the current run's");
        }

        // Stop is the button that cancels the countdown, so it has to be pressable while one ticks - and
        // Ended(Done) has already left the committed window by then. Start's own look stays on `running`.
        private static void StopStaysPressableWhileAHandoverRuns()
        {
            TestKit.Suite("The handover: Stop stays pressable while a run is going");

            string src = TestKit.FormSource();
            if (src == null)
            {
                TestKit.Skip("Stop's predicate", "no source tree beside the tests");
                return;
            }
            string sync = CodeOnly(Body(src, "private void SyncRunButtons(") ?? "");
            TestKit.Ok(sync.Length > 0, "SyncRunButtons is there to read");
            TestKit.Ok(sync.IndexOf("HandoverRunning()") >= 0,
                "Stop is enabled while a handover runs, the countdown included");
            TestKit.Ok(sync.IndexOf("bool on = running;") >= 0,
                "and Start's look is left on `running` alone - a handover does not light the lever");
            TestKit.Ok(sync.IndexOf("if (!btnStart.Enabled) btnStart.Enabled = true;") >= 0,
                "the unconditional re-enable stays, or the collapse test flips");

            // No new call site: the collapse path must still never reach it (CollapseNeverEnablesStart).
            TestKit.Eq(LinesUsing(CodeOnly(src), "SyncRunButtons").Count, 3,
                "SyncRunButtons still has exactly its declaration and its two call sites");
        }

        // Three words of its own, and not a reuse of "Работает": the channel band below the word lights off
        // Running/WaitingForGame, and none of the three is the advert cycle going round.
        private static void TheRailHasItsOwnHandoverWords()
        {
            TestKit.Suite("The handover: the rail has words of its own");

            RailModel m = new RailModel();
            m.Run = RailRun.Handover;
            TestKit.Ok(m.IsLive, "a handover is live - it is typing, clicking and leaving the party now");
            m.Run = RailRun.NextRound;
            TestKit.Ok(!m.IsLive, "a countdown is not: nothing is being typed");
            m.Run = RailRun.Answering;
            TestKit.Ok(!m.IsLive, "and neither is a sender answering with the spam stopped");

            string bands = Src("Bands.cs");
            if (bands == null)
            {
                TestKit.Skip("the channel band", "no source tree beside the tests");
                return;
            }
            string sweep = CodeOnly(Body(bands, "private void PaintSweep(") ?? "");
            TestKit.Ok(sweep.IndexOf("RailRun.Handover") < 0 && sweep.IndexOf("RailRun.NextRound") < 0,
                "the channel sweep knows nothing of the three: it lights off Running and WaitingForGame alone");

            string shell = Src("Shell.cs");
            if (shell == null) return;
            string rail = CodeOnly(Body(shell, "private RailModel ReadRail(") ?? "");
            int handover = rail.IndexOf("RailRun.Handover");
            int full = rail.IndexOf("RailRun.PartyFull");
            TestKit.Ok(handover >= 0 && full > handover,
                "and the handover is asked BEFORE the full party: during a commit the party IS full, and "
                + "the full-party word would hide the thing that is happening");
        }

        // The readiness table of 7.1, in the owner's own words: the FIRST thing missing, never a bare "no".
        private static void AHandoverSaysWhatIsMissing()
        {
            TestKit.Suite("The handover: it says what is missing");

            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                // Nothing filled in: the master switch is the first thing it asks for.
                SetF(f, "promoteOn", false);
                HandoverSettings s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                string why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("передача пати выключена") >= 0,
                    "with the master switch clear it says so first, got \"" + why + "\"");

                SetF(f, "promoteOn", true);
                SetF(f, "runnerNick", "");
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("аккаунт") >= 0, "then the account, got \"" + why + "\"");

                SetF(f, "runnerNick", "RunnerAcc#4711");
                SetF(f, "runnerChar", "");
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("ник") >= 0, "then the character, got \"" + why + "\"");

                // Slots: four buyers + the runner + the owner is the game's six, so five slots leaves the
                // runner no seat. His own live journal ran with five.
                SetF(f, "runnerChar", "RunnerOne");
                SetF(f, "inviteSlots", 5);
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("больше четырёх") >= 0,
                    "five slots leave the runner no seat, and it says which, got \"" + why + "\"");

                // The say line: a party line or nothing. "%/exit" would be a COMMAND typed into the party
                // channel, which is why it is refused as hard as a line with no marker at all.
                SetF(f, "inviteSlots", 4);
                SetF(f, "handoverSay", "платим бегуну");
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("строка в пати") >= 0,
                    "a line with no % is not a party line, got \"" + why + "\"");
                SetF(f, "handoverSay", "%/exit");
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                why = (string)Call(f, "HandoverReady", s);
                TestKit.Ok(why.IndexOf("строка в пати") >= 0,
                    "and neither is a command behind the marker, got \"" + why + "\"");

                // "" is "say nothing", which IS ready, and the settings are then whole: what is left is the
                // eyes, the log and this window's own place, which a suite window has none of.
                SetF(f, "handoverSay", "");
                s = (HandoverSettings)Call(f, "HandoverSettingsNow");
                TestKit.Eq(HandoverSettings.Ready(s), "",
                    "an empty line means 'say nothing' and the settings are ready");
                TestKit.Eq(HandoverSettings.SayLine("", "RunnerOne"), "",
                    "and the step is skipped rather than typed");

                // {runner} is expanded where the owner put it, and the line is flattened to one.
                TestKit.Eq(HandoverSettings.SayLine("%платит\r\n  {runner}", "RunnerOne"), "%платит RunnerOne",
                    "the party line is one line, with the runner's name in it");

                // Nothing armed: the box is clear, so the strip shows Off and nothing watches.
                SetF(f, "autoHandover", false);
                HandoverView v = (HandoverView)Call(f, "HandoverNow");
                TestKit.Eq(v.Step, HandoverStep.Off, "with the box clear the strip's item is hidden");
                Call(f, "ArmHandover", "test", false);
                TestKit.Eq(Call(f, "HandoverRunning"), false, "and nothing arms");

                // The box on but no round running: it says that, and still nothing watches. A handover
                // holds a round; with none there is nothing to hold.
                SetF(f, "autoHandover", true);
                SetF(f, "runOn", false);
                Call(f, "ArmHandover", "test", false);
                TestKit.Eq(Call(f, "HandoverRunning"), false, "with no round of his, nothing arms either");
                v = (HandoverView)Call(f, "HandoverNow");
                TestKit.Eq(v.Step, HandoverStep.NotReady, "and the strip says it is not ready");
                TestKit.Ok(v.NotReady.IndexOf("Start") >= 0,
                    "naming what to do about it, got \"" + v.NotReady + "\"");
            }
            finally { if (f != null) f.Dispose(); }
        }

        // W6: the button is the same controller, started by hand. The by-hand worker that walked the rows
        // and clicked by position is gone, and nothing may bring it back - it confirmed nothing by reading.
        private static void TheHandoverButtonDoesTheWholeThing()
        {
            TestKit.Suite("The handover: the button does the whole thing");

            string src = TestKit.FormSource();
            if (src == null)
            {
                TestKit.Skip("the button", "no source tree beside the tests");
                return;
            }
            string code = CodeOnly(src);
            TestKit.Eq(code.IndexOf("HandOverWorker"), -1,
                "the by-hand worker is gone: nothing walks the rows and clicks by position any more");

            string hand = CodeOnly(Body(src, "private void HandOver(") ?? "");
            TestKit.Ok(hand.IndexOf("ArmHandover(") >= 0, "the button arms the one controller");
            TestKit.Ok(hand.IndexOf("HandoverRunning()") >= 0,
                "and refuses while an automatic run owns the party - the countdown included");
            TestKit.Ok(hand.IndexOf("promoteOn") >= 0, "the master switch is still its first question");

            // The press still goes through AfterSwitchToGame, so it waits for the game instead of reading
            // whatever is in front (ScreenButtonsWaitForTheGame drives that half). Read off the RAW source:
            // CodeOnly blanks the caption, which is half of what this pins.
            TestKit.Ok(src.IndexOf("AfterSwitchToGame(\"\u043f\u0435\u0440\u0435\u0434\u0430\u0447\u0430 \u043b\u0438\u0434\u0435\u0440\u0441\u0442\u0432\u0430\", HandOver)") >= 0,
                "and the button still waits for the game to come forward");

            // A form the suites build has no run and no busy flag - said here because
            // ScreenButtonsWaitForTheGame reads promoteBusy by name and would pass on a field that no
            // longer means anything.
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);
                TestKit.Eq(F(f, "promoteBusy"), false, "a fresh window is not handing anything over");
                TestKit.Eq(Call(f, "HandoverRunning"), false, "and has no run");
            }
            finally { if (f != null) f.Dispose(); }
        }

        // "With every new box unticked the program is what it was" - for this button it was not. HandOver()
        // arms the whole controller, so with the automatic box CLEAR the old «передача лидерства» would
        // invite the runner, write in party chat and LEAVE THE PARTY, none of which it ever did, and it
        // refused outright unless a round was running, which it never needed. Q6 (a) is the owner's answer
        // for the box TICKED ("the manual button does promote, say and leave"); with it clear the button
        // promotes and stops there. The whole press is driven end to end in E2EHandoverScenarios' H7; what
        // is here is the decision itself and the two refusals that must not apply to it.
        private static void TheButtonWithTheBoxClearPromotesAndNoMore()
        {
            TestKit.Suite("The handover: with the box clear the button promotes and no more");

            // The settings core: a promote-only run waits for nothing and says nothing, so the two rows
            // that are about the watch and about the party line cannot refuse it.
            HandoverSettings s = new HandoverSettings();
            s.RunnerAccount = "RunnerAcc#4711";
            s.RunnerChar = "RunnerOne";
            s.Say = "платим бегуну";              // no %: not a party line at all
            s.Slots = 9;                          // and more slots than the game has seats
            TestKit.Ok(HandoverSettings.Ready(s).Length > 0,
                "an automatic run refuses both: " + HandoverSettings.Ready(s));
            s.PromoteOnly = true;
            TestKit.Eq(HandoverSettings.Ready(s), "",
                "a promote-only press is ready anyway - it neither watches nor writes");

            // ...and of the two names it reads, only the ACCOUNT is demanded: an updated 1.15.0 profile
            // carries no RunnerChar key at all, and a by-hand press - which at 1.15.0 needed the account and
            // nothing else - finds his row by the account in the menu header (src\HandoverRun.cs:134, pinned
            // by «кнопка работает от одного аккаунта»). The character stays the better path and the
            // AUTOMATIC run still demands it.
            s.RunnerChar = "";
            TestKit.Eq(HandoverSettings.Ready(s), "",
                "a promote-only press works from the account alone, got \"" + HandoverSettings.Ready(s) + "\"");
            s.PromoteOnly = false;
            TestKit.Ok(HandoverSettings.Ready(s).IndexOf("ник") >= 0,
                "the automatic run still wants the character, got \"" + HandoverSettings.Ready(s) + "\"");
            s.PromoteOnly = true;
            s.RunnerChar = "RunnerOne";
            s.RunnerAccount = "";
            TestKit.Ok(HandoverSettings.Ready(s).IndexOf("аккаунт") >= 0,
                "and his account, got \"" + HandoverSettings.Ready(s) + "\"");

            string src = TestKit.FormSource();
            if (src == null)
            {
                TestKit.Skip("the box-clear button", "no source tree beside the tests");
                return;
            }
            string arm = CodeOnly(Body(src, "private void ArmHandover(string why, bool fromButton)") ?? "");
            TestKit.Ok(arm.IndexOf("fromButton && !autoHandover") >= 0,
                "the arm reads the box: the press with it clear is the promote-only one");
            TestKit.Ok(arm.IndexOf("!runOn && !promoteOnly") >= 0,
                "and a promote needs no round of his - the old button never did");
            TestKit.Ok(arm.IndexOf("!handoverRearmOk && !promoteOnly") >= 0,
                "nor the per-round latch, which is about re-arming a WATCH after a cancel (K#9)");

            // The run itself: it starts at the promote and ends at the leader notice.
            string run = Src("HandoverRun.cs");
            if (run == null) return;
            string ctor = CodeOnly(Body(run, "public HandoverRun(IHandoverWorld world") ?? "");
            TestKit.Ok(ctor.IndexOf("cfg.PromoteOnly ? HandoverStep.Promoting") >= 0,
                "a promote-only run starts AT the promote: nothing to watch for, nothing to hold");
            string say = CodeOnly(Body(run, "private int StartSay(DateTime now)") ?? "");
            TestKit.Ok(say.IndexOf("cfg.PromoteOnly") >= 0,
                "and the step after the confirmed leader is where it stops, before the party line");
            // The RAW body: CodeOnly blanks string literals, and "/leave" is one.
            string go = Body(run, "private int StartLeave(DateTime now)") ?? "";
            TestKit.Ok(go.IndexOf("/leave") >= 0, "the /leave is still typed by StartLeave");
            TestKit.Ok(say.IndexOf("StartLeave") >= 0,
                "and it is still reachable for the automatic run, through the same step");
        }

        // Q2 (a), and the field that changed meaning under it. `workerRunning` is a mirror of the core's "a
        // sender thread is alive" now (5.2), and a thread with nothing to do exits - so the phone's
        // answer-and-invite was refused with «цикл макроса остановлен» in exactly the state his new box
        // exists for: the box ticked, the queue empty, the thread gone.
        private static void ThePhoneAsksTheRunNotTheThread()
        {
            TestKit.Suite("The phone: what blocks its typing is the run, not the sender thread");

            const string Stopped = "цикл макроса остановлен";
            Form f = null;
            try
            {
                f = (Form)Activator.CreateInstance(typeof(MainForm), true);

                SetF(f, "running", false);
                SetF(f, "typeWhenStopped", false);
                SetF(f, "workerRunning", false);
                string why = (string)Call(f, "TgTypingBlocked");
                TestKit.Ok(why.IndexOf(Stopped) >= 0,
                    "with no run and the box clear a Stop means stop, got \"" + why + "\"");

                // The box ticked, with the thread still gone - which is what an empty queue leaves behind.
                SetF(f, "typeWhenStopped", true);
                why = (string)Call(f, "TgTypingBlocked");
                TestKit.Eq(why.IndexOf(Stopped), -1,
                    "with the box ticked it is not refused for the cycle being stopped, got \"" + why + "\"");

                // A run of his own is the other way in, box or no box.
                SetF(f, "typeWhenStopped", false);
                SetF(f, "running", true);
                why = (string)Call(f, "TgTypingBlocked");
                TestKit.Eq(why.IndexOf(Stopped), -1, "a run of his own is enough on its own, got \"" + why + "\"");

                // A live thread is NOT a run: it winds down after a Stop, and answering off it is how a
                // line got typed after the press.
                SetF(f, "running", false);
                SetF(f, "workerRunning", true);
                why = (string)Call(f, "TgTypingBlocked");
                TestKit.Ok(why.IndexOf(Stopped) >= 0,
                    "a sender thread that has not left yet opens nothing, got \"" + why + "\"");
            }
            finally { if (f != null) f.Dispose(); }
        }

    }
}
