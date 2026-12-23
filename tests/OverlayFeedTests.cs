using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Serialization.Json;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The overlay's chat feed reads the same tail of the game log as the
    // auto-invite: one reader of the file, two consumers of its lines.
    //
    // Somebody is playing on the machine these run on, so this file is
    // stricter than the wiring suite. A real watcher thread is only ever
    // started here with the auto-invite OFF, where the loop hands every line to
    // the feed and does nothing else. Whatever needs the auto-invite ON beside
    // a running tail is driven against a parked stand-in thread, so the polls
    // that look at the screen and move the mouse cannot be reached from here.
    // No form is shown, no worker is launched, nothing is typed.
    internal static class OverlayFeedTests
    {
        // ---- the wiring suite's reflection helpers; they are private there ----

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

        // Assigning Checked raises nothing; only a click does.
        private static void Click(ShadCheck box)
        {
            MethodInfo mi = typeof(ShadCheck).GetMethod("OnClick",
                BindingFlags.Instance | BindingFlags.NonPublic);
            mi.Invoke(box, new object[] { EventArgs.Empty });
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

        private static string TestsDir([CallerFilePath] string here = "")
        {
            return Path.GetDirectoryName(here);
        }

        private static string Src(string name)
        {
            // MainForm's whole source: Program.cs and its other partial files.
            if (name == "Program.cs") return TestKit.FormSource();
            string path = Path.Combine(Path.Combine(TestsDir(), ".." + Path.DirectorySeparatorChar + "src"), name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        // One method body, from its signature to the brace that closes it.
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
        // mistaken for code.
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

        // ---- what this file adds ----------------------------------------------

        // A missing field is a FAIL here, not a throw: these read LogTail's and
        // the pool's own state, and a rename there must not take the suite down.
        private static bool TryF(object o, string name, out object value)
        {
            value = null;
            if (o == null) return false;
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) return false;
            value = fi.GetValue(o);
            return true;
        }

        // Waits on a condition, never on a guess: back as soon as it holds,
        // false when the deadline passes first.
        private static bool WaitFor(Func<bool> holds, int deadlineMs)
        {
            Stopwatch sw = Stopwatch.StartNew();
            while (true)
            {
                if (holds()) return true;
                if (sw.ElapsedMilliseconds >= deadlineMs) return false;
                Thread.Sleep(15);
            }
        }

        private const int Patience = 5000;

        // A form as the wiring suite builds them - never shown, no handle, no
        // worker - with every switch that could look at the screen, move the
        // mouse or reach the network forced off, whatever a settings file left
        // beside the test exe may say.
        private static MainForm QuietForm()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Call(f, "StopWatcher", (object)null);
                SetF(f, "inviteOn", false);
                ((ShadCheck)F(f, "chkInvite")).Checked = false;
                SetF(f, "screenOn", false);
                SetF(f, "inviteBackOn", false);
                SetF(f, "tgOn", false);
                SetF(f, "tgDaily", false);
                SetF(f, "tgQuestions", false);
                SetF(f, "apiOn", false);
            }
            catch (Exception)
            {
                // A name that is no longer there: the form is not handed out
                // half quietened.
                Retire(f);
                throw;
            }
            return f;
        }

        // Everything a test here may have started is stopped and waited out
        // before the form goes: Dispose alone leaves a watcher thread running.
        // Each step stands on its own. This runs in a finally, often after
        // the test has already thrown, and one name that is no longer there
        // must not leave a thread reading behind it.
        private static void Retire(MainForm f)
        {
            if (f == null) return;
            object held;
            Thread t = TryF(f, "watcher", out held) ? held as Thread : null;
            try { SetF(f, "inviteOn", false); } catch (Exception) { }
            try { f.SetFeedWanted(false); } catch (Exception) { }
            try { Call(f, "StopWatcher", (object)null); } catch (Exception) { }
            if (t != null) WaitFor(delegate() { return !t.IsAlive; }, Patience);
            f.Dispose();
        }

        // A test that throws is a failed test, not a dead run. F, SetF and Call
        // throw on a name that is not there, and nothing above RunAll catches:
        // one private field renamed on another branch would end the whole
        // process - every suite after this one unrun, and no line at the end
        // to say how any of it went.
        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            try { test(); }
            catch (Exception ex)
            {
                TestKit.Check(false, "the test ran to its end", Why(ex));
            }
        }

        // On one line, and out of the wrapper reflection puts round whatever
        // the method it called has thrown.
        private static string Why(Exception ex)
        {
            while (ex is TargetInvocationException && ex.InnerException != null) ex = ex.InnerException;
            return ex.GetType().Name + ": " + ex.Message.Replace("\r", " ").Replace("\n", " ");
        }

        // A stand-in for the game's Client.txt, with a little history in it.
        private static string TempLog()
        {
            string path = Path.Combine(Path.GetTempPath(),
                "poe-overlay-test-" + Guid.NewGuid().ToString("N") + ".txt");
            File.WriteAllText(path, Line("#Buyer_Zero: an old line") + Line("#Buyer_Zero: another"));
            return path;
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }

        // The way the game writes one: a stamp, two ids, the source, the message.
        private static string Line(string message)
        {
            return "2026/12/22 21:14:05 123456789 cff945b9 [INFO Client 12345] " + message + "\r\n";
        }

        private static void Append(string path, string s)
        {
            using (FileStream fs = new FileStream(path, FileMode.Append, FileAccess.Write,
                FileShare.ReadWrite | FileShare.Delete))
            {
                byte[] b = Encoding.UTF8.GetBytes(s);
                fs.Write(b, 0, b.Length);
            }
        }

        // The watcher's own LogTail. Its first read only finds the end of the
        // file, so a line written before that is history and is never handed
        // out: a test has to see it primed before it appends anything.
        private static bool TailPrimed(MainForm f)
        {
            object primed;
            return TryF(F(f, "tail"), "_primed", out primed) && (bool)primed;
        }

        // How far into the file the tail has read; -1 when that cannot be told.
        private static long TailPos(MainForm f)
        {
            object pos;
            return TryF(F(f, "tail"), "_pos", out pos) ? (long)pos : -1L;
        }

        private static bool TailReadAll(MainForm f, string path)
        {
            return TailPos(f) == new FileInfo(path).Length;
        }

        private static bool PoolIdle(MainForm f)
        {
            object threads, waiting;
            if (!TryF(f, "poolThreads", out threads) || !TryF(f, "pending", out waiting)) return false;
            return (int)threads == 0 && ((ICollection)waiting).Count == 0;
        }

        // What TheScreenAndTheMouseStayBehindTheSwitch found, and it runs
        // first: 1 when the source shows the polls behind the switch, -1 when
        // it shows them outside it, 0 when there is no source to look at. A
        // real watcher thread is started from this file only on a 1 - with the
        // auto-invite off, that question is the whole reason a running loop
        // cannot look at the screen or move the mouse.
        private static int pollsBehindTheSwitch;

        private static bool RealWatcherAllowed(string what)
        {
            if (pollsBehindTheSwitch > 0) return true;
            if (pollsBehindTheSwitch == 0)
                TestKit.Skip(what, "no source tree to show the polls are behind the switch");
            else
                TestKit.Check(false, what,
                    "not run: no real watcher thread while the polls are outside the switch");
            return false;
        }

        // What StartWatcherMakesNoThreadUnasked found, and it runs second: 1
        // when StartWatcher's own text shows it leaving, before the one place
        // it makes a thread, both for a log that is not there and for a tail
        // that already runs; -1 when it does not; 0 with no source to look at.
        // The two tests that tick the auto-invite click only on a 1.
        private static int startIsGuarded;

        private static bool TickingAllowed(string what)
        {
            if (startIsGuarded > 0) return true;
            if (startIsGuarded == 0)
                TestKit.Skip(what, "no source tree to show what StartWatcher does with a ticked auto-invite");
            else
                TestKit.Check(false, what,
                    "not run: the auto-invite is not ticked while StartWatcher could make a thread for it");
            return false;
        }

        // After every click that reaches StartWatcher with the auto-invite on:
        // the only thread the form may hold is the stand-in the test put
        // there (none, when it put none). Anything else is a real watcher
        // beside a ticked auto-invite - switched off before another word.
        private static bool NoRealThread(MainForm f, Thread standIn, string after)
        {
            object held;
            bool known = TryF(f, "watcher", out held);
            if (known && (held == null || object.ReferenceEquals(held, standIn))) return true;

            try { SetF(f, "inviteOn", false); } catch (Exception) { }
            try { Call(f, "StopWatcher", (object)null); } catch (Exception) { }
            TestKit.Check(false, "no real watcher thread " + after,
                known ? "one was started beside a ticked auto-invite; it has been stopped and the test ends here"
                      : "the form's thread cannot be read; everything was stopped and the test ends here");
            return false;
        }

        public static void RunAll()
        {
            Run("Overlay feed: the screen and the mouse stay behind the switch", TheScreenAndTheMouseStayBehindTheSwitch);
            Run("Overlay feed: StartWatcher makes no thread unasked", StartWatcherMakesNoThreadUnasked);
            Run("Overlay feed: the tail runs for the feed alone", TheTailRunsForTheFeedAlone);
            Run("Overlay feed: the engine hears nothing with auto-invite off", TheEngineHearsNothingWithAutoInviteOff);
            Run("Overlay feed: the auto-invite switch beside an open overlay", TheSwitchBesideAnOpenOverlay);
            Run("Overlay feed: unticking leaves a real tail reading", UntickingLeavesARealTailReading);
            Run("Overlay feed: a log that is not there starts nothing", ABadPathStartsNothing);
            Run("Overlay feed: stop then start leaves one thread", StopThenStartLeavesOneThread);
            Run("Overlay feed: the character name is a setting", TheCharacterNameSurvives);
            Run("Overlay feed: what was typed lately", TypedLinesAreRemembered);
            Run("Overlay feed: FeedOffer takes anything", FeedOfferTakesAnything);
            Run("Overlay feed: every channel reaches the feed", EveryChannelReachesTheFeed);
            Run("Overlay feed: FeedOffer keeps what the line says", FeedOfferKeepsWhatTheLineSays);
            Run("Overlay feed: a whisper waits, then gets its verdict", AWhisperWaitsThenGetsItsVerdict);
            Run("Overlay feed: a whisper with no verdict says why", AWhisperWithNoVerdictSaysWhy);
            Run("Overlay feed: listeners are told on the UI thread only", TheFeedTellsItsListenersOnTheUiThreadOnly);
            Run("Overlay feed: the echo names the character", TheEchoNamesTheCharacter);
            Run("Overlay feed: a broken feed does not stop the watcher", ABrokenFeedDoesNotStopTheWatcher);
            Run("Overlay feed: a stranger's words do not reach the engine", AStrangersWordsDoNotReachTheEngine);
            Run("Overlay feed: a whisper stays a whisper, whatever it says", AWhisperStaysAWhisperWhateverItSays);
            Run("Overlay feed: the game's own lines still reach the engine", TheGamesOwnLinesStillReachTheEngine);
            Run("Overlay feed: with auto-invite off HearLine feeds only the overlay", WithAutoInviteOffHearLineFeedsOnlyTheOverlay);
            Run("Overlay feed: distrust is written down, without the words", DistrustIsWrittenDownWithoutTheWords);
            Run("Overlay feed: the loop hears every line through HearLine", TheLoopHearsEveryLineThroughHearLine);
            Run("Overlay feed: an update waits only for what it would interrupt", AnUpdateWaitsOnlyForWhatItWouldInterrupt);
            Run("Overlay feed: a live tail moves to a new log", ALiveTailMovesToANewLog);
            Run("Overlay feed: unticking revives a dead tail for the overlay", UntickingRevivesADeadTailForTheOverlay);
            Run("Overlay feed: a failed thread does not switch off its successor", AFailedThreadDoesNotSwitchOffItsSuccessor);
            Run("Overlay feed: a profile with auto-invite off stops the tail", AProfileWithAutoInviteOffStopsTheTail);
            Run("Overlay feed: a profile that switches the auto-invite off says so", AProfileThatSwitchesTheAutoInviteOffSaysSo);
        }

        // ---------------------------------------------------------------
        // Two tests below tick the auto-invite and so reach StartWatcher with
        // it on. A real watcher thread started there would poll the screen
        // while somebody is playing, and what stands in its way is the code
        // those tests are about. So its text is read first: the one place a
        // thread is made must come after both ways out - the log that is not
        // there, and the tail that already runs - and `alive` may only be
        // taken back for a log that IS there (the tail moving to another
        // file), which the missing path those tests use can never be.
        // ---------------------------------------------------------------
        private static void StartWatcherMakesNoThreadUnasked()
        {
            startIsGuarded = 0;
            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string body = CodeOnly(Body(src, "private void StartWatcher(") ?? "");
            int thread = body.IndexOf("new Thread(");
            bool once = thread >= 0 && body.IndexOf("new Thread(", thread + 1) < 0;
            TestKit.Ok(once, "StartWatcher makes its thread in one place");

            bool refuses = LeavesBefore(body, "if (!alive && (path.Length == 0 || !File.Exists(path)))", thread);
            TestKit.Ok(refuses, "a log that is not there is turned away before it");

            bool leaves = LeavesBefore(body, "if (alive)", thread);
            TestKit.Ok(leaves, "and a tail that already runs is left as it is before it");

            bool honest = true;
            int places = 0;
            for (int at = body.IndexOf("alive = false"); at >= 0; at = body.IndexOf("alive = false", at + 1))
            {
                places++;
                int cond = body.LastIndexOf("if (", at);
                string between = cond < 0 ? "" : body.Substring(cond, at - cond);
                if (cond < 0 || between.IndexOf(';') >= 0 || between.IndexOf("&& File.Exists(path)") < 0)
                    honest = false;
            }
            TestKit.Ok(honest, "'alive' is only taken back for a log that is there (" + places + " place(s))");

            startIsGuarded = once && refuses && leaves && honest ? 1 : -1;
        }

        // A statement that begins with `head`, whose block - the brace right
        // after it to the brace that closes that one - holds a return and is
        // over before `limit`.
        private static bool LeavesBefore(string code, string head, int limit)
        {
            int at = code.IndexOf(head);
            if (at < 0 || limit < 0 || at > limit) return false;
            int from = at + head.Length;
            int open = code.IndexOf('{', from);
            if (open < 0 || code.Substring(from, open - from).Trim().Length != 0) return false;
            int depth = 0, close = -1;
            for (int k = open; k < code.Length; k++)
            {
                if (code[k] == '{') depth++;
                else if (code[k] == '}')
                {
                    depth--;
                    if (depth == 0) { close = k; break; }
                }
            }
            return close > open && close < limit
                && code.Substring(open, close - open).IndexOf("return;") >= 0;
        }

        // ---------------------------------------------------------------
        // The overlay is open and the auto-invite is off. Until now that meant
        // the log was not read at all: the tail only ever started behind the
        // auto-invite's own switch.
        // ---------------------------------------------------------------
        private static void TheTailRunsForTheFeedAlone()
        {
            if (!RealWatcherAllowed("the tail runs for the feed alone")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", path);
                TestKit.Ok(!f.FeedWanted, "nobody wants the feed before the overlay opens");
                TestKit.Ok(!(bool)F(f, "watcherRunning"), "and the log is not being read");
                TestKit.Ok(!f.TailRunning, "which is what the form says when asked");

                f.SetFeedWanted(true);

                Thread tail = (Thread)F(f, "watcher");
                TestKit.Ok(f.FeedWanted, "opening the overlay asks for the feed");
                TestKit.Ok(f.TailRunning, "and the overlay can see that the tail did start");
                TestKit.Eq(F(f, "inviteOn"), false, "the auto-invite is still off");
                TestKit.Ok((bool)F(f, "watcherRunning") && tail != null && tail.IsAlive,
                    "and the log is read all the same: the watcher thread is alive");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "it found the end of the log");
                TestKit.Ok(F(f, "engine") == null,
                    "with no engine built - the feed alone decides nothing");

                f.SetFeedWanted(true);
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), tail),
                    "asking a second time starts nothing new");

                f.SetFeedWanted(false);
                TestKit.Ok(!f.FeedWanted, "closing the overlay withdraws the request");
                TestKit.Ok(tail != null && WaitFor(delegate() { return !tail.IsAlive; }, Patience),
                    "and the thread ends, because nobody else wanted the log");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "the form knows it has stopped");
                TestKit.Ok(!f.TailRunning, "and says so");
                TestKit.Ok(F(f, "engine") == null, "still with no engine");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // One tail, two consumers - and the engine is only one of them while
        // the auto-invite is on. The engine is put in by hand here, ready to
        // invite anybody: once the auto-invite has run in a session it is
        // never taken away again, so "there is no engine" is not what keeps a
        // whisper from being answered with the switch off. The loop is.
        // ---------------------------------------------------------------
        private static void TheEngineHearsNothingWithAutoInviteOff()
        {
            if (!RealWatcherAllowed("the engine hears nothing with auto-invite off")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                Settings cfg = (Settings)Call(f, "CaptureSettings");
                InviteConfig ic = cfg.ToInviteConfig();
                int calls = 0;
                InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
                {
                    return new Verdict(ChatLabel.Buy, TopicId.None);
                });
                SetF(f, "engineCfg", ic);
                SetF(f, "engine", e);
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    Interlocked.Increment(ref calls);
                    return "BUY";
                }));
                SetF(f, "gameLogPath", path);

                f.SetFeedWanted(true);
                TestKit.Eq(F(f, "inviteOn"), false, "the auto-invite is off the whole time");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "the tail found the end of the log");

                string whisper = Line("@From Buyer_One: +");
                Append(path, whisper + Line(": Buyer_Two has joined the area."));
                TestKit.Ok(WaitFor(delegate() { return TailReadAll(f, path); }, Patience),
                    "the tail read a whisper and an arrival");

                // The next read only begins when the loop is through with the
                // lines of this one, so a second read says the first is done.
                Append(path, Line("#Buyer_Three: anybody selling a map"));
                TestKit.Ok(WaitFor(delegate() { return TailReadAll(f, path); }, Patience),
                    "and came round again, so both lines have been through the loop");
                TestKit.Ok(WaitFor(delegate() { return PoolIdle(f); }, Patience),
                    "nothing is being classified");

                TestKit.Eq(calls, 0, "the whisper cost no classifier call");
                TestKit.Eq(e.InvitesSent, 0, "nobody was invited");
                TestKit.Eq(((DecisionLog)F(f, "decisions")).Count, 0,
                    "the decision feed has no row for it");
                TestKit.Eq(Call(f, "InboxCount"), 0, "and nothing is waiting to be typed");

                Thread tail = (Thread)F(f, "watcher");
                f.SetFeedWanted(false);
                TestKit.Ok(tail != null && WaitFor(delegate() { return !tail.IsAlive; }, Patience),
                    "the tail has stopped");

                // The control: the same line, offered to the same engine by
                // hand, IS read and acted on. Without it the silence above
                // could just as well be an engine that never invites.
                Call(f, "OfferLine", ChatLog.Parse(whisper.TrimEnd()), DateTime.UtcNow);
                TestKit.Ok(WaitFor(delegate() { return e.InvitesSent == 1; }, Patience),
                    "control: offered by hand, that same whisper is invited");
                TestKit.Eq(calls, 1, "control: and costs one classifier call");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // Counting the party off the screen and inviting back used to be safe
        // from a closed switch for free: without the auto-invite the loop did
        // not run. It runs for the overlay now, so the loop has to ask. This
        // one is pinned in the source, like the wiring suite's own watcher
        // pins - staging it would mean running the very polls it is about.
        //
        // It runs first, and the tests below that start a real watcher thread
        // go by what it found.
        // ---------------------------------------------------------------
        private static void TheScreenAndTheMouseStayBehindTheSwitch()
        {
            pollsBehindTheSwitch = 0;
            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string loop = CodeOnly(Body(src, "private void WatcherLoop(") ?? "");
            bool seen = loop.IndexOf("HearLine(") >= 0;
            TestKit.Ok(seen, "the scanner still sees the watcher loop");

            // The question, and the block that is its answer: from the brace
            // that follows it to the brace that closes that one.
            const string Question = "if (inviteOn)";
            int gate = loop.IndexOf(Question);
            int open = gate < 0 ? -1 : loop.IndexOf('{', gate);
            int close = -1;
            if (open >= 0)
            {
                int depth = 0;
                for (int k = open; k < loop.Length; k++)
                {
                    if (loop[k] == '{') depth++;
                    else if (loop[k] == '}')
                    {
                        depth--;
                        if (depth == 0) { close = k; break; }
                    }
                }
            }
            bool block = open >= 0 && close > open
                && loop.Substring(gate + Question.Length, open - gate - Question.Length).Trim().Length == 0;
            TestKit.Ok(block, "the loop asks whether the auto-invite is on");

            // Every call of each poll, not just the first one found.
            bool all = seen && block;
            string[] polls = new string[] { "PollPanel(", "PollInvites(", "PollDaySummary(" };
            for (int i = 0; i < polls.Length; i++)
            {
                int calls = 0;
                bool inside = true;
                for (int at = loop.IndexOf(polls[i]); at >= 0; at = loop.IndexOf(polls[i], at + 1))
                {
                    calls++;
                    if (!(block && at > open && at < close)) inside = false;
                }
                if (calls == 0 || !inside) all = false;
                TestKit.Ok(calls > 0 && inside,
                    polls[i].TrimEnd('(') + " is called, and only inside that question");
            }
            pollsBehindTheSwitch = all ? 1 : -1;
        }

        // ---------------------------------------------------------------
        // The auto-invite's own switch, with the overlay open beside it. The
        // tail here is a parked stand-in: StartWatcher and StopWatcher only
        // ever look at "is the thread alive", and a real loop behind a ticked
        // auto-invite would poll the screen while somebody is playing.
        //
        // The auto-invite IS on for part of this test, so what keeps a real
        // watcher thread from starting behind it has to be said exactly. It
        // is StartWatcher itself - the code under test - leaving for a tail
        // that already runs and for a log that is not there (the path here
        // names no file, on purpose). That is no protection against
        // StartWatcher being wrong, so two things stand beside it: its text
        // is read before the first click (see StartWatcherMakesNoThreadUnasked)
        // and nothing is clicked unless both ways out are there; and after
        // every call that reaches it the form's thread is looked at - anything
        // but the stand-in is stopped at once and ends the test. A thread that
        // did get that far would find every switch QuietForm turned off.
        // ---------------------------------------------------------------
        private static void TheSwitchBesideAnOpenOverlay()
        {
            if (!TickingAllowed("the auto-invite switch beside an open overlay")) return;

            string path = Path.Combine(Path.GetTempPath(),
                "poe-overlay-no-such-" + Guid.NewGuid().ToString("N") + ".txt");
            MainForm f = QuietForm();
            ManualResetEvent release = new ManualResetEvent(false);
            Thread standIn = new Thread(delegate() { release.WaitOne(); });
            standIn.IsBackground = true;
            try
            {
                standIn.Start();
                LogTail planted = new LogTail(path);
                SetF(f, "gameLogPath", path);
                SetF(f, "tail", planted);
                SetF(f, "watcher", standIn);
                SetF(f, "watcherRunning", true);

                ShadCheck box = (ShadCheck)F(f, "chkInvite");
                Label status = (Label)F(f, "lblDetail");

                f.SetFeedWanted(true);
                if (!NoRealThread(f, standIn, "after the overlay opened")) return;
                TestKit.Ok(F(f, "engine") == null,
                    "the overlay opening on a tail that already runs builds no engine");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "and starts no second thread");

                // He ticks the auto-invite while the tail runs for the overlay.
                Click(box);
                if (!NoRealThread(f, standIn, "after the first tick")) return;
                TestKit.Eq(F(f, "inviteOn"), true, "the switch is on");
                TestKit.Ok(F(f, "engine") != null,
                    "ticking it on a tail that already runs still builds the engine");
                TestKit.Ok(F(f, "engineCfg") != null, "and the engine's config");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "on the thread that was already reading");
                TestKit.Ok(object.ReferenceEquals(F(f, "tail"), planted),
                    "at the place in the log it had already reached");

                // He unticks it again; the overlay is still open.
                Click(box);
                if (!NoRealThread(f, standIn, "after the untick")) return;
                TestKit.Eq(F(f, "inviteOn"), false, "the switch is off");
                TestKit.Ok((bool)F(f, "watcherRunning"),
                    "unticking it with the overlay open leaves the tail running");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "the same thread, not a restarted one");
                TestKit.Eq(status.Text, MainForm.FeedOnlyStatus,
                    "and the status line says which half is still on");
                TestKit.Ok(MainForm.FeedOnlyStatus != "Watcher off.",
                    "which is not the sentence for a tail that stopped");

                // And ticks it once more.
                Click(box);
                if (!NoRealThread(f, standIn, "after the second tick")) return;
                TestKit.Eq(status.Text, "Watching " + path,
                    "ticking it again takes that sentence off the status line");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "still on the one thread");

                // The overlay closes while the auto-invite is on.
                f.SetFeedWanted(false);
                if (!NoRealThread(f, standIn, "after the overlay closed")) return;
                TestKit.Ok((bool)F(f, "watcherRunning")
                    && object.ReferenceEquals(F(f, "watcher"), standIn),
                    "closing the overlay leaves the auto-invite its tail");

                // Now nobody else wants the log, and the switch is what it was.
                Click(box);
                if (!NoRealThread(f, standIn, "after the last untick")) return;
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "with the overlay closed, unticking stops the tail as it always has");
                TestKit.Eq(status.Text, "Watcher off.", "and says so");
            }
            finally
            {
                release.Set();
                Retire(f);
            }
        }

        // Unticks the auto-invite's switch the way a hand does, from a box that
        // shows ticked - so the click can only ever turn it OFF, and a real
        // watcher thread running underneath never sees the auto-invite on.
        private static void Untick(MainForm f)
        {
            ShadCheck box = (ShadCheck)F(f, "chkInvite");
            // Quietly: `Checked` raises CheckedChanged now, and letting it run here would turn the
            // auto-invite ON over a real log-reading thread - the one thing this helper exists to avoid.
            // The box only has to SHOW ticked so that the click below can turn it off.
            box.SetCheckedQuietly(true);
            Click(box);
        }

        // ---------------------------------------------------------------
        // The same click as above, against a real thread this time. The
        // auto-invite is never on here: the box is only made to SHOW ticked,
        // and what the click then does - the handler writing "off" and asking
        // the watcher to stop - is exactly what a real untick ends with.
        // ---------------------------------------------------------------
        private static void UntickingLeavesARealTailReading()
        {
            if (!RealWatcherAllowed("unticking leaves a real tail reading")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", path);
                f.SetFeedWanted(true);
                Thread tail = (Thread)F(f, "watcher");
                TestKit.Ok(tail != null && tail.IsAlive, "the tail runs for the overlay");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "and has found the end of the log");

                Untick(f);
                TestKit.Eq(F(f, "inviteOn"), false, "the switch says off");
                TestKit.Ok((bool)F(f, "watcherRunning")
                    && object.ReferenceEquals(F(f, "watcher"), tail) && tail.IsAlive,
                    "the click did not stop the thread, nor swap it for another");
                TestKit.Eq(((Label)F(f, "lblDetail")).Text, MainForm.FeedOnlyStatus,
                    "the status line says the log is still read for the overlay");

                // Alive is not the same as reading.
                Append(path, Line("#Buyer_Five: still here"));
                TestKit.Ok(WaitFor(delegate() { return TailReadAll(f, path); }, Patience),
                    "and it goes on reading what the game writes");
                TestKit.Ok(F(f, "engine") == null, "still without an engine");

                // The overlay is gone but the tail was not told - set behind
                // the form's back, to get the one case a real untick meets
                // with the auto-invite's own tail. Now the click stops it.
                SetF(f, "feedWanted", false);
                Untick(f);
                TestKit.Ok(tail != null && WaitFor(delegate() { return !tail.IsAlive; }, Patience),
                    "with nobody else wanting the log, the same click ends the thread");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "and the form knows");
                TestKit.Eq(((Label)F(f, "lblDetail")).Text, "Watcher off.", "and says so");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // The path is checked before anything is built, for either reader: a
        // log that is not there starts no thread and makes no engine.
        //
        // This one ticks the auto-invite too, and is held to the same two
        // rules as the test above: StartWatcher's text is read first, and
        // after every call that reaches it a thread on the form - any thread,
        // there is no stand-in here - is stopped and ends the test.
        // ---------------------------------------------------------------
        private static void ABadPathStartsNothing()
        {
            if (!TickingAllowed("a log that is not there starts nothing")) return;

            MainForm f = QuietForm();
            try
            {
                string nowhere = Path.Combine(Path.GetTempPath(),
                    "poe-overlay-no-such-" + Guid.NewGuid().ToString("N") + ".txt");
                SetF(f, "gameLogPath", nowhere);

                ShadCheck box = (ShadCheck)F(f, "chkInvite");
                Label status = (Label)F(f, "lblDetail");

                Click(box);
                if (!NoRealThread(f, null, "after the tick")) return;
                TestKit.Eq(F(f, "inviteOn"), true, "the switch is on");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "but no thread was started for a file that is not there");
                TestKit.Ok(F(f, "engine") == null, "and no engine was built for it");

                f.SetFeedWanted(true);
                if (!NoRealThread(f, null, "after the overlay opened")) return;
                TestKit.Ok(f.FeedWanted, "the overlay still wants the feed");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "engine") == null,
                    "and gets the same answer: nothing started, nothing built");
                TestKit.Ok(!f.TailRunning, "which the overlay can tell: wanted is not the same as running");
                TestKit.Eq(status.Text, "Point 'Game log' at the game's Client.txt first.",
                    "with the reason on the status line");

                // Nothing is being read, so unticking must not claim otherwise.
                // (With the overlay open the untick tries the tail once more
                // for it - and is turned away again by the same missing file.)
                Click(box);
                if (!NoRealThread(f, null, "after the untick")) return;
                TestKit.Eq(F(f, "inviteOn"), false, "the switch is off");
                TestKit.Ok(!f.TailRunning, "the tail is not running");
                TestKit.Eq(status.Text, "Watcher off.",
                    "with no tail running, the status does not say the overlay still reads");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // StopWatcher does not wait for its thread, and the next StartWatcher
        // raises the same flag again - so the thread that was told to stop
        // wakes up, sees the flag up, and carries on next to the new one: two
        // readers on one LogTail, which keeps its place in the file unguarded.
        // Picking a new log file did exactly that; an overlay that opens and
        // closes does it far more often.
        // ---------------------------------------------------------------
        private static void StopThenStartLeavesOneThread()
        {
            if (!RealWatcherAllowed("stop then start leaves one thread")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", path);
                f.SetFeedWanted(true);

                var seen = new List<Thread>();
                seen.Add((Thread)F(f, "watcher"));
                TestKit.Ok(seen[0] != null && seen[0].IsAlive, "a first thread is reading");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "and is inside its loop");

                // No pause between the two: the old thread is still asleep
                // between polls when the flag goes back up.
                for (int i = 0; i < 5; i++)
                {
                    f.SetFeedWanted(false);
                    f.SetFeedWanted(true);
                    seen.Add((Thread)F(f, "watcher"));
                }

                Thread last = seen[seen.Count - 1];
                bool distinct = true;
                for (int i = 0; i < seen.Count; i++)
                    for (int k = i + 1; k < seen.Count; k++)
                        if (seen[i] == null || object.ReferenceEquals(seen[i], seen[k])) distinct = false;
                TestKit.Ok(distinct && last != null, "every start made a thread of its own");

                bool gone = WaitFor(delegate()
                {
                    for (int i = 0; i < seen.Count - 1; i++)
                        if (seen[i] != null && seen[i].IsAlive) return false;
                    return true;
                }, Patience);
                int alive = 0;
                for (int i = 0; i < seen.Count; i++)
                    if (seen[i] != null && seen[i].IsAlive) alive++;
                TestKit.Ok(gone, "every thread that was stopped has gone (" + alive + " of "
                    + seen.Count + " alive)");
                TestKit.Ok(last != null && last.IsAlive, "the one started last is still there");
                TestKit.Eq(alive, 1, "so exactly one thread reads the log");

                // And it is a working reader, not merely a live thread.
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "the survivor found the end of the log");
                Append(path, Line("#Buyer_Four: hello"));
                TestKit.Ok(WaitFor(delegate() { return TailReadAll(f, path); }, Patience),
                    "and reads what is written after that");

                f.SetFeedWanted(false);
                TestKit.Ok(last != null && WaitFor(delegate() { return !last.IsAlive; }, Patience),
                    "until it, too, is stopped");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // The owner's own character name is a setting like the log path: it
        // has to come through CaptureSettings, the profile file and the load,
        // and a profile written before it existed has to read as "not known".
        // ---------------------------------------------------------------
        private static void TheCharacterNameSurvives()
        {
            MainForm f = QuietForm();
            try
            {
                TestKit.Eq(f.CharacterName, "", "not known until something says otherwise");

                SetF(f, "characterName", "Seller_One");
                TestKit.Eq(f.CharacterName, "Seller_One", "the form hands out the name it holds");

                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.CharacterName, "Seller_One", "CaptureSettings keeps the name");

                Settings back = Reserialize(snap);
                TestKit.Eq(back.CharacterName, "Seller_One", "the profile file keeps it");

                SetF(f, "characterName", "");
                Call(f, "BuildUi", back);
                TestKit.Eq(F(f, "characterName"), "Seller_One",
                    "and loading puts it back, so a theme switch does not forget it");

                // A profile from before the field existed.
                string old = "{\"ActivePreset\":0,\"DarkTheme\":true,\"MaxTrade\":10,"
                    + "\"Message\":\"old profile\",\"Steps\":\"{cmd} {t}|1000\"}";
                Settings loaded;
                using (var ms = new MemoryStream(new UTF8Encoding(false).GetBytes(old)))
                {
                    loaded = (Settings)new DataContractJsonSerializer(typeof(Settings)).ReadObject(ms);
                }
                TestKit.Ok(loaded.CharacterName == null,
                    "an old profile really does deserialise without the name");
                loaded.NormalisePool();
                TestKit.Eq(loaded.CharacterName, "", "and normalises to an empty one, not a null");

                Call(f, "AdoptInviteSettings", loaded);
                TestKit.Eq(f.CharacterName, "", "which the form takes as not known");

                // The load normalises for itself, whoever hands it the settings.
                Settings bare = new Settings();
                bare.NormalisePool();
                bare.CharacterName = null;
                SetF(f, "characterName", "Seller_One");
                Call(f, "AdoptInviteSettings", bare);
                TestKit.Eq(f.CharacterName, "", "a null name never reaches the form");
            }
            finally
            {
                Classifier.AskPriceDiv = Classifier.OwnerPriceDiv;
                Retire(f);
            }
        }

        // ---------------------------------------------------------------
        // What this program typed lately, kept so that the game's echo of a
        // line can be recognised as the owner's own. A short memory on
        // purpose: an echo arrives within a poll or two, and an old line that
        // happens to match somebody else's words would name the wrong man.
        // ---------------------------------------------------------------
        private static void TypedLinesAreRemembered()
        {
            MainForm f = QuietForm();
            try
            {
                DateTime t0 = new DateTime(2026, 12, 22, 21, 0, 0, DateTimeKind.Utc);
                TestKit.Eq(MainForm.EchoWindowMs, 15000, "the echo window is fifteen seconds");
                TestKit.Eq(f.TypedLately(t0).Length, 0, "nothing typed, nothing remembered");

                f.NoteTyped(null, t0);
                f.NoteTyped("", t0);
                TestKit.Eq(f.TypedLately(t0).Length, 0, "an empty line is not a line");

                // Capacity.
                for (int i = 1; i <= 10; i++) f.NoteTyped("line " + i, t0.AddMilliseconds(i));
                string[] kept = f.TypedLately(t0.AddMilliseconds(10));
                TestKit.Eq(kept.Length, 8, "no more than eight are kept");
                TestKit.Eq(string.Join("|", kept),
                    "line 3|line 4|line 5|line 6|line 7|line 8|line 9|line 10",
                    "the newest eight, oldest first");

                // The window, on the way out. "line 3" was typed at t0 + 3 ms.
                DateTime oldest = t0.AddMilliseconds(3);
                TestKit.Eq(f.TypedLately(oldest.AddMilliseconds(MainForm.EchoWindowMs)).Length, 8,
                    "a line exactly as old as the window is still an echo's match");
                TestKit.Eq(f.TypedLately(oldest.AddMilliseconds(MainForm.EchoWindowMs + 1)).Length, 7,
                    "a millisecond later it is not");
                TestKit.Eq(f.TypedLately(t0.AddMilliseconds(10 + MainForm.EchoWindowMs + 1)).Length, 0,
                    "and past the window nothing is");
                TestKit.Eq(f.TypedLately(t0.AddMilliseconds(10)).Length, 8,
                    "asking does not wear the memory out");

                // The window, on the way in: a new line throws the stale ones
                // out for good. Asked as of a moment when all eight were
                // fresh, they would still be listed if they were still held.
                f.NoteTyped("a minute later", t0.AddMinutes(1));
                TestKit.Eq(string.Join("|", f.TypedLately(t0.AddMilliseconds(10))), "a minute later",
                    "a new line throws the stale ones out");

                // Any thread: the sender types while the watcher reads the echo.
                const int Writers = 8, Readers = 2, Each = 400;
                DateTime at = t0.AddMinutes(5);
                var go = new ManualResetEvent(false);
                string fault = null;
                var threads = new List<Thread>();
                for (int w = 0; w < Writers; w++)
                {
                    int id = w;
                    threads.Add(new Thread(delegate()
                    {
                        try
                        {
                            go.WaitOne();
                            for (int i = 0; i < Each; i++) f.NoteTyped("w" + id + " " + i, at);
                        }
                        catch (Exception ex) { fault = ex.GetType().Name + ": " + ex.Message; }
                    }));
                }
                for (int r = 0; r < Readers; r++)
                {
                    threads.Add(new Thread(delegate()
                    {
                        try
                        {
                            go.WaitOne();
                            for (int i = 0; i < Each; i++)
                            {
                                string[] got = f.TypedLately(at);
                                if (got.Length > 8) throw new Exception("read " + got.Length + " lines");
                                for (int k = 0; k < got.Length; k++)
                                    if (got[k] == null) throw new Exception("read a null line");
                            }
                        }
                        catch (Exception ex) { fault = ex.GetType().Name + ": " + ex.Message; }
                    }));
                }
                for (int i = 0; i < threads.Count; i++) { threads[i].IsBackground = true; threads[i].Start(); }
                go.Set();
                bool done = WaitFor(delegate()
                {
                    for (int i = 0; i < threads.Count; i++)
                        if (threads[i].IsAlive) return false;
                    return true;
                }, 2 * Patience);
                TestKit.Ok(done, "eight writers and two readers all finish");
                TestKit.Check(fault == null, "and none of them trips over another", fault ?? "");
                TestKit.Eq(f.TypedLately(at).Length, 8, "with exactly eight lines left when they are done");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // FeedOffer is called on the watcher thread for every line of the log,
        // and an exception on that thread stops the tail for the rest of the
        // session - the auto-invite's tail too. So whatever it is handed, it
        // answers; and what is not a chat line becomes no feed line.
        // ---------------------------------------------------------------
        private static void FeedOfferTakesAnything()
        {
            MainForm f = QuietForm();
            try
            {
                DateTime now = new DateTime(2026, 12, 22, 21, 0, 0, DateTimeKind.Utc);
                string[] junk = new string[]
                {
                    null, "", "   ", "\0\0\0", "]", "] ", "\uD800", new string('x', 200000)
                };
                string[] names = new string[]
                {
                    "null", "an empty line", "blanks", "NUL bytes", "a lone bracket",
                    "a bracket and a blank", "half a surrogate pair", "200 000 letters"
                };

                for (int i = 0; i < junk.Length; i++)
                {
                    long id = -1;
                    string threw = "";
                    try { id = f.FeedOffer(junk[i], now, i % 2 == 0); }
                    catch (Exception ex) { threw = ex.GetType().Name + ": " + ex.Message; }
                    TestKit.Check(threw.Length == 0, names[i] + " does not throw", threw);
                    TestKit.Eq(id, 0L, names[i] + " becomes no feed line");
                }
                TestKit.Eq(f.Feed.Count, 0, "and the feed holds none of it");
            }
            finally { Retire(f); }
        }

        // ================================================================
        // The feed itself: what the tail hands it, and what the auto-invite
        // tells it afterwards.
        // ================================================================

        // One line of the client's own log, as the tail hands it over: stamp,
        // two ids, the INFO header, the message. `second` is the SS of the stamp.
        private static string LogLine(int second, string message)
        {
            return "2026/12/22 19:20:" + second.ToString("00")
                + " 123456789 3ef23181 [INFO Client 15528] " + message;
        }

        private static DateTime StampOf(int second)
        {
            return new DateTime(2026, 12, 22, 19, 20, second);
        }

        // The feed line with this id - or a FAIL and null, which every caller
        // checks: a line that is not there must fail a test, not the suite.
        private static FeedLine Shown(MainForm f, long id, string what)
        {
            FeedLine line = id > 0 ? f.Feed.Find(id) : null;
            TestKit.Ok(line != null, what);
            return line;
        }

        // What the watcher does with a whisper once the auto-invite is on: the
        // feed first, then the line - carrying the feed line's id - to the reader.
        private static ChatLine Offered(MainForm f, string raw, DateTime now, out long id)
        {
            id = f.FeedOffer(raw, now, true);
            ChatLine parsed = ChatLog.Parse(raw);
            parsed.FeedId = id;
            return parsed;
        }

        // An engine and a stand-in for the gateway, put in by hand the way the
        // wiring suite does it. The stub's rule: "boom" is an outage, a plus is
        // a buyer, anything else is noise.
        private static InviteEngine PlantEngine(MainForm f, string ignored)
        {
            Settings cfg = (Settings)Call(f, "CaptureSettings");
            InviteConfig ic = cfg.ToInviteConfig();
            ic.Ignore = new List<string>();
            if (ignored != null) ic.Ignore.Add(ignored);
            InviteEngine e = new InviteEngine(ic, delegate(string[] h, string t)
            {
                return new Verdict(ChatLabel.Junk, TopicId.None);
            });
            SetF(f, "engineCfg", ic);
            SetF(f, "engine", e);
            SetF(f, "model", GatewayStub());
            return e;
        }

        private static ModelClassifier GatewayStub()
        {
            return new ModelClassifier(delegate(string[] h, string t)
            {
                if (t.IndexOf("boom") >= 0) throw new InvalidOperationException("the gateway is down");
                return t.IndexOf('+') >= 0 ? "BUY" : "JUNK";
            });
        }

        // ---------------------------------------------------------------
        // Every channel the game writes, through the REAL tail, with the
        // auto-invite off. Parse - the engine's reading - knows a whisper to
        // me, an arrival and a refusal; everything else it calls nothing, and
        // until now nothing was what happened to it.
        // ---------------------------------------------------------------
        private static void EveryChannelReachesTheFeed()
        {
            if (!RealWatcherAllowed("every channel reaches the feed")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                int heard = 0;
                f.Feed.Changed += delegate(FeedLine line, bool added) { Interlocked.Increment(ref heard); };

                SetF(f, "gameLogPath", path);
                f.SetFeedWanted(true);
                TestKit.Eq(F(f, "inviteOn"), false, "the auto-invite is off the whole time");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "the tail found the end of the log");
                TestKit.Eq(f.Feed.Count, 0, "what was in the log before is history, not feed");

                // Three lines in the middle are the client talking to itself.
                string[] said = new string[]
                {
                    "@From <ABC> Buyer_One: hello, is the four floor run still open for one more",
                    "@To Buyer_Two: yes it is, the invite is on its way to you right now",
                    "$Seller_One: WTS Trial of the Sekhemas, four floors, pay after the run",
                    null,
                    "#Buyer_Three: anybody running the trial of chaos tonight, need one more",
                    "%Buyer_Four: I am at the entrance already, waiting for the rest of you",
                    null,
                    null,
                    "&<GLD> Buyer_Five: the guild stash has the maps you were asking about",
                    "Buyer_Six: is this the right hideout for the run today or the other one",
                    ": Buyer_Seven has joined the area."
                };
                string[] noise = new string[]
                {
                    "2026/12/22 19:20:04 123456789 3ef23181 [DEBUG Client 15528] Got Instance Details from login server",
                    LogLine(7, "[SCENE] Set Source [Hideout]"),
                    LogLine(8, "Tile hash: 2130706433")
                };
                FeedChannel[] channels = new FeedChannel[]
                {
                    FeedChannel.WhisperIn, FeedChannel.WhisperOut, FeedChannel.Trade, FeedChannel.Global,
                    FeedChannel.Party, FeedChannel.Guild, FeedChannel.Local, FeedChannel.System
                };
                string[] names = new string[]
                {
                    "Buyer_One", "Buyer_Two", "Seller_One", "Buyer_Three",
                    "Buyer_Four", "Buyer_Five", "Buyer_Six", ""
                };
                string[] tags = new string[] { "ABC", "", "", "", "", "GLD", "", "" };
                string[] texts = new string[]
                {
                    "hello, is the four floor run still open for one more",
                    "yes it is, the invite is on its way to you right now",
                    "WTS Trial of the Sekhemas, four floors, pay after the run",
                    "anybody running the trial of chaos tonight, need one more",
                    "I am at the entrance already, waiting for the rest of you",
                    "the guild stash has the maps you were asking about",
                    "is this the right hideout for the run today or the other one",
                    "Buyer_Seven has joined the area."
                };

                var written = new StringBuilder();
                var seconds = new List<int>();
                int nextNoise = 0;
                for (int i = 0; i < said.Length; i++)
                {
                    if (said[i] == null) { written.Append(noise[nextNoise++]).Append("\r\n"); continue; }
                    seconds.Add(i + 1);
                    written.Append(LogLine(i + 1, said[i])).Append("\r\n");
                }
                Append(path, written.ToString());

                // The last line written is a feed line, so eight in the feed
                // means the loop has been through all eleven.
                bool all = WaitFor(delegate() { return f.Feed.Count >= channels.Length; }, Patience);
                FeedLine[] got = f.Feed.Snapshot();
                TestKit.Ok(all, "the lines came through the tail (" + got.Length + " in the feed)");
                TestKit.Eq(got.Length, channels.Length, "eight lines, and none of the client's own chatter");

                for (int i = 0; i < got.Length && i < channels.Length; i++)
                {
                    string what = channels[i].ToString();
                    TestKit.Eq(got[i].Channel, channels[i], what + ": the channel");
                    TestKit.Eq(got[i].Name, names[i], what + ": who said it");
                    TestKit.Eq(got[i].Tag, tags[i], what + ": the guild tag, kept apart from the name");
                    TestKit.Eq(got[i].Text, texts[i], what + ": the whole text");
                    TestKit.Ok(got[i].Text.Length > 24,
                        what + ": longer than the 24 letters the decision feed shows");
                    TestKit.Eq(got[i].Time, StampOf(seconds[i]), what + ": the game's own time for it");
                    TestKit.Eq(got[i].State, FeedVerdict.None, what + ": no verdict asked, none awaited");
                    TestKit.Eq(got[i].Id, (long)(i + 1), what + ": numbered in the order of the log");
                }

                TestKit.Ok(F(f, "engine") == null, "and still no engine was built");
                TestKit.Eq(((DecisionLog)F(f, "decisions")).Count, 0, "nor a decision made");
                TestKit.Ok(!f.IsHandleCreated && heard == 0,
                    "a form with no handle has nobody to tell, and told nobody");
                TestKit.Eq(f.Feed.LastFault, "", "which is not a fault");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // The two things FeedOffer decides for itself: what time a line gets,
        // and which line is allowed to wait for a verdict.
        // ---------------------------------------------------------------
        private static void FeedOfferKeepsWhatTheLineSays()
        {
            MainForm f = QuietForm();
            try
            {
                DateTime now = new DateTime(2026, 12, 22, 16, 0, 0, DateTimeKind.Utc);

                // No header, the way a paste or a test gives it: the channel
                // mark is enough, and there is no stamp to go by.
                long bare = f.FeedOffer("$Seller_One: a bare line with no header in front of it", now, false);
                FeedLine pasted = Shown(f, bare, "a marked line with no header is still a feed line");
                if (pasted != null)
                {
                    TestKit.Eq(pasted.Channel, FeedChannel.Trade, "in the channel its mark names");
                    TestKit.Eq(pasted.Time, now.ToLocalTime(),
                        "timed by the moment it was read, in local time like the game's own stamps");
                }

                long stamped = f.FeedOffer(LogLine(7, "$Seller_One: the same thing under the client's header"), now, false);
                FeedLine logged = Shown(f, stamped, "a line with a header is a feed line too");
                if (logged != null)
                    TestKit.Eq(logged.Time, StampOf(7), "timed by the game's own stamp, not by when it was read");

                // Asking for a verdict only means something for a whisper to me.
                long trade = f.FeedOffer(LogLine(8, "$Seller_One: a trade line nobody is going to judge"), now, true);
                long sent = f.FeedOffer(LogLine(9, "@To Buyer_One: nor a whisper of my own going out"), now, true);
                long mine = f.FeedOffer(LogLine(10, "@From Buyer_One: but a whisper to me is, when asked"), now, true);
                long unasked = f.FeedOffer(LogLine(11, "@From Buyer_Two: and is not when nobody asked"), now, false);
                FeedLine a = Shown(f, trade, "the trade line is there");
                FeedLine b = Shown(f, sent, "the outgoing whisper is there");
                FeedLine c = Shown(f, mine, "the whisper to me is there");
                FeedLine d = Shown(f, unasked, "and the other whisper to me");
                if (a == null || b == null || c == null || d == null) return;
                TestKit.Eq(a.State, FeedVerdict.None, "a trade line never waits for a verdict");
                TestKit.Eq(b.State, FeedVerdict.None, "nor does a whisper going out");
                TestKit.Eq(c.State, FeedVerdict.Pending, "a whisper to me does, when the auto-invite will read it");
                TestKit.Eq(d.State, FeedVerdict.None, "and does not when it will not");
                TestKit.Ok(bare < stamped && stamped < trade && trade < sent && sent < mine && mine < unasked,
                    "the ids rise in the order the lines were offered");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // A whisper is in the feed the moment it is read - waiting - and the
        // same line gets its verdict when the classifier comes back, which can
        // be twelve seconds later and after other people's.
        // ---------------------------------------------------------------
        private static void AWhisperWaitsThenGetsItsVerdict()
        {
            MainForm f = QuietForm();
            try
            {
                PlantEngine(f, null);
                DecisionLog decisions = (DecisionLog)F(f, "decisions");
                DateTime now = DateTime.UtcNow;
                long id;

                // A buyer, read by the gateway.
                string raw = LogLine(1, "@From Buyer_One: + can I still join the four floor run");
                ChatLine parsed = Offered(f, raw, now, out id);
                FeedLine before = Shown(f, id, "the whisper is in the feed before anybody has read it");
                if (before == null) return;
                TestKit.Eq(before.State, FeedVerdict.Pending, "waiting for its verdict");
                TestKit.Eq(before.Channel, FeedChannel.WhisperIn, "as a whisper to me");
                TestKit.Eq(before.Action, "", "with nothing done about it yet");
                TestKit.Eq(before.Time, StampOf(1), "at the time the game gave it");
                int rows = decisions.Count;

                Call(f, "ProcessLine", parsed, now);

                FeedLine after = Shown(f, id, "the same line is still there afterwards");
                if (after == null) return;
                TestKit.Eq(after.State, FeedVerdict.Decided, "decided");
                TestKit.Eq(after.Label, ChatLabel.Buy, "a buyer");
                TestKit.Eq(after.Gateway, true, "by the gateway");
                TestKit.Eq(after.Failed, false, "which answered");
                TestKit.Ok(after.Action.StartsWith("invite", StringComparison.Ordinal),
                    "and invited, in the decision feed's own words: " + after.Action);
                TestKit.Eq(after.Context, 0, "read on its own");
                TestKit.Eq(after.Text, "+ can I still join the four floor run", "its text whole");
                TestKit.Eq(before.State, FeedVerdict.Pending,
                    "the copy somebody was already holding did not change under his hands");
                TestKit.Eq(decisions.Count, rows + 1, "the decision feed got its usual row");
                TestKit.Ok(decisions.Text.IndexOf("Buyer_One") >= 0 && decisions.Text.IndexOf("BUY") >= 0,
                    "with the name and the label where they have always been");

                // Somebody whose first words are not a request: nothing is done,
                // and the words are remembered.
                long first, second;
                parsed = Offered(f, LogLine(2, "@From Buyer_Two: hello there, are you the one selling"),
                    now.AddSeconds(1), out first);
                Call(f, "ProcessLine", parsed, now.AddSeconds(1));
                FeedLine one = Shown(f, first, "his first whisper is in the feed");
                if (one == null) return;
                TestKit.Eq(one.State, FeedVerdict.Decided, "decided too");
                TestKit.Eq(one.Label, ChatLabel.Junk, "as noise");
                TestKit.Eq(one.Action, "ignore", "and left alone");
                TestKit.Eq(one.Context, 0, "with nothing said before it");

                // Half a minute later he asks. The verdict saw both lines.
                parsed = Offered(f, LogLine(3, "@From Buyer_Two: ok then + please"),
                    now.AddSeconds(31), out second);
                Call(f, "ProcessLine", parsed, now.AddSeconds(31));
                FeedLine two = Shown(f, second, "his second whisper is in the feed");
                if (two == null) return;
                TestKit.Eq(two.Label, ChatLabel.Buy, "the second one is a request");
                TestKit.Eq(two.Context, 1, "read together with the one before it");
                TestKit.Ok(two.Action.StartsWith("invite", StringComparison.Ordinal)
                    && two.Action.IndexOf("ctx") < 0,
                    "the action says what was done and nothing about context: " + two.Action);
                TestKit.Ok(decisions.Text.IndexOf("[+1 ctx]") >= 0,
                    "the decision feed still marks it its own way");

                // The gateway falls over: the word lists decide, and it shows.
                long outage;
                parsed = Offered(f, LogLine(4, "@From Buyer_Three: boom +"), now.AddSeconds(40), out outage);
                Call(f, "ProcessLine", parsed, now.AddSeconds(40));
                FeedLine three = Shown(f, outage, "a whisper read during an outage is in the feed");
                if (three == null) return;
                TestKit.Eq(three.State, FeedVerdict.Decided, "decided all the same");
                TestKit.Eq(three.Gateway, false, "by the word lists");
                TestKit.Eq(three.Failed, true, "because the gateway was asked and fell over");

                // No gateway at all.
                SetF(f, "model", null);
                long plain;
                parsed = Offered(f, LogLine(5, "@From Buyer_Four: +"), now.AddSeconds(50), out plain);
                Call(f, "ProcessLine", parsed, now.AddSeconds(50));
                FeedLine four = Shown(f, plain, "a whisper read with no gateway is in the feed");
                if (four == null) return;
                TestKit.Eq(four.State, FeedVerdict.Decided, "decided");
                TestKit.Eq(four.Label, ChatLabel.Buy, "a plus is a buyer to the word lists as well");
                TestKit.Eq(four.Gateway, false, "by the word lists");
                TestKit.Eq(four.Failed, false, "and nothing failed: nobody was asked");

                // A line with no feed line behind it - the suite's own, a
                // whisper typed from the phone - still goes through as before.
                rows = decisions.Count;
                Call(f, "ProcessLine", ChatLog.Parse("@From Buyer_Five: +"), now.AddSeconds(55));
                TestKit.Eq(decisions.Count, rows + 1, "a whisper with no feed line is decided as it always was");
                TestKit.Eq(f.Feed.Count, 5, "and adds nothing to the feed");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // A whisper that was promised a verdict and will not get one must not
        // sit in the overlay looking as if the gateway were still thinking.
        // Three ways that happens, and each says which it was.
        // ---------------------------------------------------------------
        private static void AWhisperWithNoVerdictSaysWhy()
        {
            // He is on the ignore list.
            MainForm f = QuietForm();
            try
            {
                int calls = 0;
                InviteEngine e = PlantEngine(f, "Buyer_Mute");
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    Interlocked.Increment(ref calls);
                    return "BUY";
                }));
                DateTime now = DateTime.UtcNow;
                long id;
                ChatLine parsed = Offered(f, LogLine(1, "@From Buyer_Mute: + let me in, I have been waiting"),
                    now, out id);
                FeedLine before = Shown(f, id, "an ignored man's whisper is in the feed");
                if (before != null)
                {
                    TestKit.Eq(before.State, FeedVerdict.Pending, "waiting, like any other");
                    Call(f, "ProcessLine", parsed, now);
                    FeedLine after = Shown(f, id, "and stays there");
                    if (after != null)
                    {
                        TestKit.Eq(after.State, FeedVerdict.Dropped, "but is dropped, not left waiting");
                        TestKit.Eq(after.Action, "ignore list", "and says he is on the ignore list");
                    }
                    TestKit.Eq(calls, 0, "it still costs no gateway call");
                    TestKit.Eq(e.InvitesSent, 0, "and invites nobody");
                }
            }
            finally { Retire(f); }

            // The auto-invite was on when the line was read, and the engine
            // was not there yet when a reader got to it.
            f = QuietForm();
            try
            {
                TestKit.Ok(F(f, "engine") == null, "no engine on this form");
                DateTime now = DateTime.UtcNow;
                long id;
                ChatLine parsed = Offered(f, LogLine(2, "@From Buyer_Late: + is there still room for me"),
                    now, out id);
                FeedLine before = Shown(f, id, "a whisper read with no engine is in the feed");
                if (before != null)
                {
                    TestKit.Eq(before.State, FeedVerdict.Pending, "waiting");
                    Call(f, "OfferLine", parsed, now);
                    bool settled = WaitFor(delegate()
                    {
                        FeedLine line = f.Feed.Find(id);
                        return line != null && line.State != FeedVerdict.Pending;
                    }, Patience);
                    TestKit.Ok(settled, "the reader that took it lets go of it");
                    FeedLine after = f.Feed.Find(id);
                    if (after != null)
                    {
                        TestKit.Eq(after.State, FeedVerdict.Dropped, "dropped");
                        TestKit.Eq(after.Action, "no verdict", "and says no verdict is coming");
                    }
                    TestKit.Ok(WaitFor(delegate() { return PoolIdle(f); }, Patience), "the reader has gone home");
                }
            }
            finally { Retire(f); }

            // More whispers are waiting than the queue will hold.
            f = QuietForm();
            try
            {
                FieldInfo capField = typeof(MainForm).GetField("PendingCap",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public);
                object waiting;
                bool known = capField != null && TryF(f, "pending", out waiting) && waiting is IList;
                TestKit.Ok(known, "the queue and its cap are where they were");
                if (!known) return;

                // Nothing reads this queue: no reader is started on this form,
                // and the one line offered below is turned away at the door.
                IList queue = (IList)F(f, "pending");
                int cap = (int)capField.GetRawConstantValue();
                for (int i = 0; i < cap; i++) queue.Add(null);
                try
                {
                    DateTime now = DateTime.UtcNow;
                    long id;
                    ChatLine parsed = Offered(f, LogLine(3, "@From Buyer_Flood: + one of two hundred and one"),
                        now, out id);
                    FeedLine before = Shown(f, id, "the whisper over the cap is in the feed");
                    if (before != null)
                    {
                        Call(f, "OfferLine", parsed, now);
                        FeedLine after = f.Feed.Find(id);
                        TestKit.Ok(after != null && after.State == FeedVerdict.Dropped,
                            "it is dropped at once, not left waiting");
                        TestKit.Eq(after == null ? "" : after.Action, "queue full", "and says the queue was full");
                    }
                    TestKit.Eq(queue.Count, cap, "the queue did not grow");
                    object readers;
                    TestKit.Ok(TryF(f, "poolThreads", out readers) && (int)readers == 0,
                        "and no reader was started for it");
                }
                finally { queue.Clear(); }
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // The feed's listeners are windows. A change made on the watcher
        // thread or in the classifier pool reaches them through the form's
        // own BeginInvoke or not at all - and a form with no handle, which is
        // every form in this suite, is "not at all". What the feed holds is
        // read straight from it instead.
        // ---------------------------------------------------------------
        private static void TheFeedTellsItsListenersOnTheUiThreadOnly()
        {
            MainForm f = QuietForm();
            try
            {
                int heard = 0;
                f.Feed.Changed += delegate(FeedLine line, bool added) { Interlocked.Increment(ref heard); };
                DateTime now = DateTime.UtcNow;

                long id = f.FeedOffer(LogLine(1, "#Buyer_One: a line for the listeners to hear about"), now, false);
                TestKit.Ok(id > 0 && f.Feed.Find(id) != null, "a line was added to the feed");
                long whisper = f.FeedOffer(LogLine(2, "@From Buyer_Two: + and one that will be settled"), now, true);
                TestKit.Ok(whisper > 0 && f.Feed.Drop(whisper, "nobody home"), "and another was settled");

                TestKit.Ok(!f.IsHandleCreated, "the form has no handle");
                TestKit.Eq(heard, 0, "so no listener was called, on this thread or any other");
                TestKit.Eq(f.Feed.LastFault, "", "and that is not a fault");
                TestKit.Eq(f.Feed.Snapshot().Length, 2, "the feed itself holds both lines all the same");
            }
            finally { Retire(f); }

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }
            string post = Body(src, "private void PostFeed(");
            TestKit.Ok(post != null, "PostFeed is in the source");
            if (post != null)
            {
                TestKit.Ok(post.IndexOf("BeginInvoke") >= 0, "it hops to the UI thread with BeginInvoke");
                TestKit.Ok(post.IndexOf("IsHandleCreated") >= 0,
                    "and refuses a form with no handle, like every other hop here");
            }
            // Both are read inside the constructor: MainForm's source is several
            // files, and an order across files would say nothing about this.
            string code = CodeOnly(Body(src, "public MainForm()") ?? "");
            int made = code.IndexOf("feed = new ChatFeed(ChatFeed.DefaultCapacity, PostFeed);");
            TestKit.Ok(made >= 0, "the feed is made with that road to its listeners and no other");
            int built = code.IndexOf("BuildUi(cfg);");
            TestKit.Ok(made >= 0 && built > made,
                "before the UI is built - building it can start the watcher that feeds it");
            string hear = CodeOnly(Body(src, "internal void HearLine(") ?? "");
            int offered = hear.IndexOf("parsed.FeedId = FeedOffer(");
            int toEngine = hear.IndexOf("OfferLine(parsed");
            TestKit.Ok(offered >= 0 && toEngine > offered,
                "and the watcher gives the feed line's id to the line it hands the engine");
        }

        // ---------------------------------------------------------------
        // The game writes a line sent to a channel back into its log under
        // the sender's own character name. That echo of something this
        // program typed is the one honest way to learn what the owner's
        // character is called - and somebody else saying the same words must
        // not be able to pass for it.
        // ---------------------------------------------------------------
        private static void TheEchoNamesTheCharacter()
        {
            // The rule on its own.
            TestKit.Ok(MainForm.EchoOf("$WTS four floors", FeedChannel.Trade, "WTS four floors"),
                "a line typed with the trade mark is echoed in trade");
            TestKit.Ok(MainForm.EchoOf("#hello all", FeedChannel.Global, "hello all")
                && MainForm.EchoOf("%come in", FeedChannel.Party, "come in")
                && MainForm.EchoOf("&maps are in", FeedChannel.Guild, "maps are in"),
                "and so for global, party and guild");
            TestKit.Ok(MainForm.EchoOf("$  WTS four floors  ", FeedChannel.Trade, "WTS four floors"),
                "blanks around the text do not count");
            TestKit.Ok(!MainForm.EchoOf("$WTS four floors", FeedChannel.Global, "WTS four floors"),
                "the same words in another channel are not its echo");
            TestKit.Ok(!MainForm.EchoOf("$WTS four floors", FeedChannel.Trade, "wts four floors"),
                "nor are nearly the same words");
            TestKit.Ok(!MainForm.EchoOf("@Buyer_One hello", FeedChannel.Global, "@Buyer_One hello")
                && !MainForm.EchoOf("@Buyer_One hello", FeedChannel.WhisperOut, "hello"),
                "a whisper is never echoed into a channel");
            TestKit.Ok(!MainForm.EchoOf("/trade 1", FeedChannel.Global, "/trade 1")
                && !MainForm.EchoOf("/invite Buyer_One", FeedChannel.Local, "/invite Buyer_One"),
                "nor is a command");
            TestKit.Ok(!MainForm.EchoOf("$", FeedChannel.Trade, "")
                && !MainForm.EchoOf("", FeedChannel.Trade, "") && !MainForm.EchoOf(null, FeedChannel.Trade, ""),
                "and nothing is the echo of nothing");
            FeedChannel[] open = new FeedChannel[]
            {
                FeedChannel.Trade, FeedChannel.Global, FeedChannel.Party, FeedChannel.Guild, FeedChannel.Local
            };
            bool anywhere = true;
            for (int i = 0; i < open.Length; i++)
                if (!MainForm.EchoOf(" plain words ", open[i], "plain words")) anywhere = false;
            TestKit.Ok(anywhere, "a line typed with no mark may come back in any of the five channels");
            TestKit.Ok(!MainForm.EchoOf("plain words", FeedChannel.WhisperIn, "plain words")
                && !MainForm.EchoOf("plain words", FeedChannel.WhisperOut, "plain words")
                && !MainForm.EchoOf("plain words", FeedChannel.System, "plain words"),
                "but not as a whisper, and not as the game speaking");

            // And through the form, the way the watcher meets it.
            MainForm f = QuietForm();
            try
            {
                DateTime t0 = new DateTime(2026, 12, 22, 19, 20, 0, DateTimeKind.Utc);
                TestKit.Eq(f.CharacterName, "", "the name is not known at the start");

                f.FeedOffer(LogLine(1, "$Buyer_One: WTS Trial of the Sekhemas, four floors"), t0, false);
                TestKit.Eq(f.CharacterName, "", "somebody's line teaches nothing when nothing was typed");

                f.NoteTyped("$WTS Trial of the Sekhemas, four floors", t0);
                f.FeedOffer(LogLine(2, "$Seller_One: WTS Trial of the Sekhemas, four floors"),
                    t0.AddMilliseconds(300), false);
                TestKit.Eq(f.CharacterName, "Seller_One", "the echo of a typed line names the character");
                TestKit.Eq(f.TypedLately(t0.AddMilliseconds(300)).Length, 0, "and uses that typed line up");

                f.FeedOffer(LogLine(3, "$Copy_Cat: WTS Trial of the Sekhemas, four floors"),
                    t0.AddMilliseconds(600), false);
                TestKit.Eq(f.CharacterName, "Seller_One",
                    "so the same words from somebody else, a moment later, change nothing");

                // Too late is not an echo.
                DateTime t1 = t0.AddMinutes(1);
                f.NoteTyped("$still selling", t1);
                f.FeedOffer(LogLine(4, "$Late_Comer: still selling"),
                    t1.AddMilliseconds(MainForm.EchoWindowMs + 1), false);
                TestKit.Eq(f.CharacterName, "Seller_One", "a match after the window has closed teaches nothing");

                // The wrong channel is not an echo, and does not use the line up.
                DateTime t2 = t0.AddMinutes(2);
                f.NoteTyped("$only in trade", t2);
                f.FeedOffer(LogLine(5, "#Wrong_Channel: only in trade"), t2.AddMilliseconds(100), false);
                TestKit.Eq(f.CharacterName, "Seller_One", "trade words read in global are somebody else's");
                f.FeedOffer(LogLine(6, "$Seller_Two: only in trade"), t2.AddMilliseconds(MainForm.EchoWindowMs), false);
                TestKit.Eq(f.CharacterName, "Seller_Two",
                    "the real echo still counts, at the very edge of the window - and a new name replaces the old");

                // Whispers and commands never teach.
                DateTime t3 = t0.AddMinutes(3);
                f.NoteTyped("@Buyer_One the invite is coming", t3);
                f.NoteTyped("/invite Buyer_One", t3);
                f.FeedOffer(LogLine(7, "@To Buyer_One: the invite is coming"), t3.AddMilliseconds(100), false);
                f.FeedOffer(LogLine(8, "#Trickster: @Buyer_One the invite is coming"), t3.AddMilliseconds(200), false);
                f.FeedOffer(LogLine(9, "#Trickster: /invite Buyer_One"), t3.AddMilliseconds(300), false);
                TestKit.Eq(f.CharacterName, "Seller_Two", "a typed whisper or command teaches nothing, whoever repeats it");
                TestKit.Eq(f.TypedLately(t3.AddMilliseconds(300)).Length, 2, "and neither is used up");

                // No mark: whatever channel is open in the game.
                DateTime t4 = t0.AddMinutes(4);
                string[] marks = new string[] { "$", "#", "%", "&", "" };
                string[] who = new string[] { "In_Trade", "In_Global", "In_Party", "In_Guild", "In_Local" };
                bool each = true;
                for (int i = 0; i < marks.Length; i++)
                {
                    DateTime at = t4.AddSeconds(i);
                    f.NoteTyped("come to my hideout " + i, at);
                    f.FeedOffer(LogLine(10 + i, marks[i] + who[i] + ": come to my hideout " + i),
                        at.AddMilliseconds(200), false);
                    if (f.CharacterName != who[i]) each = false;
                }
                TestKit.Ok(each, "a line typed with no mark is learnt from any of the five channels");
                TestKit.Eq(f.CharacterName, "In_Local", "the last of them being plain local chat");

                DateTime t5 = t0.AddMinutes(5);
                f.NoteTyped("come to my hideout", t5);
                f.FeedOffer(LogLine(20, "@From Trickster: come to my hideout"), t5.AddMilliseconds(100), false);
                f.FeedOffer(LogLine(21, ": come to my hideout"), t5.AddMilliseconds(200), false);
                TestKit.Eq(f.CharacterName, "In_Local", "but never from a whisper or from the game itself");

                // The name is a setting: it leaves with the next ordinary save.
                Settings snap = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(snap.CharacterName, "In_Local", "and the learnt name is what the next save writes");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // Whatever goes wrong inside the feed, FeedOffer answers 0 and the
        // watcher goes on: an exception on that thread would stop the tail,
        // the auto-invite's tail too, for the rest of the session. The feed
        // is taken away outright here, which is as wrong as it can get.
        // ---------------------------------------------------------------
        private static void ABrokenFeedDoesNotStopTheWatcher()
        {
            MainForm f = QuietForm();
            ChatFeed real = f.Feed;
            try
            {
                DateTime now = DateTime.UtcNow;
                string line = LogLine(1, "#Buyer_One: an ordinary line of global chat");
                object quiet;

                SetF(f, "feed", null);
                long id = -1;
                string threw = "";
                try
                {
                    id = f.FeedOffer(line, now, false);
                    f.FeedOffer(line, now, false);
                }
                catch (Exception ex) { threw = ex.GetType().Name + ": " + ex.Message; }
                TestKit.Check(threw.Length == 0, "with the feed gone FeedOffer still does not throw", threw);
                TestKit.Eq(id, 0L, "and answers that there is no feed line");
                TestKit.Ok(TryF(f, "feedQuiet", out quiet) && (bool)quiet,
                    "the failure was written down once and is not repeated per line");

                SetF(f, "feed", real);
                id = f.FeedOffer(line, now, false);
                TestKit.Ok(id > 0, "with the feed back the next line goes in");
                TestKit.Ok(TryF(f, "feedQuiet", out quiet) && !(bool)quiet,
                    "and a later failure would be written down again");
            }
            finally
            {
                SetF(f, "feed", real);
                Retire(f);
            }
        }

        // ================================================================
        // What the engine may be told. Parse finds its phrases anywhere in a
        // line, so a stranger could say them in a public channel and be
        // believed: "@From Victim: +" in global chat was an invite for anybody
        // he cared to name, and the game's own sentences - an arrival, a full
        // party, a level load, the log's opening banner - stopped the cycle or
        // wiped what the engine knew. HearLine is the one place a line of the
        // log goes through, so everything below goes through it, with no
        // watcher thread: the auto-invite is marked on by its field alone.
        // ================================================================

        private static string DebugLine(int second, string message)
        {
            return "2026/12/22 19:20:" + second.ToString("00")
                + " 123456789 3ef23181 [DEBUG Client 15528] " + message;
        }

        // An engine, a counting stand-in for the gateway (a plus is a buyer,
        // anything else is noise), and the auto-invite marked ON. Marked, not
        // switched: no click, no StartWatcher, and an empty log path - so no
        // watcher thread exists on this form and no poll can run behind it.
        private static InviteEngine ArmedEngine(MainForm f, int[] calls)
        {
            InviteEngine e = PlantEngine(f, null);
            SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
            {
                Interlocked.Increment(ref calls[0]);
                return t.IndexOf('+') >= 0 ? "BUY" : "JUNK";
            }));
            SetF(f, "gameLogPath", "");
            SetF(f, "inviteOn", true);
            return e;
        }

        // The engine's state, read the way the form reads it: under its lock.
        private static int ArrivedIn(MainForm f, InviteEngine e)
        {
            lock (F(f, "engineLock")) { return e.Arrived; }
        }

        private static int RememberedOf(MainForm f, InviteEngine e, string name, DateTime now)
        {
            lock (F(f, "engineLock")) { return e.ContextFor(name, now).Length; }
        }

        private static bool FullIn(MainForm f, InviteEngine e)
        {
            lock (F(f, "engineLock")) { return e.PartyFull; }
        }

        // One real whisper through HearLine, waited out: back when the
        // decision feed has its row, so the engine has finished with it.
        private static bool HearWhisper(MainForm f, string raw, DateTime now)
        {
            DecisionLog decisions = (DecisionLog)F(f, "decisions");
            int rows = decisions.Count;
            f.HearLine(raw, now);
            return WaitFor(delegate() { return decisions.Count > rows && PoolIdle(f); }, Patience);
        }

        // ---------------------------------------------------------------
        // Each case has its control beside it: the very same line, handed to
        // the engine the old way, DOES move it. Without the guard in HearLine
        // every one of these would fail.
        // ---------------------------------------------------------------
        private static void AStrangersWordsDoNotReachTheEngine()
        {
            DateTime now = DateTime.UtcNow;

            // A whisper faked in global chat.
            MainForm f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                DecisionLog decisions = (DecisionLog)F(f, "decisions");
                string forged = LogLine(1, "#Villain_One: @From Victim_One: + let me into the four floor run");

                f.HearLine(forged, now);
                TestKit.Ok(WaitFor(delegate() { return PoolIdle(f); }, Patience), "no reader is busy with it");
                TestKit.Eq(calls[0], 0, "a whisper faked in global costs no classifier call");
                TestKit.Eq(e.InvitesSent, 0, "invites nobody");
                TestKit.Eq(decisions.Count, 0, "leaves no row in the decision feed");
                TestKit.Eq(Call(f, "InboxCount"), 0, "and nothing to type");
                FeedLine[] shown = f.Feed.Snapshot();
                TestKit.Eq(shown.Length, 1, "the overlay still shows the line, once");
                if (shown.Length == 1)
                {
                    TestKit.Eq(shown[0].Channel, FeedChannel.Global, "as what it is: global chat");
                    TestKit.Eq(shown[0].Name, "Villain_One", "from the one who said it");
                    TestKit.Eq(shown[0].Text, "@From Victim_One: + let me into the four floor run",
                        "with everything he said");
                    TestKit.Eq(shown[0].State, FeedVerdict.None, "and no verdict awaited");
                }

                ChatLine old = ChatLog.Parse(forged);
                TestKit.Ok(old.Kind == ChatKind.Whisper && old.Name == "Victim_One",
                    "control: Parse does take it for a whisper from the victim");
                Call(f, "OfferLine", old, now);
                TestKit.Ok(WaitFor(delegate() { return e.InvitesSent == 1 && PoolIdle(f); }, Patience),
                    "control: handed over the old way, the victim is invited");
            }
            finally { Retire(f); }

            // The game's refusal, faked in trade chat.
            f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                DecisionLog decisions = (DecisionLog)F(f, "decisions");
                string forged = LogLine(2,
                    "$Villain_Two: Failed to send invitation because your party is already full.");

                f.HearLine(forged, now);
                TestKit.Ok(!FullIn(f, e), "the game's refusal faked in trade does not fill the party");
                TestKit.Eq(decisions.Count, 0, "and stops nothing: no 'party full' row");
                TestKit.Eq(F(f, "stopPending"), false, "no stop is waiting");
                FeedLine[] shown = f.Feed.Snapshot();
                TestKit.Ok(shown.Length == 1 && shown[0].Channel == FeedChannel.Trade,
                    "the overlay shows it as the trade chat it is");

                ChatLine old = ChatLog.Parse(forged);
                TestKit.Eq(old.Kind, ChatKind.PartyFull, "control: Parse does take it for the game's refusal");
                Call(f, "ProcessLine", old, now);
                TestKit.Ok(FullIn(f, e), "control: handed over the old way, the party is full");
                TestKit.Eq(decisions.Count, 1, "control: and the cycle is told to stop");
            }
            finally { Retire(f); }

            // An arrival, faked in global chat.
            f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                // An arrival only counts for somebody who was invited.
                TestKit.Ok(HearWhisper(f, LogLine(3, "@From Victim_Three: +"), now) && e.InvitesSent == 1,
                    "somebody really was invited");
                string forged = LogLine(4, "#Villain_Three: Victim_Three has joined the area.");

                f.HearLine(forged, now.AddSeconds(1));
                TestKit.Eq(ArrivedIn(f, e), 0, "an arrival faked in global counts nobody in");

                ChatLine old = ChatLog.Parse(forged);
                TestKit.Ok(old.Kind == ChatKind.Joined && old.Name == "Victim_Three",
                    "control: Parse does take it for his arrival");
                Call(f, "ProcessLine", old, now.AddSeconds(2));
                TestKit.Eq(ArrivedIn(f, e), 1, "control: handed over the old way, he is counted in");
            }
            finally { Retire(f); }

            // The log's banner and a level load, faked in global chat.
            f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                string banner = LogLine(8, "#Villain_Four: ***** LOG FILE OPENING *****");
                string load = LogLine(9, "#Villain_Four: Generating level 68 area \"x\" with seed 1");

                // Something worth losing: a man who arrived, and what another said.
                bool built = HearWhisper(f, LogLine(5, "@From Buyer_In: +"), now);
                f.HearLine(LogLine(6, ": Buyer_In has joined the area."), now.AddSeconds(1));
                built = HearWhisper(f, LogLine(7, "@From Buyer_Ctx: hello, are you the one selling"),
                    now.AddSeconds(2)) && built;
                TestKit.Ok(built && ArrivedIn(f, e) == 1 && RememberedOf(f, e, "Buyer_Ctx", now.AddSeconds(2)) == 1,
                    "the engine holds an arrival and a buyer's words");

                f.HearLine(banner, now.AddSeconds(3));
                f.HearLine(load, now.AddSeconds(4));
                TestKit.Eq(ArrivedIn(f, e), 1, "a banner and a level load faked in global do not empty the party count");
                TestKit.Eq(RememberedOf(f, e, "Buyer_Ctx", now.AddSeconds(4)), 1, "nor wipe what the buyer said");

                TestKit.Eq(ChatLog.Parse(banner).Kind, ChatKind.LogReopened,
                    "control: Parse does take the banner for a reopened log");
                Call(f, "ProcessLine", ChatLog.Parse(banner), now.AddSeconds(5));
                TestKit.Ok(ArrivedIn(f, e) == 0 && RememberedOf(f, e, "Buyer_Ctx", now.AddSeconds(5)) == 0,
                    "control: handed over the old way, it wipes both");

                // The same again for the level load, on the state put back.
                f.HearLine(LogLine(10, ": Buyer_In has joined the area."), now.AddSeconds(6));
                built = HearWhisper(f, LogLine(11, "@From Buyer_Ctx: still here, are you there"), now.AddSeconds(7));
                TestKit.Ok(built && ArrivedIn(f, e) == 1 && RememberedOf(f, e, "Buyer_Ctx", now.AddSeconds(7)) == 1,
                    "(the arrival and the words are back)");
                TestKit.Eq(ChatLog.Parse(load).Kind, ChatKind.RunStart,
                    "control: Parse does take the other for a level load");
                Call(f, "ProcessLine", ChatLog.Parse(load), now.AddSeconds(8));
                TestKit.Ok(ArrivedIn(f, e) == 0 && RememberedOf(f, e, "Buyer_Ctx", now.AddSeconds(8)) == 0,
                    "control: and it wipes both as well");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // The other half of the same rule: a whisper is never the game
        // speaking. Parse looks for an arrival before it looks for a whisper,
        // so a buyer who whispers the game's own sentence was read as that
        // sentence - with somebody else's name in it.
        // ---------------------------------------------------------------
        private static void AWhisperStaysAWhisperWhateverItSays()
        {
            MainForm f = QuietForm();
            var hold = new ManualResetEvent(false);
            try
            {
                InviteEngine e = PlantEngine(f, null);
                // The reader is held on the one line this test is about, so
                // the feed can be seen waiting for it.
                SetF(f, "model", new ModelClassifier(delegate(string[] h, string t)
                {
                    if (t.IndexOf("joined the area") >= 0) hold.WaitOne(Patience);
                    return t.IndexOf('+') >= 0 ? "BUY" : "JUNK";
                }));
                SetF(f, "gameLogPath", "");
                SetF(f, "inviteOn", true);
                DecisionLog decisions = (DecisionLog)F(f, "decisions");
                DateTime now = DateTime.UtcNow;

                TestKit.Ok(HearWhisper(f, LogLine(1, "@From Victim_Five: +"), now) && e.InvitesSent == 1,
                    "somebody really was invited");

                string sly = LogLine(2, "@From Buyer_One: Victim_Five has joined the area.");
                ChatLine old = ChatLog.Parse(sly);
                TestKit.Ok(old.Kind == ChatKind.Joined && old.Name == "Victim_Five",
                    "control: Parse reads this whisper as the victim's arrival");

                int rows = decisions.Count;
                f.HearLine(sly, now.AddSeconds(1));
                FeedLine[] shown = f.Feed.Snapshot();
                FeedLine waiting = shown.Length == 2 ? shown[1] : null;
                TestKit.Ok(waiting != null, "the whisper is in the feed");
                if (waiting != null)
                {
                    TestKit.Eq(waiting.Channel, FeedChannel.WhisperIn, "as a whisper to me");
                    TestKit.Eq(waiting.Name, "Buyer_One", "from the one who wrote it");
                    TestKit.Eq(waiting.Text, "Victim_Five has joined the area.", "saying what he wrote");
                    TestKit.Eq(waiting.State, FeedVerdict.Pending, "and waiting for a verdict like any other");
                }

                hold.Set();
                TestKit.Ok(WaitFor(delegate() { return decisions.Count == rows + 1 && PoolIdle(f); }, Patience),
                    "it is read as a whisper");
                FeedLine done = waiting == null ? null : f.Feed.Find(waiting.Id);
                TestKit.Ok(done != null && done.State == FeedVerdict.Decided && done.Label == ChatLabel.Junk,
                    "and decided as one");
                TestKit.Ok(decisions.Text.IndexOf("Buyer_One") >= 0, "under the name of the one who wrote it");
                TestKit.Eq(ArrivedIn(f, e), 0, "nobody is counted in");

                Call(f, "ProcessLine", old, now.AddSeconds(2));
                TestKit.Eq(ArrivedIn(f, e), 1, "control: handed over the old way, the victim would have been");
            }
            finally
            {
                hold.Set();
                Retire(f);
            }
        }

        // ---------------------------------------------------------------
        // And the guard must cost the engine nothing it had: a whisper, an
        // arrival, a level load (the client says that to itself, at DEBUG) and
        // the log's opening banner (a line with no header at all) go through
        // HearLine to the engine exactly as they went before.
        // ---------------------------------------------------------------
        private static void TheGamesOwnLinesStillReachTheEngine()
        {
            MainForm f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                DateTime now = DateTime.UtcNow;

                TestKit.Ok(HearWhisper(f, LogLine(1, "@From Buyer_One: +"), now) && e.InvitesSent == 1,
                    "a real whisper is read and invited");
                TestKit.Eq(calls[0], 1, "for one classifier call");
                FeedLine[] shown = f.Feed.Snapshot();
                TestKit.Ok(shown.Length == 1 && shown[0].Channel == FeedChannel.WhisperIn
                    && shown[0].State == FeedVerdict.Decided && shown[0].Label == ChatLabel.Buy,
                    "and the overlay shows it with its verdict");

                f.HearLine(LogLine(2, ": Buyer_One has joined the area."), now.AddSeconds(1));
                TestKit.Eq(ArrivedIn(f, e), 1, "a real arrival is counted in");

                TestKit.Ok(HearWhisper(f, LogLine(3, "@From Buyer_Two: hello, are you the one selling"),
                    now.AddSeconds(2)) && RememberedOf(f, e, "Buyer_Two", now.AddSeconds(2)) == 1,
                    "a buyer's words are remembered");

                f.HearLine(DebugLine(4, "Generating level 68 area \"x\" with seed 1"), now.AddSeconds(3));
                TestKit.Ok(ArrivedIn(f, e) == 0 && RememberedOf(f, e, "Buyer_Two", now.AddSeconds(3)) == 0,
                    "a level load under the client's DEBUG header starts the run, as before");

                f.HearLine(LogLine(5, ": Buyer_One has joined the area."), now.AddSeconds(4));
                TestKit.Ok(HearWhisper(f, LogLine(6, "@From Buyer_Two: still here"), now.AddSeconds(5))
                    && ArrivedIn(f, e) == 1 && RememberedOf(f, e, "Buyer_Two", now.AddSeconds(5)) == 1,
                    "(the arrival and the words are back)");

                f.HearLine("2026/12/22 19:21:00 ***** LOG FILE OPENING *****", now.AddSeconds(6));
                TestKit.Ok(ArrivedIn(f, e) == 0 && RememberedOf(f, e, "Buyer_Two", now.AddSeconds(6)) == 0,
                    "and so does the log's opening banner, on its line with no header");

                TestKit.Eq(f.Feed.Count, 5, "the overlay saw the five that are chat, not the client's own two");

                object last, said;
                TestKit.Ok(TryF(f, "distrustLast", out last) && (string)last == ""
                    && TryF(f, "distrustSaid", out said) && (DateTime)said == DateTime.MinValue,
                    "and none of the game's own lines left a note of distrust");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // With the auto-invite off the same road feeds the overlay and nothing
        // else - the proof without a thread of what the tail tests show with one.
        // ---------------------------------------------------------------
        private static void WithAutoInviteOffHearLineFeedsOnlyTheOverlay()
        {
            MainForm f = QuietForm();
            try
            {
                int[] calls = new int[1];
                InviteEngine e = ArmedEngine(f, calls);
                SetF(f, "inviteOn", false);
                DecisionLog decisions = (DecisionLog)F(f, "decisions");
                DateTime now = DateTime.UtcNow;
                string whisper = LogLine(1, "@From Buyer_One: + is there room in the four floor run");

                f.HearLine(whisper, now);
                f.HearLine(LogLine(2, ": Buyer_One has joined the area."), now);
                TestKit.Ok(WaitFor(delegate() { return PoolIdle(f); }, Patience), "no reader is busy");
                TestKit.Eq(calls[0], 0, "the whisper cost no classifier call");
                TestKit.Eq(e.InvitesSent, 0, "nobody was invited");
                TestKit.Eq(decisions.Count, 0, "the decision feed has no row");
                TestKit.Eq(Call(f, "InboxCount"), 0, "nothing is waiting to be typed");

                FeedLine[] shown = f.Feed.Snapshot();
                TestKit.Eq(shown.Length, 2, "the overlay has both lines");
                if (shown.Length == 2)
                {
                    TestKit.Ok(shown[0].Channel == FeedChannel.WhisperIn && shown[0].State == FeedVerdict.None
                        && shown[0].Text == "+ is there room in the four floor run",
                        "the whisper, whole, with no verdict awaited");
                    TestKit.Eq(shown[1].Channel, FeedChannel.System, "and the game's notice");
                }

                SetF(f, "inviteOn", true);
                TestKit.Ok(HearWhisper(f, whisper, now.AddSeconds(1)) && e.InvitesSent == 1,
                    "control: with the auto-invite on, the same whisper is read and invited");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // A line the engine was not allowed to take the way Parse read it is
        // written down - a real line of the game in a shape nobody has seen
        // yet must show itself, not vanish. But what is written is ours, word
        // for word: the line may be a stranger's, composed to be read in the
        // journal, and a flood of them must not fill it.
        // ---------------------------------------------------------------
        private static void DistrustIsWrittenDownWithoutTheWords()
        {
            string forged = LogLine(1, "#Villain_One: @From Victim_One: + come to my hideout now");
            string note = MainForm.DistrustNote(forged, ChatKind.Whisper, ChatKind.None, 0);
            TestKit.Ok(note.IndexOf("parse=Whisper") >= 0 && note.IndexOf("engine=None") >= 0
                && note.IndexOf("channel=Global") >= 0 && note.IndexOf("header=INFO") >= 0
                && note.IndexOf("skipped=0") >= 0,
                "the note says how Parse read the line, what the engine was told, the channel and the header: " + note);
            TestKit.Ok(note.IndexOf("Villain") < 0 && note.IndexOf("Victim") < 0,
                "it names nobody");
            TestKit.Ok(note.IndexOf("hideout") < 0 && note.IndexOf("come") < 0 && note.IndexOf("now") < 0
                && note.IndexOf('+') < 0 && note.IndexOf('@') < 0,
                "and repeats no word of the message");
            TestKit.Ok(MainForm.DistrustNote(forged, ChatKind.Whisper, ChatKind.None, 7).EndsWith("skipped=7"),
                "it carries how many went unwritten before it");

            TestKit.Eq(MainForm.HeaderLevel(forged), "INFO", "the client's INFO header is called INFO");
            TestKit.Eq(MainForm.HeaderLevel(DebugLine(2, "Generating level 68 area \"x\" with seed 1")), "DEBUG",
                "its DEBUG header DEBUG");
            TestKit.Eq(MainForm.HeaderLevel("2026/12/22 19:21:00 ***** LOG FILE OPENING *****"), "none",
                "a line with no header has none");
            TestKit.Eq(MainForm.HeaderLevel(null), "none", "nor has no line at all");
            string bracketed = "#Villain_Two: [Victim_Two said] @From Victim_Two: +";
            TestKit.Eq(MainForm.HeaderLevel(bracketed), "other",
                "and what a player put in brackets is not repeated as a level");
            TestKit.Ok(MainForm.DistrustNote(bracketed, ChatKind.Whisper, ChatKind.None, 0).IndexOf("Victim") < 0,
                "so it cannot get into the note that way either");

            string summary = Journal.Summarize(new string[] { Journal.Line(DateTime.Now, Journal.App, note) });
            TestKit.Ok(summary.IndexOf("\u041e\u0448\u0438\u0431\u043e\u043a: 0") >= 0,
                "the day's summary does not count such a note as an error");

            MainForm f = QuietForm();
            try
            {
                int[] calls = new int[1];
                ArmedEngine(f, calls);
                DateTime t0 = new DateTime(2026, 12, 22, 16, 20, 0, DateTimeKind.Utc);
                object last, skipped, said;

                f.HearLine(forged, t0);
                bool have = TryF(f, "distrustLast", out last);
                TestKit.Ok(have, "the form keeps the last note it wrote");
                if (!have) return;
                string first = (string)last;
                TestKit.Eq(first, MainForm.DistrustNote(forged, ChatKind.Whisper, ChatKind.None, 0),
                    "the first line the engine was not told as read is written down");

                f.HearLine(LogLine(2, "$Villain_Two: Failed to send invitation because your party is already full."),
                    t0.AddSeconds(1));
                f.HearLine(LogLine(3, "#Villain_Three: Victim_Three has joined the area."), t0.AddMilliseconds(9999));
                TryF(f, "distrustLast", out last);
                TryF(f, "distrustSkipped", out skipped);
                TestKit.Eq((string)last, first, "a second and a third inside ten seconds are not");
                TestKit.Eq(skipped, 2, "they are counted instead");

                f.HearLine(LogLine(4, "#Villain_Four: ***** LOG FILE OPENING *****"), t0.AddSeconds(10));
                TryF(f, "distrustLast", out last);
                TryF(f, "distrustSkipped", out skipped);
                TryF(f, "distrustSaid", out said);
                TestKit.Eq((string)last,
                    MainForm.DistrustNote(LogLine(4, "#Villain_Four: ***** LOG FILE OPENING *****"),
                        ChatKind.LogReopened, ChatKind.None, 2),
                    "ten seconds on the next one is written, and says two went unwritten");
                TestKit.Eq(skipped, 0, "and the count starts again");
                TestKit.Eq(said, t0.AddSeconds(10), "from that moment");
                TestKit.Eq(calls[0], 0, "none of the four reached the classifier");
            }
            finally { Retire(f); }
        }

        // ---------------------------------------------------------------
        // Pinned in the source, because a second road past HearLine would be
        // invisible to every test above: the loop must read no line itself.
        // ---------------------------------------------------------------
        private static void TheLoopHearsEveryLineThroughHearLine()
        {
            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string loop = CodeOnly(Body(src, "private void WatcherLoop(") ?? "");
            TestKit.Ok(loop.IndexOf("HearLine(") >= 0, "the watcher loop hands each line to HearLine");
            TestKit.Ok(loop.IndexOf("PollInvites(") >= 0 && loop.IndexOf("PollPanel(") >= 0,
                "and still polls where it always did");
            TestKit.Ok(loop.IndexOf("ChatLog.Parse(") < 0 && loop.IndexOf("OfferLine(") < 0
                && loop.IndexOf("ProcessLine(") < 0,
                "it reads no line and tells the engine nothing by itself");

            string hear = CodeOnly(Body(src, "internal void HearLine(") ?? "");
            int trusted = hear.IndexOf("ChatLog.Trusted(");
            int toEngine = hear.IndexOf("OfferLine(");
            TestKit.Ok(trusted >= 0 && toEngine > trusted,
                "HearLine asks what the engine may be told before it tells it anything");
            TestKit.Ok(hear.IndexOf("ChatLine parsed = ChatLog.Trusted(") >= 0 && hear.IndexOf("OfferLine(parsed") >= 0
                && hear.IndexOf("ProcessLine(") < 0,
                "and what it hands over is that answer, never Parse's own reading");

            // The note goes into the journal as APP. The day's summary counts
            // every ERROR line as a failure of ours, and a forgery is not one.
            string note = CodeOnly(Body(src, "private void NoteDistrust(") ?? "");
            TestKit.Ok(note.IndexOf("J(Journal.App,") >= 0 && note.IndexOf("Journal.Error") < 0,
                "the note of distrust is journalled as APP, not as an error");
        }

        // ================================================================
        // What "the log is being read" used to mean - the auto-invite is on -
        // and no longer does. Five places took the one for the other.
        // ================================================================

        private static string TailPath(MainForm f)
        {
            LogTail tail = F(f, "tail") as LogTail;
            return tail == null ? null : tail.Path;
        }

        // ---------------------------------------------------------------
        // The update button declines while a restart would cut something off.
        // A tail kept for the overlay alone holds nothing a restart would
        // lose, and "stop the macro and the auto-invite first" is not
        // something he can do about it. The question is put to the form
        // directly: pressing the button for real goes out to GitHub.
        // ---------------------------------------------------------------
        private static void AnUpdateWaitsOnlyForWhatItWouldInterrupt()
        {
            MainForm f = QuietForm();
            try
            {
                TestKit.Ok(!f.UpdateWouldInterrupt(), "with nothing running an update interrupts nothing");

                SetF(f, "running", true);
                TestKit.Ok(f.UpdateWouldInterrupt(), "a spam cycle that runs would be cut off");
                SetF(f, "running", false);

                SetF(f, "workerRunning", true);
                TestKit.Ok(f.UpdateWouldInterrupt(), "so would a line that is being typed");
                SetF(f, "workerRunning", false);

                // The two flags only: no thread stands behind them here.
                SetF(f, "watcherRunning", true);
                SetF(f, "inviteOn", true);
                TestKit.Ok(f.UpdateWouldInterrupt(), "and so would the auto-invite reading the log");

                SetF(f, "inviteOn", false);
                TestKit.Ok(!f.UpdateWouldInterrupt(), "the tail kept for the overlay alone is no reason to wait");

                SetF(f, "watcherRunning", false);
                SetF(f, "inviteOn", true);
                TestKit.Ok(!f.UpdateWouldInterrupt(), "nor is a ticked auto-invite with no log to read");
                SetF(f, "inviteOn", false);
            }
            finally { Retire(f); }

            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }
            string check = CodeOnly(Body(src, "private void CheckForUpdate(") ?? "");
            int asked = check.IndexOf("if (UpdateWouldInterrupt())");
            int goes = check.IndexOf("new Thread(UpdateWorker)");
            TestKit.Ok(asked >= 0 && goes > asked, "the button asks that question before it starts anything");
            TestKit.Ok(check.IndexOf("watcherRunning") < 0, "and decides by nothing else");
        }

        // ---------------------------------------------------------------
        // The tail is on one log; he points the program at another and
        // something calls StartWatcher - the auto-invite's tick, in the
        // complaint. The thread was alive, so nothing moved, and the engine
        // went on being fed from the old file. Staged with the overlay's
        // own call into StartWatcher, which may run with the auto-invite off.
        // ---------------------------------------------------------------
        private static void ALiveTailMovesToANewLog()
        {
            if (!RealWatcherAllowed("a live tail moves to a new log")) return;

            string first = TempLog();
            string second = TempLog();
            MainForm f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", first);
                f.SetFeedWanted(true);
                Thread one = F(f, "watcher") as Thread;
                TestKit.Ok(one != null && one.IsAlive
                    && WaitFor(delegate() { return TailPrimed(f); }, Patience), "the tail reads the first log");
                if (one == null) return;

                // The same file, spelled another way.
                SetF(f, "gameLogPath", "  " + first.ToUpperInvariant() + "  ");
                f.SetFeedWanted(true);
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), one) && one.IsAlive,
                    "the same path in other letters, with blanks round it, moves nothing");

                // A path with no file behind it.
                SetF(f, "gameLogPath", second + ".gone");
                f.SetFeedWanted(true);
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), one) && TailPath(f) == first,
                    "a path that names no file leaves the tail where it works");

                // Another log that is there.
                SetF(f, "gameLogPath", second);
                f.SetFeedWanted(true);
                Thread two = F(f, "watcher") as Thread;
                bool moved = two != null && !object.ReferenceEquals(two, one) && two.IsAlive;
                TestKit.Ok(moved, "pointed at another log that is there, the tail starts again");
                TestKit.Eq(TailPath(f), second, "on that log");
                if (!moved) return;
                TestKit.Ok(WaitFor(delegate() { return !one.IsAlive; }, Patience), "the thread on the old log leaves");
                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "the new one finds the end of its log");

                Append(first, Line("#Buyer_Old: written to the log nobody reads now"));
                Append(second, Line("#Buyer_New: written to the log he pointed at"));
                TestKit.Ok(WaitFor(delegate() { return f.Feed.Count >= 1 && TailReadAll(f, second); }, Patience),
                    "what is written to the new log is read");
                FeedLine[] shown = f.Feed.Snapshot();
                TestKit.Ok(shown.Length == 1 && shown[0].Name == "Buyer_New",
                    "and nothing from the old one (" + shown.Length + " line(s) in the feed)");
                TestKit.Eq(F(f, "inviteOn"), false, "the auto-invite was off the whole time");
            }
            finally
            {
                Retire(f);
                TryDelete(first);
                TryDelete(second);
            }
        }

        // ---------------------------------------------------------------
        // An exception on the watcher thread ends it for good: the flag goes
        // down and the form is left holding a thread that has finished. With
        // the overlay open, unticking the auto-invite then went all the way
        // to "Watcher off." - the branch that keeps the tail for the overlay
        // only looked at a tail that was running - and the overlay sat there
        // with nobody reading for it.
        // ---------------------------------------------------------------
        private static void UntickingRevivesADeadTailForTheOverlay()
        {
            if (!RealWatcherAllowed("unticking revives a dead tail for the overlay")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                // What the exception leaves behind, set by hand.
                Thread dead = new Thread(delegate() { });
                dead.IsBackground = true;
                dead.Start();
                TestKit.Ok(dead.Join(Patience), "(a thread that has ended)");
                SetF(f, "gameLogPath", path);
                SetF(f, "tail", new LogTail(path));
                SetF(f, "watcher", dead);
                SetF(f, "watcherRunning", false);
                SetF(f, "feedWanted", true);

                Untick(f);
                TestKit.Eq(F(f, "inviteOn"), false, "the switch says off");
                Thread tail = F(f, "watcher") as Thread;
                bool back = tail != null && !object.ReferenceEquals(tail, dead) && tail.IsAlive && f.TailRunning;
                TestKit.Ok(back, "unticking with the overlay open and the tail dead starts the tail again");
                TestKit.Eq(((Label)F(f, "lblDetail")).Text, MainForm.FeedOnlyStatus,
                    "and says the log is read for the overlay");
                if (!back) return;

                TestKit.Ok(WaitFor(delegate() { return TailPrimed(f); }, Patience),
                    "the tail that came back finds the end of the log");
                Append(path, Line("#Buyer_One: read by the tail that came back"));
                TestKit.Ok(WaitFor(delegate() { return f.Feed.Count == 1; }, Patience),
                    "and the overlay gets its lines again");
                TestKit.Ok(F(f, "engine") == null, "with no engine built for it");
            }
            finally
            {
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // A watcher thread that fails says so on the status line, writes it
        // in the journal and lowers the flag. It checked first that it had
        // not been replaced - but the flag came down last, after the two
        // writes, and a tail restarted in that gap had its flag lowered by
        // the thread it replaced. The journal is held shut here, which stops
        // the failing thread exactly in that gap for as long as the test
        // needs.
        // ---------------------------------------------------------------
        private static void AFailedThreadDoesNotSwitchOffItsSuccessor()
        {
            if (!RealWatcherAllowed("a failed thread does not switch off its successor")) return;

            FieldInfo gate = typeof(Journal).GetField("_file", BindingFlags.Static | BindingFlags.NonPublic);
            object journal = gate == null ? null : gate.GetValue(null);
            TestKit.Ok(journal != null, "the journal's lock is where it was");
            if (journal == null) return;

            string path = TempLog();
            MainForm f = QuietForm();
            bool held = false;
            try
            {
                SetF(f, "gameLogPath", path);
                f.SetFeedWanted(true);
                Thread failing = F(f, "watcher") as Thread;
                TestKit.Ok(failing != null && failing.IsAlive
                    && WaitFor(delegate() { return TailPrimed(f); }, Patience), "a tail is reading");
                object tail = F(f, "tail");
                object was;
                bool reachable = failing != null && TryF(tail, "_path", out was);
                TestKit.Ok(reachable, "the tail's path is where it was");
                if (!reachable) return;

                Monitor.Enter(journal);
                held = true;

                // Its next read throws: no path at all is not an I/O error,
                // and those are the only ones the tail swallows.
                SetF(tail, "_path", null);

                TestKit.Ok(WaitFor(delegate() { return !f.TailRunning; }, Patience),
                    "a thread that fails lowers the flag at once, before it writes a word");

                // He restarts the tail while that thread is still at the journal.
                f.SetFeedWanted(false);
                f.SetFeedWanted(true);
                Thread next = F(f, "watcher") as Thread;
                bool restarted = next != null && !object.ReferenceEquals(next, failing) && next.IsAlive;
                TestKit.Ok(restarted && f.TailRunning, "the tail is started again meanwhile");

                Monitor.Exit(journal);
                held = false;
                TestKit.Ok(WaitFor(delegate() { return !failing.IsAlive; }, Patience),
                    "the failed thread writes its last words and goes");
                if (!restarted) return;

                bool primed = WaitFor(delegate() { return TailPrimed(f); }, Patience);
                Append(path, Line("#Buyer_One: read after the other thread failed"));
                bool reads = primed && WaitFor(delegate() { return TailReadAll(f, path); }, Patience);
                TestKit.Ok(reads && f.TailRunning && next.IsAlive,
                    "and the thread that took over is still reading: its flag was left alone");
            }
            finally
            {
                if (held) Monitor.Exit(journal);
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // Loading a profile that has the auto-invite off used to leave its
        // tail running. The loop no longer feeds the engine then, which is
        // right - but the thread lived on with nobody wanting it: the update
        // button refused, and the next tick found "a tail that already runs"
        // and never looked at the path again.
        // ---------------------------------------------------------------
        private static void AProfileWithAutoInviteOffStopsTheTail()
        {
            // The flags and a parked thread: what the form holds while the
            // auto-invite's own tail runs, without a loop behind it.
            MainForm f = QuietForm();
            ManualResetEvent release = new ManualResetEvent(false);
            Thread standIn = new Thread(delegate() { release.WaitOne(); });
            standIn.IsBackground = true;
            try
            {
                standIn.Start();
                Settings off = (Settings)Call(f, "CaptureSettings");
                off.InviteOn = false;
                Settings on = (Settings)Call(f, "CaptureSettings");
                on.InviteOn = true;

                SetF(f, "watcher", standIn);
                SetF(f, "watcherRunning", true);
                SetF(f, "inviteOn", true);
                SetF(f, "feedWanted", false);
                Call(f, "AdoptInviteSettings", on);
                TestKit.Ok((bool)F(f, "watcherRunning") && object.ReferenceEquals(F(f, "watcher"), standIn),
                    "a profile that keeps the auto-invite on leaves its tail alone");

                SetF(f, "feedWanted", true);
                Call(f, "AdoptInviteSettings", off);
                TestKit.Eq(F(f, "inviteOn"), false, "a profile with the auto-invite off switches it off");
                TestKit.Ok((bool)F(f, "watcherRunning") && object.ReferenceEquals(F(f, "watcher"), standIn),
                    "and leaves the tail to the overlay while that is open");

                SetF(f, "inviteOn", true);
                SetF(f, "feedWanted", false);
                Call(f, "AdoptInviteSettings", off);
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "with nobody else wanting the log, it stops the tail");
                TestKit.Ok(!f.UpdateWouldInterrupt(), "so an update no longer has anything to wait for");
            }
            finally
            {
                release.Set();
                Retire(f);
            }

            // The same with a real thread, through BuildUi - what a profile
            // load and a theme switch both go through. The auto-invite is off
            // from start to finish: the tail is the overlay's, and the overlay
            // is then taken away behind the form's back, which leaves exactly
            // the thread nobody wants.
            if (!RealWatcherAllowed("a profile with auto-invite off stops a real tail")) return;

            string path = TempLog();
            f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", path);
                f.SetFeedWanted(true);
                Thread tail = F(f, "watcher") as Thread;
                TestKit.Ok(tail != null && tail.IsAlive
                    && WaitFor(delegate() { return TailPrimed(f); }, Patience), "a tail is reading");
                if (tail == null) return;

                SetF(f, "feedWanted", false);
                Settings profile = (Settings)Call(f, "CaptureSettings");
                TestKit.Ok(!profile.InviteOn, "the profile has the auto-invite off");
                Call(f, "BuildUi", profile);

                TestKit.Ok(WaitFor(delegate() { return !tail.IsAlive; }, Patience),
                    "loading it ends the thread nobody wants");
                TestKit.Ok(!f.TailRunning && F(f, "watcher") == null, "and the form knows");
            }
            finally
            {
                Classifier.AskPriceDiv = Classifier.OwnerPriceDiv;
                Retire(f);
                TryDelete(path);
            }
        }

        // ---------------------------------------------------------------
        // A profile may carry the auto-invite switched off, and loading one
        // used to switch it off in silence: the owner saw "Profile "X"
        // loaded." and nothing else, then waited for invites that were never
        // going to come. The switch now says the owner's own words, pinned in
        // the status bar so the next routine line cannot push them out, and
        // writes them into the journal. Keyed on the on->off switch, not on
        // the watcher, which may stay up for the overlay's feed.
        // ---------------------------------------------------------------
        private static void AProfileThatSwitchesTheAutoInviteOffSaysSo()
        {
            MainForm f = QuietForm();
            try
            {
                StatusBarView bar = (StatusBarView)F(f, "statusBar");
                TestKit.Ok(bar != null, "there is a status bar to pin the words in");
                if (bar == null) return;

                Settings off = (Settings)Call(f, "CaptureSettings");
                off.InviteOn = false;
                Settings on = (Settings)Call(f, "CaptureSettings");
                on.InviteOn = true;

                // On -> off, with the feed still wanting the tail: the words.
                SetF(f, "inviteOn", true);
                SetF(f, "feedWanted", true);
                bar.SayPinned("", 1);
                bar.Say("routine chatter");
                Call(f, "AdoptInviteSettings", off);
                TestKit.Eq(bar.Shown, MainForm.AutoInviteOffByProfile,
                    "a profile that switches the auto-invite off says so in the status bar");
                bar.Say("later chatter");
                TestKit.Eq(bar.Shown, MainForm.AutoInviteOffByProfile,
                    "and it is pinned, so later chatter cannot push it out");

                // A profile that leaves it on says nothing.
                SetF(f, "inviteOn", true);
                bar.SayPinned("", 1);
                bar.Say("quiet");
                Call(f, "AdoptInviteSettings", on);
                TestKit.Eq(bar.Shown, "quiet",
                    "a profile that keeps the auto-invite on says nothing");

                // Already off: nothing was switched, so nothing is said.
                SetF(f, "inviteOn", false);
                bar.SayPinned("", 1);
                bar.Say("quiet");
                Call(f, "AdoptInviteSettings", off);
                TestKit.Eq(bar.Shown, "quiet",
                    "and neither does one that was already off");

                // The journal line, pinned in the source: it is written where
                // the switch is seen, as APP, with the owner's words.
                string src = Src("Program.cs");
                if (src == null)
                {
                    TestKit.Skip("MainForm's source beside the suite", "source tree not next to the tests");
                    return;
                }
                string adopt = Body(src, "private void AdoptInviteSettings(") ?? "";
                string code = CodeOnly(adopt);
                TestKit.Ok(code.IndexOf("J(Journal.App,") >= 0 && code.IndexOf("Journal.Error") < 0,
                    "the switch is journalled as APP, not as an error");
                TestKit.Ok(adopt.IndexOf("AutoInviteOffByProfile") >= 0,
                    "and the journal line carries the owner's own words");
                TestKit.Ok(code.IndexOf("wasOn") >= 0 && code.IndexOf("SayPinned") >= 0,
                    "keyed on the on->off switch, and pinned in the bar");
                TestKit.Ok(code.IndexOf("watcherRunning && ") < 0 || code.IndexOf("wasOn && !inviteOn") >= 0,
                    "not keyed on the watcher, which may stay up for the feed");
            }
            finally { Retire(f); }
        }
    }
}
