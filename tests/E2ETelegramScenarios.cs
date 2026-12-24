using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for the phone side, offline. The same harness as
    // E2EScenarios - the real MainForm on its own thread, its watcher tailing a
    // Client.txt written here, its sender typing into a sink - with one thing
    // added that only this area needs: Tg.Api is pointed at a local HttpListener
    // that answers exactly as Telegram does (the shape TelegramTests uses), so
    // the program's own Send, Edit, Delete, SendDocument, AnswerCallback and the
    // one getUpdates poller run over real sockets and real JSON.
    //
    // Nothing reaches api.telegram.org: Tg.Api is a field for this very reason
    // and E2EHarness.Stop puts it back. The scenarios that want a Telegram that
    // never answers leave it at the harness's dead end (127.0.0.1:9).
    //
    // Telegram is switched on the way the owner switches it on - by pressing
    // chkTg, the checkbox in Settings > Telegram - because the harness refuses
    // to open a window with it already on. POE_REDESIGN_TAB and
    // POE_SETTINGS_SECTION (the window's own dev aids) open the window on that
    // section so the checkbox and "Upload log" are really pressable.
    //
    // Every name and every message here is invented.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2ETelegramScenarios
    {
        // The stand-in bot. One listener for the whole file: a scenario clears
        // what it heard instead of opening a new port.
        private static Bot bot;

        // The k-th "tg ..." step of a scenario wants the k-th such request OF
        // THAT SCENARIO. These counts are not the harness's "since the mark":
        // the bot's own record is cleared when a scenario starts and the
        // harness's "mark" step does not touch it.
        private static readonly Dictionary<string, int> wanted = new Dictionary<string, int>();

        public static void RunAll()
        {
            TestKit.Suite("E2E Telegram: the phone side, against a local stand-in");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every Telegram E2E scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): run the suites through tools\\quiet\\quiet.ps1");
                return;
            }

            bot = new Bot();
            string why = bot.Start();
            if (why.Length > 0)
            {
                TestKit.Check(false, "a local stand-in for Telegram opens on " + Bot.Prefix, why);
                return;
            }
            Console.WriteLine("      Telegram stands in at " + Bot.Prefix + ", token " + Bot.Token
                + ", chat " + Bot.Chat);

            ParkAnyProfile();
            try
            {
                WriteOldJournals();
                foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
                StepsOfThisArea();
            }
            finally
            {
                bot.Stop();
                bot = null;
                Environment.SetEnvironmentVariable("POE_REDESIGN_TAB", null);
                Environment.SetEnvironmentVariable("POE_SETTINGS_SECTION", null);
                DropOldJournals();
                UnparkProfile();
            }
        }

        // The program's bugs these scenarios found. Empty: every expectation
        // below is met by the program as it stands.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("T1. a question the macro cannot answer reaches the phone; \"Позвать\" invites him",
                    Phone(5, true, null), false, QuestionAndPress),
                new E2EScenario("T2. the answer he types on the phone is whispered, then the invite goes",
                    Phone(5, true, null), false, AnswerTypedOnThePhone),
                new E2EScenario("T3. what the bot must not act on: another chat, a command, a reply nobody waits for",
                    Phone(5, true, null), false, TheBotIgnores),
                new E2EScenario("T4. the party fills: one push, and it is the only line that notifies",
                    Phone(5, true, TwoSlotsTheGameJudges), false, PartyFullPush),
                new E2EScenario("T5. yesterday's summary: counts only, 'dm' for a whisper, sent once and silently",
                    Phone(5, true, DailyOwedForYesterday), false, DaySummary),
                new E2EScenario("T6. Upload log: three days in one file, the span in its caption",
                    Phone(5, true, null), false, UploadThreeDays),
                new E2EScenario("T7. a Telegram that never answers stalls neither the typing nor the watcher",
                    Phone(5, false, null), false, TelegramNeverAnswers),
                new E2EScenario("T8. the update check does not reach GitHub while the auto-invite is on",
                    Phone(6, false, null), false, UpdateCheckDeclines)
            };
        }

        // What every scenario here starts from: the window open on Settings >
        // <section>, the bot set up in the profile but the switch still OFF (the
        // harness refuses a window with Telegram on; the scenario presses the
        // checkbox itself), and Telegram either at the local stand-in or at the
        // harness's dead end.
        private static Action<Settings> Phone(int section, bool live, Action<Settings> more)
        {
            return delegate(Settings s)
            {
                bot.Clear();
                lock (wanted) wanted.Clear();
                // Each scenario starts with no round message of its own on the
                // phone. Without this the second one inherits the first one's:
                // MainForm's constructor loads the profile beside the exe, and
                // the program deliberately keeps a stored message id when the
                // token and the chat are the same (AdoptInviteSettings: a
                // restart must edit the same message rather than start a third),
                // so the round message would be edited where it should be sent.
                DropOwnProfile();
                Environment.SetEnvironmentVariable("POE_REDESIGN_TAB", "2");
                Environment.SetEnvironmentVariable("POE_SETTINGS_SECTION",
                    section.ToString(CultureInfo.InvariantCulture));
                if (live) Tg.Api = Bot.Prefix;      // Start() set the dead end; this is the stand-in
                s.TgOn = false;
                s.TgToken = Bot.Token;
                s.TgChat = Bot.Chat;
                s.TgQuestions = true;
                s.TgDaily = false;
                s.TgSummaryDay = Day(DateTime.Now);   // nothing owed unless a scenario says so
                if (more != null) more(s);
            };
        }

        private static void TwoSlotsTheGameJudges(Settings s)
        {
            s.InviteSlots = 2;
            s.InviteOnlyGameFull = true;     // only arrivals end the round
            // The push is not the questions: with them off no poller starts, and
            // the round that stops itself (StopCycle, not the Stop button) leaves
            // nothing of Telegram's running behind it.
            s.TgQuestions = false;
        }

        private static void DailyOwedForYesterday(Settings s)
        {
            s.TgDaily = true;
            s.TgSummaryDay = Day(DateTime.Now.AddDays(-1));   // yesterday is owed
        }

        // ------------------------------------------------------------------ T1

        private static readonly string[] QuestionAndPress =
        {
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "tg        sent Круг идёт                   within 8000",
            "game-in-front",
            "// a whisper the word list can name as a question but has no answer for",
            "log       @From Buyer1: а шапку с собой брать?",
            "tg        card а шапку с собой брать?      within 8000",
            "journal   TG send (question) ok            within 6000",
            "// his nickname is not on the card: the owner reads the question, not who asked",
            "phone     count sendMessage Buyer1 = 0",
            "// the poller drops whatever was on the bot from before this run",
            "journal   TG poller: dropped               within 12000",
            "phone     press Позвать",
            "tg        answered callback_query_id       within 12000",
            "tg        deleted message_id               within 12000",
            "typed     /invite Buyer1                   within 12000",
            "tg        sent Позвал Buyer1               within 12000",
            "red:      phone count sendMessage Позвал Buyer1 = 2",
            "phone     count sendMessage Позвал Buyer1 = 1",
            "field     engine.InvitesSent = 1",
            "press     btnStop",
            "journal   TG poller: stop                  within 12000",
            "stopped                                    within 8000"
        };

        // ------------------------------------------------------------------ T2

        private static readonly string[] AnswerTypedOnThePhone =
        {
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "game-in-front",
            "log       @From Buyer2: а кота пускают?",
            "tg        card а кота пускают?             within 8000",
            "journal   TG poller: dropped               within 12000",
            "phone     press Ответить и позвать",
            "tg        edited Жду ответ                 within 12000",
            "// the text edit takes the keyboard with it, so the buttons are taken off by name",
            "tg        markup \"inline_keyboard\":[]      within 12000",
            "journal   TG press: answer and invite      within 8000",
            "// the player hears the answer first, then gets the invite",
            "phone     types да, можно",
            "typed     @Buyer2 да, можно                within 12000",
            "typed     /invite Buyer2                   within 12000",
            "tg        sent Ответил и позвал Buyer2     within 12000",
            "// and his own message is taken off his phone, because the whisper carries it now",
            "tg        deleted message_id=777           within 12000",
            "red:      phone count sendMessage Ответил и позвал Buyer2 = 0",
            "phone     count sendMessage Ответил и позвал Buyer2 = 1",
            "press     btnStop",
            "journal   TG poller: stop                  within 12000",
            "stopped                                    within 8000"
        };

        // ------------------------------------------------------------------ T3

        private static readonly string[] TheBotIgnores =
        {
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "game-in-front",
            "log       @From Buyer3: а чай будет?",
            "tg        card а чай будет?                within 8000",
            "journal   TG poller: dropped               within 12000",
            "mark",
            "// a bot answers anybody who finds it; a press from another chat is not his",
            "phone     press-from 999 Позвать",
            "journal   TG press from another chat ignored   within 12000",
            "phone     none answerCallbackQuery *",
            "// nor is a line typed in another chat",
            "phone     types-from 999 да, можно",
            "journal   TG text from another chat ignored    within 12000",
            "// his own /command is not an answer",
            "phone     types /stop",
            "journal   TG text ignored (empty or a command) within 12000",
            "// and neither is a line with nothing waiting: the question's buttons were never pressed",
            "phone     types да, можно",
            "journal   TG text ignored: no question is waiting   within 12000",
            "red:      count /invite Buyer3 = 1",
            "count     /invite Buyer3 = 0",
            "field     engine.InvitesSent = 0",
            "phone     count deleteMessage * = 0",
            "press     btnStop",
            "journal   TG poller: stop                  within 12000",
            "stopped                                    within 8000"
        };

        // ------------------------------------------------------------------ T4

        private static readonly string[] PartyFullPush =
        {
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "tg        sent Круг идёт                   within 8000",
            "log       @From Buyer1: +",
            "log       @From Buyer2: +",
            "typed     /invite Buyer1                   within 8000",
            "typed     /invite Buyer2                   within 8000",
            "log       : Buyer1 has joined the area.",
            "log       : Buyer2 has joined the area.",
            "journal   PARTY filled sec=                within 8000",
            "tg        sent Пати собрана за             within 12000",
            "journal   TG send (party full) ok          within 8000",
            "// the round message is rewritten to the result, in place and without a notification",
            "tg        edited Пати собрана за           within 12000",
            "red:      phone count sendMessage Пати собрана = 2",
            "phone     count sendMessage Пати собрана = 1",
            "// one notification a round: the round message is created silently, the push is not",
            "phone     count sendMessage disable_notification=false = 1",
            "stopped                                    within 12000",
            "status    Party full - 2 in the party.     within 4000"
        };

        // ------------------------------------------------------------------ T5

        private static readonly string[] DaySummary =
        {
            "press     chkTg",
            "tg        sent Сводка за {day-1}           within 15000",
            "// a whisper is \"dm\" here as everywhere else, and the two written for yesterday are counted",
            "tg        sent dm: 2                       within 15000",
            "tg        sent Приглашений отправлено: 1   within 15000",
            "journal   TG send (day summary) ok         within 8000",
            "// counts only: not one nickname and not one message out of yesterday's journal",
            "phone     count sendMessage Buyer1 = 0",
            "phone     count sendMessage а чай будет = 0",
            "// yesterday's numbers must not wake him",
            "phone     count sendMessage disable_notification=true = 1",
            "phone     count sendMessage Сводка = 1",
            "// and the debt is settled: the next watcher tick must not send it again",
            "tg        quiet                            for 2500",
            "red:      phone count sendMessage Сводка = 2",
            "phone     count sendMessage Сводка = 1"
        };

        // ------------------------------------------------------------------ T6

        private static readonly string[] UploadThreeDays =
        {
            "press     chkTg",
            "press     btnTgUpload",
            "tg        file Журнал PoE Chat Macro за {day-2} - {day-0}   within 40000",
            "journal   TG send (log) ok                 within 20000",
            "tg        says lblTg за три дня            within 40000",
            "red:      journal TG send (log) failed     within 2000",
            "nojournal TG send (log) failed",
            "// and when none of the three days kept a journal, the button says so and sends nothing",
            "phone     upload-empty",
            "journal   TG send (log) failed: no journal in 3 days   within 20000",
            "tg        says lblTg журнала за последние три дня нет   within 20000",
            "phone     count sendDocument Журнал PoE Chat Macro за = 1"
        };

        // ------------------------------------------------------------------ T7

        private static readonly string[] TelegramNeverAnswers =
        {
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "game-in-front",
            "// the round message cannot go out, and the cycle does not care",
            "journal   TG send (round message) failed   within 15000",
            "log       @From Buyer1: +",
            "typed     /invite Buyer1                   within 12000",
            "log       @From Buyer2: а чай будет?",
            "journal   CHAT Buyer2: а чай будет?        within 12000",
            "journal   TG send (question) failed        within 15000",
            "// the watcher kept reading and the sender kept typing through all of it",
            "settle                                     within 12000",
            "typed     /trade 2 en                      within 20000",
            "red:      journal TG send (question) ok    within 2000",
            "nojournal TG send (question) ok",
            "press     btnStop",
            "journal   TG poller: stop                  within 15000",
            "stopped                                    within 8000"
        };

        // ------------------------------------------------------------------ T8
        //
        // The one half of the update check that can be driven offline. There is
        // no seam for the other: Updater.LatestUrl is api.github.com, hard
        // coded, so a scenario must never press this button with the macro and
        // the auto-invite both stopped. Here the auto-invite is on from the
        // first line, which is what UpdateWouldInterrupt reads.

        private static readonly string[] UpdateCheckDeclines =
        {
            "press     btnUpdate",
            "tg        says lblUpdate Сначала останови макрос и авто-инвайт.   within 6000",
            "red:      field updateBusy = True",
            "field     updateBusy = False",
            "// pressed again, it says the same and still asks nobody",
            "press     btnUpdate",
            "field     updateBusy = False",
            "quiet                                      for 800",
            "tg        quiet                            for 800"
        };

        // ==================================================================
        // The two steps this area adds, and their own test
        // ==================================================================

        // Dispatched from E2EScript.Do:
        //
        //   tg <what> ... within <ms>   waits on the bot, or on what a note says
        //       sent <text>        a sendMessage whose body holds the text
        //       card <text>        a sendMessage with buttons, holding the text
        //       edited <text>      editMessageText
        //       markup <text>      editMessageReplyMarkup
        //       deleted <text>     deleteMessage
        //       answered <text>    answerCallbackQuery
        //       polled <text>      getUpdates
        //       file <text>        sendDocument (its caption; never its bytes)
        //       says <field> <text>   the note in that field of MainForm says it
        //       quiet for <ms>     nothing at all reached Telegram
        //
        //   phone <what> ...            the phone's side, and the negatives
        //       press <caption>              press that button on the newest card
        //       press-from <chat> <caption>  the same press, from another chat
        //       types <text>                 he types that line to the bot
        //       types-from <chat> <text>     somebody else types it
        //       none <what> <text>           no such request, this scenario
        //       count <what> <text> = <n>    exactly n such requests
        //       upload-empty                 run "Upload log" against a journal
        //                                    folder with nothing in it
        //
        // A text of "*" matches any body. {day-0}, {day-1} and {day-2} in a text
        // become those dates, so a caption's span is checked against dates this
        // file works out for itself.
        internal static bool Step(E2EHarness h, E2EStep st, out string detail)
        {
            detail = "";
            string arg = (st.Arg ?? "").Trim();
            int sp = arg.IndexOf(' ');
            string what = sp < 0 ? arg : arg.Substring(0, sp);
            string rest = sp < 0 ? "" : arg.Substring(sp + 1).Trim();

            if (st.Verb == "tg") return TgStep(h, st, what, rest, out detail);
            if (st.Verb == "phone") return PhoneStep(h, st, what, rest, out detail);
            detail = "\"" + st.Verb + "\" is not one of this area's steps";
            return false;
        }

        private static bool TgStep(E2EHarness h, E2EStep st, string what, string rest, out string detail)
        {
            detail = "";
            if (what == "quiet")
            {
                if (h == null) { detail = "no window"; return false; }
                int from = bot.Total();
                bool moved = h.WaitUntil(delegate { return bot.Total() > from; }, st.Ms);
                detail = moved ? "Telegram heard from after " + st.Ms + " ms: " + bot.Digest(6) : "";
                return !moved;
            }
            if (what == "says")
            {
                int gap = rest.IndexOf(' ');
                if (gap < 0) { detail = "\"tg says\" wants a field and a text"; return false; }
                if (h == null) { detail = "no window"; return false; }
                string field = rest.Substring(0, gap);
                string want = Expand(rest.Substring(gap + 1).Trim());
                bool said = h.WaitUntil(delegate
                {
                    string now = NoteText(h, field);
                    return now != null && now.IndexOf(want, StringComparison.Ordinal) >= 0;
                }, st.Ms);
                detail = said ? "" : field + " says: " + (NoteText(h, field) ?? "(not a control)");
                return said;
            }

            string method = Method(what);
            if (method.Length == 0) { detail = "no \"tg " + what + "\" step"; return false; }
            if (h == null) { detail = "no window"; return false; }
            string needle = Expand(rest.Length == 0 ? "*" : rest);
            bool card = what == "card";
            int k = Want("tg|" + what + "|" + needle);
            bool ok = h.WaitUntil(delegate { return bot.Count(method, needle, card) >= k; }, st.Ms);
            detail = ok ? "" : "wanted it " + k + " time(s), heard " + bot.Count(method, needle, card)
                + "; Telegram heard: " + bot.Digest(8);
            return ok;
        }

        private static bool PhoneStep(E2EHarness h, E2EStep st, string what, string rest, out string detail)
        {
            detail = "";
            switch (what)
            {
                case "press":
                case "press-from":
                case "types":
                case "types-from":
                case "none":
                case "count":
                case "upload-empty":
                    break;
                default:
                    detail = "no \"phone " + what + "\" step";
                    return false;
            }
            if (h == null) { detail = "no window"; return false; }

            if (what == "press" || what == "press-from")
            {
                string chat = Bot.Chat;
                string caption = rest;
                if (what == "press-from")
                {
                    int gap = rest.IndexOf(' ');
                    if (gap < 0) { detail = "\"phone press-from\" wants a chat and a caption"; return false; }
                    chat = rest.Substring(0, gap);
                    caption = rest.Substring(gap + 1).Trim();
                }
                return bot.Press(caption, chat, out detail);
            }

            if (what == "types" || what == "types-from")
            {
                string chat = Bot.Chat;
                string text = rest;
                if (what == "types-from")
                {
                    int gap = rest.IndexOf(' ');
                    if (gap < 0) { detail = "\"phone types-from\" wants a chat and a line"; return false; }
                    chat = rest.Substring(0, gap);
                    text = rest.Substring(gap + 1).Trim();
                }
                if (text.Length == 0) { detail = "nothing to type"; return false; }
                bot.Types(text, chat);
                return true;
            }

            if (what == "upload-empty") return UploadFromAnEmptyFolder(h, out detail);

            // none / count: <what> <text> [= <n>]
            string want = "0";
            if (what == "count")
            {
                int eq = rest.LastIndexOf(" = ", StringComparison.Ordinal);
                if (eq < 0) { detail = "\"phone count\" wants \"<what> <text> = <n>\""; return false; }
                want = rest.Substring(eq + 3).Trim();
                rest = rest.Substring(0, eq).Trim();
            }
            int gap2 = rest.IndexOf(' ');
            string word = gap2 < 0 ? rest : rest.Substring(0, gap2);
            string needle = Expand(gap2 < 0 ? "*" : rest.Substring(gap2 + 1).Trim());
            string method = Method(word);
            if (method.Length == 0) method = word;            // an API name spelled out
            bool card = word == "card";
            int n = bot.Count(method, needle, card);
            bool ok = n.ToString(CultureInfo.InvariantCulture) == want;
            detail = ok ? "" : "heard it " + n + " time(s), wanted " + want + "; Telegram heard: " + bot.Digest(8);
            return ok;
        }

        // "Upload log" against a folder with no journal in it. The button
        // itself cannot be pointed anywhere: the folder is logs\ beside the exe
        // and the program is always writing today's journal into it, so the
        // one sentence for "nothing for any of those days" is reached by giving
        // the program's own worker another folder. Everything after that is the
        // program's: UploadSteps, EndUpload and the note on the page.
        private static bool UploadFromAnEmptyFolder(E2EHarness h, out string detail)
        {
            detail = "";
            Form f = E2EHarness.F(h, "form") as Form;
            if (f == null || f.IsDisposed) { detail = "the window is gone"; return false; }
            string dir = Path.Combine(Path.GetTempPath(),
                "pcm-e2e-tg-" + Guid.NewGuid().ToString("N").Substring(0, 12));
            try { Directory.CreateDirectory(dir); }
            catch (Exception ex) { detail = "no empty folder to upload from: " + ex.Message; return false; }

            Thread t = new Thread(delegate()
            {
                try { E2EHarness.Call(f, "UploadWorker", Bot.Token, Bot.Chat, dir, DateTime.Now); }
                catch (Exception) { }
                try { Directory.Delete(dir, true); }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Name = "e2e-tg-upload";
            t.Start();
            return true;
        }

        // The Text of a control in that field of MainForm, read on the window's
        // own thread; null when there is no such control.
        private static string NoteText(E2EHarness h, string field)
        {
            Form f = E2EHarness.F(h, "form") as Form;
            if (f == null || f.IsDisposed) return null;
            string got = null;
            try
            {
                IAsyncResult r = f.BeginInvoke((MethodInvoker)delegate
                {
                    try
                    {
                        Control c = E2EHarness.F(f, field) as Control;
                        if (c != null && !c.IsDisposed) got = c.Text ?? "";
                    }
                    catch (Exception) { got = null; }
                });
                if (!r.AsyncWaitHandle.WaitOne(3000)) return null;
            }
            catch (Exception) { return null; }
            return got;
        }

        private static int Want(string key)
        {
            lock (wanted)
            {
                int k;
                wanted.TryGetValue(key, out k);
                wanted[key] = ++k;
                return k;
            }
        }

        private static string Method(string what)
        {
            switch (what)
            {
                case "sent": return "sendMessage";
                case "card": return "sendMessage";
                case "edited": return "editMessageText";
                case "markup": return "editMessageReplyMarkup";
                case "deleted": return "deleteMessage";
                case "answered": return "answerCallbackQuery";
                case "polled": return "getUpdates";
                case "file": return "sendDocument";
            }
            return "";
        }

        private static string Expand(string s)
        {
            if (s == null) return "";
            DateTime today = DateTime.Now.Date;
            s = s.Replace("{day-0}", Day(today));
            s = s.Replace("{day-1}", Day(today.AddDays(-1)));
            s = s.Replace("{day-2}", Day(today.AddDays(-2)));
            return s;
        }

        private static string Day(DateTime when)
        {
            return when.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }

        // The steps above, held to what they promise. The red round proves each
        // scenario can fail; this proves the two verbs are really in the step
        // list, that a limit is still compulsory, that a sub-word nobody wrote
        // is an error rather than a pass, and that a press really rides on the
        // callback data of the card the program itself built.
        // The fixture these scenarios stand on, held to its promise. It is not
        // the steps that failed on 2026-12-24 but this: a profile left beside
        // the exe by an earlier suite made the per-scenario reset a no-op, the
        // stored round-message id survived from T1 into T2, T3 and T4, and the
        // program then EDITED message 901 where the scenario waits for a send.
        // The expectations were never wrong; the isolation was.
        private static void ProfileIsolation()
        {
            TestKit.Suite("E2E Telegram: no profile survives into a scenario");

            string parked = parkedProfile;
            try
            {
                // A profile this file did NOT create - which is exactly the case
                // the old guard let through.
                File.WriteAllText(Settings.Path, "{\"TgStatusId\":901}");
                TestKit.Ok(File.Exists(Settings.Path), "a profile planted beside the exe is there to start with");

                parkedProfile = null;      // nothing of ours is parked right now
                DropOwnProfile();
                TestKit.Ok(!File.Exists(Settings.Path),
                    "and the reset every scenario starts with removes it, whoever wrote it");
            }
            catch (Exception ex)
            {
                TestKit.Ok(false, "the profile isolation could not be exercised: " + ex.Message);
            }
            finally
            {
                parkedProfile = parked;
                try { if (File.Exists(Settings.Path)) File.Delete(Settings.Path); }
                catch (Exception) { }
            }
        }

        private static void StepsOfThisArea()
        {
            ProfileIsolation();
            TestKit.Suite("E2E Telegram: the two steps this area adds");
            string error;

            E2EStep timed = E2EStep.Parse("tg sent Позвал Buyer1 within 4000", out error);
            TestKit.Ok(timed != null && timed.Verb == "tg" && timed.Ms == 4000
                && timed.Arg == "sent Позвал Buyer1",
                "\"tg\" is a timed step of the script, and its limit is read off the end");
            E2EStep untimed = E2EStep.Parse("phone press Позвать", out error);
            TestKit.Ok(untimed != null && untimed.Verb == "phone" && untimed.Arg == "press Позвать",
                "\"phone\" is an untimed one");
            TestKit.Ok(E2EStep.Parse("tg sent Позвал", out error) == null && error.Length > 0,
                "a \"tg\" step without a limit is refused: " + error);

            string detail;
            TestKit.Ok(!Step(null, E2EStep.Parse("tg flown x within 10", out error), out detail)
                && detail.IndexOf("flown", StringComparison.Ordinal) >= 0,
                "a sub-word nobody wrote fails and names itself: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("phone flies x", out error), out detail)
                && detail.IndexOf("flies", StringComparison.Ordinal) >= 0,
                "and so does one on the phone's side: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("tg says within 10", out error), out detail)
                && detail.Length > 0, "\"tg says\" wants a field and a text: " + detail);

            // The press reads the data off a real card: the body below is the
            // one SendWithKeyboard posts for a question.
            string body = "chat_id=" + Bot.Chat + "&text=" + Uri.EscapeDataString("а чай будет?")
                + "&disable_notification=false&reply_markup="
                + Uri.EscapeDataString(Tg.Keyboard(Questions.CallbackFor("ab1", Questions.ActAnswer),
                    Questions.CallbackFor("ab1", Questions.ActInvite),
                    Questions.CallbackFor("ab1", Questions.ActIgnore)));
            string plain = Bot.Decode(body);
            TestKit.Eq(Bot.DataFor(plain, "Позвать"), "q:ab1:i",
                "a press rides on the callback data of the card the program built");
            TestKit.Eq(Bot.DataFor(plain, "Ответить и позвать"), "q:ab1:a",
                "and \"Ответить и позвать\" on its own, not on the one whose caption contains it");
            TestKit.Eq(Bot.DataFor(plain, "Игнор"), "q:ab1:x", "and Игнор on the row below");
            TestKit.Eq(Bot.DataFor(plain, "Отменить"), null, "a caption that is not on the card has no data");

            TestKit.Eq(Expand("за {day-0}"), "за " + Day(DateTime.Now.Date),
                "{day-0} in a text is today");
            TestKit.Eq(Expand("{day-2} - {day-0}"),
                Day(DateTime.Now.Date.AddDays(-2)) + " - " + Day(DateTime.Now.Date),
                "and a span is two dates this file works out itself");
        }

        // ==================================================================
        // Yesterday's and the day before's journals
        // ==================================================================

        // The summary and "Upload log" read logs\journal-<date>.txt beside the
        // exe. The suite's exe has today's (the window writes it) and nothing
        // older, so two days are written here - with invented lines - and taken
        // away again at the end. The folder is the one the quiet runner gives
        // the suite a private TEMP for; no journal of the owner's is touched.
        private static readonly List<string> written = new List<string>();

        private static string LogDir()
        {
            return Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "logs");
        }

        private static void WriteOldJournals()
        {
            for (int back = 1; back <= 2; back++)
            {
                DateTime day = DateTime.Now.AddDays(-back);
                string path = Journal.FileFor(LogDir(), day);
                if (File.Exists(path)) continue;        // somebody else's day: leave it alone
                DateTime at = day.Date.AddHours(21);
                Journal.Append(LogDir(), at, Journal.Chat, "Buyer1: а чай будет?");
                Journal.Append(LogDir(), at, Journal.Chat, "Buyer2: +");
                Journal.Append(LogDir(), at, Journal.Decide, "verdict=BUY src=wl sec=-1 invite 1/5");
                Journal.Append(LogDir(), at, Journal.Invite, "sent Buyer2");
                Journal.Append(LogDir(), at, Journal.Party, "filled sec=72");
                if (File.Exists(path)) written.Add(path);
            }
            Console.WriteLine("      wrote " + written.Count + " day(s) of journal beside the suite's exe");
        }

        // poe-chat-macro.json beside the exe: the program writes it itself
        // (KeepTgId, RememberSummaryDay), and it deliberately KEEPS a stored
        // message id across a restart with the same token and the same chat
        // (AdoptInviteSettings - a restart must edit the same round message
        // rather than start a third). Every scenario here is exactly such a
        // restart, so a profile left behind by the scenario before it makes
        // the next round EDIT that message instead of sending one, and every
        // "tg sent <the round message>" step then waits out its limit for a
        // sendMessage that never comes.
        //
        // The old guard read !File.Exists(Settings.Path) ONCE, in RunAll, and
        // dropped the profile between scenarios only when that read had said
        // "there was none". Any suite that ran earlier in the same process and
        // left a profile beside the exe therefore turned the drop into a no-op
        // for this whole file - which is why the failure needed a whole-suite
        // process and never showed when these scenarios ran first.
        //
        // Measured 2026-12-24, whole-suite run 2 of 5: T1 sent and was given
        // message 901, then T2, T3 and T4 every one of them EDITED 901, and T4
        // failed "tg sent Круг идёт" with the stand-in having heard exactly one
        // request: editMessageText message_id=901.
        //
        // So nothing is assumed about who owns the file. Whatever is there when
        // this file starts is moved aside and put back in the finally, and in
        // between every scenario starts with no profile at all.
        private static string parkedProfile;

        private static void ParkAnyProfile()
        {
            parkedProfile = null;
            try
            {
                if (!File.Exists(Settings.Path)) return;
                string aside = Settings.Path + ".e2e-parked";
                if (File.Exists(aside)) File.Delete(aside);
                File.Move(Settings.Path, aside);
                parkedProfile = aside;
            }
            catch (Exception ex)
            {
                TestKit.Check(false, "the profile beside the suite's exe is moved aside, never read", ex.Message);
            }
        }

        private static void UnparkProfile()
        {
            try
            {
                DropOwnProfile();
                if (parkedProfile == null) return;
                File.Move(parkedProfile, Settings.Path);
            }
            catch (Exception ex)
            {
                TestKit.Check(false, "the parked profile is put back where it was", ex.Message);
            }
            finally { parkedProfile = null; }
        }

        // Unconditional: see above. A refusal is said, never swallowed - a
        // profile that stays is the very thing that broke these scenarios.
        private static void DropOwnProfile()
        {
            try
            {
                if (File.Exists(Settings.Path)) File.Delete(Settings.Path);
            }
            catch (Exception ex)
            {
                TestKit.Check(false, "no profile is left beside the exe when a scenario starts", ex.Message);
            }
        }

        private static void DropOldJournals()
        {
            for (int i = 0; i < written.Count; i++)
            {
                try { File.Delete(written[i]); }
                catch (Exception) { }
            }
            written.Clear();
        }

        // ==================================================================
        // The stand-in for Telegram
        // ==================================================================

        // A local HttpListener that answers the way Telegram does, keeps what
        // it was asked and hands back what the phone would send. Nothing of it
        // is ever printed except the method, a short piece of a form body and a
        // length: a document carries the journal, and the journal carries other
        // people's chat.
        private sealed class Bot
        {
            public const string Token = "111:E2E";
            public const string Chat = "424242";
            public const string Prefix = "http://127.0.0.1:8788/";
            // The id the typed reply carries, so a scenario can name the
            // message the program takes off his phone afterwards.
            public const int ReplyId = 777;

            private static readonly Regex CardButton =
                new Regex("\\{\"text\":\"(?<cap>[^\"]*)\",\"callback_data\":\"(?<data>[^\"]*)\"\\}");
            private static readonly Regex Offset = new Regex("offset=(-?\\d+)");

            private readonly object gate = new object();
            private readonly List<string[]> heard = new List<string[]>();   // { method, body, bytes }
            private readonly List<long> ids = new List<long>();
            private readonly List<string> pending = new List<string>();
            private readonly List<string[]> buttons = new List<string[]>();  // { caption, data }, the newest card
            private HttpListener listener;
            private Thread serve;
            private int nextMessage = 900;
            private long nextUpdate = 40;

            public string Start()
            {
                try
                {
                    listener = new HttpListener();
                    listener.Prefixes.Add(Prefix);
                    listener.Start();
                }
                catch (Exception ex)
                {
                    return "could not open " + Prefix + ": " + ex.Message
                        + " (another run of the suites may hold the port)";
                }
                serve = new Thread(Loop);
                serve.IsBackground = true;
                serve.Name = "e2e-telegram";
                serve.Start();
                return "";
            }

            public void Stop()
            {
                try { if (listener != null) listener.Stop(); }
                catch (Exception) { }
                try { if (listener != null) listener.Close(); }
                catch (Exception) { }
            }

            public void Clear()
            {
                lock (gate)
                {
                    heard.Clear();
                    ids.Clear();
                    pending.Clear();
                    buttons.Clear();
                }
            }

            private void Loop()
            {
                while (true)
                {
                    HttpListenerContext ctx;
                    try { ctx = listener.GetContext(); }
                    catch (Exception) { return; }
                    try { Answer(ctx); }
                    catch (Exception) { }
                }
            }

            private void Answer(HttpListenerContext ctx)
            {
                string path = ctx.Request.Url.AbsolutePath;
                int slash = path.LastIndexOf('/');
                string method = slash < 0 ? path : path.Substring(slash + 1);

                byte[] raw = ReadAll(ctx.Request.InputStream);
                bool multipart = (ctx.Request.ContentType ?? "")
                    .IndexOf("multipart/", StringComparison.OrdinalIgnoreCase) >= 0;
                // A document's bytes are the journal and a zip of pictures: only
                // the head of it is read, which is where chat_id and the caption
                // are, and the rest is counted, never decoded.
                int head = multipart ? Math.Min(raw.Length, 4096) : raw.Length;
                string body = Decode(Encoding.UTF8.GetString(raw, 0, head));

                string reply;
                lock (gate)
                {
                    heard.Add(new string[] { method, body, raw.Length.ToString(CultureInfo.InvariantCulture) });
                    if (method == "sendMessage" && body.IndexOf("inline_keyboard", StringComparison.Ordinal) >= 0)
                        ReadButtons(body);

                    if (method == "getUpdates") reply = Updates(body);
                    else if (method == "sendMessage" || method == "sendDocument")
                        reply = "{\"ok\":true,\"result\":{\"message_id\":"
                            + (++nextMessage).ToString(CultureInfo.InvariantCulture) + ",\"date\":1}}";
                    else reply = "{\"ok\":true,\"result\":true}";
                }

                byte[] data = Encoding.UTF8.GetBytes(reply);
                ctx.Response.ContentType = "application/json";
                ctx.Response.ContentLength64 = data.Length;
                ctx.Response.OutputStream.Write(data, 0, data.Length);
                ctx.Response.OutputStream.Close();
            }

            // Under gate. Everything the caller has confirmed goes; the rest is
            // handed over exactly as Telegram hands it over.
            private string Updates(string body)
            {
                long from = 0;
                Match m = Offset.Match(body);
                if (m.Success) long.TryParse(m.Groups[1].Value, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out from);
                for (int i = ids.Count - 1; i >= 0; i--)
                    if (ids[i] < from) { ids.RemoveAt(i); pending.RemoveAt(i); }

                var sb = new StringBuilder();
                sb.Append("{\"ok\":true,\"result\":[");
                for (int i = 0; i < pending.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    sb.Append(pending[i]);
                }
                sb.Append("]}");
                return sb.ToString();
            }

            // Under gate: the newest card's buttons replace the last one's.
            private void ReadButtons(string body)
            {
                buttons.Clear();
                foreach (Match m in CardButton.Matches(body))
                    buttons.Add(new string[] { m.Groups["cap"].Value, m.Groups["data"].Value });
            }

            public int Total()
            {
                lock (gate) return heard.Count;
            }

            public int Count(string method, string needle, bool card)
            {
                lock (gate)
                {
                    int n = 0;
                    for (int i = 0; i < heard.Count; i++)
                    {
                        if (heard[i][0] != method) continue;
                        if (card && heard[i][1].IndexOf("inline_keyboard", StringComparison.Ordinal) < 0) continue;
                        if (needle != "*" && heard[i][1].IndexOf(needle, StringComparison.Ordinal) < 0) continue;
                        n++;
                    }
                    return n;
                }
            }

            // What Telegram was asked, for a failure message. A document is
            // named and measured, never shown.
            public string Digest(int max)
            {
                lock (gate)
                {
                    var show = new List<string>();
                    for (int i = 0; i < heard.Count && show.Count < max; i++)
                    {
                        string one = heard[i][0];
                        if (one == "sendDocument") show.Add(one + " <" + heard[i][2] + " bytes>");
                        else show.Add(one + " " + Short(heard[i][1]));
                    }
                    if (heard.Count > show.Count) show.Add("... " + (heard.Count - show.Count) + " more");
                    return heard.Count == 0 ? "nothing" : string.Join(" | ", show.ToArray());
                }
            }

            private static string Short(string s)
            {
                string one = (s ?? "").Replace("\r", " ").Replace("\n", " ");
                return one.Length <= 120 ? one : one.Substring(0, 120) + "...";
            }

            // He presses a button on the newest card. The callback data is the
            // card's own, so a press this program cannot recognise could only
            // come from the program writing the card wrong.
            public bool Press(string caption, string chat, out string why)
            {
                why = "";
                string data;
                lock (gate) data = DataFrom(buttons, caption);
                if (data == null)
                {
                    lock (gate)
                    {
                        var caps = new List<string>();
                        for (int i = 0; i < buttons.Count; i++) caps.Add(buttons[i][0]);
                        why = buttons.Count == 0
                            ? "no card with buttons has reached Telegram yet"
                            : "no button \"" + caption + "\" on the newest card; it has: "
                                + string.Join(", ", caps.ToArray());
                    }
                    return false;
                }
                lock (gate)
                {
                    long id = ++nextUpdate;
                    ids.Add(id);
                    pending.Add("{\"update_id\":" + id.ToString(CultureInfo.InvariantCulture)
                        + ",\"callback_query\":{\"id\":\"cb" + id.ToString(CultureInfo.InvariantCulture)
                        + "\",\"data\":\"" + data + "\",\"from\":{\"id\":" + chat
                        + "},\"message\":{\"message_id\":" + nextMessage.ToString(CultureInfo.InvariantCulture)
                        + ",\"chat\":{\"id\":" + chat + ",\"type\":\"private\"},\"text\":\"card\"}}}");
                }
                return true;
            }

            public void Types(string text, string chat)
            {
                lock (gate)
                {
                    long id = ++nextUpdate;
                    ids.Add(id);
                    pending.Add("{\"update_id\":" + id.ToString(CultureInfo.InvariantCulture)
                        + ",\"message\":{\"message_id\":" + ReplyId.ToString(CultureInfo.InvariantCulture)
                        + ",\"chat\":{\"id\":" + chat + ",\"type\":\"private\"},\"text\":\""
                        + Esc(text) + "\"}}");
                }
            }

            private static string Esc(string s)
            {
                var sb = new StringBuilder();
                for (int i = 0; s != null && i < s.Length; i++)
                {
                    char c = s[i];
                    if (c == '"') sb.Append("\\\"");
                    else if (c == '\\') sb.Append("\\\\");
                    else if (c < ' ') sb.Append(' ');
                    else sb.Append(c);
                }
                return sb.ToString();
            }

            // The callback data behind a caption in a body the program posted;
            // null when that caption is not on it.
            public static string DataFor(string body, string caption)
            {
                var found = new List<string[]>();
                foreach (Match m in CardButton.Matches(body ?? ""))
                    found.Add(new string[] { m.Groups["cap"].Value, m.Groups["data"].Value });
                return DataFrom(found, caption);
            }

            private static string DataFrom(List<string[]> list, string caption)
            {
                for (int i = 0; i < list.Count; i++)
                    if (list[i][0] == caption) return list[i][1];
                return null;
            }

            public static string Decode(string body)
            {
                try { return Uri.UnescapeDataString(body == null ? "" : body); }
                catch (Exception) { return body == null ? "" : body; }
            }

            private static byte[] ReadAll(Stream s)
            {
                var ms = new MemoryStream();
                var buf = new byte[8192];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return ms.ToArray();
            }
        }
    }
}
