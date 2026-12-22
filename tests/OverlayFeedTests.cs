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
            Call(f, "StopWatcher", (object)null);
            SetF(f, "inviteOn", false);
            ((ShadCheck)F(f, "chkInvite")).Checked = false;
            SetF(f, "screenOn", false);
            SetF(f, "inviteBackOn", false);
            SetF(f, "tgOn", false);
            SetF(f, "tgDaily", false);
            SetF(f, "tgQuestions", false);
            SetF(f, "apiOn", false);
            return f;
        }

        // Everything a test here may have started is stopped and waited out
        // before the form goes: Dispose alone leaves a watcher thread running.
        private static void Retire(MainForm f)
        {
            if (f == null) return;
            Thread t = (Thread)F(f, "watcher");
            SetF(f, "inviteOn", false);
            f.SetFeedWanted(false);
            Call(f, "StopWatcher", (object)null);
            if (t != null) WaitFor(delegate() { return !t.IsAlive; }, Patience);
            f.Dispose();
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

        public static void RunAll()
        {
            TheScreenAndTheMouseStayBehindTheSwitch();
            TheTailRunsForTheFeedAlone();
            TheEngineHearsNothingWithAutoInviteOff();
            TheSwitchBesideAnOpenOverlay();
            UntickingLeavesARealTailReading();
            ABadPathStartsNothing();
            StopThenStartLeavesOneThread();
            TheCharacterNameSurvives();
            TypedLinesAreRemembered();
            FeedOfferTakesAnything();
        }

        // ---------------------------------------------------------------
        // The overlay is open and the auto-invite is off. Until now that meant
        // the log was not read at all: the tail only ever started behind the
        // auto-invite's own switch.
        // ---------------------------------------------------------------
        private static void TheTailRunsForTheFeedAlone()
        {
            TestKit.Suite("Overlay feed: the tail runs for the feed alone");
            if (!RealWatcherAllowed("the tail runs for the feed alone")) return;

            string path = TempLog();
            MainForm f = QuietForm();
            try
            {
                SetF(f, "gameLogPath", path);
                TestKit.Ok(!f.FeedWanted, "nobody wants the feed before the overlay opens");
                TestKit.Ok(!(bool)F(f, "watcherRunning"), "and the log is not being read");

                f.SetFeedWanted(true);

                Thread tail = (Thread)F(f, "watcher");
                TestKit.Ok(f.FeedWanted, "opening the overlay asks for the feed");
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
            TestKit.Suite("Overlay feed: the engine hears nothing with auto-invite off");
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
            TestKit.Suite("Overlay feed: the screen and the mouse stay behind the switch");

            pollsBehindTheSwitch = 0;
            string src = Src("Program.cs");
            if (src == null)
            {
                TestKit.Skip("Program.cs beside the suite", "source tree not next to the tests");
                return;
            }

            string loop = CodeOnly(Body(src, "private void WatcherLoop(") ?? "");
            bool seen = loop.IndexOf("OfferLine(") >= 0;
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
        // The log path names a file that does not exist, on purpose. Whatever
        // the code under test does with this switch, the only way it has of
        // starting a real thread is past the "is the file there" check - so
        // in this test it cannot start one at all, not even by being wrong.
        // ---------------------------------------------------------------
        private static void TheSwitchBesideAnOpenOverlay()
        {
            TestKit.Suite("Overlay feed: the auto-invite switch beside an open overlay");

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
                TestKit.Ok(F(f, "engine") == null,
                    "the overlay opening on a tail that already runs builds no engine");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "and starts no second thread");

                // He ticks the auto-invite while the tail runs for the overlay.
                Click(box);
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
                TestKit.Eq(status.Text, "Watching " + path,
                    "ticking it again takes that sentence off the status line");
                TestKit.Ok(object.ReferenceEquals(F(f, "watcher"), standIn),
                    "still on the one thread");

                // The overlay closes while the auto-invite is on.
                f.SetFeedWanted(false);
                TestKit.Ok((bool)F(f, "watcherRunning")
                    && object.ReferenceEquals(F(f, "watcher"), standIn),
                    "closing the overlay leaves the auto-invite its tail");

                // Now nobody else wants the log, and the switch is what it was.
                Click(box);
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
            box.Checked = true;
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
            TestKit.Suite("Overlay feed: unticking leaves a real tail reading");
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
        // ---------------------------------------------------------------
        private static void ABadPathStartsNothing()
        {
            TestKit.Suite("Overlay feed: a log that is not there starts nothing");

            MainForm f = QuietForm();
            try
            {
                string nowhere = Path.Combine(Path.GetTempPath(),
                    "poe-overlay-no-such-" + Guid.NewGuid().ToString("N") + ".txt");
                SetF(f, "gameLogPath", nowhere);

                ShadCheck box = (ShadCheck)F(f, "chkInvite");
                Label status = (Label)F(f, "lblDetail");

                Click(box);
                TestKit.Eq(F(f, "inviteOn"), true, "the switch is on");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "watcher") == null,
                    "but no thread was started for a file that is not there");
                TestKit.Ok(F(f, "engine") == null, "and no engine was built for it");

                f.SetFeedWanted(true);
                TestKit.Ok(f.FeedWanted, "the overlay still wants the feed");
                TestKit.Ok(!(bool)F(f, "watcherRunning") && F(f, "engine") == null,
                    "and gets the same answer: nothing started, nothing built");
                TestKit.Eq(status.Text, "Point 'Game log' at the game's Client.txt first.",
                    "with the reason on the status line");

                // Nothing is being read, so unticking must not claim otherwise.
                Click(box);
                TestKit.Eq(F(f, "inviteOn"), false, "the switch is off");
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
            TestKit.Suite("Overlay feed: stop then start leaves one thread");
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
            TestKit.Suite("Overlay feed: the character name is a setting");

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
            TestKit.Suite("Overlay feed: what was typed lately");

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
            TestKit.Suite("Overlay feed: FeedOffer takes anything");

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
            }
            finally { Retire(f); }
        }
    }
}
