using System;
using System.Collections.Generic;
using System.Threading;

namespace PoeChatMacro
{
    /// <summary>Where a line came from. The serve order is Handover, then Direct,
    /// then Engine, FIFO within each (design v5, 5.7).</summary>
    internal enum LineSource { Engine, Direct, Handover }

    /// <summary>Queued -&gt; Typing -&gt; Typed | Failed, or Queued -&gt; Stale | Withdrawn,
    /// or Refused at post (5.7).</summary>
    internal enum TicketState { Queued, Typing, Typed, Failed, Stale, Withdrawn, Refused }

    /// <summary>What the one sender thread is doing. Hold = alive with nothing
    /// desired: it types eligible queued lines only (5.4).</summary>
    internal enum SenderJob { None, Cycle, Lap, Macro, Hold }

    /// <summary>Who ended a job, for the visible stop (5.11).</summary>
    internal enum StopOrigin { Engine, JobEnded, NoSteps, SendFailed, Panic }

    /// <summary>Why the gate refused a line. NotNow leaves a queued line queued and
    /// a step un-typed - the cursor does not move (5.5).</summary>
    internal enum NotNow { None, Held, Suspended, Closing, Panic, Moved, NoGame, Gone }

    /// <summary>What one pass of the sender did (5.4).</summary>
    internal enum SenderPass { Typed, NotNow, Waited, JobEnded, GaveBack, Exited }

    /// <summary>One line and what became of it. The state changes only under the
    /// sender's own locks (lineLock, or the gate for Typing/Typed).</summary>
    internal sealed class LineTicket
    {
        public readonly long Id;
        public readonly LineSource Source;
        public readonly string Text;
        public readonly object Owner;
        public readonly DateTime PostedAt;

        private TicketState state;
        private string why;
        private DateTime changedAt;

        internal LineTicket(long id, LineSource source, string text, object owner,
            DateTime postedAt, TicketState state, string why)
        {
            Id = id; Source = source; Text = text; Owner = owner; PostedAt = postedAt;
            this.state = state; this.why = why; this.changedAt = postedAt;
        }

        public TicketState State { get { return state; } }
        public string Why { get { return why; } }
        public DateTime ChangedAt { get { return changedAt; } }

        /// <summary>Not Queued and not Typing: nothing more will happen to it.</summary>
        public bool Done
        {
            get { TicketState s = state; return s != TicketState.Queued && s != TicketState.Typing; }
        }

        internal void Set(TicketState s, string w, DateTime at) { state = s; why = w; changedAt = at; }
    }

    /// <summary>Where the next step of a run stands.</summary>
    internal struct SenderCursor
    {
        public readonly int Step;
        public readonly int Trade;
        public readonly int Counter;

        public SenderCursor(int step, int trade, int counter) { Step = step; Trade = trade; Counter = counter; }
    }

    /// <summary>The run settings one pass works from. Immutable; the host builds it
    /// from its own RunCfg. "Type when stopped" is NOT here: that box and the
    /// handover's commit are read LIVE off the core's own fields (V7).</summary>
    internal sealed class SenderConfig
    {
        public readonly int StepCount;
        public readonly int[] StepDelayMs;
        public readonly int CycleDelayMs;
        public readonly int JitterMs;
        public readonly int TradeStart;
        public readonly int MaxTrade;
        public readonly int CounterStep;
        public readonly bool Rotate;
        public readonly bool UseClipboard;
        public readonly int OpenDelayMs;
        public readonly int PreSendMs;

        public SenderConfig(int stepCount, int[] stepDelayMs, int cycleDelayMs, int jitterMs,
            int tradeStart, int maxTrade, int counterStep, bool rotate, bool useClipboard,
            int openDelayMs, int preSendMs)
        {
            StepCount = stepCount;
            StepDelayMs = stepDelayMs == null ? new int[0] : stepDelayMs;
            CycleDelayMs = cycleDelayMs; JitterMs = jitterMs;
            TradeStart = tradeStart; MaxTrade = maxTrade; CounterStep = counterStep;
            Rotate = rotate; UseClipboard = useClipboard;
            OpenDelayMs = openDelayMs; PreSendMs = preSendMs;
        }
    }

    /// <summary>Everything the sender needs of the window, the keyboard, the
    /// clipboard and the UI thread. The core itself never grabs the screen, sends
    /// input, touches the clipboard or starts a thread.</summary>
    internal interface ISenderHost
    {
        /// <summary>The run settings. May Invoke the UI; null = the form is gone.
        /// Never called under a lock or the gate.</summary>
        SenderConfig ReadConfig();

        /// <summary>strict = the foreground window IS the game window by identity
        /// (5.10). Loose = today's title-and-focus test, for job lines only.</summary>
        bool InFront(bool strict);

        bool PanicDown();

        /// <summary>The step text at the cursor; publishes the cursor to the form.</summary>
        string StepText(SenderCursor at);

        /// <summary>One macro line, expanded. May take engineLock for a field read
        /// ({party}); never Invoke, never a sleep.</summary>
        string Expand(string raw);

        /// <summary>One whole chat line. May throw.</summary>
        void Type(string text, bool fromJob);

        /// <summary>typedHook plus the status line; outside the gate, never throws.</summary>
        void Typed(string text, LineSource? source, DateTime at);

        /// <summary>The visible stop, posted. No-op without a handle.</summary>
        void ShowStop(string reason, int seq, StopOrigin origin);

        void PostWake();
        void PostIdleAfterHold();
        void AdvancePool();

        /// <summary>Posted; the form mirrors workerRunning (M7).</summary>
        void AliveChanged(bool alive);

        /// <summary>Posted; the form mirrors stopPending/stopReason (I8).</summary>
        void StopPendingChanged();

        /// <summary>The one launch site: an STA background thread. false = refused.</summary>
        bool StartThread(ThreadStart body);

        void Borrow();
        void GiveBack();

        void Journal(string kind, string text);

        /// <summary>A pass's prune aged queued lines out: how many. Said where the owner reads, not only in
        /// the journal - this is the one thing that happens to his queue with nobody asking.</summary>
        void Staled(int count);

        DateTime Now { get; }
        int Jitter(int maxMs);
        void Sleep(int ms);
    }

    /// <summary>An immutable snapshot of the sender for the rail, the strip and the
    /// journal. Built by <see cref="ChatSender.Now"/>, which has no side effects.</summary>
    internal sealed class WriterView
    {
        public SenderJob Job;
        public bool Alive;
        public int DesireSeq;
        public bool WaitingForGame;
        public DateTime WaitingSince;
        public string WaitingWhy;
        public DateTime NextSendNotBefore;        // MinValue = none
        public int Queued, QueuedEngine, QueuedDirect, QueuedHandover;
        public string LastTyped;
        public DateTime LastTypedAt;
        public string LastFailed;
        public DateTime LastFailedAt;
        public bool Held;
        public string HeldWhy;
        public bool Suspended;
        public string SuspendedWhy;
        public bool Stoppable;                    // a job desired, or eligible lines queued
    }

    /// <summary>The gate, held for one whole click block. Ok false = it was refused
    /// and Why says so; Dispose then does nothing.</summary>
    internal sealed class InputLease : IDisposable
    {
        public readonly bool Ok;
        public readonly string Why;

        // What giving it back DOES. The sender passes its own LeaveInput; a suite that
        // has no sender - the handover's, which only has to see that the lease was
        // released, and released last - passes its own recorder. Nothing else may.
        private readonly Action release;
        private bool spent;

        internal InputLease(ChatSender owner, bool ok, string why)
            : this(owner == null ? null : new Action(owner.LeaveInput), ok, why) { }

        internal InputLease(Action release, bool ok, string why) { this.release = release; Ok = ok; Why = why; }

        public void Dispose()
        {
            if (spent) return;
            spent = true;
            if (Ok && release != null) release();
        }
    }

    // =====================================================================
    // The one sender ("своя печать"), design v5 sections 5.1-5.11.
    //
    // One thread types into the game, in every state. It either runs a JOB
    // (Cycle, Lap, Macro) or HOLDS - types eligible queued lines only - and ends
    // when there is nothing left to do; the next post relaunches it. The owner
    // and the engine write a DESIRE, which the thread adopts at a pass boundary;
    // every "may I type" question is asked INSIDE the gate in a fixed order, and
    // the commit point is ONE senderLock section, so a Stop, a Start, a panic, a
    // close or a hold either completed before it (and is seen) or lands after it
    // (and the line it meets is "the line in flight", which finishes).
    //
    // Lock order: gate -> senderLock -> lineLock. Nothing waits for the gate
    // while holding either lock, and no lock is held across Invoke, a sleep, a
    // screen read or the network.
    //
    // Nothing here is wired into the form yet: every effect goes through
    // ISenderHost, and this file starts no thread, reads no screen, sends no
    // input and touches no clipboard of its own.
    // =====================================================================
    internal sealed class ChatSender
    {
        internal const int InboxMaxAgeMs = 90000, NotInFrontRetryMs = 300, SliceMs = 50,
                           ClipboardQuietMs = 2000, ClosingSlackMs = 1000;

        private enum PlanAct { None, Line, Step, Macro, GiveBack, Wait, Exit }

        // What one pass decided, under the locks, to do outside them.
        private sealed class Plan
        {
            public PlanAct What;
            public LineTicket Line;
            public SenderCursor At;
            public string MacroText;
            public int MacroDelayMs;
            public int Seq;
            public bool StopSeen;                 // stopPending as this pass left it
            public bool JobLine;                  // a step or a macro line
            public bool Advance;                  // the pass's own step: move the cursor after it
            public bool ForceJob;                 // DrainAll: today's DrainInbox path
            public bool Unconditional;            // DrainAll: no eligibility re-check
            public bool FromJob;                  // filled in the gate, from the live desire
            public LineSource? Source;
            public DateTime Until;
            public bool Ended;
            public bool PostStop;
            public string Reason;
            public StopOrigin Origin;
            public int StopSeq;
            public bool StopChanged;
            public bool AliveOff;
            public int Staled;                    // queued lines this pass's prune aged out
        }

        private readonly ISenderHost host;
        private readonly object gate = new object();
        private readonly object senderLock = new object();
        private readonly object lineLock = new object();

        // ---- lineLock
        private readonly List<LineTicket> lines = new List<LineTicket>();
        private readonly List<object> closedOwners = new List<object>();
        private long lastId;

        // ---- senderLock
        private bool alive;
        private SenderJob desireKind = SenderJob.None;
        private bool desireHasCursor;
        private SenderCursor desireCursor;
        private IList<KeyValuePair<string, int>> desireMacro;
        private int desireSeq, adoptedSeq;
        private SenderJob job = SenderJob.Hold;
        private SenderCursor cursor;
        private bool stopPending;
        private string stopReason;
        private DateTime nextAt;
        private bool waitingForGame;
        private DateTime waitingSince;
        private string waitingWhy;
        private string lastTyped, lastFailed;
        private DateTime lastTypedAt, lastFailedAt;
        private int holdCount;
        private string holdWhy;
        private bool idleWanted;
        private bool typeWhenStopped;
        private bool handoverCommitted;
        private int senderThreadId;
        private bool exitedNormally;
        private int wakeStamp;                    // bumped by anything a wait should notice
        private volatile bool suspended;
        private string suspendedWhy;
        private volatile bool closing;
        private bool borrowed;
        private DateTime lastPasteAt;
        private NotNow lastNotNow = NotNow.None;
        // The last pass's answer to "does a paste job still want the clipboard", so
        // that Wake and the thread's finally can ask it without reading the UI.
        private bool pasteJobDesired;

        // ---- the thread's own
        private bool engineWindow;
        private IList<KeyValuePair<string, int>> macro;
        private int macroIndex;
        private bool lapWrapped;
        private int waitStamp;

        internal ChatSender(ISenderHost host)
        {
            if (host == null) throw new ArgumentNullException("host");
            this.host = host;
        }

        /// <summary>How long Closing may wait for the gate: the delays plus two
        /// whole lines plus a second of slack (V5).</summary>
        internal static int ClosingWaitMs(SenderConfig c, int longestLineMs)
        {
            if (c == null) return ClosingSlackMs;
            return c.OpenDelayMs + c.PreSendMs + 2 * longestLineMs + ClosingSlackMs;
        }

        // ============================================================ readers

        internal int DesireSeq { get { lock (senderLock) return desireSeq; } }
        internal bool Spamming { get { lock (senderLock) return desireKind == SenderJob.Cycle; } }
        internal bool StopPending { get { lock (senderLock) return stopPending; } }
        internal bool Suspended { get { return suspended; } }

        /// <summary>The form's `running`: a job - Cycle, Lap or Macro - is desired
        /// (5.3, V9). A sender that only HOLDS is not running.</summary>
        internal bool Running { get { lock (senderLock) return desireKind != SenderJob.None; } }

        /// <summary>Why the engine asked for a stop, while one is pending.</summary>
        internal string StopReason { get { lock (senderLock) return stopReason; } }

        /// <summary>Where the run stands. The cursor is the thread's; the form
        /// mirrors it so the status line and {t}/{n} read the step that went out.</summary>
        internal SenderCursor At { get { lock (senderLock) return cursor; } }

        /// <summary>Why the gate last refused a line. A test hook: the design's own
        /// surface returns only <see cref="SenderPass"/>, which cannot say which
        /// check refused (tests 17, 24).</summary>
        internal NotNow LastNotNow { get { lock (senderLock) return lastNotNow; } }

        /// <summary>A snapshot. No prune, no host call, no side effect (test 20).</summary>
        internal WriterView Now()
        {
            WriterView v = new WriterView();
            lock (senderLock)
            {
                v.Alive = alive;
                v.Job = !alive ? SenderJob.None
                      : (desireKind != SenderJob.None ? desireKind : SenderJob.Hold);
                v.DesireSeq = desireSeq;
                v.WaitingForGame = waitingForGame; v.WaitingSince = waitingSince; v.WaitingWhy = waitingWhy;
                v.NextSendNotBefore = desireKind == SenderJob.None ? DateTime.MinValue : nextAt;
                v.LastTyped = lastTyped; v.LastTypedAt = lastTypedAt;
                v.LastFailed = lastFailed; v.LastFailedAt = lastFailedAt;
                v.Held = holdCount > 0; v.HeldWhy = holdCount > 0 ? holdWhy : null;
                v.Suspended = suspended; v.SuspendedWhy = suspendedWhy;
                lock (lineLock) CountLocked(v);
                v.Stoppable = desireKind != SenderJob.None || v.Queued > 0;
            }
            return v;
        }

        // ============================================================ the lines

        internal LineTicket Post(string text, LineSource source, object owner)
        {
            return Post(text, source, owner, host.Now);
        }

        internal LineTicket Post(string text, LineSource source, object owner, DateTime postedAt)
        {
            if (text == null || text.Length == 0)
                return Stillborn(source, text == null ? "" : text, owner, postedAt, "empty");

            LineTicket t;
            lock (lineLock)
            {
                if (owner != null && Closed(owner))
                    return Stillborn(source, text, owner, postedAt, "withdrawn");
                if (source == LineSource.Direct && suspended)
                    return Stillborn(source, text, owner, postedAt, "suspended");
                t = new LineTicket(NextId(), source, text, owner, postedAt, TicketState.Queued, null);
                lines.Add(t);
            }

            // lineLock released: the two locks are never held together on this path (C#0).
            bool wake;
            lock (senderLock)
            {
                if (source != LineSource.Engine) wakeStamp++;
                wake = !alive;
            }
            if (wake) host.PostWake();
            return t;
        }

        /// <summary>Every queued line of that owner goes, and its later posts are
        /// refused. Returns how many were taken.</summary>
        internal int Withdraw(object owner, string why)
        {
            DateTime now = host.Now;
            int n = 0;
            lock (lineLock)
            {
                for (int i = lines.Count - 1; i >= 0; i--)
                {
                    if (!ReferenceEquals(lines[i].Owner, owner)) continue;
                    if (lines[i].State != TicketState.Queued) continue;
                    lines[i].Set(TicketState.Withdrawn, why, now);
                    lines.RemoveAt(i);
                    n++;
                }
                if (owner != null && !Closed(owner)) closedOwners.Add(owner);
            }
            return n;
        }

        internal bool Withdraw(LineTicket t, string why)
        {
            if (t == null) return false;
            lock (lineLock)
            {
                if (t.State != TicketState.Queued) return false;
                t.Set(TicketState.Withdrawn, why, host.Now);
                lines.Remove(t);
                return true;
            }
        }

        /// <summary>All sources, any eligibility (today's InboxCount). prune = age
        /// the Engine and Direct lines out first.</summary>
        internal int InboxCount(bool prune)
        {
            DateTime now = host.Now;
            lock (lineLock)
            {
                if (prune) PruneLocked(now);
                int n = 0;
                foreach (LineTicket t in lines) if (t.State == TicketState.Queued) n++;
                return n;
            }
        }

        private LineTicket Stillborn(LineSource source, string text, object owner, DateTime at, string why)
        {
            return new LineTicket(NextId(), source, text, owner, at, TicketState.Refused, why);
        }

        private long NextId() { return Interlocked.Increment(ref lastId); }

        private bool Closed(object owner)        // under lineLock
        {
            foreach (object o in closedOwners) if (ReferenceEquals(o, owner)) return true;
            return false;
        }

        /// <summary>Returns how many queued lines aged out, so the pass can tell the owner outside the
        /// locks. He used to be told by the form's InboxCount, which the pass called through ServeInbox;
        /// the prune moved in here and nothing said anything, so an /invite could quietly vanish from the
        /// queue after a long alt-tab with no word of it anywhere.</summary>
        private int PruneLocked(DateTime now)    // under lineLock
        {
            int n = 0;
            for (int i = lines.Count - 1; i >= 0; i--)
            {
                LineTicket t = lines[i];
                if (t.State != TicketState.Queued || !Ages(t, now)) continue;
                t.Set(TicketState.Stale, "too old", now);
                lines.RemoveAt(i);
                n++;
            }
            return n;
        }

        private static bool Ages(LineTicket t, DateTime now)
        {
            return t.Source != LineSource.Handover
                && (now - t.PostedAt).TotalMilliseconds >= InboxMaxAgeMs;
        }

        // Whether a queued line may be served at all under the CURRENT desire and
        // the live fields. Age is not part of it: the prune belongs to the pass, so
        // the view can count without a side effect (5.4 step 6, test 20).
        private bool ServableLocked(LineTicket t)       // under senderLock + lineLock
        {
            if (t.State != TicketState.Queued) return false;
            if (t.Owner != null && Closed(t.Owner)) return false;
            if (suspended) return false;
            if (t.Source == LineSource.Engine)
            {
                bool jobDesired = desireKind == SenderJob.Cycle || desireKind == SenderJob.Lap;
                if (!jobDesired && !(typeWhenStopped && !handoverCommitted)) return false;
            }
            // The overlay's or the phone's own /invite must not take the runner's
            // seat while a handover is committed: it waits, and ages as usual (M4).
            if (handoverCommitted && t.Source == LineSource.Direct
                && t.Text != null && t.Text.StartsWith("/invite", StringComparison.OrdinalIgnoreCase))
                return false;
            return true;
        }

        private bool EligibleQueuedLocked(DateTime now)  // under senderLock
        {
            lock (lineLock)
                foreach (LineTicket t in lines)
                    if (ServableLocked(t) && !Ages(t, now)) return true;
            return false;
        }

        private void CountLocked(WriterView v)           // under senderLock + lineLock
        {
            foreach (LineTicket t in lines)
            {
                if (!ServableLocked(t)) continue;
                v.Queued++;
                if (t.Source == LineSource.Engine) v.QueuedEngine++;
                else if (t.Source == LineSource.Direct) v.QueuedDirect++;
                else v.QueuedHandover++;
            }
        }

        // The next line to serve: Handover, then Direct, then Engine, FIFO within
        // each source. Only the sources asked for.
        private LineTicket PickLocked(bool handover, bool direct, bool engine, DateTime now)
        {
            lock (lineLock)
            {
                if (handover)
                { LineTicket t = FirstLocked(LineSource.Handover, now); if (t != null) return t; }
                if (direct)
                { LineTicket t = FirstLocked(LineSource.Direct, now); if (t != null) return t; }
                if (engine)
                { LineTicket t = FirstLocked(LineSource.Engine, now); if (t != null) return t; }
            }
            return null;
        }

        private LineTicket FirstLocked(LineSource source, DateTime now)
        {
            foreach (LineTicket t in lines)
                if (t.Source == source && ServableLocked(t) && !Ages(t, now)) return t;
            return null;
        }

        private LineTicket FirstQueuedLocked()           // under lineLock, any source, any eligibility
        {
            foreach (LineTicket t in lines) if (t.State == TicketState.Queued) return t;
            return null;
        }

        // ============================================================ entry points

        /// <summary>Start / F8-start: an OWNER start. null = the engine refill's
        /// Resume. Refused while a Macro is desired ("Busy", V9).</summary>
        internal bool StartCycle(SenderCursor? from)
        {
            return from.HasValue ? CycleStart(from.Value, false) : ResumeCore();
        }

        /// <summary>auto: true = "start the next round" (W1). Identical to the owner
        /// start - INCLUDING its "Busy" refusal while a Macro is desired (V9, D1) -
        /// except that it is REFUSED while suspended and never writes suspended.
        /// One senderLock section, so a panic cannot be raced across a UI check.</summary>
        internal bool StartCycle(SenderCursor from, bool auto) { return CycleStart(from, auto); }

        /// <summary>The engine refill's ResumeMacro, and only that. Keeps the cursor
        /// and the round. Refused while suspended or a Macro is desired.</summary>
        internal bool Resume() { return ResumeCore(); }

        internal bool StartLap(SenderCursor from)
        {
            bool ok = false, launched = false, stopWas = false;
            lock (senderLock)
            {
                if (desireKind == SenderJob.None)
                {
                    stopWas = stopPending;
                    desireKind = SenderJob.Lap; desireHasCursor = true; desireCursor = from;
                    desireMacro = null; desireSeq++;
                    stopPending = false; stopReason = null;
                    suspended = false; suspendedWhy = null;
                    wakeStamp++;
                    ok = true;
                    if (!alive) { launched = LaunchLocked(); ok = launched; }
                }
            }
            Announce(launched, stopWas);
            return ok;
        }

        /// <summary>"" = accepted, else why. Refused while a Cycle, Lap or Macro is
        /// desired; accepted while the sender holds or none is alive.</summary>
        internal string StartMacro(IList<KeyValuePair<string, int>> lines)
        {
            if (lines == null || lines.Count == 0) return "No macro lines.";
            string why = "";
            bool launched = false, stopWas = false;
            lock (senderLock)
            {
                if (desireKind != SenderJob.None) why = "Busy - stop the current run first.";
                else
                {
                    stopWas = stopPending;
                    desireKind = SenderJob.Macro; desireMacro = lines; desireHasCursor = false;
                    desireSeq++;
                    stopPending = false; stopReason = null;
                    suspended = false; suspendedWhy = null;
                    wakeStamp++;
                    if (!alive && !LaunchLocked()) why = "The sender could not be started.";
                    else launched = true;
                }
            }
            Announce(launched, stopWas);
            return why;
        }

        /// <summary>Stop, F9, F8-stop, a profile load - every owner stop. Nothing
        /// else: the thread itself decides whether it holds or ends.</summary>
        internal void StopJob()
        {
            bool stopWas;
            lock (senderLock)
            {
                stopWas = stopPending;
                desireKind = SenderJob.None; desireHasCursor = false; desireMacro = null;
                desireSeq++;
                stopPending = false; stopReason = null;
                wakeStamp++;
            }
            if (stopWas) host.StopPendingChanged();
        }

        /// <summary>The engine's StopCycle, from any thread. While a job is desired
        /// it waits behind that job's own lines; with nothing desired it is the
        /// visible stop at once. Atomic: the old check-then-act from two threads is
        /// gone (C#12).</summary>
        internal void EngineStop(string reason)
        {
            bool post = false, pending = false;
            int seq = 0;
            lock (senderLock)
            {
                if (desireKind != SenderJob.None)
                { stopPending = true; stopReason = reason; pending = true; wakeStamp++; }
                else { post = true; seq = desireSeq; }
            }
            if (pending) host.StopPendingChanged();
            if (post) host.ShowStop(reason, seq, StopOrigin.Engine);
        }

        /// <summary>Launch when there is something to do and nothing is alive. A wake
        /// that lands on a live sender only pulses its wait, and never changes a
        /// desire (5.6).</summary>
        internal void Wake()
        {
            bool launched = false;
            lock (senderLock)
            {
                wakeStamp++;
                if (!alive && (desireKind != SenderJob.None
                               || EligibleQueuedLocked(host.Now) || GiveBackPendingLocked()))
                    launched = LaunchLocked();
            }
            if (launched) host.AliveChanged(true);
        }

        /// <summary>The live box, read by the gate and the exit predicate - never a
        /// SenderConfig snapshot (V7).</summary>
        internal void SetTypeWhenStopped(bool on)
        {
            lock (senderLock) { typeWhenStopped = on; wakeStamp++; }
            Wake();
        }

        /// <summary>True at the handover's Commit, false at its Ended, cancel or
        /// panic. Clearing it serves the lines that waited (V6).</summary>
        internal void SetHandoverCommitted(bool on)
        {
            lock (senderLock) { handoverCommitted = on; wakeStamp++; }
            Wake();
        }

        /// <summary>The panic key, seen by whoever saw it: ONE senderLock section
        /// with lineLock inside (V12). Cleared only by an OWNER start.</summary>
        internal void Panic(string where) { PanicCore(where); }

        /// <summary>The owner's silence (Q8): suspended without withdrawing.</summary>
        internal void Silence(string why)
        {
            lock (senderLock) { suspended = true; suspendedWhy = why; wakeStamp++; }
        }

        /// <summary>Asked by the form BEFORE it opens the next round (5.3: "the refusal is checked
        /// FIRST"): "" = the automatic start would be taken, else why it would not be ("panic" or the
        /// panic's own word, "busy" for a Macro of his own). The AUTHORITY is still CycleStart's one
        /// senderLock section; this question only keeps a whole round from being opened in front of a
        /// refusal that was already standing. It writes nothing - it can neither clear `suspended` nor
        /// take a desire - so a panic latched on another thread cannot be wiped or raced by asking.
        /// The form's `running` cannot answer it: that mirrors "any job is desired", and his own macro
        /// IS a job, so the refusal of the macro half was invisible to it.</summary>
        internal string WhyNextRoundWouldBeRefused()
        {
            lock (senderLock)
            {
                if (suspended) return string.IsNullOrEmpty(suspendedWhy) ? "panic" : suspendedWhy;
                if (desireKind == SenderJob.Macro) return "busy";
                return "";
            }
        }

        /// <summary>The FORM's give-back, taken under the gate (5.9, V5). The clipboard is the form's,
        /// not the core's (ISenderHost.ReadConfig says why `UseClipboard` is false), so `borrowed` is
        /// never set and the gated give-backs below it never run - but the GATE is still the one thing
        /// that knows whether a line of ours is between its Ctrl+V and its Enter, and that line must
        /// finish before the owner's text goes back. true = given back; false = a line was still typing
        /// and nothing was touched. Never called from the sender's own thread.</summary>
        internal bool GiveBackNow(int waitMs)
        {
            if (!Monitor.TryEnter(gate, waitMs < 0 ? 0 : waitMs)) return false;
            try
            {
                lock (senderLock) borrowed = false;
                host.GiveBack();
            }
            finally { Monitor.Exit(gate); }
            ReleaseNotice();
            return true;
        }

        /// <summary>The form is closing. true = the gate was got; the clipboard is
        /// then given back under it, and never without it (V5).</summary>
        internal bool Closing(int waitMs)
        {
            lock (senderLock) { closing = true; wakeStamp++; }
            Wake();
            if (!Monitor.TryEnter(gate, waitMs < 0 ? 0 : waitMs))
            {
                host.Journal("app", "clipboard left: a line was still typing");
                return false;
            }
            try
            {
                bool owed;
                lock (senderLock) { owed = borrowed; borrowed = false; }
                if (owed) host.GiveBack();
            }
            finally { Monitor.Exit(gate); }
            ReleaseNotice();
            return true;
        }

        /// <summary>Never blocks (C#10): it returns at once, true when no line is in
        /// flight. On false the caller waits for IdleAfterHold, which every release
        /// of the gate posts.</summary>
        internal bool HoldTyping(string why)
        {
            lock (senderLock) { holdCount++; holdWhy = why; idleWanted = true; }
            if (Monitor.TryEnter(gate, 0))
            {
                lock (senderLock) idleWanted = false;
                Monitor.Exit(gate);
                return true;
            }
            return false;
        }

        internal void ReleaseTyping()
        {
            bool under = false;
            lock (senderLock)
            {
                if (holdCount > 0) holdCount--; else under = true;
                if (holdCount == 0) holdWhy = null;
                wakeStamp++;
            }
            if (under) host.Journal("app", "ReleaseTyping with no hold outstanding");
            Wake();
        }

        /// <summary>The gate for one whole click block. Never on the UI thread. The
        /// holder must itself check the panic key, InFront and the hold before every
        /// click and every Escape.</summary>
        internal InputLease EnterInput(int timeoutMs)
        {
            if (!Monitor.TryEnter(gate, timeoutMs < 0 ? 0 : timeoutMs))
                return new InputLease(this, false, "busy");

            NotNow why = EarlyOut();
            if (why == NotNow.None && host.PanicDown())
            { PanicCore("controller, at the gate"); why = NotNow.Panic; }
            if (why == NotNow.None) why = EarlyOut();        // the step-7 re-check

            if (why != NotNow.None)
            {
                Monitor.Exit(gate);
                ReleaseNotice();
                return new InputLease(this, false, why.ToString().ToLowerInvariant());
            }
            return new InputLease(this, true, "");
        }

        internal void LeaveInput()
        {
            Monitor.Exit(gate);
            ReleaseNotice();
        }

        // ============================================================ the primitives

        /// <summary>Today's DrainInbox: every queued line, FIFO, whatever is
        /// eligible, through the cycle's own path, honouring gameFocused. Returns
        /// how many were typed.</summary>
        internal int DrainAll(Func<bool> gameFocused)
        {
            SenderConfig cfg = host.ReadConfig();
            if (cfg == null) return 0;
            int n = 0;
            while (true)
            {
                if (gameFocused != null && !gameFocused()) return n;
                LineTicket t;
                lock (lineLock) t = FirstQueuedLocked();
                if (t == null) return n;

                Plan p = new Plan();
                p.What = PlanAct.Line; p.Line = t; p.Source = t.Source;
                p.ForceJob = true; p.Unconditional = true;
                lock (senderLock) p.Seq = desireSeq;
                if (RunGate(p, cfg) != NotNow.None) return n;
                n++;
            }
        }

        /// <summary>Today's OneStep: one step now, with no desire and without moving
        /// the run's cursor.</summary>
        internal bool StepNow(SenderCursor at)
        {
            SenderConfig cfg = host.ReadConfig();
            if (cfg == null) return false;
            Plan p = new Plan();
            p.What = PlanAct.Step; p.At = at; p.JobLine = true; p.Advance = false;
            lock (senderLock) p.Seq = desireSeq;
            return RunGate(p, cfg) == NotNow.None;
        }

        /// <summary>Tests only: "a sender is alive" without a thread.</summary>
        internal void FakeAlive(SenderJob kind)
        {
            lock (senderLock)
            {
                alive = true; exitedNormally = false;
                senderThreadId = Thread.CurrentThread.ManagedThreadId;
                job = kind == SenderJob.None ? SenderJob.Hold : kind;
            }
        }

        // ============================================================ the thread

        /// <summary>The thread body (5.4). Its finally acts only on the abnormal
        /// path, and only for the registered thread (V10).</summary>
        internal void Run()
        {
            lock (senderLock)
            {
                senderThreadId = Thread.CurrentThread.ManagedThreadId;
                exitedNormally = false;
            }
            try
            {
                while (RunOnePass() != SenderPass.Exited) { }
            }
            catch (Exception ex)
            {
                try { host.Journal("error", "the sender thread fell over: " + ex.Message); }
                catch { }
            }
            finally { AfterRun(); }
        }

        // The finally. Nothing on the normal path; otherwise, and only for the
        // registered thread, clear alive and ask for a wake if work is waiting.
        private void AfterRun()
        {
            bool off = false, wake = false;
            lock (senderLock)
            {
                if (exitedNormally) return;
                if (senderThreadId != Thread.CurrentThread.ManagedThreadId) return;
                alive = false; senderThreadId = 0; off = true;
                wake = desireKind != SenderJob.None
                    || EligibleQueuedLocked(host.Now) || GiveBackPendingLocked();
            }
            if (off) host.AliveChanged(false);
            if (wake) host.PostWake();
        }

        /// <summary>One pass on the caller's thread (tests, and Run's own loop).</summary>
        internal SenderPass RunOnePass()
        {
            SenderConfig cfg = host.ReadConfig();
            if (cfg == null)
            {
                bool off = false;
                lock (senderLock)
                {
                    exitedNormally = true; senderThreadId = 0;
                    if (alive) { alive = false; off = true; }
                }
                if (off) host.AliveChanged(false);
                return SenderPass.Exited;
            }
            Plan p = Decide(cfg, host.Now);
            return Act(p, cfg);
        }

        // ---- decide: under senderLock (+ lineLock inside), in 5.4's exact order
        private Plan Decide(SenderConfig cfg, DateTime now)
        {
            Plan p = new Plan();
            lock (senderLock)
            {
                Plan r = Route(p, cfg, now);
                // The pending stop AS THIS PASS LEAVES IT. A wait ends early on the
                // flag CHANGING under it, never on its mere level: one EngineStop
                // wakes the loop exactly once, and the pass that follows - which in
                // a Macro or a Hold cannot consume the flag - waits again instead of
                // spinning with no sleep at all (5.5).
                r.StopSeen = stopPending;
                return r;
            }
        }

        private Plan Route(Plan p, SenderConfig cfg, DateTime now)      // under senderLock
        {
            // 1. adopt, at the TOP of a pass
            if (adoptedSeq != desireSeq)
            {
                job = desireKind == SenderJob.None ? SenderJob.Hold : desireKind;
                if ((desireKind == SenderJob.Cycle || desireKind == SenderJob.Lap) && desireHasCursor)
                    cursor = desireCursor;
                if (desireKind == SenderJob.Macro) { macro = desireMacro; macroIndex = 0; }
                if (desireKind == SenderJob.Lap) lapWrapped = false;
                engineWindow = false;
                nextAt = now;
                adoptedSeq = desireSeq;
            }

            // 2. prune the whole list, not only its head. What it took is carried out on the plan and said
            //    in Act, outside both locks: nothing calls the host from in here.
            lock (lineLock) p.Staled = PruneLocked(now);

            // 3. suspended or closing: give the clipboard back at once, then leave
            if (suspended || closing)
            {
                if (borrowed) { p.What = PlanAct.GiveBack; return p; }
                return Settle(p, cfg, now);
            }

            // 4. by job
            if (job == SenderJob.Cycle || job == SenderJob.Lap) return Spam(p, cfg, now);
            if (job == SenderJob.Macro) return MacroPass(p, cfg, now);
            return Holding(p, cfg, now);
        }

        private Plan Spam(Plan p, SenderConfig cfg, DateTime now)      // under senderLock
        {
            if (cfg.StepCount <= 0)
            {
                EndJobLocked(p, StopOrigin.NoSteps, "No steps defined.");
                return Settle(p, cfg, now);
            }
            if (stopPending)
            {
                LineTicket e = PickLocked(false, false, true, now);
                if (e != null) return Serve(p, e);
                EndJobLocked(p, StopOrigin.Engine, stopReason);
                return Settle(p, cfg, now);
            }
            LineTicket own = PickLocked(true, true, false, now);
            if (own != null) return Serve(p, own);
            if (engineWindow)
            {
                LineTicket e = PickLocked(false, false, true, now);
                if (e != null) return Serve(p, e);
            }
            engineWindow = false;
            if (job == SenderJob.Lap && lapWrapped)
            {
                EndJobLocked(p, StopOrigin.JobEnded, null);
                return Settle(p, cfg, now);
            }
            if (now >= nextAt)
            {
                p.What = PlanAct.Step; p.At = cursor; p.Seq = desireSeq;
                p.JobLine = true; p.Advance = true;
                return p;
            }
            p.What = PlanAct.Wait; p.Until = nextAt; p.Seq = desireSeq;
            return p;
        }

        private Plan MacroPass(Plan p, SenderConfig cfg, DateTime now)  // under senderLock
        {
            LineTicket own = PickLocked(true, true, false, now);
            if (own != null) return Serve(p, own);
            if (macro == null || macroIndex >= macro.Count)
            {
                EndJobLocked(p, StopOrigin.JobEnded, null);
                return Settle(p, cfg, now);
            }
            if (now >= nextAt)
            {
                p.What = PlanAct.Macro;
                p.MacroText = macro[macroIndex].Key;
                p.MacroDelayMs = macro[macroIndex].Value;
                p.Seq = desireSeq; p.JobLine = true; p.Advance = true;
                return p;
            }
            p.What = PlanAct.Wait; p.Until = nextAt; p.Seq = desireSeq;
            return p;
        }

        private Plan Holding(Plan p, SenderConfig cfg, DateTime now)    // under senderLock
        {
            if (GiveBackDueLocked(cfg, now)) { p.What = PlanAct.GiveBack; return p; }
            LineTicket t = PickLocked(true, true, true, now);
            if (t != null) return Serve(p, t);
            return Settle(p, cfg, now);
        }

        private Plan Serve(Plan p, LineTicket t)                        // under senderLock
        {
            p.What = PlanAct.Line; p.Line = t; p.Source = t.Source; p.Seq = desireSeq;
            return p;
        }

        // 6. the exit predicate, in the same critical section that writes alive
        private Plan Settle(Plan p, SenderConfig cfg, DateTime now)     // under senderLock
        {
            bool owed = borrowed && !PasteJobDesiredLocked(cfg);
            bool stay = (!closing && !suspended
                         && (desireKind != SenderJob.None || EligibleQueuedLocked(now)))
                        || owed;
            if (!stay)
            {
                if (alive) { alive = false; p.AliveOff = true; }
                exitedNormally = true; senderThreadId = 0;
                p.What = PlanAct.Exit;
                return p;
            }
            p.What = PlanAct.Wait;
            p.Seq = desireSeq;
            p.Until = owed && lastPasteAt > DateTime.MinValue
                ? lastPasteAt.AddMilliseconds(ClipboardQuietMs)
                : now.AddMilliseconds(NotInFrontRetryMs);
            return p;
        }

        private bool PasteJobDesiredLocked(SenderConfig cfg)
        {
            return cfg != null && cfg.UseClipboard && desireKind != SenderJob.None;
        }

        // A give-back is OWED while the clipboard is ours and no paste job wants it:
        // the exit predicate keeps the thread alive until it has happened (5.9). Wake
        // and the finally have no config to read, so they use the last pass's answer.
        private bool GiveBackPendingLocked() { return borrowed && !pasteJobDesired; }

        private bool GiveBackDueLocked(SenderConfig cfg, DateTime now)
        {
            return borrowed && !PasteJobDesiredLocked(cfg)
                && (now - lastPasteAt).TotalMilliseconds >= ClipboardQuietMs;
        }

        private void EndJobLocked(Plan p, StopOrigin origin, string reason)
        {
            if (desireSeq != adoptedSeq) return;             // a newer desire stands untouched
            bool was = stopPending;
            desireKind = SenderJob.None; desireHasCursor = false; desireMacro = null; macro = null;
            desireSeq++; adoptedSeq = desireSeq;
            job = SenderJob.Hold;
            stopPending = false; stopReason = null;
            engineWindow = false;
            p.Ended = true; p.PostStop = true;
            p.Reason = reason; p.Origin = origin; p.StopSeq = desireSeq;
            p.StopChanged = was;
        }

        // ---- act: outside the locks
        private SenderPass Act(Plan p, SenderConfig cfg)
        {
            lock (senderLock) pasteJobDesired = PasteJobDesiredLocked(cfg);
            // An /invite is only worth sending while the buyer is still waiting, so one that waited out
            // InboxMaxAgeMs is dropped - and the owner is told, because the alternative is a line he watched
            // queue up disappearing with nothing anywhere to say why.
            if (p.Staled > 0) host.Staled(p.Staled);
            if (p.PostStop) host.ShowStop(p.Reason, p.StopSeq, p.Origin);
            if (p.StopChanged) host.StopPendingChanged();
            if (p.AliveOff) host.AliveChanged(false);

            switch (p.What)
            {
                case PlanAct.Exit:
                    return SenderPass.Exited;
                case PlanAct.GiveBack:
                    GiveBackUnderGate();
                    return SenderPass.GaveBack;
                case PlanAct.Wait:
                    WaitUntil(p.Until, p.Seq, p.StopSeen);
                    return p.Ended ? SenderPass.JobEnded : SenderPass.Waited;
                default:
                    NotNow why = RunGate(p, cfg);
                    if (why == NotNow.NoGame || why == NotNow.Held)
                        WaitUntil(host.Now.AddMilliseconds(NotInFrontRetryMs), p.Seq, p.StopSeen);
                    if (why == NotNow.None) return SenderPass.Typed;
                    return p.Ended ? SenderPass.JobEnded : SenderPass.NotNow;
            }
        }

        private void GiveBackUnderGate()
        {
            Monitor.Enter(gate);
            try
            {
                bool owed;
                lock (senderLock) { owed = borrowed; borrowed = false; }
                if (owed) host.GiveBack();
            }
            finally { Monitor.Exit(gate); }
            ReleaseNotice();
        }

        // WAIT in slices, ending early on anything the pass should re-decide for: a
        // desire change, suspended, closing, the panic key, a new Handover/Direct
        // post, a pending stop, a ReleaseTyping.
        //
        // stop0 is the flag as the pass left it (Plan.StopSeen), so the pending stop
        // is an EDGE here and not a level: a stop that ARRIVES under the wait ends it
        // at once, and one that was already standing - which a Macro or a Hold pass
        // cannot consume - lets the wait run, instead of returning with no sleep and
        // turning the pass loop into a spin (verifier's finding 1).
        private void WaitUntil(DateTime until, int seq0, bool stop0)
        {
            lock (senderLock) waitStamp = wakeStamp;
            while (true)
            {
                DateTime now = host.Now;
                if (now >= until) return;
                if (host.PanicDown()) { PanicCore("sender, in a wait"); return; }
                lock (senderLock)
                {
                    if (desireSeq != seq0 || suspended || closing) return;
                    if (stopPending && !stop0) return;
                    if (wakeStamp != waitStamp) return;
                }
                double left = (until - now).TotalMilliseconds;
                int slice = left < SliceMs ? (left < 1 ? 1 : (int)left) : SliceMs;
                host.Sleep(slice);
            }
        }

        // ============================================================ the gate

        private NotNow EarlyOut()                 // steps 2-4, and the step-7 re-check
        {
            lock (senderLock)
            {
                if (holdCount > 0) return NotNow.Held;
                if (suspended) return NotNow.Suspended;
                if (closing) return NotNow.Closing;
            }
            return NotNow.None;
        }

        // One line, in 5.5's exact order. The commit point (step 7) is ONE senderLock
        // section with lineLock inside: it is the authority, and steps 2-5 are only
        // cheap early-outs.
        private NotNow RunGate(Plan p, SenderConfig cfg)
        {
            Monitor.Enter(gate);
            NotNow why = NotNow.None;
            string text = null;
            DateTime at = host.Now;
            bool typed = false, threw = false;
            string message = null;
            bool wrapped = false, rotate = false;

            try
            {
                why = EarlyOut();                                        // 2, 3, 4
                if (why == NotNow.None && host.PanicDown())              // 5
                { PanicCore("sender, at the gate"); why = NotNow.Panic; }

                int seq0 = 0;
                if (why == NotNow.None)                                  // 6: focus, no lock held
                {
                    bool jobDesired;
                    lock (senderLock) { seq0 = desireSeq; jobDesired = desireKind != SenderJob.None; }
                    p.FromJob = p.ForceJob || p.JobLine
                                || (p.Source == LineSource.Engine && jobDesired);
                    if (!host.InFront(!p.FromJob))
                    {
                        lock (senderLock)
                        {
                            waitingForGame = true; waitingSince = host.Now;
                            waitingWhy = p.FromJob ? "the game is not in front"
                                                   : "the game window is not the one in front";
                        }
                        why = NotNow.NoGame;
                    }
                    else lock (senderLock) { waitingForGame = false; waitingWhy = null; }
                }

                if (why == NotNow.None) why = Commit(p, seq0);           // 7

                if (why == NotNow.None)
                {
                    // 8: the text, outside the sender's locks, with the gate held
                    if (p.What == PlanAct.Step) text = host.StepText(p.At);
                    else if (p.What == PlanAct.Macro) text = host.Expand(p.MacroText);
                    else text = p.Line.Text;

                    if (p.FromJob && cfg.UseClipboard)
                    {
                        bool need;
                        lock (senderLock) need = !borrowed;
                        if (need) { host.Borrow(); lock (senderLock) borrowed = true; }
                    }

                    // 9: one whole line
                    try { host.Type(text, p.FromJob); typed = true; }
                    catch (Exception ex) { threw = true; message = ex.Message; }

                    // 10
                    at = host.Now;
                    if (p.Line != null)
                        lock (lineLock)
                            p.Line.Set(threw ? TicketState.Failed : TicketState.Typed, message, at);
                    After(p, cfg, at, threw, text, out wrapped, out rotate);
                }
            }
            finally { Monitor.Exit(gate); }                              // 11

            ReleaseNotice();
            lock (senderLock) lastNotNow = why;

            if (rotate) { try { host.AdvancePool(); } catch { } }
            if (typed)                                                   // 12, outside the gate
            { try { host.Typed(text, p.Source, at); } catch { } }
            if (threw) FailJob(message);
            return why;
        }

        // 7: the commit point. Whatever changed after the focus read is seen here, and
        // a superseded step is never begun.
        private NotNow Commit(Plan p, int seq0)
        {
            lock (senderLock)
            {
                if (holdCount > 0) return NotNow.Held;
                if (suspended) return NotNow.Suspended;
                if (closing) return NotNow.Closing;
                if (desireSeq != seq0) return NotNow.Moved;
                if (p.JobLine && p.Advance && p.Seq != desireSeq) return NotNow.Moved;

                if (p.Line != null)
                {
                    lock (lineLock)
                    {
                        if (p.Line.State != TicketState.Queued || !lines.Contains(p.Line))
                            return NotNow.Gone;
                        if (!p.Unconditional && !ServableLocked(p.Line)) return NotNow.Moved;
                        lines.Remove(p.Line);
                        p.Line.Set(TicketState.Typing, null, host.Now);
                    }
                }
                // "the line in flight" from here on: whatever lands after this section
                // waits for it. The ticket's Typing state is what says so (test 8).
                return NotNow.None;
            }
        }

        // After the line: the ticket is already set; here the cursor, the clock, the
        // engine window and what the rail reads.
        private void After(Plan p, SenderConfig cfg, DateTime at, bool threw, string text,
            out bool wrapped, out bool rotate)
        {
            wrapped = false; rotate = false;
            int jit = threw ? 0 : host.Jitter(cfg.JitterMs);
            lock (senderLock)
            {
                if (threw) { lastFailed = text; lastFailedAt = at; }
                else
                {
                    lastTyped = text; lastTypedAt = at;
                    if (p.FromJob && cfg.UseClipboard) lastPasteAt = at;
                }
                if (threw || !p.Advance) return;

                if (p.What == PlanAct.Step)
                {
                    int step = cursor.Step + 1;
                    int trade = cursor.Trade, counter = cursor.Counter;
                    wrapped = step >= cfg.StepCount;
                    if (wrapped)
                    {
                        step = 0;
                        trade = trade + 1;
                        if (trade > cfg.MaxTrade) trade = cfg.TradeStart;
                        counter = counter + cfg.CounterStep;
                        if (job == SenderJob.Lap) lapWrapped = true;
                        rotate = cfg.Rotate;
                    }
                    cursor = new SenderCursor(step, trade, counter);
                    // today's quirk: the wait after a step is the NEW step's number
                    nextAt = at.AddMilliseconds((wrapped ? cfg.CycleDelayMs : DelayAt(cfg, step)) + jit);
                    engineWindow = true;
                }
                else if (p.What == PlanAct.Macro)
                {
                    nextAt = at.AddMilliseconds(p.MacroDelayMs + jit);
                    macroIndex++;
                }
            }
        }

        private static int DelayAt(SenderConfig cfg, int step)
        {
            if (cfg.StepDelayMs == null || cfg.StepDelayMs.Length == 0) return cfg.CycleDelayMs;
            return step >= 0 && step < cfg.StepDelayMs.Length
                ? cfg.StepDelayMs[step] : cfg.StepDelayMs[cfg.StepDelayMs.Length - 1];
        }

        // Today's catch-all: a send that threw ends the job, without killing the thread.
        private void FailJob(string message)
        {
            Plan q = new Plan();
            lock (senderLock)
            {
                if (desireKind == SenderJob.None) return;
                EndJobLocked(q, StopOrigin.SendFailed, "Send failed: " + message);
            }
            if (q.PostStop) host.ShowStop(q.Reason, q.StopSeq, q.Origin);
            if (q.StopChanged) host.StopPendingChanged();
        }

        // Every release of the gate runs this: a typed line, every NotNow, a
        // give-back and InputLease.Dispose. Read AFTER the exit, so a HoldTyping
        // whose TryEnter failed just before has already set idleWanted (V4).
        private void ReleaseNotice()
        {
            bool idle;
            lock (senderLock)
            {
                idle = holdCount > 0 && idleWanted;
                if (idle) idleWanted = false;
            }
            if (idle) { try { host.PostIdleAfterHold(); } catch { } }
        }

        // ============================================================ the rest

        private bool CycleStart(SenderCursor from, bool auto)
        {
            bool ok = false, launched = false, stopWas = false;
            lock (senderLock)
            {
                // the next round can neither undo a panic nor replace a macro (W1, D1)
                if (auto && suspended) return false;
                if (desireKind == SenderJob.Macro) return false;

                stopWas = stopPending;
                desireKind = SenderJob.Cycle; desireHasCursor = true; desireCursor = from;
                desireMacro = null; desireSeq++;
                stopPending = false; stopReason = null;
                if (!auto) { suspended = false; suspendedWhy = null; }
                wakeStamp++;
                ok = true;
                if (!alive) { launched = LaunchLocked(); ok = launched; }
            }
            Announce(launched, stopWas);
            return ok;
        }

        private bool ResumeCore()
        {
            bool ok = false, launched = false, stopWas = false;
            lock (senderLock)
            {
                if (suspended) return false;                 // never undone by a refill (V2)
                if (desireKind == SenderJob.Macro) return false;
                stopWas = stopPending;
                if (desireKind == SenderJob.Cycle)
                {
                    stopPending = false; stopReason = null;  // V11: no seq change
                }
                else
                {
                    desireKind = SenderJob.Cycle; desireHasCursor = false; desireMacro = null;
                    desireSeq++;
                    stopPending = false; stopReason = null;
                }
                wakeStamp++;
                ok = true;
                if (!alive) { launched = LaunchLocked(); ok = launched; }
            }
            Announce(launched, stopWas);
            return ok;
        }

        private void Announce(bool launched, bool stopWas)
        {
            if (launched) host.AliveChanged(true);
            if (stopWas) host.StopPendingChanged();
        }

        private bool LaunchLocked()               // under senderLock
        {
            alive = true; exitedNormally = false;
            if (host.StartThread(Run)) return true;
            alive = false;
            return false;
        }

        private void PanicCore(string where)
        {
            int seq;
            DateTime now = host.Now;
            lock (senderLock)
            {
                suspended = true; suspendedWhy = where;
                lock (lineLock)
                {
                    for (int i = lines.Count - 1; i >= 0; i--)
                    {
                        if (lines[i].State != TicketState.Queued) continue;
                        lines[i].Set(TicketState.Withdrawn, "panic", now);
                        lines.RemoveAt(i);
                    }
                }
                desireKind = SenderJob.None; desireHasCursor = false; desireMacro = null;
                desireSeq++; seq = desireSeq;
                stopPending = false; stopReason = null;
                wakeStamp++;
            }
            host.ShowStop("Panic key pressed.", seq, StopOrigin.Panic);
        }
    }
}
