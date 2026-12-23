using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // End-to-end rounds for the phone side when TELEGRAM ITSELF REFUSES, offline.
    //
    // The same harness as E2EScenarios - the real MainForm on its own thread,
    // its watcher tailing a Client.txt written here, its sender typing into a
    // sink - with one thing added that only this area needs: Tg.Api is pointed
    // at a local HttpListener that answers the way Telegram answers, including
    // the three ways it refuses:
    //
    //   429       "Too Many Requests: retry after 5" with retry_after in the
    //             BODY and no Retry-After header, which is how Telegram rate
    //             limits a bot's chat;
    //   missing   400 "Bad Request: message to edit not found" - he deleted the
    //             round message by hand, or it aged past the 48 hours a bot may
    //             reach back;
    //   garbage   200 and a provider's HTML page instead of JSON - what a RU
    //             link to api.telegram.org answers when something in the middle
    //             decides to answer for it.
    //
    // Nothing reaches api.telegram.org: Tg.Api is a field for this very reason
    // and E2EHarness.Stop puts it back.
    //
    // Telegram is switched on the way the owner switches it on - by pressing
    // chkTg, the checkbox in Settings > Telegram - because the harness refuses
    // to open a window with it already on. POE_REDESIGN_TAB and
    // POE_SETTINGS_SECTION (the window's own dev aids) open the window on that
    // section so the checkbox is really pressable.
    //
    // THE NAME: the critic's batch asked for these scenarios inside
    // tests\E2ETelegramScenarios.cs, the file the first round of this wave
    // wrote. That file is not on feat/remote-pc-s1 yet, so this is a file of
    // its own, with a stand-in and two steps of its own and on another port, so
    // that the two can be merged without either touching the other.
    //
    // Every name and every message here is invented.
    //
    // Each scenario was first run with its "red:" line - a deliberately wrong
    // expectation - and went red; PCM_E2E_RED=1 runs those lines again.
    internal static class E2ETelegramScenarios2
    {
        // The stand-in. One listener for the whole file: a scenario clears what
        // it heard instead of opening another port.
        private static Bot bot;

        // The k-th "bot ..." step of a scenario wants the k-th such request OF
        // THAT SCENARIO. These counts are not the harness's "since the mark":
        // the stand-in's record is cleared when a scenario starts and the
        // harness's "mark" step does not touch it.
        private static readonly Dictionary<string, int> wanted = new Dictionary<string, int>();

        public static void RunAll()
        {
            // These three open no window - they build the form and read it, the
            // way the wiring suite does - so they run before the station guard
            // below and on any window station.
            TokenIsMaskedLikeTheKey();
            NoSuccessfulSendSaysFail();
            TheBoxLowersPartySlots();

            TestKit.Suite("E2E Telegram refusals: 429, \"message to edit not found\", a body that is not JSON");
            if (Environment.UserInteractive)
            {
                TestKit.Skip("every Telegram-refusal scenario", "this process is on an interactive window station ("
                    + E2EHarness.StationName() + "): the window would open on the owner's desktop - run the suites "
                    + "through tools\\quiet\\quiet.ps1");
                return;
            }

            bot = new Bot();
            string why = bot.Start();
            if (why.Length > 0)
            {
                TestKit.Check(false, "a stand-in for Telegram that can refuse opens on a local port", why);
                bot = null;
                return;
            }
            Console.WriteLine("      Telegram stands in at " + Bot.Prefix + ", token " + Bot.Token);

            try
            {
                foreach (E2EScenario sc in Scenarios()) E2EScript.Run(sc, Bugs);
                StepsOfThisArea();
            }
            finally
            {
                bot.Stop();
                bot = null;
                Environment.SetEnvironmentVariable("POE_REDESIGN_TAB", null);
                Environment.SetEnvironmentVariable("POE_SETTINGS_SECTION", null);
            }
        }

        // ==================================================================
        // Three readings of the window and the journal that need no round.
        // ==================================================================
        //
        // A field of the form, by name; and a click the way E2EHarness.Press
        // clicks - through the protected OnClick, which is what a ShadCheck
        // toggles on and what a ShadButton raises its Click from.
        private static object F(object o, string name)
        {
            System.Reflection.FieldInfo fi = o.GetType().GetField(name,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name + " on " + o.GetType().Name);
            return fi.GetValue(o);
        }

        private static void ClickIt(Control c)
        {
            c.GetType().GetMethod("OnClick", System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public)
                .Invoke(c, new object[] { EventArgs.Empty });
        }

        // The bot token used to be painted in clear on Settings > Telegram while the gateway key two
        // sections above it was masked and had a Show button of its own. It is the one secret that hands a
        // stranger the bot - and on 2026-12-23 a screenshot of that page cost a trip to BotFather.
        //
        // NOTHING HERE READS OR PRINTS EITHER VALUE: every check below is about the box's style and the
        // button beside it. A test that printed the token to prove it was hidden would be the leak.
        private static void TokenIsMaskedLikeTheKey()
        {
            TestKit.Suite("Settings: the bot token is masked, like the gateway key");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                ShadInput token = (ShadInput)F(f, "inpTgToken");
                ShadInput key = (ShadInput)F(f, "inpApiKey");
                TestKit.Ok(token != null && key != null, "both secret boxes exist");
                if (token == null || key == null) return;

                TestKit.Ok(key.Inner.UseSystemPasswordChar,
                    "the gateway key is masked - the pattern the token now copies");
                TestKit.Ok(token.Inner.UseSystemPasswordChar,
                    "and the bot token is masked too: a screenshot of this page cannot carry it");

                Panel tg = TestKit.SettingsSection(f, "Telegram");
                ShadButton show = tg == null ? null : TestKit.ButtonUnder(tg, "Show");
                TestKit.Ok(show != null, "the Telegram section has a Show button of its own");
                if (show == null) return;

                ClickIt(show);
                TestKit.Ok(!token.Inner.UseSystemPasswordChar && show.Text == "Hide",
                    "Show reveals it and turns into Hide, as the key's button does");
                ClickIt(show);
                TestKit.Ok(token.Inner.UseSystemPasswordChar && show.Text == "Show",
                    "and Hide puts it back");

                // The placeholder survives the mask: the kit paints its own cue (CueBox), so an empty box
                // still says what shape a token has.
                TestKit.Eq(token.Placeholder, "8123456789:AAH...",
                    "the empty box still shows what a token looks like");
            }
            finally { f.Dispose(); }
        }

        // «Сбоев телеграма» counts a TG row whose detail holds "fail" (src\Journal.cs). The detail of a
        // NOTICE that Telegram delivered perfectly used to be "send (failure line) ok", so every refusal the
        // program reported to his phone was counted as Telegram misbehaving: 12 against a true 10 on his own
        // 22 December, over-reporting on exactly the evenings something else went wrong.
        //
        // The details are not typed out here: they are READ OFF THE FORM'S OWN SOURCE and every one of them
        // is then run through the real Journal.Summarize. So the check is about what the program actually
        // writes, and the next detail named "...failed over..." cannot slip in either.
        private static void NoSuccessfulSendSaysFail()
        {
            TestKit.Suite("Telegram: a successfully sent line is not a Telegram failure");

            DateTime at = new DateTime(2026, 12, 22, 21, 0, 0);

            // The control first, so a summary that counts nothing at all cannot pass as a fix: a send that
            // really did not go through is still a failure of Telegram's.
            string[] control = { Journal.Line(at, Journal.Tg, MainForm.TgDetail("send (line)", false, "timeout")) };
            TestKit.Ok(Journal.Summarize(control).Contains("Сбоев телеграма: 1"),
                "a send that did not go through is a Telegram failure: " + One(Journal.Summarize(control)));

            string src = TestKit.FormSource();
            if (src == null)
            {
                TestKit.Skip("every ok detail the form writes", "no src\\Program.cs beside tests\\");
                return;
            }
            System.Text.RegularExpressions.MatchCollection ms = System.Text.RegularExpressions.Regex.Matches(src,
                @"TgDetail\(\s*(?:[A-Za-z0-9_]+\s*\?\s*)?""(?<a>[^""]*)""\s*(?::\s*""(?<b>[^""]*)""\s*)?,\s*(?<ok>true|false)\b");
            var details = new List<string>();
            foreach (System.Text.RegularExpressions.Match m in ms)
            {
                if (m.Groups["ok"].Value != "true") continue;
                string[] both = { "a", "b" };
                foreach (string g in both)
                    if (m.Groups[g].Success && !details.Contains(m.Groups[g].Value)) details.Add(m.Groups[g].Value);
            }
            TestKit.Walked(details.Count, 10, "the details the form writes with ok = true");

            var lines = new List<string>();
            var says = new List<string>();
            foreach (string what in details)
            {
                lines.Add(Journal.Line(at, Journal.Tg, MainForm.TgDetail(what, true, "")));
                if (what.IndexOf("fail", StringComparison.OrdinalIgnoreCase) >= 0) says.Add(what);
            }
            string summary = Journal.Summarize(lines.ToArray());
            TestKit.Ok(summary.Contains("Сбоев телеграма: 0"),
                "a day of nothing but successful sends is a day of no Telegram failures: " + One(summary));
            TestKit.Check(says.Count == 0, "and not one of those details holds \"fail\", which the summary counts",
                string.Join("; ", says.ToArray()));
        }

        // The automatic handover works with FOUR buyers and no more: the game's party holds six, the sixth
        // seat is the runner's, and he has to be in it while the owner still is to be made its leader. Party
        // slots is five out of the box, so ticking the box used to arm nothing at all and leave a refusal
        // reason behind. The owner's call on 2026-12-23: the box lowers the field and says so.
        private static void TheBoxLowersPartySlots()
        {
            TestKit.Suite("Settings: ticking the automatic handover lowers Party slots to four");

            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                // The two fours are pinned to each other: the one the page sets (MainForm.HandoverMaxSlots)
                // and the one the core refuses a fifth over (HandoverSettings.Ready). Neither can drift alone.
                int max = (int)F(f, "HandoverMaxSlots");
                HandoverSettings cfg = new HandoverSettings();
                cfg.RunnerAccount = "Runner#1234";
                cfg.RunnerChar = "Runnerman";
                cfg.Say = "%плачу Runnerman";
                cfg.Slots = max;
                TestKit.Eq(HandoverSettings.Ready(cfg), "", "the core takes the " + max + " the page sets");
                cfg.Slots = max + 1;
                TestKit.Ok(HandoverSettings.Ready(cfg).Length > 0,
                    "and refuses one more: " + HandoverSettings.Ready(cfg));

                ShadNumeric slots = (ShadNumeric)F(f, "numSlots");
                ShadCheck box = (ShadCheck)F(f, "chkAutoHandover");
                Label note = (Label)F(f, "lblHandoverSlots");
                TestKit.Ok(slots != null && box != null && note != null,
                    "the field, the box and the line that explains them exist");
                if (slots == null || box == null || note == null) return;
                TestKit.Eq(note.Text, "", "the line says nothing until there is something to say");

                // Five is what Party slots is out of the box (src\Program.cs, inviteSlots).
                TestKit.Eq(slots.Value, max + 1, "Party slots starts at " + (max + 1) + ", one too many");
                TestKit.Eq(F(f, "inviteSlots"), max + 1, "and the engine agrees with the field");
                slots.Value = max + 1;              // whatever a profile beside the exe may have said
                ClickIt(box);
                TestKit.Ok(box.Checked, "the box is ticked");
                TestKit.Eq(slots.Value, max, "Party slots came down to " + max);
                TestKit.Eq(F(f, "inviteSlots"), max, "and the engine was told, not just the field");
                TestKit.Ok(note.Text.Length > 0
                        && note.Text.IndexOf(max.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal) >= 0
                        && note.Text.IndexOf("бегун", StringComparison.Ordinal) >= 0,
                    "and the section says what it did and why: " + One(note.Text));
                // Its own Visible bit and a real rectangle inside the section: a line nobody can read is not
                // a line. (Control.Visible is false for every child of a form that was never shown.)
                TestKit.Ok(TestKit.OwnVisible(note) && note.Height > 0 && note.Width > 0
                        && TestKit.IsDescendant(note, TestKit.SettingsSection(f, "Party and screen")),
                    "on a line he can actually see, in the section the box is in");

                // He can put it back, and nothing undoes him: the handover then refuses as it did before.
                slots.Value = max + 1;
                TestKit.Eq(slots.Value, max + 1, "he can set the bigger number again - his field, his call");

                // And it keeps its hands off a number that is already small enough.
                ClickIt(box);                       // clear
                ClickIt(box);                       // tick again, over the bigger number
                TestKit.Eq(slots.Value, max, "ticking it again lowers it again");
                slots.Value = 2;
                ClickIt(box);                       // clear
                note.Text = "";
                ClickIt(box);                       // tick over two
                TestKit.Eq(slots.Value, 2, "two slots are left alone: only a bigger number is in the way");
                TestKit.Eq(note.Text, "", "and nothing is said when nothing was done");
            }
            finally { f.Dispose(); }
        }

        private static string One(string s)
        {
            return (s ?? "").Replace("\r", " ").Replace("\n", " ").Trim();
        }

        private static E2EScenario[] Scenarios()
        {
            return new E2EScenario[]
            {
                new E2EScenario("TG1. 429 on a question: it is reported not sent, nothing is left waiting for an answer",
                    Phone(true), false, Refused429Question),
                new E2EScenario("TG2. 429 on the round message: it is asked again, and how often it is asked again",
                    Phone(false), false, Refused429Round),
                new E2EScenario("TG3. \"message to edit not found\": one new round message, silent, and its id is kept",
                    Phone(false), false, EditNotFound),
                new E2EScenario("TG4. a body that is not JSON: the poller backs off, a refused send is reported",
                    Phone(true), false, NotJson)
            };
        }

        // What every scenario here starts from: the window open on Settings >
        // Telegram, the bot filled in but the switch still OFF (the harness
        // refuses a window with Telegram on; the scenario presses the box
        // itself), and Tg.Api at the stand-in instead of the harness's dead end.
        //
        // The chat id is a NEW one every scenario. The program keeps a stored
        // message id while the token and the chat are the same ("the two message
        // ids belong to one bot and one chat", MainForm.Settings.cs), and it
        // writes that id into poe-chat-macro.json beside the suite's exe as soon
        // as it creates a round message - so without a new chat the second
        // scenario would start by EDITING a message the first one sent. A new
        // chat makes the stored ids unadoptable, which is the program's own rule
        // doing the cleaning: this file never opens that profile.
        private static Action<Settings> Phone(bool questions)
        {
            return delegate(Settings s)
            {
                bot.Clear();
                lock (wanted) wanted.Clear();
                Environment.SetEnvironmentVariable("POE_REDESIGN_TAB", "2");        // Settings
                Environment.SetEnvironmentVariable("POE_SETTINGS_SECTION", "5");    // > Telegram
                Tg.Api = Bot.Prefix;                   // Start() set the dead end; this is the stand-in
                s.TgOn = false;
                s.TgToken = Bot.Token;
                s.TgChat = Bot.NextChat();
                s.TgQuestions = questions;
                s.TgDaily = false;
                s.TgSummaryDay = DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            };
        }

        // The program's bugs these scenarios found. A "known" step names one; it
        // is reported, never counted, and fails the day it passes.
        //
        // Empty since tg-429-hammered was fixed. That one said: a 429 did not
        // slow the round message down by one millisecond. Telegram answers
        // "Too Many Requests: retry after 5" and nothing read the number, so
        // the half-second clock tick re-asked sendMessage about twice a second
        // for as long as Telegram kept refusing - which is what makes Telegram
        // hold the chat longer. MainForm now keeps the moment Telegram asked
        // to be left until (tgQuietUntil, written by KeepTgWait off
        // Tg.RetryAfterMs) and no push before it asks again; TG2's last step
        // is what holds it to that.
        private static readonly Dictionary<string, string> Bugs = new Dictionary<string, string>();

        // ------------------------------------------------------------------ TG1
        //
        // The question is the one thing here the owner cannot get back: the
        // whisper is in the game's log, the program decided it cannot answer it,
        // and if the card never reaches his phone nobody will ever look at it.
        // So it has to be REPORTED - in the journal and on the page - and it
        // must not be left sitting in the window's own waiting list, where a
        // line he types for something else would be matched to it.

        private static readonly string[] Refused429Question =
        {
            "refuse    429 sendMessage",
            "press     chkTg",
            "field     tgStatusId = 0",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "// a whisper the word list can name as a question but has no answer for",
            "log       @From Buyer1: а печеньки будут?",
            "journal   TG send (question) failed: Too Many Requests: retry after 5   within 12000",
            "// reported, not silently forgotten: the page says so, in his own words",
            "bot       says lblTg вопрос не ушёл        within 10000",
            "// and nothing is left waiting: a line he types later cannot be taken for its answer",
            "bot       waiting 0                        within 10000",
            "// there was nothing on his phone to take away either",
            "bot       most deleteMessage * 0           for 1",
            "// the poller is listening all the same - a refused send does not stop it reading",
            "journal   TG poller: dropped               within 15000",
            "// and the typing does not care what Telegram thinks",
            "log       @From Buyer2: +",
            "typed     /invite Buyer2                   within 12000",
            "settle                                     within 12000",
            "// and when the 429 reaches the listening side too, the poller waits its ten",
            "// seconds (ErrorBackoffMs) instead of asking again at once",
            "refuse    429 getUpdates",
            "journal   TG poll failed: Too Many Requests: retry after 5   within 15000",
            "bot       rate getUpdates * 0              for 3000",
            "red:      journal TG send (question) ok    within 2000",
            "nojournal TG send (question) ok",
            "press     btnStop",
            "journal   TG poller: stop                  within 15000",
            "stopped                                    within 10000"
        };

        // ------------------------------------------------------------------ TG2
        //
        // The round message under the same refusal, with the questions off so
        // that nothing but the round message talks to Telegram and the rate can
        // be measured. Asking again is RIGHT - the message would otherwise stop
        // updating for the rest of the round; asking again twice a second was
        // the bug, and the wait Telegram itself names is what the last step
        // holds the program to.

        private static readonly string[] Refused429Round =
        {
            "refuse    429 sendMessage",
            "press     chkTg",
            "field     tgStatusId = 0",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "journal   TG send (round message) failed: Too Many Requests: retry after 5   within 8000",
            "// it does not latch the failure off: the next tick asks again, which is what he wants",
            "journal   TG send (round message) failed: Too Many Requests: retry after 5   within 8000",
            "// and nothing of the cycle waits for Telegram",
            "settle                                     within 10000",
            "typed     /trade 2 en                      within 20000",
            "red:      journal TG send (round message) ok   within 2000",
            "nojournal TG send (round message) ok",
            "// Telegram asked for five seconds and gets them: whatever the clock tick",
            "// does, no more than one attempt can fall inside any three of them.",
            "bot       rate sendMessage * 1                 for 3000"
        };

        // ------------------------------------------------------------------ TG3
        //
        // The round message is gone from his chat - he deleted it himself, or it
        // aged past the 48 hours. Tg.Gone reads "message to edit not found" and
        // the program starts a new one (MainForm.Telegram.cs, the "edit: the
        // message is gone" line). What matters afterwards is that it started
        // exactly ONE, that it did not buzz his phone with it, and that it kept
        // the new id - a lost id means the next round sends a third message that
        // nothing can ever edit or delete.

        private static readonly string[] EditNotFound =
        {
            "press     chkTg",
            "field     tgStatusId = 0",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "bot       sent Круг идёт                   within 10000",
            "journal   TG send (round message) ok       within 10000",
            "// the message the program just created is the stand-in's 901st",
            "field     tgStatusId = 901",
            "// and now it is gone from his chat",
            "refuse    missing editMessageText",
            "mark",
            "press     btnStop",
            "// Stop rewrites the round message: the edit goes to 901 and is refused",
            "bot       edited message_id=901            within 12000",
            "journal   TG edit: the message is gone, sending a new one   within 12000",
            "// so a new one is sent - once, and not once per attempt",
            "bot       sent Круг остановлен             within 12000",
            "journal   TG send (round message) ok       within 12000",
            "bot       most sendMessage * 2             for 2500",
            "// and it does not buzz: the round message is silent even when it is re-created",
            "bot       most sendMessage disable_notification=false 0   for 1",
            "// the new message is the one it edits from now on - the id was kept, not lost",
            "refuse    nothing",
            "mark",
            "press     btnStart",
            "red:      bot most sendMessage * 1         for 1",
            "bot       edited message_id=902            within 12000",
            "bot       most sendMessage * 2             for 2000",
            "press     btnStop",
            "stopped                                    within 10000"
        };

        // ------------------------------------------------------------------ TG4
        //
        // Something in the middle answers for Telegram with a page of HTML. The
        // program's own reader asks for "ok":true and finds none, so every call
        // reads as "Telegram отказал" - a sentence that tells him the truth
        // without pretending to know more. The poller is the part that must not
        // turn that into a hot loop: it backs off ten seconds (ErrorBackoffMs)
        // instead of asking again at once.

        private static readonly string[] NotJson =
        {
            "refuse    garbage getUpdates",
            "press     chkTg",
            "press     btnStart",
            "typed     /trade 1 en                      within 6000",
            "bot       sent Круг идёт                   within 10000",
            "// only the listening side is broken: the question still reaches his phone",
            "log       @From Buyer4: а кофе будет?",
            "bot       card а кофе будет?               within 12000",
            "journal   TG send (question) ok            within 12000",
            "bot       waiting 1                        within 12000",
            "// what comes back from getUpdates is a page, not JSON. The poller says so",
            "journal   TG poll failed: Telegram отказал within 15000",
            "// and then it waits instead of spinning: not one more poll for three seconds",
            "bot       rate getUpdates * 0              for 3000",
            "// the watcher kept reading and the sender kept typing through all of it",
            "log       @From Buyer5: +",
            "typed     /invite Buyer5                   within 12000",
            "settle                                     within 12000",
            "// nothing was ever read off that page: no update of his was acted on",
            "red:      journal TG poller: dropped       within 2000",
            "nojournal TG poller: dropped",
            "// the same page in place of a send: the question is reported, not forgotten",
            "mark",
            "refuse    garbage sendMessage",
            "log       @From Buyer6: а шарики будут?",
            "journal   TG send (question) failed: Telegram отказал   within 12000",
            "bot       says lblTg вопрос не ушёл        within 12000",
            "// and the waiting list did not grow by it: only the card that really is on",
            "// his phone is still waiting, so the next line he types there can only be",
            "// the answer to that one",
            "bot       waiting 1                        within 12000",
            "press     btnStop",
            "journal   TG poller: stop                  within 15000",
            "stopped                                    within 10000"
        };

        // ==================================================================
        // The two steps this area adds, and their own test
        // ==================================================================
        //
        // Dispatched from E2EScript.Do:
        //
        //   bot <what> ... within/for <ms>     waits on the stand-in
        //       sent <text>        a sendMessage whose body holds the text
        //       card <text>        a sendMessage with buttons, holding the text
        //       edited <text>      editMessageText
        //       deleted <text>     deleteMessage
        //       polled <text>      getUpdates
        //       says <field> <text>        the note in that field of MainForm says it
        //       waiting <n>                the window holds n unanswered questions
        //       most <what> [<text>] <n>   never more than n such requests in this scenario
        //       rate <what> [<text>] <n>   no more than n such requests ARRIVE in that window
        //       quiet                      nothing at all reached Telegram
        //
        //   refuse <mode> <method>             how the stand-in answers that method from now on
        //       429 <method>       429, "Too Many Requests: retry after 5", retry_after in the
        //                          body and NO Retry-After header, as Telegram sends it
        //       missing <method>   400 "Bad Request: message to edit not found"
        //       garbage <method>   200 and a provider's HTML page instead of JSON
        //       nothing            every method is answered properly again
        //
        // A text of "*", or no text at all, matches any body. <what> may also be
        // the API name itself ("sendMessage"), which is how a ceiling over every
        // send is written.
        internal static bool Step(E2EHarness h, E2EStep st, out string detail)
        {
            detail = "";
            string arg = (st.Arg ?? "").Trim();
            int sp = arg.IndexOf(' ');
            string what = sp < 0 ? arg : arg.Substring(0, sp);
            string rest = sp < 0 ? "" : arg.Substring(sp + 1).Trim();

            if (st.Verb == "bot") return BotStep(h, st, what, rest, out detail);
            if (st.Verb == "refuse") return RefuseStep(h, what, rest, out detail);
            detail = "\"" + st.Verb + "\" is not one of this area's steps";
            return false;
        }

        private static readonly string[] Methods =
        {
            "sendMessage", "editMessageText", "editMessageReplyMarkup", "deleteMessage",
            "answerCallbackQuery", "getUpdates", "sendDocument"
        };

        private static readonly string[] Modes = { "429", "missing", "garbage" };

        private static bool RefuseStep(E2EHarness h, string mode, string rest, out string detail)
        {
            detail = "";
            if (mode == "nothing")
            {
                if (rest.Length > 0) { detail = "\"refuse nothing\" takes no method: it clears them all"; return false; }
                if (!Live(h, out detail)) return false;
                bot.Heal();
                return true;
            }
            if (Array.IndexOf(Modes, mode) < 0)
            {
                detail = "no \"refuse " + mode + "\" mode (" + string.Join(", ", Modes) + ", nothing)";
                return false;
            }
            if (Array.IndexOf(Methods, rest) < 0)
            {
                detail = "\"refuse " + mode + "\" wants one of Telegram's methods, not \"" + rest + "\" ("
                    + string.Join(", ", Methods) + ")";
                return false;
            }
            if (!Live(h, out detail)) return false;
            bot.Refuse(rest, mode);
            return true;
        }

        private static bool BotStep(E2EHarness h, E2EStep st, string what, string rest, out string detail)
        {
            detail = "";
            switch (what)
            {
                case "sent":
                case "card":
                case "edited":
                case "deleted":
                case "polled":
                case "says":
                case "waiting":
                case "most":
                case "rate":
                case "quiet":
                    break;
                default:
                    detail = "no \"bot " + what + "\" step";
                    return false;
            }

            // Each branch reads its own words FIRST and only then asks for the
            // window: a step written wrongly must say so, not blame the window.
            if (what == "quiet")
            {
                if (!Live(h, out detail)) return false;
                int from = bot.Total();
                bool moved = h.WaitUntil(delegate { return bot.Total() > from; }, st.Ms);
                detail = moved ? "Telegram was asked for something: " + bot.Digest(6) : "";
                return !moved;
            }
            if (what == "says") return Says(h, st, rest, out detail);
            if (what == "waiting") return StillWaiting(h, st, rest, out detail);
            if (what == "most" || what == "rate") return Ceiling(h, st, what == "rate", rest, out detail);

            if (!Live(h, out detail)) return false;
            string method = Method(what);
            string needle = rest.Length == 0 ? "*" : rest;
            bool card = what == "card";
            int k = Want("bot|" + what + "|" + needle);
            bool ok = h.WaitUntil(delegate { return bot.Count(method, needle, card) >= k; }, st.Ms);
            detail = ok ? "" : "wanted it " + k + " time(s), heard " + bot.Count(method, needle, card)
                + "; Telegram was asked: " + bot.Digest(8);
            return ok;
        }

        // The note in a field of MainForm - lblTg is where the Telegram section
        // tells him what happened - read on the window's own thread.
        private static bool Says(E2EHarness h, E2EStep st, string rest, out string detail)
        {
            detail = "";
            int gap = rest.IndexOf(' ');
            if (gap < 0) { detail = "\"bot says\" wants a field and a text"; return false; }
            string field = rest.Substring(0, gap);
            string want = rest.Substring(gap + 1).Trim();
            if (!Live(h, out detail)) return false;
            bool said = h.WaitUntil(delegate
            {
                string now = NoteText(h, field);
                return now != null && now.IndexOf(want, StringComparison.Ordinal) >= 0;
            }, st.Ms);
            detail = said ? "" : field + " says: " + (NoteText(h, field) ?? "(not a control)");
            return said;
        }

        // How many questions the window is still waiting on. A question whose
        // card never reached Telegram must not stay on this list: the next line
        // he types in the bot chat would be taken for its answer.
        private static bool StillWaiting(E2EHarness h, E2EStep st, string rest, out string detail)
        {
            detail = "";
            int n;
            if (!int.TryParse(rest, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                detail = "\"bot waiting\" wants a number";
                return false;
            }
            if (!Live(h, out detail)) return false;
            bool ok = h.WaitUntil(delegate { return Pending(h) == n; }, st.Ms);
            detail = ok ? "" : "the window holds " + Pending(h) + " unanswered question(s)";
            return ok;
        }

        // most: never more than n such requests in the whole scenario.
        // rate: no more than n such requests arrive while this step waits.
        private static bool Ceiling(E2EHarness h, E2EStep st, bool window, string rest, out string detail)
        {
            detail = "";
            int sp = rest.IndexOf(' ');
            if (sp < 0) { detail = "\"bot " + (window ? "rate" : "most") + "\" wants \"<what> [<text>] <n>\""; return false; }
            string word = rest.Substring(0, sp);
            string tail = rest.Substring(sp + 1).Trim();
            int last = tail.LastIndexOf(' ');
            string number = last < 0 ? tail : tail.Substring(last + 1).Trim();
            string needle = last < 0 ? "*" : tail.Substring(0, last).Trim();
            if (needle.Length == 0) needle = "*";
            int n;
            if (!int.TryParse(number, NumberStyles.Integer, CultureInfo.InvariantCulture, out n))
            {
                detail = "\"bot " + (window ? "rate" : "most") + "\" wants a number last, not \"" + number + "\"";
                return false;
            }
            // A ceiling over a method nobody has - a typo - would count nothing
            // and pass for ever, which is the one way a step here could lie.
            string method = Method(word);
            if (method.Length == 0 && Array.IndexOf(Methods, word) >= 0) method = word;   // an API name spelled out
            if (method.Length == 0)
            {
                detail = "\"bot " + (window ? "rate" : "most") + "\" counts a step word (sent, card, edited, deleted, "
                    + "polled) or one of Telegram's methods, not \"" + word + "\"";
                return false;
            }
            if (!Live(h, out detail)) return false;
            bool card = word == "card";
            int from = window ? bot.Count(method, needle, card) : 0;
            System.Diagnostics.Stopwatch sw = System.Diagnostics.Stopwatch.StartNew();
            bool over = h.WaitUntil(delegate { return bot.Count(method, needle, card) - from > n; }, st.Ms);
            if (!over) return true;
            detail = (window ? "arrived " : "heard ") + (bot.Count(method, needle, card) - from) + " time(s) after "
                + sw.ElapsedMilliseconds + " ms of " + st.Ms + ", wanted at most " + n
                + "; Telegram was asked: " + bot.Digest(10);
            return false;
        }

        private static bool Live(E2EHarness h, out string detail)
        {
            detail = "";
            if (bot == null) { detail = "the stand-in for Telegram is not running"; return false; }
            if (h == null) { detail = "no window"; return false; }
            return true;
        }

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

        // The window's own question list, read through the program's own call;
        // -1 when the window is gone.
        private static int Pending(E2EHarness h)
        {
            try
            {
                Form f = E2EHarness.F(h, "form") as Form;
                if (f == null || f.IsDisposed) return -1;
                object questions = E2EHarness.F(f, "questions");
                if (questions == null) return -1;
                Array all = (Array)E2EHarness.Call(questions, "Expired", DateTime.MaxValue);
                return all == null ? -1 : all.Length;
            }
            catch (Exception) { return -1; }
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
                case "deleted": return "deleteMessage";
                case "polled": return "getUpdates";
            }
            return "";
        }

        // The steps above, held to what they promise, and the two readings every
        // scenario here rests on: that the program takes each refusal down the
        // branch the scenario says it does, and that the three whispers really
        // are questions the word list cannot answer.
        private static void StepsOfThisArea()
        {
            TestKit.Suite("E2E Telegram refusals: the two steps this area adds");
            string error;

            E2EStep timed = E2EStep.Parse("bot sent Круг идёт within 4000", out error);
            TestKit.Ok(timed != null && timed.Verb == "bot" && timed.Ms == 4000 && timed.Arg == "sent Круг идёт",
                "\"bot\" is a timed step of the script, and its limit is read off the end");
            E2EStep untimed = E2EStep.Parse("refuse 429 sendMessage", out error);
            TestKit.Ok(untimed != null && untimed.Verb == "refuse" && untimed.Arg == "429 sendMessage",
                "\"refuse\" is an untimed one");
            TestKit.Ok(E2EStep.Parse("bot sent Круг идёт", out error) == null && error.Length > 0,
                "a \"bot\" step without a limit is refused: " + error);

            string detail;
            TestKit.Ok(!Step(null, E2EStep.Parse("bot flown x within 10", out error), out detail)
                && detail.IndexOf("flown", StringComparison.Ordinal) >= 0,
                "a sub-word nobody wrote fails and names itself: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("refuse sulks sendMessage", out error), out detail)
                && detail.IndexOf("sulks", StringComparison.Ordinal) >= 0,
                "and so does a refusal nobody wrote: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("refuse 429 sendMessages", out error), out detail)
                && detail.IndexOf("sendMessages", StringComparison.Ordinal) >= 0,
                "a method Telegram does not have is named too, not quietly armed: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("bot most within 10", out error), out detail)
                && detail.Length > 0, "\"bot most\" wants a what and a number: " + detail);
            TestKit.Ok(!Step(null, E2EStep.Parse("bot rate sendMessage lots for 10", out error), out detail)
                && detail.IndexOf("lots", StringComparison.Ordinal) >= 0,
                "and the number really has to be one: " + detail);
            // The one way a step here could lie: a ceiling over a method that
            // does not exist counts nothing and passes for ever.
            TestKit.Ok(!Step(null, E2EStep.Parse("bot most sendMessge 1 for 10", out error), out detail)
                && detail.IndexOf("sendMessge", StringComparison.Ordinal) >= 0,
                "a ceiling over a method nobody has is refused, not quietly kept: " + detail);

            // Which branch of the program each refusal takes. The scenarios are
            // written around these three readings; if Tg ever reads them
            // differently, this says so before a scenario turns mysterious.
            TestKit.Ok(Tg.Gone("Bad Request: message to edit not found"),
                "\"message to edit not found\" is a message that is GONE: the program starts a new one");
            TestKit.Ok(!Tg.Gone("Too Many Requests: retry after 5") && !Tg.Unchanged("Too Many Requests: retry after 5")
                && !Tg.Conflicted("Too Many Requests: retry after 5"),
                "a 429 is none of gone, unchanged or conflicted: it is a plain failure and is reported as one");
            TestKit.Ok(!Tg.Gone("Telegram отказал") && !Tg.Conflicted("Telegram отказал"),
                "and so is the sentence a body that is not JSON comes back as");

            string[] questions = { "а печеньки будут?", "а кофе будет?", "а шарики будут?" };
            for (int i = 0; i < questions.Length; i++)
            {
                Verdict v = Classifier.ByWords(Vocabulary.Default(), new string[0], questions[i]);
                TestKit.Ok(v.Label == ChatLabel.Question && !TopicId.IsAnswerable(v.Topic),
                    "\"" + questions[i] + "\" is a question the word list cannot answer, so it goes to the phone"
                    + " (label " + v.Label + ", topic " + (v.Topic ?? "") + ")");
            }
        }

        // ==================================================================
        // The stand-in for Telegram, and its three refusals
        // ==================================================================
        //
        // A local HttpListener that answers the way Telegram does and can be
        // told to refuse one method at a time. Nothing of a request is ever
        // printed but the method and a short piece of a form body: what the
        // program posts carries other people's chat.
        private sealed class Bot
        {
            public const string Token = "t-e2e-refusals";
            // Not the first round's port (8788): the two files must be able to
            // run in one process, and two runs of this suite in two worktrees
            // must not take each other's port either - hence the list.
            private static readonly int[] Ports = { 8761, 8762, 8763, 8764, 8765, 8766, 8767, 8768 };

            public static string Prefix = "";
            // A new chat every scenario - see Phone() for why.
            private static int chatSeed = 7100000;
            public static string Chat = "";

            public static string NextChat()
            {
                Chat = (++chatSeed).ToString(CultureInfo.InvariantCulture);
                return Chat;
            }

            private readonly object gate = new object();
            private readonly List<string[]> heard = new List<string[]>();            // { method, body }
            private readonly Dictionary<string, string> refusing = new Dictionary<string, string>();
            private HttpListener listener;
            private Thread serve;
            private int nextMessage = 900;

            public string Start()
            {
                string last = "nothing was tried";
                for (int i = 0; i < Ports.Length && listener == null; i++)
                {
                    string prefix = "http://127.0.0.1:" + Ports[i].ToString(CultureInfo.InvariantCulture) + "/";
                    try
                    {
                        HttpListener one = new HttpListener();
                        one.Prefixes.Add(prefix);
                        one.Start();
                        listener = one;
                        Prefix = prefix;
                    }
                    catch (Exception ex) { last = prefix + " - " + ex.Message; }
                }
                if (listener == null)
                    return "no local port could be opened for the stand-in (last tried " + last
                        + "; another run of the suites may hold them)";
                serve = new Thread(Loop);
                serve.IsBackground = true;
                serve.Name = "e2e-telegram-refusals";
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

            // A scenario starts with a stand-in that refuses nothing, remembers
            // nothing, and whose first message id is 901 again.
            public void Clear()
            {
                lock (gate)
                {
                    heard.Clear();
                    refusing.Clear();
                    nextMessage = 900;
                }
            }

            public void Refuse(string method, string mode)
            {
                lock (gate) refusing[method] = mode;
            }

            public void Heal()
            {
                lock (gate) refusing.Clear();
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
                int head = multipart ? Math.Min(raw.Length, 4096) : raw.Length;
                string body = Decode(Encoding.UTF8.GetString(raw, 0, head));

                string reply;
                int status = 200;
                string type = "application/json";
                lock (gate)
                {
                    heard.Add(new string[] { method, body });
                    string mode;
                    refusing.TryGetValue(method, out mode);
                    if (string.IsNullOrEmpty(mode)) reply = Granted(method);
                    else reply = Refusal(mode, out status, out type);
                }

                byte[] data = Encoding.UTF8.GetBytes(reply);
                ctx.Response.StatusCode = status;
                ctx.Response.StatusDescription = Reason(status);
                ctx.Response.ContentType = type;
                ctx.Response.ContentLength64 = data.Length;
                ctx.Response.OutputStream.Write(data, 0, data.Length);
                ctx.Response.OutputStream.Close();
            }

            // Under gate.
            private string Granted(string method)
            {
                if (method == "getUpdates") return "{\"ok\":true,\"result\":[]}";
                if (method == "sendMessage" || method == "sendDocument")
                    return "{\"ok\":true,\"result\":{\"message_id\":"
                        + (++nextMessage).ToString(CultureInfo.InvariantCulture) + ",\"date\":1}}";
                return "{\"ok\":true,\"result\":true}";
            }

            // Telegram's three refusals, written as Telegram writes them.
            //
            // 429 carries the wait in the BODY (parameters.retry_after) and in
            // nothing else: this answer has no Retry-After header on purpose,
            // because Telegram does not always send one and the program reads
            // no headers at all.
            private static string Refusal(string mode, out int status, out string type)
            {
                switch (mode)
                {
                    case "429":
                        status = 429;
                        type = "application/json";
                        return "{\"ok\":false,\"error_code\":429,\"description\":\"Too Many Requests: retry after 5\""
                            + ",\"parameters\":{\"retry_after\":5}}";
                    case "missing":
                        status = 400;
                        type = "application/json";
                        return "{\"ok\":false,\"error_code\":400,\"description\":\"Bad Request: message to edit not found\"}";
                    case "garbage":
                        // 200 and a page: a stub answering for api.telegram.org
                        // from somewhere in the middle. No "ok", no JSON at all.
                        status = 200;
                        type = "text/html; charset=utf-8";
                        return "<html><head><title>503 Service Unavailable</title></head><body>"
                            + "<h1>The gateway could not reach the service.</h1></body></html>";
                }
                status = 200;
                type = "application/json";
                return "{\"ok\":true,\"result\":true}";
            }

            private static string Reason(int status)
            {
                if (status == 429) return "Too Many Requests";
                if (status == 400) return "Bad Request";
                return "OK";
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

            // What Telegram was asked, for a failure message.
            public string Digest(int max)
            {
                lock (gate)
                {
                    List<string> show = new List<string>();
                    for (int i = 0; i < heard.Count && show.Count < max; i++)
                        show.Add(heard[i][0] + " " + Short(heard[i][1]));
                    if (heard.Count > show.Count) show.Add("... " + (heard.Count - show.Count) + " more");
                    return heard.Count == 0 ? "nothing" : string.Join(" | ", show.ToArray());
                }
            }

            private static string Short(string s)
            {
                string one = (s ?? "").Replace("\r", " ").Replace("\n", " ");
                return one.Length <= 100 ? one : one.Substring(0, 100) + "...";
            }

            public static string Decode(string body)
            {
                try { return Uri.UnescapeDataString(body == null ? "" : body); }
                catch (Exception) { return body == null ? "" : body; }
            }

            private static byte[] ReadAll(Stream s)
            {
                MemoryStream ms = new MemoryStream();
                byte[] buf = new byte[8192];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                return ms.ToArray();
            }
        }
    }
}
