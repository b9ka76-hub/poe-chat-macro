using System;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The one sender thread (auto-handover design v5, sections 5.1-5.11, surface
    // and test list 10.1). Core 1 of the handover: tests 1-37 are the core alone,
    // nothing wired into the form; the region at the FOOT of this file drives the
    // form's two doors onto it (StartMacro(auto) and RunMacro), because that seam
    // is where the core's refusals were thrown away. Nothing here types, clicks or
    // presses a key for real, in either half.
    //
    // Every effect goes through the injected host, and the fake host below records
    // what it was asked for and when. No clock of its own, no sleep that is not the
    // fake's, no clipboard, no screen, no window. Every name is invented
    // (Runner1, Buyer2...), never a player name.
    //
    // The tests are numbered as 10.1 numbers them; the fix-round tests 24-37 each
    // name the verifier's finding they pin.
    internal static class ChatSenderTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 23, 18, 0, 0, DateTimeKind.Utc);
        private const int WorkerMs = 5000;

        public static void RunAll()
        {
            ALineIsTypedOnceAndItsTicketSaysSo();
            AHoldTypesOnlyWhatItMay();
            TheServeOrderIsHandoverDirectEngine();
            StopLetsOnlyTheLineInFlightFinish();
            AStartWhileALineIsInFlightIsKept();
            TheExitNeverStrandsALine();
            AWakeOnALiveSenderDoesNothing();
            AWakeNeverChangesTheDesire();
            ATicketTellsTheTruth();
            WithdrawTakesOnlyTheOwnersLines();
            HoldTypingStopsEveryKindOfLine();
            HoldTypingNeverBlocks();
            AMacroIsAJob();
            ALapIsExactlyOneLap();
            AnEngineStopTypesItsLinesThenStops();
            AShowStopCarriesTheSeqItWasPostedFor();
            PanicWithdrawsEverythingAndSilences();
            TheGateChecksInThisOrder();
            AQueuedLineNeedsTheGameByIdentity();
            TheClipboardBelongsToPasteJobs();
            WriterNowHasNoSideEffects();
            NoTwoInputsOverlap();
            ALaunchThatIsRefusedLeavesNoThread();
            ClosingTypesNothingMore();
            NothingBeginsAfterStopPanicOrClosing();
            APanicIsNotUndoneByAMachine();
            APanicInAPasteRunGivesTheClipboardBack();
            TheIdleNoticeIsNeverLost();
            EndingTheCommitServesWaitingLines();
            TheBoxIsReadLive();
            AStartNeverReplacesAMacro();
            OneSenderThreadAtATime();
            AResumeClearsAPendingStop();
            PanicIsOneSection();
            ThePrimitivesKeepTheirPromises();
            AgedLinesAreReportedByThePassThatTookThem();
            TheAutomaticNextRoundIsAnOwnerStartThatCannotUndoAPanic();
            APendingStopWakesTheWaitOnceAndThenTheLoopWaitsAgain();
            AStartIsNeverSwallowedByTheExit();
            // The form's two doors onto this core (see the region at the foot of this file).
            ANextRoundNeverReplacesHisMacro();
            ANextRoundIsRefusedAfterAPanic();
            AMacroPressIsAnOwnerActionLikeAnyOther();
            AStalePanicDoesNotStopTheRunThatReplacedIt();
            TheClipboardGoesBackUnderTheGate();
            AManualLapIsNotSwallowedByAHold();
            OurAdvertNeverStaysOnAnEmptyClipboard();
            AStopReasonSurvivesEveryLineEcho();
        }

        // ================================================================ the host

        // The fake host. Its clock only moves when the sender sleeps (or when a
        // test moves it), so every wait in a pass is instant and every "90 s later"
        // is exact. RealTime switches both to the wall clock for the threaded tests.
        private sealed class Host : ISenderHost
        {
            private readonly object sync = new object();

            public DateTime Clock = T0;
            public bool RealTime;
            public SenderConfig Cfg = Steps(3);
            public bool NoConfig;                 // ReadConfig returns null: the form is gone
            public bool ThrowConfig;              // ReadConfig throws: a bug, not a send failure
            public bool Loose = true;             // InFront(false)
            public bool Strict = true;            // InFront(true)
            public bool PanicKey;
            public bool RefuseLaunch;
            public bool ReallyStart;              // StartThread starts a real background thread
            public int TypeMs;                    // how long Type takes, in real time
            public ManualResetEvent TypeHolds;    // Type waits on it before returning
            public string ThrowOn;                // Type throws for this text
            public Action InFrontHook;            // runs inside InFront: between the focus read and the commit
            public Action SleepHook;              // runs inside the FIRST Sleep of a wait, once
            public Action AliveOffHook;           // runs inside AliveChanged(false), once: the exit's own window

            public readonly List<string> Calls = new List<string>();
            public readonly List<string> Lines = new List<string>();      // text|fromJob
            public readonly List<string> Steps_ = new List<string>();     // the cursors StepText was asked for
            public readonly List<string> Stops = new List<string>();      // reason|seq|origin
            public readonly List<string> Journals = new List<string>();
            public readonly List<string> Spans = new List<string>();      // typing spans, for the overlap detector
            public int Wakes, Idles, Pools, AliveOn, AliveOff, StopPendings, Borrows, GiveBacks, Threads;
            public int Sleeps;                    // how often the sender really waited (tests 36-37)
            public readonly List<Thread> Started = new List<Thread>();

            private long tick;

            public DateTime Now
            {
                get { if (RealTime) return DateTime.UtcNow; lock (sync) return Clock; }
            }

            public void Sleep(int ms)
            {
                lock (sync) Sleeps++;
                Action k = SleepHook;
                if (k != null) { SleepHook = null; k(); }
                if (RealTime) { Thread.Sleep(ms); return; }
                lock (sync) Clock = Clock.AddMilliseconds(ms);
            }

            public int Jitter(int maxMs) { return 0; }

            public SenderConfig ReadConfig()
            {
                Say("ReadConfig");
                if (ThrowConfig) throw new InvalidOperationException("the settings are gone");
                return NoConfig ? null : Cfg;
            }

            public bool InFront(bool strict)
            {
                Say(strict ? "InFront(strict)" : "InFront(loose)");
                Action h = InFrontHook;
                if (h != null) { InFrontHook = null; h(); }
                return strict ? Strict : Loose;
            }

            public bool PanicDown() { Say("PanicDown"); return PanicKey; }

            public string StepText(SenderCursor at)
            {
                Say("StepText");
                lock (sync) Steps_.Add(at.Step + "/" + at.Trade + "/" + at.Counter);
                return "step " + at.Step + " trade " + at.Trade;
            }

            public string Expand(string raw) { Say("Expand"); return raw + " (expanded)"; }

            public void Type(string text, bool fromJob)
            {
                Say("Type");
                DateTime began = Now;
                int id = Thread.CurrentThread.ManagedThreadId;
                if (ThrowOn != null && text == ThrowOn) throw new InvalidOperationException("the chat box is gone");
                ManualResetEvent h = TypeHolds;
                if (h != null) h.WaitOne(WorkerMs);
                if (TypeMs > 0) Thread.Sleep(TypeMs);
                lock (sync)
                {
                    Lines.Add(text + "|" + (fromJob ? "job" : "own"));
                    Spans.Add(id + " " + began.Ticks + " " + Now.Ticks);
                }
            }

            public void Typed(string text, LineSource? source, DateTime at) { Say("Typed"); }

            public void ShowStop(string reason, int seq, StopOrigin origin)
            {
                lock (sync) Stops.Add((reason == null ? "" : reason) + "|" + seq + "|" + origin);
            }

            public void PostWake() { lock (sync) { Wakes++; Calls.Add("PostWake"); } }
            public void PostIdleAfterHold() { lock (sync) { Idles++; Calls.Add("Idle"); } }
            public void AdvancePool() { lock (sync) { Pools++; Calls.Add("AdvancePool"); } }
            public void AliveChanged(bool alive)
            {
                lock (sync) { if (alive) AliveOn++; else AliveOff++; }
                if (alive) return;
                Action k = AliveOffHook;
                if (k != null) { AliveOffHook = null; k(); }
            }
            public void StopPendingChanged() { lock (sync) StopPendings++; }

            public bool StartThread(ThreadStart body)
            {
                lock (sync) { Threads++; Calls.Add("StartThread"); }
                if (RefuseLaunch) return false;
                if (!ReallyStart) return true;
                Thread t = new Thread(body);
                t.IsBackground = true;
                lock (sync) Started.Add(t);
                t.Start();
                return true;
            }

            /// <summary>One more input span, for the overlap detector (test 21).</summary>
            public void AddSpan(int id, DateTime from, DateTime to)
            {
                lock (sync) Spans.Add(id + " " + from.Ticks + " " + to.Ticks);
            }

            public void Borrow() { lock (sync) { Borrows++; Calls.Add("Borrow"); } }
            public void GiveBack() { lock (sync) { GiveBacks++; Calls.Add("GiveBack"); } }
            public void Journal(string kind, string text) { lock (sync) Journals.Add(kind + ": " + text); }

            // How many lines the passes have aged out, and in how many separate tellings. Deliberately NOT
            // through Say: several tests compare the whole call sequence, and a telling that only ever
            // happens when something really aged out has no business in it.
            public int StaledLines, StaledCalls;
            public void Staled(int count)
            {
                lock (sync) { StaledLines += count; StaledCalls++; }
            }

            private void Say(string what) { lock (sync) { Calls.Add(what); tick++; } }

            // ---- readers the tests use (each takes the same lock the writers do)
            public string Said { get { lock (sync) return string.Join(",", Calls.ToArray()); } }
            public string Typed_s { get { lock (sync) return string.Join("|", Lines.ToArray()); } }
            public int Count { get { lock (sync) return Lines.Count; } }
            public string StopsSaid { get { lock (sync) return string.Join(" ; ", Stops.ToArray()); } }
            public string[] SpanList { get { lock (sync) return Spans.ToArray(); } }
            public string[] LineList { get { lock (sync) return Lines.ToArray(); } }
            public string[] StepList { get { lock (sync) return Steps_.ToArray(); } }
            public void Forget() { lock (sync) { Calls.Clear(); Lines.Clear(); Steps_.Clear(); Spans.Clear(); } }
            public int Says(string what)
            {
                int n = 0;
                lock (sync) foreach (string c in Calls) if (c == what) n++;
                return n;
            }
        }

        // ================================================================ helpers

        private static SenderConfig Steps(int n)
        {
            int[] delays = new int[n < 1 ? 1 : n];
            for (int i = 0; i < delays.Length; i++) delays[i] = 100;
            return new SenderConfig(n, delays, 1000, 0, 1, 9, 1, false, false, 0, 0);
        }

        // The same shape with 10 ms delays: the threaded tests wait in real time.
        private static SenderConfig Fast(int n, bool clipboard)
        {
            int[] delays = new int[n < 1 ? 1 : n];
            for (int i = 0; i < delays.Length; i++) delays[i] = 10;
            return new SenderConfig(n, delays, 10, 0, 1, 9, 1, false, clipboard, 0, 0);
        }

        private static SenderConfig Pasting(int n)
        {
            SenderConfig c = Steps(n);
            return new SenderConfig(c.StepCount, c.StepDelayMs, c.CycleDelayMs, c.JitterMs,
                c.TradeStart, c.MaxTrade, c.CounterStep, c.Rotate, true, c.OpenDelayMs, c.PreSendMs);
        }

        private static SenderCursor C0() { return new SenderCursor(0, 1, 0); }

        private static ChatSender New(out Host h)
        {
            h = new Host();
            return new ChatSender(h);
        }

        // Run up to max passes, stopping when the thread leaves. Returns the passes run.
        private static int Pump(ChatSender s, int max)
        {
            for (int i = 0; i < max; i++)
                if (s.RunOnePass() == SenderPass.Exited) return i + 1;
            return max;
        }

        private static readonly object OwnerOverlay = new object();
        private static readonly object OwnerPhone = new object();
        private static readonly object OwnerRun = new object();

        // Two typing spans overlap when one begins before the other ends. The
        // detector of tests 21 and 4; "0" means every line had the input to itself.
        private static string Overlaps(string[] spans)
        {
            var begun = new List<long>(); var ended = new List<long>();
            foreach (string s in spans)
            {
                string[] p = s.Split(' ');
                begun.Add(long.Parse(p[1])); ended.Add(long.Parse(p[2]));
            }
            int bad = 0;
            for (int i = 0; i < spans.Length; i++)
                for (int j = i + 1; j < spans.Length; j++)
                    if (begun[i] < ended[j] && begun[j] < ended[i]) bad++;
            return bad.ToString();
        }

        private static string Why(Exception ex)
        {
            return ex.GetType().Name + ": " + ex.Message;
        }

        // ================================================================ 1

        private static void ALineIsTypedOnceAndItsTicketSaysSo()
        {
            TestKit.Suite("ChatSender 1: a line is typed once and its ticket says so");

            Host h; ChatSender s = New(out h);
            LineTicket t = s.Post("@Runner1 ready", LineSource.Direct, OwnerOverlay);
            TestKit.Eq(t.State, TicketState.Queued, "a posted line starts Queued");
            TestKit.Eq(h.Wakes, 1, "the poster saw no sender and asked for exactly one wake");

            s.Wake();
            TestKit.Ok(s.Now().Alive, "the wake launched a sender");

            s.RunOnePass();
            TestKit.Eq(h.Typed_s, "@Runner1 ready|own", "the pass typed it, with keys of its own (not the cycle's paste path)");
            TestKit.Eq(t.State, TicketState.Typed, "and the ticket says Typed");
            TestKit.Ok(t.Done, "a typed ticket is Done");

            h.Forget();
            s.RunOnePass();
            TestKit.Eq(h.Count, 0, "the next pass types nothing: the line is gone from the inbox");
            TestKit.Eq(s.InboxCount(false), 0, "and the inbox is empty");
        }

        // ================================================================ 2

        private static void AHoldTypesOnlyWhatItMay()
        {
            TestKit.Suite("ChatSender 2: a hold types only what it may");

            Host h; ChatSender s = New(out h);
            LineTicket direct = s.Post("@Buyer2 coming", LineSource.Direct, OwnerOverlay);
            LineTicket engine = s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Wake();

            Pump(s, 6);
            TestKit.Eq(h.Typed_s, "@Buyer2 coming|own", "box off: the direct line only");
            TestKit.Eq(engine.State, TicketState.Queued, "the engine line stays Queued");
            TestKit.Eq(h.Says("StepText"), 0, "and a hold never types a step");

            s.SetTypeWhenStopped(true);
            Pump(s, 6);
            TestKit.Eq(h.Typed_s, "@Buyer2 coming|own|/invite Buyer2|own",
                "box on: then the engine line, and still with keys of its own");
            TestKit.Eq(engine.State, TicketState.Typed, "its ticket says Typed");
            TestKit.Eq(h.Says("StepText"), 0, "still no step");
            TestKit.Eq(direct.State, TicketState.Typed, "the direct line stayed Typed");
        }

        // ================================================================ 3

        private static void TheServeOrderIsHandoverDirectEngine()
        {
            TestKit.Suite("ChatSender 3: the serve order is Handover, Direct, Engine - FIFO within a source");

            Host h; ChatSender s = New(out h);
            s.SetTypeWhenStopped(true);
            s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Post("@Buyer2 one", LineSource.Direct, OwnerOverlay);
            s.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            s.Post("@Buyer2 two", LineSource.Direct, OwnerPhone);
            s.Post("/leave", LineSource.Handover, OwnerRun);
            s.Wake();

            Pump(s, 12);
            TestKit.Eq(h.Typed_s,
                "%pay Runner1|own|/leave|own|@Buyer2 one|own|@Buyer2 two|own|/invite Buyer2|own",
                "handover lines first, then direct, then engine - posting order kept inside each source");
        }

        // ================================================================ 4

        private static void StopLetsOnlyTheLineInFlightFinish()
        {
            TestKit.Suite("ChatSender 4: a Stop lets only the line in flight finish");

            TestKit.Eq(StopRun(true), "1", "with the Stop: only the line in flight was typed, the three behind it waited");
            TestKit.Eq(StopRun(false), "4", "control - the same run without the Stop types all four, so the detector is not vacuous");
        }

        // The e2e 5b shape: a step is in flight (the fake typer holds it) with three
        // engine lines queued behind it, and StopJob lands while it types. Returns
        // how many lines were typed in all.
        private static string StopRun(bool stop)
        {
            Host h = new Host();
            h.RealTime = true;
            h.Cfg = Fast(1, false);
            h.TypeHolds = new ManualResetEvent(false);
            ChatSender s = new ChatSender(h);

            s.StartCycle(C0());                    // a Cycle is desired, so engine lines are eligible
            s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Post("/invite Buyer3", LineSource.Engine, null);
            s.Post("/invite Buyer4", LineSource.Engine, null);

            string error = "";
            Thread worker = new Thread(delegate()
            {
                // exactly four passes: the step and the three lines behind it
                try { for (int i = 0; i < 4; i++) if (s.RunOnePass() == SenderPass.Exited) break; }
                catch (Exception ex) { error = Why(ex); }
            });
            worker.IsBackground = true;
            worker.Start();

            // wait for the first line to be in flight, then stop
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (!s.Now().Alive && DateTime.UtcNow < until) Thread.Sleep(1);
            while (h.Says("Type") == 0 && DateTime.UtcNow < until) Thread.Sleep(1);
            if (stop) s.StopJob();
            h.TypeHolds.Set();
            if (!worker.Join(WorkerMs)) return "the worker never came back";
            if (error.Length > 0) return error;
            return h.Count.ToString();
        }

        // ================================================================ 5

        private static void AStartWhileALineIsInFlightIsKept()
        {
            TestKit.Suite("ChatSender 5: a Start while a line is in flight is kept");

            // Stop + an owner Start during a step: the next step is step 0 of the new run.
            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            s.RunOnePass();                         // step 0
            s.RunOnePass();                         // the wait
            s.RunOnePass();                         // step 1
            TestKit.Eq(string.Join(",", h.StepList), "0/1/0,1/1/0", "the first run typed steps 0 then 1");

            s.StopJob();
            s.StartCycle(C0());
            Pump(s, 2);
            TestKit.Eq(string.Join(",", h.StepList), "0/1/0,1/1/0,0/1/0", "after Stop+Start the next step is step 0 of the new run");

            // A Resume during a run keeps the cursor: the next step is the following one.
            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            s2.RunOnePass();                        // step 0
            s2.RunOnePass();                        // the wait
            s2.RunOnePass();                        // step 1
            s2.Resume();
            Pump(s2, 3);
            TestKit.Eq(string.Join(",", h2.StepList), "0/1/0,1/1/0,2/1/0",
                "a Resume keeps the cursor: the next step is the following one, none twice and none skipped");
        }

        // ================================================================ 6

        private static void TheExitNeverStrandsALine()
        {
            TestKit.Suite("ChatSender 6: the exit never strands a line");

            Host h; ChatSender s = New(out h);
            s.FakeAlive(SenderJob.Hold);            // a sender exists, nothing is queued
            TestKit.Ok(s.Now().Alive, "a sender is alive");

            // The pass finds nothing, writes alive = false and leaves. The post that
            // lands after that scan sees !alive and asks for a wake.
            TestKit.Eq(s.RunOnePass(), SenderPass.Exited, "with nothing eligible the pass leaves");
            TestKit.Ok(!s.Now().Alive, "and alive is false");

            int wakes = h.Wakes;
            LineTicket t = s.Post("@Buyer2 late", LineSource.Direct, OwnerOverlay);
            TestKit.Eq(h.Wakes - wakes, 1, "the poster saw !alive and asked for a wake");
            s.Wake();
            TestKit.Ok(s.Now().Alive, "the wake launched a sender");
            s.RunOnePass();
            TestKit.Eq(t.State, TicketState.Typed, "and the line is typed - never stranded");
        }

        // ================================================================ 7

        private static void AWakeOnALiveSenderDoesNothing()
        {
            TestKit.Suite("ChatSender 7a: a wake on a live sender does nothing");

            Host h; ChatSender s = New(out h);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s.Wake();
            int threads = h.Threads;
            s.Wake(); s.Wake(); s.Wake();
            TestKit.Eq(h.Threads, threads, "three more wakes on a live sender launch no second thread");
            TestKit.Ok(s.Now().Alive, "and it is still alive");
        }

        private static void AWakeNeverChangesTheDesire()
        {
            TestKit.Suite("ChatSender 7b: a wake never changes the desire");

            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            int seq = s.DesireSeq;
            s.Wake();
            TestKit.Eq(s.DesireSeq, seq, "the seq did not move");
            TestKit.Ok(s.Spamming, "and the Cycle is still desired");

            s.StopJob();
            int seq2 = s.DesireSeq;
            s.Wake();
            TestKit.Eq(s.DesireSeq, seq2, "a wake after a Stop does not undo it");
            TestKit.Ok(!s.Spamming, "nothing is desired");
        }

        // ================================================================ 8

        private static void ATicketTellsTheTruth()
        {
            TestKit.Suite("ChatSender 8: a ticket tells the truth");

            // Typing while Type runs, Typed after.
            Host h = new Host();
            h.RealTime = true;
            h.TypeHolds = new ManualResetEvent(false);
            ChatSender s = new ChatSender(h);
            LineTicket t = s.Post("@Buyer2 hold", LineSource.Direct, OwnerOverlay);
            s.Wake();
            Thread w = new Thread(delegate() { s.RunOnePass(); });
            w.IsBackground = true; w.Start();
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (h.Says("Type") == 0 && DateTime.UtcNow < until) Thread.Sleep(1);
            TestKit.Eq(t.State, TicketState.Typing, "while Type runs the ticket says Typing");
            h.TypeHolds.Set();
            TestKit.Ok(w.Join(WorkerMs), "the pass came back");
            TestKit.Eq(t.State, TicketState.Typed, "and then Typed");

            // Failed when Type throws; the cycle ends with SendFailed, one ShowStop.
            Host h2; ChatSender s2 = New(out h2);
            h2.ThrowOn = "/invite Buyer3";
            s2.StartCycle(C0());
            s2.RunOnePass();                         // step 0: the engine window opens
            LineTicket bad = s2.Post("/invite Buyer3", LineSource.Engine, null);
            Pump(s2, 6);
            TestKit.Eq(bad.State, TicketState.Failed, "a send that threw leaves the ticket Failed");
            TestKit.Ok(bad.Why != null && bad.Why.IndexOf("chat box is gone", StringComparison.Ordinal) >= 0,
                "and the ticket carries the message");
            TestKit.Eq(h2.Stops.Count, 1, "the job ended once");
            TestKit.Ok(h2.StopsSaid.IndexOf("SendFailed", StringComparison.Ordinal) >= 0,
                "with origin SendFailed   [" + h2.StopsSaid + "]");

            // Stale past 90 s - engine and direct, never handover.
            Host h3; ChatSender s3 = New(out h3);
            LineTicket eng = s3.Post("/invite Buyer4", LineSource.Engine, null, T0);
            LineTicket dir = s3.Post("@Buyer4 late", LineSource.Direct, OwnerOverlay, T0);
            LineTicket han = s3.Post("/leave", LineSource.Handover, OwnerRun, T0);
            h3.Clock = T0.AddMilliseconds(90001);
            h3.Strict = false;                       // so the handover line is not typed before we look
            s3.FakeAlive(SenderJob.Hold);
            s3.RunOnePass();
            TestKit.Eq(eng.State, TicketState.Stale, "an engine line past 90 s is Stale");
            TestKit.Eq(dir.State, TicketState.Stale, "a direct line past 90 s is Stale");
            TestKit.Eq(han.State, TicketState.Queued, "a handover line never ages");

            // Withdrawn, then Refused after the owner closed; Refused when empty.
            Host h4; ChatSender s4 = New(out h4);
            LineTicket mine = s4.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            TestKit.Eq(s4.Withdraw(OwnerRun, "cancelled"), 1, "withdraw took the one queued line");
            TestKit.Eq(mine.State, TicketState.Withdrawn, "its ticket says Withdrawn");
            TestKit.Eq(mine.Why, "cancelled", "with the reason");
            LineTicket after = s4.Post("/leave", LineSource.Handover, OwnerRun);
            TestKit.Eq(after.State, TicketState.Refused, "a post with a closed owner is refused");
            TestKit.Eq(after.Why, "withdrawn", "and says why");
            LineTicket empty = s4.Post("", LineSource.Direct, OwnerOverlay);
            TestKit.Eq(empty.State, TicketState.Refused, "an empty line is refused");
            TestKit.Eq(empty.Why, "empty", "and says why");
        }

        // ================================================================ 9

        private static void WithdrawTakesOnlyTheOwnersLines()
        {
            TestKit.Suite("ChatSender 9: withdraw takes only that owner's lines");

            Host h; ChatSender s = New(out h);
            LineTicket a = s.Post("@Buyer2 overlay", LineSource.Direct, OwnerOverlay);
            LineTicket b = s.Post("@Buyer3 phone", LineSource.Direct, OwnerPhone);
            LineTicket c = s.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            LineTicket d = s.Post("/leave", LineSource.Handover, OwnerRun);

            TestKit.Eq(s.Withdraw(OwnerRun, "cancel"), 2, "both of the run's lines went");
            TestKit.Eq(c.State, TicketState.Withdrawn, "the first is Withdrawn");
            TestKit.Eq(d.State, TicketState.Withdrawn, "the second is Withdrawn");
            TestKit.Eq(a.State, TicketState.Queued, "the overlay's line stays");
            TestKit.Eq(b.State, TicketState.Queued, "the phone's line stays");
            TestKit.Eq(s.Post("/leave again", LineSource.Handover, OwnerRun).State, TicketState.Refused,
                "and the run's later posts are refused");
            TestKit.Eq(s.Post("@Buyer2 more", LineSource.Direct, OwnerOverlay).State, TicketState.Queued,
                "while the overlay may still post");

            TestKit.Ok(s.Withdraw(a, "just this one"), "one line can be withdrawn by its ticket");
            TestKit.Eq(a.State, TicketState.Withdrawn, "and only it");
            TestKit.Eq(b.State, TicketState.Queued, "the other is untouched");
            TestKit.Ok(!s.Withdraw(a, "again"), "withdrawing it twice says no");
        }

        // ================================================================ 10

        private static void HoldTypingStopsEveryKindOfLine()
        {
            TestKit.Suite("ChatSender 10: a hold stops every kind of line");

            Host h; ChatSender s = New(out h);
            s.SetTypeWhenStopped(true);
            s.StartCycle(C0());
            s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s.Post("%pay Runner1", LineSource.Handover, OwnerRun);

            TestKit.Ok(s.HoldTyping("the overlay's field is open"), "nothing was in flight, so HoldTyping got the gate");
            Pump(s, 8);
            TestKit.Eq(h.Count, 0, "held: no step, engine, direct or handover line begins");
            TestKit.Ok(s.Now().Held, "and the view says held");
            TestKit.Eq(s.Now().HeldWhy, "the overlay's field is open", "with the reason");

            // Holds nest: one release is not enough.
            s.HoldTyping("a second field");
            s.ReleaseTyping();
            Pump(s, 4);
            TestKit.Eq(h.Count, 0, "holds nest: one release of two still holds");

            s.ReleaseTyping();
            TestKit.Ok(!s.Now().Held, "the second release lets go");
            Pump(s, 10);
            TestKit.Ok(h.Count >= 4, "released: the handover, direct, engine lines and a step are typed   [" + h.Typed_s + "]");

            // A macro line is held too.
            Host h2; ChatSender s2 = New(out h2);
            s2.HoldTyping("field");
            var macro = new List<KeyValuePair<string, int>>();
            macro.Add(new KeyValuePair<string, int>("%first", 0));
            TestKit.Eq(s2.StartMacro(macro), "", "a macro is accepted while the sender holds");
            Pump(s2, 4);
            TestKit.Eq(h2.Count, 0, "but no macro line begins while held");
            s2.ReleaseTyping();
            Pump(s2, 4);
            TestKit.Eq(h2.Typed_s, "%first (expanded)|job", "and it is typed once the hold goes");
        }

        // ================================================================ 11

        private static void HoldTypingNeverBlocks()
        {
            TestKit.Suite("ChatSender 11: HoldTyping never blocks");

            Host h = new Host();
            h.RealTime = true;
            h.TypeHolds = new ManualResetEvent(false);
            ChatSender s = new ChatSender(h);
            s.Post("@Buyer2 slow", LineSource.Direct, OwnerOverlay);
            s.Wake();
            Thread w = new Thread(delegate() { s.RunOnePass(); });
            w.IsBackground = true; w.Start();
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (h.Says("Type") == 0 && DateTime.UtcNow < until) Thread.Sleep(1);

            DateTime t1 = DateTime.UtcNow;
            bool got = s.HoldTyping("overlay");
            double ms = (DateTime.UtcNow - t1).TotalMilliseconds;
            TestKit.Ok(!got, "with a line in flight HoldTyping returns false");
            TestKit.Ok(ms < 50, "and it did not block   [" + ((int)ms) + " ms, the line is still typing]");
            TestKit.Eq(h.Idles, 0, "no idle notice yet");

            h.TypeHolds.Set();
            TestKit.Ok(w.Join(WorkerMs), "the line finished");
            TestKit.Eq(h.Idles, 1, "and IdleAfterHold was posted when it ended");

            s.ReleaseTyping();
            Host h2; ChatSender s2 = New(out h2);
            TestKit.Ok(s2.HoldTyping("nothing in flight"), "with nothing in flight it returns true");
        }

        // ================================================================ 12

        private static void AMacroIsAJob()
        {
            TestKit.Suite("ChatSender 12: a macro is a job of the one sender");

            Host h; ChatSender s = New(out h);
            var macro = new List<KeyValuePair<string, int>>();
            macro.Add(new KeyValuePair<string, int>("%one", 200));
            macro.Add(new KeyValuePair<string, int>("%two", 0));
            TestKit.Eq(s.StartMacro(macro), "", "accepted while nothing runs");
            TestKit.Eq(s.Now().Job, SenderJob.Macro, "the job is Macro");

            s.RunOnePass();                          // %one
            s.Post("@Buyer2 between", LineSource.Direct, OwnerOverlay);
            Pump(s, 8);
            TestKit.Eq(h.Typed_s, "%one (expanded)|job|@Buyer2 between|own|%two (expanded)|job",
                "its lines carry their delays and a direct line is served between them");
            TestKit.Eq(h.Stops.Count, 1, "after the last line the job ended once");
            TestKit.Ok(h.StopsSaid.IndexOf("JobEnded", StringComparison.Ordinal) >= 0,
                "with origin JobEnded   [" + h.StopsSaid + "]");

            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            TestKit.Eq(s2.StartMacro(macro), "Busy - stop the current run first.",
                "Busy while a Cycle is desired");

            Host h3; ChatSender s3 = New(out h3);
            s3.StartMacro(macro);
            s3.RunOnePass();
            s3.StopJob();
            Pump(s3, 4);
            TestKit.Eq(h3.Count, 1, "StopJob ends a macro: only the line already typed");
            TestKit.Eq(h3.Stops.Count, 0, "and the owner's own stop posts nothing from the thread");
        }

        // ================================================================ 13

        private static void ALapIsExactlyOneLap()
        {
            TestKit.Suite("ChatSender 13: a lap is exactly one lap");

            Host h; ChatSender s = New(out h);
            TestKit.Ok(s.StartLap(C0()), "a lap starts");
            Pump(s, 30);
            TestKit.Eq(h.Says("StepText"), 3, "StepCount steps, no more");
            TestKit.Eq(h.Stops.Count, 1, "one stop");
            TestKit.Ok(h.StopsSaid.IndexOf("JobEnded", StringComparison.Ordinal) >= 0,
                "with origin JobEnded   [" + h.StopsSaid + "]");
            TestKit.Eq(s.Now().Job, SenderJob.None, "and no sender is left");

            // Not endless after a hold: the hold delays the lap, it does not restart it.
            Host h2; ChatSender s2 = New(out h2);
            s2.StartLap(C0());
            s2.RunOnePass();
            s2.HoldTyping("field");
            Pump(s2, 4);
            s2.ReleaseTyping();
            Pump(s2, 30);
            TestKit.Eq(h2.Says("StepText"), 3, "still exactly StepCount steps");

            Host h3; ChatSender s3 = New(out h3);
            s3.StartCycle(C0());
            TestKit.Ok(!s3.StartLap(C0()), "a lap is Busy while a Cycle is desired");
        }

        // ================================================================ 14

        private static void AnEngineStopTypesItsLinesThenStops()
        {
            TestKit.Suite("ChatSender 14: an engine stop types its lines, then stops");

            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            s.RunOnePass();                                  // step 0
            h.Forget();
            s.Post("/invite Buyer5", LineSource.Engine, null);
            s.EngineStop("Party full.");
            TestKit.Ok(s.StopPending, "the stop is pending");

            Pump(s, 8);
            TestKit.Eq(h.Typed_s, "/invite Buyer5|job", "the 5th invite is typed");
            TestKit.Eq(h.Says("StepText"), 0, "and no extra step after it");
            TestKit.Eq(h.Stops.Count, 1, "one stop");
            TestKit.Eq(h.StopsSaid, "Party full.|" + s.DesireSeq + "|Engine", "with the engine's reason and origin");
            TestKit.Ok(!s.StopPending, "and the pending stop is cleared");

            // An EngineStop with no spam is visible at once.
            Host h2; ChatSender s2 = New(out h2);
            s2.EngineStop("Party full.");
            TestKit.Eq(h2.Stops.Count, 1, "with nothing desired the stop is posted at once");
            TestKit.Ok(!s2.StopPending, "and nothing is left pending");
        }

        // ================================================================ 15

        private static void AShowStopCarriesTheSeqItWasPostedFor()
        {
            TestKit.Suite("ChatSender 15: a ShowStop carries the seq it was posted for");

            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            int afterStart = s.DesireSeq;
            s.StopJob();
            s.StartLap(C0());
            Pump(s, 30);
            TestKit.Ok(s.DesireSeq > afterStart, "the seq moved with every desire change");
            TestKit.Eq(h.Stops.Count, 1, "the lap posted its own end");
            TestKit.Eq(h.StopsSaid, "|" + s.DesireSeq + "|JobEnded", "carrying the seq the thread ended on");

            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            int seq = s2.DesireSeq;
            s2.EngineStop("Party full.");
            s2.StopJob();                                     // the owner's stop clears the pending one
            TestKit.Ok(!s2.StopPending, "an owner stop clears a pending engine stop");
            Pump(s2, 4);
            TestKit.Eq(h2.Stops.Count, 0, "and no stop is posted from the thread for it");
            TestKit.Ok(s2.DesireSeq > seq, "the seq moved for the owner's stop");
        }

        // ================================================================ 16

        private static void PanicWithdrawsEverythingAndSilences()
        {
            TestKit.Suite("ChatSender 16: the panic key withdraws everything and silences typing");

            Host h; ChatSender s = New(out h);
            s.SetTypeWhenStopped(true);
            s.StartCycle(C0());
            LineTicket a = s.Post("/invite Buyer2", LineSource.Engine, null);
            LineTicket b = s.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            int seqBefore = s.DesireSeq;

            s.Panic("the watcher");
            TestKit.Eq(a.State, TicketState.Withdrawn, "every queued line is withdrawn");
            TestKit.Eq(a.Why, "panic", "with the reason panic");
            TestKit.Eq(b.State, TicketState.Withdrawn, "the handover's line too");
            TestKit.Ok(s.Suspended, "typing is suspended");
            TestKit.Eq(s.Now().SuspendedWhy, "the watcher", "and says where it was seen");
            TestKit.Eq(h.Stops.Count, 1, "one stop is posted");
            TestKit.Eq(h.StopsSaid, "Panic key pressed.|" + s.DesireSeq + "|Panic",
                "carrying the seq captured inside Panic's own section");
            TestKit.Ok(s.DesireSeq > seqBefore, "the desire moved to Idle");

            Pump(s, 6);
            TestKit.Eq(h.Count, 0, "nothing is typed after a panic");
            TestKit.Eq(s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay).State, TicketState.Refused,
                "a Direct post while suspended is refused");
            TestKit.Eq(s.Post("/invite Buyer3", LineSource.Engine, null).State, TicketState.Queued,
                "an engine line is still queued (it is not typed, only not refused)");

            s.StartCycle(C0());
            TestKit.Ok(!s.Suspended, "an owner start clears it");
            Pump(s, 2);
            TestKit.Ok(h.Count > 0, "and typing resumes   [" + h.Typed_s + "]");

            // The panic seen inside a wait slice does the same (the 30f4ea4 hole).
            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            s2.RunOnePass();                                  // step 0, then a 100 ms wait
            h2.PanicKey = true;
            s2.RunOnePass();                                  // the wait slice sees it
            TestKit.Ok(s2.Suspended, "a panic seen in a wait slice suspends too");
            TestKit.Eq(h2.Stops.Count, 1, "and posts its one stop");
        }

        // ================================================================ 17

        private static void TheGateChecksInThisOrder()
        {
            TestKit.Suite("ChatSender 17: the gate checks in this order");

            // Which check refused is the order: the gate reports the FIRST one that
            // failed, so making several true at once pins their sequence.

            // held, with the panic key down and no game in front: Held wins.
            Host h; ChatSender s = New(out h);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s.Wake(); s.HoldTyping("field");
            h.PanicKey = true; h.Strict = false; h.Forget();
            s.RunOnePass();
            TestKit.Eq(s.LastNotNow, NotNow.Held, "held is checked before the panic key and the window");
            TestKit.Eq(h.Says("InFront(strict)"), 0, "so the foreground window is never read");
            TestKit.Eq(h.Count, 0, "and nothing is typed");

            // the panic key, before the window.
            Host h4; ChatSender s4 = New(out h4);
            s4.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s4.Wake(); h4.PanicKey = true; h4.Strict = false; h4.Forget();
            s4.RunOnePass();
            TestKit.Eq(s4.LastNotNow, NotNow.Panic, "the panic key is checked before the window");
            TestKit.Eq(h4.Says("InFront(strict)"), 0, "which is never read");
            TestKit.Eq(h4.Count, 0, "nothing is typed");

            // the window, before the text is built.
            Host h5; ChatSender s5 = New(out h5);
            s5.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s5.Wake(); h5.Strict = false; h5.Forget();
            s5.RunOnePass();
            TestKit.Eq(s5.LastNotNow, NotNow.NoGame, "the window is checked before the text is built");
            TestKit.Ok(h5.Says("InFront(strict)") > 0, "it was read");
            TestKit.Eq(h5.Count, 0, "and nothing is typed");

            // inside the commit point, in the same order: hold, suspended, closing,
            // then the seq. Each is made true in the window before it.
            TestKit.Eq(Window("hold+panic+closing"), "typed 0, built 0, NotNow Held",
                "the commit point checks the hold first");
            TestKit.Eq(Window("panic+closing"), "typed 0, built 0, NotNow Suspended", "then suspended");
            TestKit.Eq(Window("closing"), "typed 0, built 0, NotNow Closing", "then closing");
            TestKit.Eq(Window("stop"), "typed 0, built 0, NotNow Moved", "and then the seq");

            // all clear: PanicDown, InFront, StepText, Type - in that order.
            Host h6; ChatSender s6 = New(out h6);
            s6.StartCycle(C0()); h6.Forget();
            s6.RunOnePass();
            string said = h6.Said;
            int panic = said.IndexOf("PanicDown", StringComparison.Ordinal);
            int front = said.IndexOf("InFront(loose)", StringComparison.Ordinal);
            int text = said.IndexOf("StepText", StringComparison.Ordinal);
            int type = said.IndexOf("Type,", StringComparison.Ordinal);
            TestKit.Ok(panic >= 0 && front > panic && text > front && type > text,
                "clear: panic key, then the window, then the text, then the typing   [" + said + "]");
        }

        // ================================================================ 18

        private static void AQueuedLineNeedsTheGameByIdentity()
        {
            TestKit.Suite("ChatSender 18: a queued line needs the game by identity");

            Host h; ChatSender s = New(out h);
            h.Strict = false; h.Loose = true;
            LineTicket t = s.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            s.Wake();
            s.RunOnePass();
            TestKit.Eq(h.Count, 0, "InFront(true) false: nothing is typed");
            TestKit.Eq(t.State, TicketState.Queued, "the ticket is still Queued");
            TestKit.Ok(s.Now().WaitingForGame, "and the view says it is waiting for the game");

            h.Strict = true;
            Pump(s, 4);
            TestKit.Eq(t.State, TicketState.Typed, "with the game in front it is typed");
            TestKit.Ok(!s.Now().WaitingForGame, "and the waiting is over");

            // A job line asks the loose question - today's rule for the spam.
            Host h2; ChatSender s2 = New(out h2);
            h2.Strict = false; h2.Loose = true;
            s2.StartCycle(C0());
            s2.RunOnePass();
            TestKit.Ok(h2.Says("InFront(loose)") > 0, "a step asks InFront(false)");
            TestKit.Eq(h2.Says("InFront(strict)"), 0, "and never the strict one");
            TestKit.Eq(h2.Count, 1, "so the spam types as it does today");
        }

        // ================================================================ 19

        private static void TheClipboardBelongsToPasteJobs()
        {
            TestKit.Suite("ChatSender 19: the clipboard belongs to paste jobs");

            Host h; ChatSender s = New(out h);
            h.Cfg = Pasting(1);
            s.StartCycle(C0());
            s.RunOnePass();                                     // step 0
            TestKit.Eq(h.Borrows, 1, "a paste job borrows before its first line");
            s.RunOnePass(); s.RunOnePass();
            TestKit.Eq(h.Borrows, 1, "and only once");
            TestKit.Eq(h.GiveBacks, 0, "nothing is given back while the job runs");

            s.StopJob();
            s.RunOnePass();
            TestKit.Eq(h.GiveBacks, 0, "nor straight after the stop: the 2 s quiet has not passed");
            TestKit.Ok(s.Now().Alive, "and the thread is kept alive for it");
            Pump(s, 200);
            TestKit.Eq(h.GiveBacks, 1, "it is given back once the quiet time passed");
            TestKit.Ok(!s.Now().Alive, "and only then may the thread leave");

            // A hold never borrows.
            Host h2; ChatSender s2 = New(out h2);
            h2.Cfg = Pasting(1);
            s2.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay);
            s2.Wake();
            Pump(s2, 6);
            TestKit.Eq(h2.Borrows, 0, "a hold never borrows the clipboard");
            TestKit.Eq(h2.Typed_s, "@Buyer2 hi|own", "its line is typed with keys of its own");

            // Closing gives it back.
            Host h3; ChatSender s3 = New(out h3);
            h3.Cfg = Pasting(1);
            s3.StartCycle(C0());
            s3.RunOnePass();
            TestKit.Eq(h3.Borrows, 1, "borrowed");
            TestKit.Ok(s3.Closing(1000), "Closing got the gate");
            TestKit.Eq(h3.GiveBacks, 1, "and gave the clipboard back under it");
        }

        // ================================================================ 20

        private static void WriterNowHasNoSideEffects()
        {
            TestKit.Suite("ChatSender 20: WriterNow has no side effects");

            Host h; ChatSender s = New(out h);
            s.SetTypeWhenStopped(true);
            LineTicket old = s.Post("/invite Buyer2", LineSource.Engine, null, T0);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay, T0);
            s.Post("%pay Runner1", LineSource.Handover, OwnerRun, T0);
            h.Clock = T0.AddMilliseconds(90001);

            int asked = h.Calls.Count;
            WriterView v = s.Now();
            TestKit.Eq(old.State, TicketState.Queued, "Now() does not prune a stale line");
            TestKit.Eq(v.QueuedEngine, 1, "it counts the engine line");
            TestKit.Eq(v.QueuedDirect, 1, "the direct line");
            TestKit.Eq(v.QueuedHandover, 1, "and the handover line");
            TestKit.Eq(v.Queued, 3, "three in all");
            TestKit.Ok(v.Stoppable, "with eligible lines queued it is stoppable");
            TestKit.Eq(h.Calls.Count, asked, "and it asked the host for nothing");

            s.FakeAlive(SenderJob.Hold);
            s.RunOnePass();
            TestKit.Eq(old.State, TicketState.Stale, "the pass, not the view, prunes it");

            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            s2.RunOnePass();
            WriterView v2 = s2.Now();
            TestKit.Eq(v2.Job, SenderJob.Cycle, "the job is named");
            TestKit.Eq(v2.LastTyped, "step 0 trade 1", "the last line typed is remembered");
            TestKit.Ok(v2.NextSendNotBefore > h2.Clock, "and the next send is not before the step delay");
            TestKit.Ok(v2.Stoppable, "a desired job is stoppable");
            h2.ThrowOn = "step 1 trade 1";
            Pump(s2, 6);
            TestKit.Eq(s2.Now().LastFailed, "step 1 trade 1", "a failed send is remembered too");

            Host h3; ChatSender s3 = New(out h3);
            s3.HoldTyping("the overlay");
            s3.Silence("the owner");
            WriterView v3 = s3.Now();
            TestKit.Ok(v3.Held, "held is reported");
            TestKit.Eq(v3.HeldWhy, "the overlay", "with its reason");
            TestKit.Ok(v3.Suspended, "suspended is reported");
            TestKit.Eq(v3.SuspendedWhy, "the owner", "with its reason");
            TestKit.Ok(!v3.Stoppable, "and with nothing desired or queued it is not stoppable");
        }

        // ================================================================ 21

        private static void NoTwoInputsOverlap()
        {
            TestKit.Suite("ChatSender 21: no two inputs overlap");

            Host h = new Host();
            h.RealTime = true;
            h.Cfg = Steps(2);
            h.TypeMs = 2;
            ChatSender s = new ChatSender(h);
            var rng = new Random(20261223);
            string error = "";
            int leases = 0, refused = 0;

            Thread sender = new Thread(delegate()
            {
                try { for (int i = 0; i < 200; i++) { if (s.RunOnePass() == SenderPass.Exited) break; } }
                catch (Exception ex) { error = Why(ex); }
            });
            Thread clicker = new Thread(delegate()
            {
                try
                {
                    for (int i = 0; i < 40; i++)
                    {
                        using (InputLease lease = s.EnterInput(200))
                        {
                            if (!lease.Ok) { refused++; continue; }
                            leases++;
                            DateTime began = DateTime.UtcNow;
                            Thread.Sleep(1 + rng.Next(3));
                            h.AddSpan(Thread.CurrentThread.ManagedThreadId, began, DateTime.UtcNow);
                        }
                        Thread.Sleep(rng.Next(3));
                    }
                }
                catch (Exception ex) { error = Why(ex); }
            });
            Thread holder = new Thread(delegate()
            {
                try
                {
                    for (int i = 0; i < 40; i++)
                    {
                        s.HoldTyping("round " + i);
                        Thread.Sleep(rng.Next(2));
                        s.ReleaseTyping();
                        Thread.Sleep(rng.Next(3));
                    }
                }
                catch (Exception ex) { error = Why(ex); }
            });

            s.StartCycle(C0());
            sender.IsBackground = clicker.IsBackground = holder.IsBackground = true;
            sender.Start(); clicker.Start(); holder.Start();
            bool back = clicker.Join(WorkerMs * 4) & holder.Join(WorkerMs * 4);
            s.StopJob();
            back = sender.Join(WorkerMs * 4) & back;

            TestKit.Ok(back, "every thread came back");
            TestKit.Eq(error, "", "and nothing threw");
            TestKit.Ok(leases + refused == 40, "all 40 click blocks were attempted   [" + leases + " taken, " + refused + " refused]");
            TestKit.Ok(leases > 0, "and some were taken");
            TestKit.Eq(Overlaps(h.SpanList), "0",
                "no two input spans overlap   [" + h.SpanList.Length + " spans: lines and click blocks]");

            // Control: the detector is not vacuous - two spans that really overlap are found.
            TestKit.Eq(Overlaps(new string[] { "1 100 300", "2 200 400" }), "1",
                "control: a lease that did not take the gate is detected as an overlap");
        }

        // ================================================================ 22

        private static void ALaunchThatIsRefusedLeavesNoThread()
        {
            TestKit.Suite("ChatSender 22: a launch that is refused leaves no thread");

            Host h; ChatSender s = New(out h);
            h.RefuseLaunch = true;
            TestKit.Ok(!s.StartCycle(C0()), "StartCycle says no");
            TestKit.Ok(!s.Now().Alive, "alive is false");
            TestKit.Eq(h.Count, 0, "and nothing is typed");
            TestKit.Eq(h.Threads, 1, "the one launch was attempted");

            h.RefuseLaunch = false;
            TestKit.Ok(s.StartCycle(C0()), "and a later start is accepted");
            TestKit.Ok(s.Now().Alive, "with a sender alive");

            // ReadConfig null = the form is gone: the thread leaves.
            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            h2.NoConfig = true;
            TestKit.Eq(s2.RunOnePass(), SenderPass.Exited, "a null config ends the pass");
            TestKit.Ok(!s2.Now().Alive, "the form is gone, so the thread leaves");
            TestKit.Eq(h2.Count, 0, "typing nothing");
        }

        // ================================================================ 23

        private static void ClosingTypesNothingMore()
        {
            TestKit.Suite("ChatSender 23: closing types nothing more");

            Host h = new Host();
            h.RealTime = true;
            h.Cfg = Fast(1, true);                  // a paste job, so the clipboard is borrowed
            h.TypeHolds = new ManualResetEvent(false);
            ChatSender s = new ChatSender(h);
            s.StartCycle(C0());
            s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Post("/invite Buyer3", LineSource.Engine, null);

            string error = "";
            Thread w = new Thread(delegate()
            {
                try { for (int i = 0; i < 6; i++) if (s.RunOnePass() == SenderPass.Exited) break; }
                catch (Exception ex) { error = Why(ex); }
            });
            w.IsBackground = true; w.Start();
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (h.Says("Type") == 0 && DateTime.UtcNow < until) Thread.Sleep(1);

            TestKit.Eq(h.Borrows, 1, "the paste job borrowed the clipboard before its first line");
            bool got = s.Closing(50);
            TestKit.Ok(!got, "a line held the gate longer than the wait: Closing says no");
            TestKit.Eq(h.GiveBacks, 0, "and the clipboard is NOT touched while a paste may be in flight (V5)");
            TestKit.Ok(h.Journals.Count > 0, "the reason is journalled   [" + string.Join(" / ", h.Journals.ToArray()) + "]");

            h.TypeHolds.Set();
            TestKit.Ok(w.Join(WorkerMs), "the line in flight finished");
            TestKit.Eq(error, "", "and nothing threw");
            TestKit.Eq(h.Count, 1, "nothing began after Closing: only the line in flight");
            TestKit.Eq(h.GiveBacks, 1, "the thread gave the clipboard back on its own way out, under the gate");

            TestKit.Ok(s.Closing(1000), "a later Closing gets the free gate");
            TestKit.Eq(h.GiveBacks, 1, "and never gives it back twice");
        }

        // ================================================================ 24 (V1)

        private static void NothingBeginsAfterStopPanicOrClosing()
        {
            TestKit.Suite("ChatSender 24 (V1): nothing begins after a Stop, a panic or a close that landed in the window");

            TestKit.Eq(Window(null), "typed 1, built 1, NotNow None",
                "control: with nothing landing in the window the line is built and typed");
            TestKit.Eq(Window("stop"), "typed 0, built 0, NotNow Moved",
                "a Stop between the focus read and the commit point: the line never begins");
            TestKit.Eq(Window("start"), "typed 0, built 0, NotNow Moved", "a Start in that window: the same");
            TestKit.Eq(Window("panic"), "typed 0, built 0, NotNow Suspended", "a Panic in that window: the same");
            TestKit.Eq(Window("closing"), "typed 0, built 0, NotNow Closing", "a Closing in that window: the same");
            TestKit.Eq(Window("hold"), "typed 0, built 0, NotNow Held", "a HoldTyping in that window: the same");

            // The cursor did not move either: the next pass of a run that was only
            // stopped and started again takes step 0 and never step 1.
            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            h.InFrontHook = delegate() { s.StopJob(); s.StartCycle(C0()); };
            s.RunOnePass();                                    // refused at the commit point
            Pump(s, 2);
            TestKit.Eq(string.Join(",", h.StepList), "0/1/0",
                "and the cursor did not move: the first step ever built is still step 0");
        }

        // One pass whose host runs `what` inside InFront - that is, after the focus
        // read and before the commit point. Returns what was typed, how many step
        // texts were built (step 8 is past the commit) and why the gate refused.
        private static string Window(string what)
        {
            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            if (what != null)
                h.InFrontHook = delegate()
                {
                    if (what.IndexOf("hold", StringComparison.Ordinal) >= 0) s.HoldTyping("the overlay");
                    if (what.IndexOf("panic", StringComparison.Ordinal) >= 0) s.Panic("the watcher");
                    if (what.IndexOf("closing", StringComparison.Ordinal) >= 0) s.Closing(0);
                    if (what == "stop") s.StopJob();
                    else if (what == "start") s.StartCycle(C0());
                };
            s.RunOnePass();
            return "typed " + h.Count + ", built " + h.StepList.Length + ", NotNow " + s.LastNotNow;
        }

        // ================================================================ 25 (V2, W1)

        private static void APanicIsNotUndoneByAMachine()
        {
            TestKit.Suite("ChatSender 25 (V2, W1): a panic is not undone by a machine");

            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            s.Panic("the sender");
            h.Forget();
            int threads = h.Threads;

            TestKit.Ok(!s.Resume(), "the engine refill's Resume is refused while suspended");
            TestKit.Ok(!s.StartCycle(C0(), true), "and so is the automatic next round");
            TestKit.Ok(s.Suspended, "suspended is still set");
            TestKit.Eq(h.Threads, threads, "no thread was launched");
            Pump(s, 6);
            TestKit.Eq(h.Count, 0, "and nothing is typed");

            TestKit.Ok(s.StartCycle(C0()), "an owner start is accepted");
            TestKit.Ok(!s.Suspended, "it clears the panic");
            Pump(s, 2);
            TestKit.Eq(h.Count, 1, "and types   [" + h.Typed_s + "]");

            // Positive control: the v3 reading, where "the next round" IS the owner
            // start that clears suspended, types a step after the panic key.
            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            s2.Panic("the sender");
            h2.Forget();
            s2.StartCycle(C0());                     // v3's reading of "start the next round"
            Pump(s2, 2);
            TestKit.Eq(h2.Count, 1,
                "control: reading the next round as a plain owner start types a step after the panic - the detector fires");

            // The second control of 10.1: there is no public "may I start?" query to
            // race, because the check lives inside the call.
            bool has = false;
            foreach (System.Reflection.MethodInfo m in typeof(ChatSender).GetMethods(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                | System.Reflection.BindingFlags.Instance))
                if (m.ReturnType == typeof(bool) && m.GetParameters().Length == 0
                    && (m.Name.IndexOf("May", StringComparison.Ordinal) >= 0
                        || m.Name.IndexOf("CanStart", StringComparison.Ordinal) >= 0)) has = true;
            TestKit.Ok(!has, "no public \"may I start?\" query exists to race: the check is inside the call");
        }

        // ================================================================ 26 (V3)

        private static void APanicInAPasteRunGivesTheClipboardBack()
        {
            TestKit.Suite("ChatSender 26 (V3): a panic in a paste run gives the clipboard back");

            Host h; ChatSender s = New(out h);
            h.Cfg = Pasting(1);
            s.StartCycle(C0());
            s.RunOnePass();
            TestKit.Eq(h.Borrows, 1, "the paste job borrowed");

            s.Panic("the watcher");
            TestKit.Eq(s.RunOnePass(), SenderPass.GaveBack, "the next pass gives it back");
            TestKit.Eq(h.GiveBacks, 1, "once, with no 2 s quiet - nothing of ours will paste again");
            TestKit.Eq(s.RunOnePass(), SenderPass.Exited, "and then the thread leaves");
            TestKit.Ok(!s.Now().Alive, "alive is false");
            TestKit.Eq(h.GiveBacks, 1, "and it was given back exactly once");
        }

        // ================================================================ 27 (V4)

        private static void TheIdleNoticeIsNeverLost()
        {
            TestKit.Suite("ChatSender 27 (V4): the idle notice is never lost");

            // HoldTyping's TryEnter fails while a line is in flight; the notice comes
            // when that line ends.
            Host h = new Host();
            h.RealTime = true;
            h.TypeHolds = new ManualResetEvent(false);
            ChatSender s = new ChatSender(h);
            s.Post("@Buyer2 slow", LineSource.Direct, OwnerOverlay);
            s.Wake();
            Thread w = new Thread(delegate() { s.RunOnePass(); });
            w.IsBackground = true; w.Start();
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (h.Says("Type") == 0 && DateTime.UtcNow < until) Thread.Sleep(1);
            TestKit.Ok(!s.HoldTyping("overlay"), "the TryEnter failed");
            h.TypeHolds.Set();
            TestKit.Ok(w.Join(WorkerMs), "the line ended");
            TestKit.Eq(h.Idles, 1, "exactly one IdleAfterHold, never zero");

            Host h0; ChatSender s0 = New(out h0);
            TestKit.Ok(s0.HoldTyping("overlay"), "a HoldTyping that got the gate returns true");
            TestKit.Eq(h0.Idles, 0, "and owes no notice");

            // A NotNow release posts it: the sender is inside the gate, past the focus
            // read, when the hold arrives from another thread; the commit point then
            // refuses and the release carries the notice.
            Host h2 = new Host();
            h2.RealTime = true;
            ChatSender s2 = new ChatSender(h2);
            var atFocus = new ManualResetEvent(false);
            var goOn = new ManualResetEvent(false);
            s2.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            s2.Wake();
            h2.InFrontHook = delegate() { atFocus.Set(); goOn.WaitOne(WorkerMs); };
            Thread w2 = new Thread(delegate() { s2.RunOnePass(); });
            w2.IsBackground = true; w2.Start();
            TestKit.Ok(atFocus.WaitOne(WorkerMs), "the sender is inside the gate, past the focus read");
            TestKit.Ok(!s2.HoldTyping("overlay"), "a hold from another thread cannot get the gate");
            goOn.Set();
            TestKit.Ok(w2.Join(WorkerMs), "the pass came back");
            TestKit.Eq(h2.Count, 0, "the commit point refused the line");
            TestKit.Eq(h2.Idles, 1, "and the NotNow release posted the notice");

            // And an InputLease.Dispose with a hold pending.
            Host h4 = new Host();
            h4.RealTime = true;
            ChatSender s4 = new ChatSender(h4);
            var leaseIn = new ManualResetEvent(false);
            var leaseGo = new ManualResetEvent(false);
            bool leaseOk = false;
            Thread w4 = new Thread(delegate()
            {
                using (InputLease lease = s4.EnterInput(WorkerMs))
                {
                    leaseOk = lease.Ok;
                    leaseIn.Set();
                    leaseGo.WaitOne(WorkerMs);
                }
            });
            w4.IsBackground = true; w4.Start();
            TestKit.Ok(leaseIn.WaitOne(WorkerMs) && leaseOk, "a click block took the gate");
            TestKit.Ok(!s4.HoldTyping("overlay"), "the hold cannot get it");
            leaseGo.Set();
            TestKit.Ok(w4.Join(WorkerMs), "the click block finished");
            TestKit.Eq(h4.Idles, 1, "and its Dispose posted the notice");
        }

        // ================================================================ 28 (V6)

        private static void EndingTheCommitServesWaitingLines()
        {
            TestKit.Suite("ChatSender 28 (V6): ending the commit serves the lines that waited");

            Host h; ChatSender s = New(out h);
            s.SetTypeWhenStopped(true);
            s.SetHandoverCommitted(true);
            LineTicket t = s.Post("/invite Buyer2", LineSource.Engine, null);
            s.Wake();
            TestKit.Ok(!s.Now().Alive, "committed: nothing is eligible, so the wake launches nothing");

            s.FakeAlive(SenderJob.Hold);
            TestKit.Eq(s.RunOnePass(), SenderPass.Exited, "and a sender that is alive leaves");
            TestKit.Eq(h.Count, 0, "the engine line is not typed even with the box on");

            int threads = h.Threads;
            s.SetHandoverCommitted(false);
            TestKit.Eq(h.Threads - threads, 1, "clearing it launches a sender");
            TestKit.Ok(s.Now().Alive, "which is alive");
            Pump(s, 4);
            TestKit.Eq(t.State, TicketState.Typed, "and the line that waited is typed");
        }

        // ================================================================ 29 (V7)

        private static void TheBoxIsReadLive()
        {
            TestKit.Suite("ChatSender 29 (V7): the box is read live, never from a snapshot");

            // Ticking the box while the thread decides to exit: the line is typed.
            Host h; ChatSender s = New(out h);
            LineTicket t = s.Post("/invite Buyer2", LineSource.Engine, null);
            s.FakeAlive(SenderJob.Hold);
            TestKit.Eq(s.RunOnePass(), SenderPass.Exited, "box off: the thread finds nothing eligible and leaves");
            TestKit.Eq(t.State, TicketState.Queued, "the engine line waits");
            s.SetTypeWhenStopped(true);
            TestKit.Ok(s.Now().Alive, "ticking the box launches a sender");
            Pump(s, 4);
            TestKit.Eq(t.State, TicketState.Typed, "which types it");

            // Committed: an engine line and a Direct /invite are not typed; a Direct answer is.
            Host h2; ChatSender s2 = New(out h2);
            s2.SetTypeWhenStopped(true);
            s2.SetHandoverCommitted(true);
            LineTicket eng = s2.Post("/invite Buyer3", LineSource.Engine, null);
            LineTicket inv = s2.Post("/invite Buyer4", LineSource.Direct, OwnerOverlay);
            LineTicket say = s2.Post("@Buyer4 one moment", LineSource.Direct, OwnerPhone);
            s2.Wake();
            Pump(s2, 8);
            TestKit.Eq(eng.State, TicketState.Queued, "committed: the engine line is not typed");
            TestKit.Eq(inv.State, TicketState.Queued,
                "nor a Direct /invite - it must not take the runner's seat");
            TestKit.Eq(say.State, TicketState.Typed, "but a Direct answer is typed");
            TestKit.Eq(h2.Typed_s, "@Buyer4 one moment|own", "and only it");
        }

        // ================================================================ 30 (V9)

        private static void AStartNeverReplacesAMacro()
        {
            TestKit.Suite("ChatSender 30 (V9): a start never replaces a macro");

            Host h; ChatSender s = New(out h);
            var macro = new List<KeyValuePair<string, int>>();
            macro.Add(new KeyValuePair<string, int>("%one", 0));
            s.StartMacro(macro);
            int seq = s.DesireSeq;

            TestKit.Ok(!s.StartCycle(C0()), "an owner StartCycle is refused while a Macro is desired");
            TestKit.Ok(!s.Resume(), "and so is a Resume");
            TestKit.Ok(!s.StartLap(C0()), "and a lap");
            TestKit.Eq(s.DesireSeq, seq, "none of them moved the desire");
            TestKit.Eq(s.Now().Job, SenderJob.Macro, "the macro still owns the sender");

            s.EngineStop("Party full.");
            TestKit.Ok(s.StopPending, "an EngineStop during a macro stays pending");
            TestKit.Eq(h.Stops.Count, 0, "and posts nothing yet");
        }

        // ================================================================ 31 (V10)

        private static void OneSenderThreadAtATime()
        {
            TestKit.Suite("ChatSender 31 (V10): one sender thread at a time");

            // Two real threads, one after the other: the first body exits normally
            // and its finally must write nothing over the second.
            Host h = new Host();
            h.RealTime = true;
            h.ReallyStart = true;
            ChatSender s = new ChatSender(h);
            s.Post("@Buyer2 one", LineSource.Direct, OwnerOverlay);
            s.Wake();
            DateTime until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (s.Now().Alive && DateTime.UtcNow < until) Thread.Sleep(2);
            TestKit.Ok(!s.Now().Alive, "the first body left by its exit predicate");
            TestKit.Eq(h.Count, 1, "having typed its line");

            s.Post("@Buyer2 two", LineSource.Direct, OwnerOverlay);
            s.Wake();
            until = DateTime.UtcNow.AddMilliseconds(WorkerMs);
            while (h.Count < 2 && DateTime.UtcNow < until) Thread.Sleep(2);
            TestKit.Eq(h.Count, 2, "a wake relaunched and the second line was typed");
            Thread.Sleep(60);                                   // time for a late finally to do damage
            TestKit.Eq(h.AliveOn, 2, "two launches");
            TestKit.Eq(h.AliveOff, 2, "and two normal exits - no finally wrote a third");
            TestKit.Eq(h.Threads, 2, "exactly two threads were ever started");

            // A throwing body (a bug, not a send failure): the finally clears alive
            // and posts a wake once.
            Host h2 = new Host();
            h2.RealTime = true;
            h2.ThrowConfig = true;
            ChatSender s2 = new ChatSender(h2);
            s2.Post("@Buyer3 queued", LineSource.Direct, OwnerOverlay);
            int wakes = h2.Wakes;
            s2.Wake();
            s2.Run();                                           // the body, on this thread
            TestKit.Ok(!s2.Now().Alive, "the finally cleared alive");
            TestKit.Eq(h2.Wakes - wakes, 1, "and posted exactly one wake, because a line still waits");
            TestKit.Ok(h2.Journals.Count > 0, "the bug is journalled   [" + string.Join(" / ", h2.Journals.ToArray()) + "]");
        }

        // ================================================================ 32 (V11)

        private static void AResumeClearsAPendingStop()
        {
            TestKit.Suite("ChatSender 32 (V11): a Resume clears a pending stop");

            Host h; ChatSender s = New(out h);
            s.StartCycle(C0());
            s.EngineStop("Party full.");
            TestKit.Ok(s.StopPending, "the stop is pending");
            int seq = s.DesireSeq;

            TestKit.Ok(s.Resume(), "a Resume with a Cycle already desired is accepted");
            TestKit.Ok(!s.StopPending, "it clears the pending stop");
            TestKit.Eq(s.DesireSeq, seq, "and does not move the seq");
            TestKit.Eq(h.Stops.Count, 0, "nothing was posted");
        }

        // ================================================================ 33 (V12)

        private static void PanicIsOneSection()
        {
            TestKit.Suite("ChatSender 33 (V12): a panic is one section");

            // A Start racing Panic either wins entirely or loses entirely. Both
            // orders are run; neither leaves a half state.
            Host h; ChatSender s = New(out h);
            s.Panic("the watcher");
            s.StartCycle(C0());
            TestKit.Ok(!s.Suspended, "panic then Start: the owner wins entirely - typing is on");
            TestKit.Ok(s.Spamming, "and the Cycle is desired");

            Host h2; ChatSender s2 = New(out h2);
            s2.StartCycle(C0());
            s2.Panic("the watcher");
            TestKit.Ok(s2.Suspended, "Start then panic: the panic wins entirely");
            TestKit.Ok(!s2.Spamming, "nothing is desired");
            TestKit.Eq(h2.StopsSaid, "Panic key pressed.|" + s2.DesireSeq + "|Panic",
                "and the seq it posted is the one captured inside its section");

            // Nothing in between: a line queued at the moment of the panic is
            // withdrawn by the same section that suspends.
            Host h3; ChatSender s3 = New(out h3);
            LineTicket t = s3.Post("%pay Runner1", LineSource.Handover, OwnerRun);
            s3.Panic("the sender");
            TestKit.Eq(t.State, TicketState.Withdrawn, "the withdraw and the suspend are one step");
            TestKit.Ok(s3.Suspended, "both happened");
        }

        // ================================================================ 34 (I1)

        private static void ThePrimitivesKeepTheirPromises()
        {
            TestKit.Suite("ChatSender 34 (I1): the form's test primitives keep their promises");

            Host h; ChatSender s = New(out h);
            s.Post("/invite Buyer2", LineSource.Engine, null, T0);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay, T0);
            s.Post("%pay Runner1", LineSource.Handover, OwnerRun, T0);
            TestKit.Eq(s.InboxCount(false), 3, "InboxCount counts all sources, whatever is eligible");
            h.Clock = T0.AddMilliseconds(90001);
            TestKit.Eq(s.InboxCount(false), 3, "without a prune the aged lines still count");
            TestKit.Eq(s.InboxCount(true), 1, "with one, the engine and direct lines age out");

            // DrainAll with the spam stopped types an engine line and honours gameFocused.
            Host h2; ChatSender s2 = New(out h2);
            s2.Post("/invite Buyer3", LineSource.Engine, null);
            s2.Post("@Buyer3 hi", LineSource.Direct, OwnerPhone);
            TestKit.Eq(s2.DrainAll(delegate() { return false; }), 0, "gameFocused false: DrainAll types nothing");
            TestKit.Eq(h2.Count, 0, "really nothing");
            TestKit.Eq(s2.DrainAll(delegate() { return true; }), 2, "with the game focused it drains both");
            TestKit.Eq(h2.Typed_s, "/invite Buyer3|job|@Buyer3 hi|job",
                "in FIFO order, through the cycle's own path as DrainInbox does today");

            // StepNow types a step with no desire.
            Host h3; ChatSender s3 = New(out h3);
            TestKit.Ok(s3.StepNow(new SenderCursor(1, 4, 7)), "StepNow types a step with no desire");
            TestKit.Eq(h3.Typed_s, "step 1 trade 4|job", "the step at the cursor it was given");
            TestKit.Ok(!s3.Spamming, "and nothing is desired afterwards");
        }

        // The prune lives in the pass now, where the form's InboxCount used to do it - and InboxCount is
        // where the owner was told what went. Nothing in the program calls InboxCount any more, so the pass
        // has to say it: a line he watched queue up must not vanish with no word of it anywhere.
        private static void AgedLinesAreReportedByThePassThatTookThem()
        {
            TestKit.Suite("ChatSender: the pass says what its prune aged out");

            Host h; ChatSender s = New(out h);
            // The game is not in front, so the gate types nothing and every line stays queued for the
            // prune to find: the prune is step 2 of the pass and runs whatever the gate goes on to say.
            h.Loose = false;
            h.Strict = false;
            s.Post("/invite Buyer2", LineSource.Engine, null, T0);
            s.Post("@Buyer2 hi", LineSource.Direct, OwnerOverlay, T0);
            s.Post("%pay Runner1", LineSource.Handover, OwnerRun, T0);

            s.RunOnePass();
            TestKit.Eq(h.StaledCalls, 0, "a pass that ages nothing out says nothing");

            h.Clock = T0.AddMilliseconds(90001);
            s.RunOnePass();
            TestKit.Eq(h.StaledLines, 2, "the engine line and the direct one went, and the owner is told so");
            TestKit.Eq(h.StaledCalls, 1, "in one telling, not one per line");
            TestKit.Eq(s.InboxCount(false), 1, "the handover's line never ages and is still queued");

            // And it is said ONCE: the next pass finds nothing left to age.
            s.RunOnePass();
            TestKit.Eq(h.StaledCalls, 1, "and never again for the same lines");
        }

        // ================================================================ 35 (W1)

        private static void TheAutomaticNextRoundIsAnOwnerStartThatCannotUndoAPanic()
        {
            TestKit.Suite("ChatSender 35 (W1): the automatic next round is an owner start that cannot undo a panic");

            // Not suspended: field by field the same as the owner start.
            Host ha; ChatSender a = New(out ha);
            Host hb; ChatSender b = New(out hb);
            TestKit.Ok(a.StartCycle(C0(), true), "the automatic next round is accepted");
            TestKit.Ok(b.StartCycle(C0()), "and so is the owner start");
            WriterView va = a.Now(), vb = b.Now();
            TestKit.Eq(va.Job, vb.Job, "the job is the same");
            TestKit.Eq(va.DesireSeq, vb.DesireSeq, "the seq is the same");
            TestKit.Eq(va.Alive, vb.Alive, "both launched a sender");
            TestKit.Eq(a.StopPending, b.StopPending, "both cleared a pending stop");
            TestKit.Eq(a.Spamming, b.Spamming, "both desire a Cycle");
            a.RunOnePass(); b.RunOnePass();
            TestKit.Eq(string.Join(",", ha.StepList), string.Join(",", hb.StepList),
                "and the first line typed is step 0 in both   [" + string.Join(",", ha.StepList) + "]");

            // Suspended: refused, nothing changed.
            Host h2; ChatSender s2 = New(out h2);
            s2.Panic("the watcher");
            int seq = s2.DesireSeq; int threads = h2.Threads;
            TestKit.Ok(!s2.StartCycle(C0(), true), "suspended: it is refused");
            TestKit.Eq(s2.DesireSeq, seq, "nothing changed");
            TestKit.Eq(h2.Threads, threads, "no thread was launched");
            TestKit.Ok(s2.Suspended, "and Suspended is still true");

            // A Macro desired: refused like the owner start (V9, D1).
            Host h3; ChatSender s3 = New(out h3);
            var macro = new List<KeyValuePair<string, int>>();
            macro.Add(new KeyValuePair<string, int>("%one", 0));
            s3.StartMacro(macro);
            int seq3 = s3.DesireSeq;
            TestKit.Ok(!s3.StartCycle(C0(), true), "a Macro desired: refused, exactly as the owner start is");
            TestKit.Eq(s3.DesireSeq, seq3, "the owner's macro is untouched");
            TestKit.Eq(s3.Now().Job, SenderJob.Macro, "and still owns the sender");

            // Control: implementing it as Resume() keeps the OLD cursor.
            Host h4; ChatSender s4 = New(out h4);
            s4.StartCycle(C0());
            s4.RunOnePass(); s4.RunOnePass(); s4.RunOnePass();   // steps 0 and 1
            s4.StopJob();
            h4.Forget();
            s4.Resume();                                          // the wrong reading
            s4.RunOnePass();
            TestKit.Eq(string.Join(",", h4.StepList), "2/1/0",
                "control: as a Resume the next line typed is the OLD cursor's step - the detector fires");

            Host h5; ChatSender s5 = New(out h5);
            s5.StartCycle(C0());
            s5.RunOnePass(); s5.RunOnePass(); s5.RunOnePass();
            s5.StopJob();
            h5.Forget();
            s5.StartCycle(C0(), true);
            s5.RunOnePass();
            TestKit.Eq(string.Join(",", h5.StepList), "0/1/0", "while the next round really opens at step 0");
        }

        // ================================================================ 36 (finding 1)

        // The pass loop must WAIT. A pending stop is an EDGE for a wait, never a
        // level: it ends the wait that is running when it arrives, and the pass that
        // follows waits again. A Cycle that cannot consume the flag in its next pass
        // - the game is away, so the engine line it picks is refused at the gate -
        // otherwise runs flat out with no sleep at all.
        //
        // The measurement is host.Sleep, the only thing a wait does, counted over a
        // fixed number of passes, and the same run without the pending stop is its
        // control.
        private static void APendingStopWakesTheWaitOnceAndThenTheLoopWaitsAgain()
        {
            TestKit.Suite("ChatSender 36 (finding 1): a pending stop wakes the wait once, it does not spin the pass loop");

            string stopped = SpinRun(true), control = SpinRun(false);
            TestKit.Ok(control != "0 sleeps, the clock moved 0 ms",
                "control: with no stop pending the loop really waits   [" + control + "]");
            TestKit.Eq(stopped, control,
                "with an engine stop standing it waits exactly as much   [" + stopped + "]");

            // A stop that ARRIVES under a wait still ends it at once: the fix must
            // not have muted the wake. The hook fires inside the first slice.
            Host h2; ChatSender s2 = New(out h2);
            h2.Loose = false; h2.Strict = false;
            s2.StartCycle(C0());
            h2.SleepHook = delegate() { s2.EngineStop("Party full."); };
            s2.RunOnePass();
            TestKit.Eq(h2.Sleeps, 1, "a stop that arrives under the wait ends it after that one slice");

            Host h2c; ChatSender s2c = New(out h2c);
            h2c.Loose = false; h2c.Strict = false;
            s2c.StartCycle(C0());
            s2c.RunOnePass();
            TestKit.Eq(h2c.Sleeps, ChatSender.NotInFrontRetryMs / ChatSender.SliceMs,
                "control: the same wait with no stop under it runs its whole length");

            // And one that lands between the pass's decision and the wait's own
            // latch: wakeStamp was bumped BEFORE the wait read it, so only the flag's
            // own edge can end this one. InFront is that window.
            Host h3; ChatSender s3 = New(out h3);
            h3.Loose = false; h3.Strict = false;
            s3.StartCycle(C0());
            h3.InFrontHook = delegate() { s3.EngineStop("Party full."); };
            s3.RunOnePass();
            TestKit.Eq(h3.Sleeps, 0, "a stop that lands before the wait begins is seen by it, not slept through");
            TestKit.Ok(s3.StopPending, "and it is still pending for the pass that follows");
        }

        // A Cycle with an engine line queued and the game not in front, run for a
        // fixed number of passes. Returns what the sender actually did about waiting.
        private static string SpinRun(bool stop)
        {
            Host h = new Host();
            h.Cfg = Steps(1);
            h.Loose = false; h.Strict = false;              // the game is not in front
            ChatSender s = new ChatSender(h);
            s.StartCycle(C0());
            s.Post("/invite Buyer2", LineSource.Engine, null);
            if (stop) s.EngineStop("Party full.");
            Pump(s, 12);
            return h.Sleeps + " sleeps, the clock moved "
                 + (int)(h.Clock - T0).TotalMilliseconds + " ms";
        }

        // ================================================================ 37 (finding 2)

        // e2e 5c as an invariant of this core (5.6): a Start pressed while the old
        // sender is leaving is never swallowed. The exit writes alive = false in the
        // SAME senderLock section that decided to leave, so a Start either lands
        // before it - and the live sender adopts it at its next pass - or after it,
        // and launches a sender of its own. AliveChanged(false) is that section's
        // near side seen from outside: the pass has decided, holds no lock, and has
        // not returned. Split the write out of the section and a Start landing here
        // reads a sender that is still alive, declines to launch, and is lost.
        private static void AStartIsNeverSwallowedByTheExit()
        {
            TestKit.Suite("ChatSender 37 (finding 2): a Start that lands as the sender leaves is never swallowed");

            Host h; ChatSender s = New(out h);
            s.FakeAlive(SenderJob.Hold);                    // a sender exists, nothing to do
            int threads = h.Threads;
            h.AliveOffHook = delegate() { s.StartCycle(C0()); };
            TestKit.Eq(s.RunOnePass(), SenderPass.Exited, "the old sender's pass leaves");
            TestKit.Ok(s.Now().Alive, "the Start that landed as it left launched a sender - it was not swallowed");
            TestKit.Eq(h.Threads - threads, 1, "exactly one, and the Start itself started it");
            TestKit.Ok(s.Spamming, "the Cycle it asked for is the desire");
            s.RunOnePass();
            TestKit.Eq(string.Join(",", h.StepList), "0/1/0", "and the round it opened types its step 0");

            // Control: the same leaving pass with no Start in that window leaves
            // nothing alive and starts no thread - the three readings above are not
            // things a pass does anyway.
            Host h2; ChatSender s2 = New(out h2);
            s2.FakeAlive(SenderJob.Hold);
            int threads2 = h2.Threads;
            TestKit.Eq(s2.RunOnePass(), SenderPass.Exited, "control: the same pass without the Start leaves too");
            TestKit.Ok(!s2.Now().Alive, "control: and nothing is alive after it");
            TestKit.Eq(h2.Threads - threads2, 0, "control: no thread was started");
            TestKit.Eq(string.Join(",", h2.StepList), "", "control: and nothing was typed");
        }

        // ================================================================ the form's two doors
        //
        // Everything above drives the core with the fake host. The eight checks below drive the two
        // DOORS the form puts in front of it - StartMacro(auto) and RunMacro - because that seam is
        // where the core's refusals were being thrown away: the core said no and the window opened the
        // whole round anyway. The window is the real one, built and never shown exactly as the wiring
        // suite builds it; it is pointed at a window title nothing has, with "only while the game is in
        // front" ticked, so not a key can leave for the game; and `FakeAlive` is used wherever a start
        // would otherwise launch a real sender thread, so no thread of ours runs here either. Every
        // name and every line of text is invented.

        private static void ANextRoundNeverReplacesHisMacro()
        {
            TestKit.Suite("ChatSender 38 (W1/D1, F#3): the automatic next round never replaces his macro");

            Form f = NewForm();
            try
            {
                ChatSender core = Core(f);
                core.FakeAlive(SenderJob.Hold);              // nothing here launches a thread
                TestKit.Eq(core.StartMacro(OneMacroLine()), "", "his own macro has the sender");
                Call(f, "MirrorRun");
                TestKit.Eq(F(f, "running"), true,
                    "and the window's `running` says so - a Macro IS a job, which is why reading it "
                    + "instead of the core's answer made the refusal invisible");

                // The countdown fires. The core refuses ("Busy", 5.3's inherited refusal), and not one
                // line of the round may be opened in front of that refusal.
                Call(f, "StartMacro", true);

                TestKit.Eq(F(f, "roundOpen"), false, "no round is opened");
                TestKit.Eq(F(f, "runOn"), false, "nothing is marked as running but his macro");
                TestKit.Ok(!Clock(f).Enabled, "the run clock was never started");
                TestKit.Eq(core.Now().Job, SenderJob.Macro, "his macro still owns the sender");
                TestKit.Ok(!core.Spamming, "and the desire is still his macro, not a Cycle");
                TestKit.Ok(Said(f).IndexOf("\u043d\u0435 \u0437\u0430\u043f\u0443\u0441\u0442\u0438\u043b\u0441\u044f",
                        StringComparison.Ordinal) >= 0,
                    "the refusal is said, not swallowed: \"" + Said(f) + "\"");
            }
            finally { Close(f); }

            // Control: the same call with the sender free opens the round, so the five readings above
            // are not things that are false anyway.
            Form g = NewForm();
            try
            {
                Core(g).FakeAlive(SenderJob.Hold);
                Call(g, "StartMacro", true);
                TestKit.Eq(F(g, "roundOpen"), true, "control: with the sender free the next round opens");
                TestKit.Eq(F(g, "runOn"), true, "control: and the round is marked as running");
                TestKit.Ok(Clock(g).Enabled, "control: and the run clock is started");
            }
            finally { Close(g); }
        }

        private static void ANextRoundIsRefusedAfterAPanic()
        {
            TestKit.Suite("ChatSender 39 (W1/V2, F#3): the automatic next round is refused after a panic, and opens nothing");

            Form f = NewForm();
            try
            {
                ChatSender core = Core(f);
                core.FakeAlive(SenderJob.Hold);
                core.Panic("the watcher");                   // the key was latched before the timer fired
                TestKit.Ok(core.Suspended, "the typing is silenced");

                Call(f, "StartMacro", true);

                TestKit.Eq(F(f, "roundOpen"), false, "no round is opened");
                TestKit.Eq(F(f, "runOn"), false, "and nothing is marked as running");
                // The old guard DID fire on this half - and undid three things of eleven. The run clock
                // is one of the eight it left standing: it was started, never stopped, and went on
                // counting a round that does not exist.
                TestKit.Ok(!Clock(f).Enabled, "the run clock was never started");
                TestKit.Ok(!core.Spamming, "the sender was never given a Cycle to want");
                TestKit.Ok(core.Suspended, "and the panic is not undone by the timer (V2)");
                TestKit.Ok(Said(f).IndexOf("\u043d\u0435 \u0437\u0430\u043f\u0443\u0441\u0442\u0438\u043b\u0441\u044f",
                        StringComparison.Ordinal) >= 0,
                    "the refusal is said: \"" + Said(f) + "\"");
            }
            finally { Close(f); }
        }

        private static void AMacroPressIsAnOwnerActionLikeAnyOther()
        {
            TestKit.Suite("ChatSender 40 (7.4, F#4): a macro press cancels a handover that is only watching, and is refused by one that has committed");

            // Half one: committed. MacroPass serves the run's own queued lines FIRST, so his macro text
            // would go out between the /invite, the "%" party line and the /leave.
            Form f = NewForm();
            try
            {
                FillMacroOne(f);
                SetF(f, "handoverRun", NewRun(f));
                SetF(f, "handoverCommitted", true);
                TestKit.Ok((bool)Call(f, "HandoverActive"), "the handover has committed");

                Call(f, "RunMacro", 0);

                TestKit.Eq(F(f, "pendingMacro"), null, "the press is refused: no macro is queued");
                TestKit.Eq(Core(f).Running, false, "and the sender was never given a Macro to want");
                TestKit.Ok(F(f, "handoverRun") != null, "the committed run is left alone, as 7.4 says");
                TestKit.Ok(Said(f).IndexOf("\u043f\u0435\u0440\u0435\u0434\u0430\u0447\u0430 \u043f\u0430\u0442\u0438",
                        StringComparison.Ordinal) >= 0,
                    "and it says why: \"" + Said(f) + "\"");
            }
            finally { Close(f); }

            // Half two: only watching, or only counting down to the next round. Every other owner start
            // cancels the run first; this one did not, which is the door the countdown walked through.
            Form g = NewForm();
            try
            {
                FillMacroOne(g);
                Core(g).FakeAlive(SenderJob.Hold);
                SetF(g, "handoverRun", NewRun(g));
                TestKit.Ok((bool)Call(g, "HandoverRunning"), "a run exists and has not finished");
                TestKit.Ok(!(bool)Call(g, "HandoverActive"), "and it has committed nothing");

                Call(g, "RunMacro", 0);

                TestKit.Eq(F(g, "handoverRun"), null, "the press cancels it first, like his Start and his lap");
                TestKit.Ok(F(g, "pendingMacro") != null, "and then runs his macro");
                TestKit.Eq(Core(g).Now().Job, SenderJob.Macro, "which is the sender's job now");
            }
            finally { Close(g); }
        }

        private static void AStalePanicDoesNotStopTheRunThatReplacedIt()
        {
            TestKit.Suite("ChatSender 41 (5.11, F#16): a stale panic closes the run it belonged to, not the one that replaced it");

            Form f = NewForm();
            try
            {
                ChatSender core = Core(f);
                core.FakeAlive(SenderJob.Hold);
                core.StartCycle(C0());
                int stale = core.DesireSeq;                  // the seq PanicCore posted its stop for
                SetF(f, "runOn", true);
                // His Start lands while that post is still in the UI queue: the desire moves on.
                core.StartCycle(C0());
                Call(f, "MirrorRun");
                TestKit.Ok(core.DesireSeq != stale, "the run he has just started has a desire of its own");

                Call(f, "ShowStop", "Panic key pressed.", stale, (int)StopOrigin.Panic);

                TestKit.Eq(F(f, "runOn"), false,
                    "the panic's UI part runs whatever raced it - a panic is never dropped whole (5.11)");
                TestKit.Eq(core.Running, true, "but the visible stop is NOT run over the newer desire");
                TestKit.Eq(F(f, "running"), true, "so his new round is still the window's own");

                // Control: the same post for the LIVE desire does stop it, so the reading above is not
                // "ShowStop never stops anything".
                Call(f, "ShowStop", "Panic key pressed.", core.DesireSeq, (int)StopOrigin.Panic);
                TestKit.Eq(core.Running, false, "control: a panic for the live run stops it");
            }
            finally { Close(f); }
        }

        private static void TheClipboardGoesBackUnderTheGate()
        {
            TestKit.Suite("ChatSender 42 (5.9/V5, F#20): the owner's clipboard goes back under the gate, never over a live paste");

            const string His = "PCM-TEST-HIS-OWN-CLIPBOARD";
            const string Ours = "$WTS PCM test advert";

            Form f = NewForm();
            ManualResetEvent let = new ManualResetEvent(false);
            Thread holder = null;
            try
            {
                if (!PutBoard(His))
                {
                    TestKit.Skip("the gated give-back", "this window station refused a clipboard write");
                    return;
                }
                Call(f, "StashClipboard");
                if (!MainForm.TrySetClipboard(Ours))
                {
                    TestKit.Skip("the gated give-back", "this window station would not keep our own line");
                    return;
                }
                SetF(f, "workerRunning", true);              // a sender thread is alive, as in a real run

                // A line between its CtrlTap(SC_V) and its Tap(SC_ENTER): what the gate is held for.
                ChatSender core = Core(f);
                InputLease[] held = new InputLease[1];
                ManualResetEvent got = new ManualResetEvent(false);
                holder = new Thread(delegate()
                {
                    held[0] = core.EnterInput(2000);
                    got.Set();
                    let.WaitOne(20000);
                    if (held[0] != null) held[0].Dispose();
                });
                holder.IsBackground = true;
                holder.SetApartmentState(ApartmentState.STA);
                holder.Start();
                got.WaitOne(10000);
                if (held[0] == null || !held[0].Ok)
                {
                    TestKit.Skip("the gated give-back",
                        "the gate was not free to hold: " + (held[0] == null ? "no answer" : held[0].Why));
                    return;
                }

                Call(f, "StopMacro", "test");
                TestKit.Ok(MainForm.ClipboardHolds(Ours),
                    "a Stop over a line that is still pasting does NOT put his text back under it");
                TestKit.Eq(F(f, "clipboardBorrowed"), true,
                    "the borrow stands, so the next stop or the close gives it back instead");

                let.Set();
                holder.Join(20000);
                Call(f, "StopMacro", "test");
                TestKit.Ok(MainForm.ClipboardHolds(His), "control: with the gate free it goes back at once");
                TestKit.Eq(F(f, "clipboardBorrowed"), false, "control: and the borrow is over");
            }
            finally
            {
                let.Set();
                if (holder != null) holder.Join(20000);
                Close(f);
                ClearBoard();
            }
        }

        private static void AManualLapIsNotSwallowedByAHold()
        {
            TestKit.Suite("ChatSender 43 (F#34): a manual lap is not swallowed while the sender merely holds");

            ManualResetEvent let = new ManualResetEvent(false);
            Form f = NewForm();
            try
            {
                Manual(f);
                SetF(f, "stepIndex", 1);
                ChatSender core = Core(f);
                core.FakeAlive(SenderJob.Hold);              // alive with nothing desired: the hold of 5.8
                SetF(f, "worker", Linger(let));
                TestKit.Eq(core.Now().Job, SenderJob.Hold, "the sender is holding, not running");

                Call(f, "ManualCycle");

                TestKit.Eq(F(f, "running"), true, "the press is taken: a hold is not a lap in flight");
                TestKit.Eq(F(f, "stepIndex"), 0, "and the lap it opens begins at step 0");
                core.StopJob();

                // Control, and the state the wiring suite pins: the stop is posted, the core no longer
                // counts a sender alive, and only the Thread object lingers - the dying lap. Its Job
                // reads None, not Hold, and the press is still refused, as it has to be.
                Form g = NewForm();
                try
                {
                    Manual(g);
                    SetF(g, "stepIndex", 1);
                    SetF(g, "worker", Linger(let));
                    TestKit.Eq(Core(g).Now().Job, SenderJob.None, "control: the core counts no sender alive");
                    Call(g, "ManualCycle");
                    TestKit.Eq(F(g, "stepIndex"), 1, "control: a press behind a dying lap is refused");
                    TestKit.Eq(F(g, "running"), false, "control: and starts nothing");
                }
                finally { Close(g); }
            }
            finally { let.Set(); Close(f); }
        }

        private static void OurAdvertNeverStaysOnAnEmptyClipboard()
        {
            TestKit.Suite("ChatSender 44 (F#35): a run begun on an empty clipboard does not leave the advert on it");

            const string Ours = "$WTS PCM test advert, nothing of his";
            const string His = "PCM-TEST-HIS-OWN-CLIPBOARD";

            Form f = NewForm();
            try
            {
                ClearBoard();
                Call(f, "StashClipboard");
                if (F(f, "clipboardStash") != null)
                {
                    TestKit.Skip("the give-back with nothing to give back",
                        "this window station would not let the clipboard be emptied");
                    return;
                }
                if (!MainForm.TrySetClipboard(Ours))
                {
                    TestKit.Skip("the give-back with nothing to give back",
                        "this window station would not keep our own line");
                    return;
                }
                TestKit.Ok(MainForm.ClipboardHolds(Ours), "the run put its advert there and proved it");

                Call(f, "RestoreClipboard");

                TestKit.Ok(!MainForm.ClipboardHolds(Ours),
                    "and the give-back takes it off: his next Ctrl+V is his own again");
            }
            finally { Close(f); }

            // Control: when he DID have something on it, the give-back is unchanged.
            Form g = NewForm();
            try
            {
                if (!PutBoard(His)) { TestKit.Skip("the control", "the station refused a clipboard write"); return; }
                Call(g, "StashClipboard");
                MainForm.TrySetClipboard(Ours);
                Call(g, "RestoreClipboard");
                TestKit.Ok(MainForm.ClipboardHolds(His), "control: his own text still comes back untouched");
            }
            finally { Close(g); ClearBoard(); }
        }

        // The invariant the E2E suite only sees by accident, said at the unit level: once a stop has
        // written WHY the round stopped, no number of line echoes can displace it, and the reason
        // does not depend on the ORDER in which the echo and the stop happen to be dispatched.
        //
        // Both ends are driven here exactly as the UI thread drives them - EchoStatus is what
        // BeginInvoke lands, and StopMacro is what ShowStop lands - so the test needs no window
        // station, no sender thread and no E2E harness, and it cannot be flaky: there is one thread
        // and the calls are in a row.
        //
        // The third block is the hole the old code left: a stop reason standing with the pin DOWN,
        // which is the state UpdateStatus(reason) used to pass through on its way to the repaint.
        // An echo dispatched there (a nested pump delivering the posted invoke message) won, and the
        // old trailing `statusPinned = true` then pinned the ECHO. PinStatus never enters that state.
        private static void AStopReasonSurvivesEveryLineEcho()
        {
            TestKit.Suite("ChatSender 45: a stop reason survives every line echo until the next round");

            Form f = NewForm();
            try
            {
                Call(f, "StopMacro", "Party full - 2 invited.");
                TestKit.Eq(Said(f), "Party full - 2 invited.", "the stop wrote why the round stopped");
                TestKit.Eq(F(f, "statusPinned"), true, "and pinned it in the same act");

                for (int i = 1; i <= 5; i++)
                    Call(f, "EchoStatus", "/invite Buyer" + i);
                TestKit.Eq(Said(f), "Party full - 2 invited.", "five line echoes later it still says it");
                TestKit.Eq(F(f, "statusPinned"), true, "and no echo took the pin down on its way past");

                // The write itself cannot lose the pin: PinStatus puts it up FIRST, so there is no
                // instant in which the reason stands unpinned for an echo to be dispatched into.
                SetF(f, "statusPinned", false);
                Call(f, "PinStatus", "The game says the party is full.");
                TestKit.Eq(F(f, "statusPinned"), true, "writing a reason RAISES the pin, it does not clear it");
                Call(f, "EchoStatus", "/trade 4 en");
                TestKit.Eq(Said(f), "The game says the party is full.",
                    "so the line in flight that lands after it is refused");

                // CONTROL, so none of the above can pass by exercising nothing: with a round open the
                // very same call writes. "Работает" is the word StartMacro itself writes (it is the
                // deliberate message that clears the pin), and the echo is shown again behind it.
                Call(f, "UpdateStatus", "\u0420\u0430\u0431\u043e\u0442\u0430\u0435\u0442");
                TestKit.Eq(F(f, "statusPinned"), false, "control: a message the owner asked for clears the pin");
                Call(f, "EchoStatus", "/trade 5 en");
                TestKit.Eq(Said(f), "/trade 5 en", "control: and then an echo really does reach the status line");
            }
            finally { Close(f); }
        }

        // ---------------------------------------------------------------- the window, and how to ask it

        private const BindingFlags Any = BindingFlags.Instance | BindingFlags.Static
            | BindingFlags.NonPublic | BindingFlags.Public;

        // Built, never shown, and pointed at a window title nothing has with the focus gate ticked, so
        // every line the gate is asked about is refused and no key is ever synthesized. The same shape
        // the wiring suite uses, said once here.
        private static Form NewForm()
        {
            Form f = (Form)Activator.CreateInstance(typeof(MainForm), true);
            ((ShadInput)F(f, "inpWindow")).Inner.Text = "ZZZ-no-such-window-ZZZ";
            ((ShadCheck)F(f, "chkFocus")).Checked = true;
            ((ShadInput)F(f, "inpSteps")).Inner.Text = "/trade {t} ru|0";
            return f;
        }

        private static void Manual(Form f)
        {
            ((ShadCheck)F(f, "chkManual")).Checked = true;
        }

        private static void Close(Form f)
        {
            if (f == null) return;
            try { Core(f).StopJob(); }
            catch (Exception) { }
            f.Dispose();
        }

        private static ChatSender Core(Form f) { return (ChatSender)F(f, "sender"); }

        private static System.Windows.Forms.Timer Clock(Form f)
        {
            return (System.Windows.Forms.Timer)F(f, "clockTimer");
        }

        private static string Said(Form f) { return (string)F(f, "pendingStatus") ?? ""; }

        private static List<KeyValuePair<string, int>> OneMacroLine()
        {
            var lines = new List<KeyValuePair<string, int>>();
            lines.Add(new KeyValuePair<string, int>("%one", 0));
            return lines;
        }

        // Macro slot one, filled and unbound: RunMacro reads the ACTIVE version, and an empty one is
        // refused before either guard is reached.
        private static void FillMacroOne(Form f)
        {
            MacroBind[] ms = (MacroBind[])F(f, "macros");
            MacroBind m = ms[0];
            if (m.Variants == null || m.Variants.Length == 0) m.Variants = new MacroVariant[] { new MacroVariant() };
            if (m.ActiveVariant < 0 || m.ActiveVariant >= m.Variants.Length) m.ActiveVariant = 0;
            m.Variants[m.ActiveVariant].Steps = "%one|0\r\n%two|0";
        }

        // A run that exists and has not finished, with nothing committed: BeforeClick, no thread behind
        // it, so nothing of it ever reaches the screen or the mouse.
        private static HandoverRun NewRun(Form f)
        {
            return new HandoverRun((IHandoverWorld)f, new HandoverSettings(), new object(), DateTime.UtcNow);
        }

        // A Thread object that stays alive until the test lets it go: "the sender's thread has not left
        // yet", without a sender thread that could type.
        private static Thread Linger(ManualResetEvent let)
        {
            Thread t = new Thread(delegate() { let.WaitOne(30000); });
            t.IsBackground = true;
            t.Start();
            return t;
        }

        private static bool PutBoard(string text)
        {
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try { Clipboard.SetText(text); if (MainForm.ClipboardHolds(text)) return true; }
                catch (Exception) { }
                Thread.Sleep(60);
            }
            return false;
        }

        private static void ClearBoard()
        {
            try { Clipboard.Clear(); }
            catch (Exception) { }
        }

        private static object F(object o, string name)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) return fi.GetValue(o);
            }
            throw new Exception("no field " + name + " on " + o.GetType().Name);
        }

        private static void SetF(object o, string name, object value)
        {
            for (Type t = o.GetType(); t != null; t = t.BaseType)
            {
                FieldInfo fi = t.GetField(name, Any);
                if (fi != null) { fi.SetValue(o, value); return; }
            }
            throw new Exception("no field " + name + " on " + o.GetType().Name);
        }

        private static object Call(object o, string name, params object[] args)
        {
            foreach (MethodInfo cand in o.GetType().GetMethods(Any))
                if (cand.Name == name && cand.GetParameters().Length == args.Length)
                {
                    try { return cand.Invoke(o, args); }
                    catch (TargetInvocationException ex)
                    {
                        throw ex.InnerException == null ? (Exception)ex : ex.InnerException;
                    }
                }
            throw new Exception("no method " + name + "/" + args.Length);
        }
    }
}
