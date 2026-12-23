// The form's side of the ONE sender (handover design v5, sections 5 and 11: W1 and W2).
//
// src\ChatSender.cs owns the thread, the queue and the gate; it never grabs the screen, sends input,
// touches the clipboard or starts a thread of its own. Everything it needs of this program it asks for
// through ISenderHost, and this file is that host - nothing else here decides WHEN a line is typed.
//
// What moved, and why it matters to the owner:
//   * a Stop really stops the queue. WorkerLoop used to call ServeInbox -> DrainInbox after the line in
//     flight, and DrainInbox never looked at workerRunning, so every /invite queued behind that line was
//     typed AFTER he pressed Stop (e2e 5b, "stop-types-queued"). Now the desire is cleared, the thread
//     adopts it at its next pass, and a queued engine line is only eligible while a job is desired - or
//     while his new "Keep inviting and answering while the spam is stopped" box is ticked.
//   * a Start pressed while the stopped line is still typing is no longer lost. LaunchWorker returned at
//     "worker.IsAlive" and the dying sender then stopped the round Start had just opened (e2e 5c,
//     "start-swallowed"). There is one thread now: a live one adopts the new desire, and EndJob posts a
//     stop only for the desire it actually ran.
//
// Lock order (ChatSender's own): gate -> senderLock -> lineLock. Nothing here waits for the gate, and the
// two host calls that run WITH the gate held - StepText and Expand - never hop to the UI thread: they read
// the config the pass took at its top, which is what senderCfg is for.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm : ISenderHost
    {
        // Made in the constructor, before the UI: a form the suites build and never show must still have a
        // sender to post lines at, and BuildUi itself tells it about the "type when stopped" box.
        private ChatSender sender;

        // The settings the last pass read (ISenderHost.ReadConfig). StepText and Expand run under the gate
        // and may not Invoke for one of their own (5.5 step 8, and C#10: a UI thread parked on a lock is
        // deaf to F8/F9), so they read this instead.
        private volatile RunCfg senderCfg;

        // The engine's queued lines, as tickets the core handed back, in post order. Kept for ONE thing:
        // the journal line that says how long a line waited before it reached the game, which needs the
        // post time the ticket carries. A ticket leaves the list the moment it is done with.
        private readonly List<LineTicket> postedLines = new List<LineTicket>();
        private readonly object postedLock = new object();

        internal ChatSender Sender { get { return sender; } }

        /// <summary>What the sender is doing, for the rail, the strip and the journal: waiting for the game
        /// window, what runs, when the next send is due, how many lines are queued, the last line typed,
        /// whether the typing is held and why. A snapshot with no side effects (5.11).</summary>
        internal WriterView WriterNow()
        {
            return sender != null ? sender.Now() : new WriterView();
        }

        // The form's own flags are MIRRORS of the core from here on (5.2): `running` = a job is desired,
        // `workerRunning` = a sender thread is alive, `stopPending`/`stopReason` = the engine's stop that
        // is waiting behind that job's own lines. They keep their names and stay fields: the suites and
        // the overlay read them by reflection.
        private void MirrorRun()
        {
            if (sender == null) return;
            running = sender.Running;
            stopPending = sender.StopPending;
            stopReason = sender.StopReason ?? "";
        }

        // The channel, the counter and the step the core is on. The core owns the cursor; the form shows it,
        // so the status line, the rail and {t}/{n} all read the step that really went out. Called from the
        // one place that KNOWS the core's cursor is the live one: AdvancePool, once the lap has wrapped
        // past it. StepText writes the same three fields from the cursor it is HANDED, which is the step
        // going out. Never after a queued line, which moves no cursor: reading it there would publish
        // whatever the last adopt left behind.
        private void MirrorCursor()
        {
            if (sender == null) return;
            SenderCursor at = sender.At;
            stepIndex = at.Step;
            tradeNum = at.Trade;
            counter = at.Counter;
        }

        // ================================================================ ISenderHost

        SenderConfig ISenderHost.ReadConfig()
        {
            RunCfg c = Snapshot();
            if (c == null) return null;
            senderCfg = c;

            int[] delays = new int[c.Steps.Count];
            for (int i = 0; i < c.Steps.Count; i++) delays[i] = c.Steps[i].Delay;

            return new SenderConfig(c.Steps.Count, delays, c.CycleDelay, c.JitterMs,
                c.TradeStart, c.MaxTrade, c.CounterStep,
                // Rotate: ALWAYS true, because AdvancePool is the one signal the core gives for "a lap
                // wrapped" and the form needs it for the lap counter as well. Whether the advert pool
                // really hops is the owner's own box, read where the hop happens.
                true,
                // UseClipboard: false on purpose. The clipboard is still the form's - borrowed once in
                // LaunchWorker and given back once in StopMacro, which is what every clipboard scenario
                // times against - and SendChatLine is where a line is proved onto it. 5.9's quiet
                // give-back by the sender thread is a later commit; telling the core it pastes would keep
                // the thread alive two seconds past every stop for a give-back that already happened.
                false,
                c.OpenDelay, c.PreSend);
        }

        bool ISenderHost.InFront(bool strict)
        {
            RunCfg c = senderCfg;
            if (c == null) return false;
            bool ok = strict ? StrictlyTheGame(c) : GameFocused(c);
            // PostKeeping, not Post: "I am waiting for your game window" is news the owner already
            // has - he is the one who alt-tabbed - while WHY his round stopped is said once and never
            // again. This runs on every refused pass, so with "keep inviting while the spam is
            // stopped" ticked it fires repeatedly, and through the unpinning Post it wiped the stop
            // reason every time. Measured, not reasoned: the probe caught this exact write landing
            // with the pin already up.
            if (!ok) PostKeeping("Waiting for '" + c.WindowTitle + "'");
            return ok;
        }

        /// <summary>Test seam, null in the shipped program: what "the game is in front" answers. The offline
        /// suites run on a window station that has NO foreground window at all - the quiet runner measures
        /// exactly that and reports it ("foreground window there 0x0") - so no title can make either window
        /// test true there. The handover types only lines with no job behind them, every one of which is
        /// refused unless the strict test passes, so without this seam its round cannot be driven end to
        /// end at all. Read by both window tests and by nothing else.</summary>
        private volatile Func<bool> gameProbe;

        // 5.10, as far as this commit can honestly go: identity by window handle is W5, and until the
        // program has learnt the game's window the title is all it has. So the STRICT test is the loose one
        // with the owner's "only while the game is in front" box taken out of it - a line with no job
        // behind it (the phone's answer after Stop, an overlay line) is never typed into whatever happens
        // to have the keyboard, box or no box, and with no title to recognise the game by it waits.
        private bool StrictlyTheGame(RunCfg c)
        {
            Func<bool> probe = gameProbe;
            if (probe != null) return probe();
            if (c.WindowTitle.Length == 0) return false;
            return PoeInput.ActiveWindowTitle().IndexOf(c.WindowTitle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        bool ISenderHost.PanicDown()
        {
            return PoeInput.PanicKeyDown();
        }

        string ISenderHost.StepText(SenderCursor at)
        {
            RunCfg c = senderCfg;
            if (c == null || at.Step < 0 || at.Step >= c.Steps.Count) return "";
            stepIndex = at.Step;
            tradeNum = at.Trade;
            counter = at.Counter;
            return Expand(c.Steps[at.Step].Text, c);
        }

        string ISenderHost.Expand(string raw)
        {
            RunCfg c = senderCfg;
            return c == null ? raw : Expand(raw, c);
        }

        void ISenderHost.Type(string text, bool fromJob)
        {
            RunCfg c = senderCfg;
            if (c == null) throw new InvalidOperationException("the window is gone");
            // A line with no job behind it carries its own channel prefix ("/", "%", "@") and the chat box
            // keeps the last channel, so it is cleared first and typed key by key - never pasted (5.5 step 9).
            if (!fromJob) c = c.KeysOnly();
            Emit(text, c);
        }

        void ISenderHost.Typed(string text, LineSource? source, DateTime at)
        {
            NoteTyped(text, at);
            if (!source.HasValue || source.Value != LineSource.Engine) return;

            // The decision was journalled the moment it was made; this is the moment it actually reached
            // the game. The owner asked why an answer sometimes takes forty seconds and neither of us
            // could tell, because only the first half was ever recorded.
            LineTicket t = TakePosted(text);
            if (t == null) return;
            double waited = (at - t.PostedAt).TotalSeconds;
            if (waited < 0.0) waited = 0.0;
            J(Journal.Say, "typed after " + waited.ToString("0.0", CultureInfo.InvariantCulture)
                + "s in the queue: " + text);
        }

        void ISenderHost.ShowStop(string reason, int seq, StopOrigin origin)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<string, int, int>(ShowStop), reason, seq, (int)origin); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The visible stop, landed on the UI thread. A stop carries the desire it was posted for, so one
        // the owner has already replaced with a Start of his own is not this round's stop and is dropped
        // (5.11, K#11: a lock cannot order two messages that are already queued - a sequence number can).
        // A panic is never dropped whole: the run is closed whatever raced it.
        private void ShowStop(string reason, int seq, int origin)
        {
            if (IsDisposed) return;
            StopOrigin from = (StopOrigin)origin;
            if (from == StopOrigin.Panic) runOn = false;
            // The panic key is a cancel path of its own (7.4 lists it beside Stop, F9, F8, a profile load
            // and closing), and it is one of the two that withdraw after the click as well (M5). It used to
            // reach the run only through StopMacro's last line, which cancels a run that is merely WATCHING
            // - so a panic over a committed run, or over the countdown to his next round, cancelled nothing
            // at all and left the controller to notice the key by itself at its next tick.
            if (from == StopOrigin.Panic && HandoverRunning()) CancelHandover("panic");
            // A panic is never dropped WHOLE - its UI part is the two lines above and has just run,
            // whatever raced it (5.11's table: "only the cosmetic part is skipped when stale"). What was
            // exempted from the staleness guard as well, and must not be, is the VISIBLE stop: the key
            // was latched for the round before this one, and StopMacro takes the desire, the run clock,
            // the phone's push and the clipboard off the round he has just started - so his Start is
            // eaten with nothing anywhere to say why, and he presses it a second time.
            if (sender != null && seq != sender.DesireSeq)
            {
                J(Journal.Cycle, "stop of an older run dropped: "
                    + (string.IsNullOrEmpty(reason) ? "Stopped." : reason));
                return;
            }
            StopMacro(reason);
        }

        void ISenderHost.PostWake()
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(WakeSender)); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void WakeSender()
        {
            if (sender == null) return;
            sender.Wake();
            MirrorRun();
        }

        void ISenderHost.PostIdleAfterHold()
        {
            // Nothing holds the typing yet: HoldTyping belongs to the overlay's field, which is wired in
            // its own commit. The notice is journalled rather than dropped, so a hold that appears before
            // its listener does is visible instead of silent.
            J(Journal.App, "sender idle after a hold");
        }

        void ISenderHost.AdvancePool()
        {
            // Called once per WRAPPED lap (ReadConfig says why Rotate is always true). It is the one place
            // the form hears that a lap finished, so the lap counter lives here - and the advert pool hops
            // only if the owner asked it to.
            cyclesDone++;
            MirrorCursor();
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action(RotatePoolIfAsked)); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void RotatePoolIfAsked()
        {
            if (chkRotate != null && chkRotate.Checked) AdvancePool();
        }

        void ISenderHost.AliveChanged(bool alive)
        {
            workerRunning = alive;
        }

        void ISenderHost.StopPendingChanged()
        {
            if (sender == null) return;
            stopPending = sender.StopPending;
            stopReason = sender.StopReason ?? "";
        }

        bool ISenderHost.StartThread(ThreadStart body)
        {
            try
            {
                Thread t = new Thread(body);
                t.IsBackground = true;
                // STA or the clipboard calls throw - OLE clipboard needs an STA thread.
                t.SetApartmentState(ApartmentState.STA);
                // Assigned before Start: the suites join this field to prove no thread of ours is left.
                worker = t;
                t.Start();
                return true;
            }
            catch (Exception ex)
            {
                J(Journal.Error, "the sender thread would not start: " + ex.Message);
                return false;
            }
        }

        void ISenderHost.Borrow() { StashClipboard(); }

        void ISenderHost.GiveBack() { RestoreClipboard(); }

        // The sentence is the one InboxCount has always used, in the place he reads it: Post lands on the
        // status line and the journal keeps it. InboxCount still says it for whoever calls it, but nothing
        // in the program does any more - the prune is the pass's, so the telling has to be the pass's too.
        void ISenderHost.Staled(int count)
        {
            if (count <= 0) return;
            J(Journal.Cycle, count + " queued line(s) went stale and were dropped.");
            Post(count + " queued line(s) went stale and were dropped.");
        }

        void ISenderHost.Journal(string kind, string text)
        {
            J(string.Equals(kind, "error", StringComparison.OrdinalIgnoreCase)
                ? Journal.Error : Journal.App, text);
        }

        DateTime ISenderHost.Now { get { return DateTime.UtcNow; } }

        int ISenderHost.Jitter(int maxMs) { return maxMs <= 0 ? 0 : rng.Next(0, maxMs + 1); }

        void ISenderHost.Sleep(int ms) { Thread.Sleep(ms); }

        // ================================================================ the owner's box

        /// <summary>"Keep inviting and answering while the spam is stopped" (Q2). Off by default: with the
        /// box clear a Stop means stop, and an /invite the engine decided on after the press waits in the
        /// queue and ages out. The core reads the LIVE field, never a settings snapshot (V7).</summary>
        private void SyncTypeWhenStopped()
        {
            if (sender == null) return;
            sender.SetTypeWhenStopped(typeWhenStopped);
            MirrorRun();
        }

        // ================================================================ the form is closing

        // The clipboard is given back under the gate or not at all: never while one of our own lines may
        // still be pasting (V5). The wait is sized from the live settings, as 5.3 says.
        private void CloseSender()
        {
            if (sender == null) return;
            RunCfg c = Snapshot();
            SenderConfig cfg = c == null ? null : new SenderConfig(0, null, 0, 0, 0, 0, 0, false, false,
                c.OpenDelay, c.PreSend);
            int longestLine = c == null ? 0 : c.OpenDelay + c.PreSend + 200;
            sender.Closing(ChatSender.ClosingWaitMs(cfg, longestLine));
        }

        // ================================================================ the tickets

        private void RememberPosted(LineTicket t)
        {
            if (t == null || t.State != TicketState.Queued) return;
            lock (postedLock)
            {
                for (int i = postedLines.Count - 1; i >= 0; i--)
                    if (postedLines[i].Done) postedLines.RemoveAt(i);
                postedLines.Add(t);
            }
        }

        private LineTicket TakePosted(string text)
        {
            lock (postedLock)
            {
                for (int i = 0; i < postedLines.Count; i++)
                {
                    LineTicket t = postedLines[i];
                    if (t.State != TicketState.Typed || t.Text != text) continue;
                    postedLines.RemoveAt(i);
                    return t;
                }
            }
            return null;
        }
    }
}
