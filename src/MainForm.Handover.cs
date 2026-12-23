// The form's side of the automatic party handover (handover design v5, sections 7, 9 and 11: W6 and W7).
//
// src\HandoverRun.cs is the controller: a state machine over an injected world and an injected clock.
// This file IS that world. It runs the machine on one background thread -
//
//     while ((ms = run.Tick()) >= 0) Sleep(ms);
//
// - and answers it over the real program: src\PartyRows.cs for who is on the member panel,
// src\PartyNotices.cs for what the game said in the lower-right stack, src\ChatSender.cs for every typed
// line and for the input lease the right-click and the PROMOTE click are taken inside, and Client.txt
// (MainForm.LogEngine.cs HearLine) for the game's own replies and the echo of the party line.
//
// What the owner asked for, and where it is:
//   «пати набирается 4из4 приглашаем 5ого это тот кому передаем пати ... написать в чат ... ливаем из
//   пати сами» - the whole table of section 7.2, in HandoverRun; this file only answers it.
//   «делай автоматику» - the box in Settings -> Party and screen, OFF by default, and nothing of this
//   runs while it is clear.
//   the next round «через N минут», and «a stop means stop» cancels it - the countdown is the run's last
//   state, so Stop, F9, F8, the panic key, a profile load and the window closing all reach it through the
//   ONE predicate HandoverRunning() (7.4). Keyed on handoverCommitted it would be dead there, which is
//   the bug B-2 of the design.
//
// Three predicates, and nothing else decides:
//   HandoverRunning()      a run exists and has not finished - watching, committed, or counting down.
//                          EVERY cancel path is keyed on this one.
//   HandoverActive()       the UI's own handoverCommitted: the window between the commit and Ended.
//                          Only Q7's Start block, the queue's eligibility and the gate read it.
//   HandoverOnlyWatching() a running run that has committed nothing. The one if/else chain (F8) needs it
//                          to decide whether the press ALSO falls through to today's stop.
//
// Nothing here reads the panel shape bare: PanelNow() is the only road to it (WiringTests' sweep over
// every MainForm file), and nothing here is called `panel`.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    /// <summary>What the suites answer in place of the screen and the mouse. The form's own answer is the
    /// live readers over <see cref="ScreenEyes"/> and the real PoeMouse; a suite hands it a scripted one,
    /// which is the only way a whole round can be driven where there is no game, no party panel and - on
    /// the window station the offline suites run on - no SendInput either. It is null in the shipped
    /// program, and the readiness table says so: the two rows that are about the REAL screen are asked of
    /// the live readers alone. The input LEASE is not here - a click waits for the sender's gate whatever
    /// answers it, and that is the thing no suite may replace.</summary>
    internal interface IHandoverSeam
    {
        RowsReading ReadRows(bool names);
        NoticeReading ReadNotices();
        PromoteAim Aim(int x, int y);
        bool RightClick(int x, int y, out string error);
        bool Click(int x, int y, out string error);
    }

    internal sealed partial class MainForm : IHandoverWorld
    {
        // ============================================================ the owner's settings (section 9)
        //
        // Every one off or empty by default: an old profile hands nothing over. The master switch for any
        // promote click at all is the older `promoteOn` ("Hand the party over to the runner"), which the
        // manual button has always needed; `autoHandover` is the one that lets the program do it by itself.

        private bool autoHandover;
        private volatile string runnerChar = "";
        private string handoverSay;                // null = the built-in line; "" = say nothing
        private bool autoNextRound;
        private int nextRoundMinutes;

        private ShadCheck chkAutoHandover;
        private ShadInput inpRunnerChar;
        private ShadInput inpHandoverSay;
        private ShadCheck chkAutoNextRound;
        private ShadNumeric numNextRoundMinutes;

        /// <summary>What is typed in party chat when the owner has not written his own line. A `%` line,
        /// which is what the game takes as party chat; {runner} is the runner's character.</summary>
        internal const string HandoverSayDefault = "%лидер пати теперь {runner} - платим ему";

        internal const int NextRoundMinutesMax = 180;

        // ============================================================ the run (UI thread, except where said)

        // The current run. Written and read on the UI thread; the controller thread only ever reads the
        // reference it was handed. Nulled by CancelHandover and when the thread reports it finished - NOT
        // by Ended, which is what keeps the countdown inside HandoverRunning() (D2).
        private HandoverRun handoverRun;
        private Thread handoverThread;

        // The committed window: set by Commit, cleared by Ended, CancelHandover and the panic's UI part.
        private bool handoverCommitted;
        private bool handoverRunOnBefore;          // his run was on when we took it away
        private bool handoverSpamStopped;          // and the sender really was spamming
        private bool handoverFromButton;           // this run was started by "Hand over the party"
        // ...with the automatic box CLEAR, which is the old button: promote and no more (Q6 read back).
        private bool handoverPromoteOnly;

        // The last view, for the strip after the run itself is gone ("передано" until the next arm).
        private volatile HandoverView handoverLast;

        // K#9: after a cancel the next arm in this round needs a fill it WATCHED - otherwise a Start over
        // a party that is still full would re-arm at once and hand over again. Set true again by a panel
        // reading that is short (MainForm.LogEngine.cs PollPanel, one line).
        private volatile bool handoverRearmOk = true;

        // Client.txt, as the watcher hears it. Appended on the watcher thread, drained on the controller's.
        private readonly List<FeedParse> handoverHeard = new List<FeedParse>();
        private readonly object handoverHeardLock = new object();
        private volatile bool handoverHearing;
        private const int HandoverHeardMax = 400;

        // Where the cursor was before the click block, so it can be put back.
        private int handoverBackX, handoverBackY;
        private bool handoverHaveCursor;

        // The suites' stand-in for the screen and the mouse. null = the live ones.
        private volatile IHandoverSeam handoverSeam;

        // ============================================================ the three predicates (7.4)

        /// <summary>A run exists and has not finished: watching, committed, or only counting down to the
        /// next round. EVERY cancel path is keyed on this and on nothing else.</summary>
        internal bool HandoverRunning()
        {
            HandoverRun r = handoverRun;
            return r != null && !r.Finished;
        }

        /// <summary>The committed window only - between Commit and Ended. False while the countdown ticks,
        /// on purpose: the Start lever must be live then.</summary>
        internal bool HandoverActive()
        {
            return handoverCommitted;
        }

        /// <summary>A running run that has committed nothing, typed nothing and clicked nothing. Read by
        /// the one site that is an if/else chain rather than a plain handler: F8.</summary>
        private bool HandoverOnlyWatching()
        {
            if (handoverCommitted) return false;
            HandoverRun r = handoverRun;
            if (r == null || r.Finished) return false;
            HandoverView v = r.View;
            if (v == null) return true;
            return v.Step == HandoverStep.Off || v.Step == HandoverStep.NotReady
                || v.Step == HandoverStep.Watching || v.Step == HandoverStep.Checking;
        }

        /// <summary>What the overlay's party strip and the rail read: the live run's view, or the last one
        /// it published, or Off while the box is clear. Any thread; no side effects (7.7).</summary>
        internal HandoverView HandoverNow()
        {
            if (!autoHandover && !handoverFromButton) return HandoverOff();
            HandoverRun r = handoverRun;
            if (r != null)
            {
                HandoverView live = r.View;
                if (live != null) { handoverLast = live; return live; }
            }
            HandoverView last = handoverLast;
            return last ?? HandoverOff();
        }

        private static HandoverView HandoverOff()
        {
            HandoverView v = new HandoverView();
            v.Step = HandoverStep.Off;
            return v;
        }

        private static HandoverView HandoverNotReady(string missing)
        {
            HandoverView v = new HandoverView();
            v.Step = HandoverStep.NotReady;
            v.NotReady = missing ?? "";
            v.Detail = "not ready: " + (missing ?? "");
            return v;
        }

        // ============================================================ readiness (7.1)

        /// <summary>The settings the run works from, taken whole on the UI thread at the arm.</summary>
        private HandoverSettings HandoverSettingsNow()
        {
            HandoverSettings s = new HandoverSettings();
            s.RunnerChar = runnerChar == null ? "" : runnerChar.Trim();
            s.RunnerAccount = runnerNick == null ? "" : runnerNick.Trim();
            s.Say = handoverSay == null ? HandoverSayDefault : handoverSay;
            s.Slots = inviteSlots;
            s.NextRound = autoNextRound;
            s.NextRoundMinutes = nextRoundMinutes;
            return s;
        }

        /// <summary>"" when every row of 7.1 holds, else the FIRST missing one in the owner's words. Rows
        /// 2-5 are the settings' own (HandoverSettings.Ready); rows 1 and 6-10 are the form's, because the
        /// core cannot see the eyes, the screen, the log, the mode or this window's place.</summary>
        private string HandoverReady(HandoverSettings s)
        {
            if (!promoteOn) return "передача пати выключена";
            string settings = HandoverSettings.Ready(s);
            if (settings.Length > 0) return settings;
            if (eyes == null || !eyes.Available) return "чтение экрана выключено";
            // The three rows below are about the AUTOMATIC run and nothing else: it hears the game's own
            // replies out of Client.txt, it is armed by the invite engine's own round, and in "по кнопке"
            // mode there is no round for it to hold. A promote-only press hears nothing and holds nothing -
            // the old button worked with the log unset and in manual mode, and so does this.
            if (!s.PromoteOnly)
            {
                if (!inviteOn) return "автоинвайт выключен";
                if (gameLogPath == null || gameLogPath.Trim().Length == 0) return "не задан лог игры";
                if (chkManual != null && chkManual.Checked) return "включён режим \"по кнопке\"";
            }
            // Rows 7 and 10 are the only two about the REAL screen: the geometry the readers were measured
            // for (G#12's 1920x1080), and this window's own place in the picture - it is always-on-top by
            // default and opens centred, so it can sit over the very rows and notices a grab of ours reads.
            // Both are asked of the live readers alone: with a scripted reader nothing is grabbed, so neither
            // the screen's size nor where this window stands says anything about the reading.
            if (handoverSeam == null)
            {
                string why;
                if (!PartyRows.Supported(ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight, out why))
                    return why.Length > 0 ? why : "экран не 1920x1080";
                if (HandoverWindowCovers()) return "окно программы закрывает панель пати";
            }
            return "";
        }

        // The three places a grab of ours reads, in screen pixels: the member rows, the notice stack and
        // the middle of the screen (the member menu opens there). This window is always-on-top by default
        // and opens centred, so it can sit in its own picture.
        private static readonly Rectangle[] HandoverZones = new Rectangle[]
        {
            new Rectangle(0, 200, 425, 349),          // the member rows (PartyRows' own grab)
            new Rectangle(1330, 580, 560, 231),       // the notice stack (Promote's notice band)
            new Rectangle(660, 340, 600, 400)         // the screen centre, where the menu opens
        };

        private bool HandoverWindowCovers()
        {
            if (IsDisposed || !Visible) return false;
            Rectangle mine = Bounds;
            for (int i = 0; i < HandoverZones.Length; i++)
                if (HandoverZones[i].IntersectsWith(mine)) return true;
            return false;
        }

        // ============================================================ arming (7.1) and cancelling (7.4)

        /// <summary>Arm a watch, if everything holds. Never discovered at "full": it is asked when the box
        /// is ticked, at every owner Start, and when the button is pressed.</summary>
        private void ArmHandover(string why, bool fromButton)
        {
            if (handoverThread != null && !handoverThread.IsAlive) handoverThread = null;
            if (HandoverRunning()) return;
            if (!autoHandover && !fromButton) { handoverLast = null; return; }

            // The press with the box CLEAR is the old «передача лидерства» button: promote the runner and
            // stop there. Q6 (a) answers the box TICKED ("the manual button does promote, say and leave"),
            // so with it clear the program has to be what it was - and what it was needed no round running
            // and knew nothing of a per-round latch. Both questions below are about the AUTOMATIC run: a
            // handover holds his round, and K#9 is about re-arming a watch after a cancel.
            bool promoteOnly = fromButton && !autoHandover;
            if (!runOn && !promoteOnly)
            {
                handoverLast = HandoverNotReady("круг не запущен - нажми Start");
                if (fromButton) SayPromote("круг не запущен - нажми Start, передача держит круг");
                return;
            }
            if (!handoverRearmOk && !promoteOnly)
            {
                handoverLast = HandoverNotReady("жду, пока пати снова соберётся");
                if (fromButton) SayPromote("передача уже отменялась в этом круге - жду, пока пати соберётся заново");
                return;
            }

            HandoverSettings s = HandoverSettingsNow();
            s.PromoteOnly = promoteOnly;
            string missing = HandoverReady(s);
            if (missing.Length > 0)
            {
                handoverLast = HandoverNotReady(missing);
                J(Journal.Party, "handover not armed (" + why + "): " + missing);
                SayPromote("передача пати не готова: " + missing);
                RailChanged();
                return;
            }

            HandoverRun run = new HandoverRun(this, s, new object(), DateTime.UtcNow);
            lock (handoverHeardLock) handoverHeard.Clear();
            handoverCommitted = false;
            handoverRunOnBefore = false;
            handoverSpamStopped = false;
            handoverFromButton = fromButton;
            handoverPromoteOnly = promoteOnly;
            handoverRun = run;
            handoverLast = run.View;
            handoverHearing = true;

            Thread t = new Thread(delegate() { HandoverLoop(run); });
            t.IsBackground = true;
            t.Name = "handover";
            handoverThread = t;
            J(Journal.Party, promoteOnly
                ? "handover armed (" + why + "): promote only, the automatic box is clear"
                : "handover armed (" + why + "): slots " + s.Slots
                  + ", next round " + (s.NextRound ? s.NextRoundMinutes + " min" : "off"));
            try { t.Start(); }
            catch (Exception ex)
            {
                handoverRun = null;
                handoverThread = null;
                handoverHearing = false;
                J(Journal.Error, "the handover thread would not start: " + ex.Message);
            }
            RailChanged();
        }

        /// <summary>Any owner action that stops or restarts. Keyed by EVERY caller on HandoverRunning(), so
        /// a run that is only counting down to the next round is cancelled exactly like any other - a stop
        /// means stop (OWNER-TIMER). Runs FIRST in its handler, before anything else of it.
        ///
        /// There is ONE of it, and no flag to get wrong. Whether the lines already queued come back is the
        /// rule of M5 and nothing else: HandoverWithdraws below, the same three-line rule the controller's
        /// own Cancelled uses. It was a `withdraw: false` parameter, and every caller but the window closing
        /// took the default - so a Stop over a queued `/invite` left it in the queue and the sender typed it
        /// AFTER the press, which is the very class of bug this whole branch was built to kill.</summary>
        private void CancelHandover(string why)
        {
            HandoverRun r = handoverRun;
            if (r == null) return;
            bool wasCommitted = handoverCommitted;

            HandoverWhy reason = string.Equals(why, "panic", StringComparison.OrdinalIgnoreCase)
                ? HandoverWhy.Panic
                : (string.Equals(why, "closing", StringComparison.OrdinalIgnoreCase)
                    ? HandoverWhy.Closing : HandoverWhy.StoppedByOwner);
            HandoverView was = r.View;
            bool withdraw = HandoverWithdraws(
                was == null ? HandoverPhase.BeforeClick : was.Phase, reason);
            r.Cancel(reason, why);

            // By TOKEN, here and in IHandoverWorld.Withdraw alike: the run is let go two lines below, so a
            // withdraw that read `handoverRun` for its token would find nothing and take nothing.
            if (withdraw && sender != null) sender.Withdraw(r.Token, why);

            // The run is let go here, so his next Start can arm at once (V8) - which means its own view of
            // the cancel, published a tick or two later, will never be read. So the cancelled view is built
            // here, in the same three cases the run itself uses: a countdown is no failure, a watch is no
            // failure, and anything from the commit on is.
            handoverLast = HandoverCancelled(r.View, why);
            handoverRun = null;
            handoverHearing = false;
            promoteBusy = false;
            handoverRearmOk = false;
            handoverCommitted = false;
            if (sender != null && wasCommitted) sender.SetHandoverCommitted(false);
            J(Journal.Party, "handover cancelled: " + why
                + (withdraw ? " (its queued lines are withdrawn)" : " (the lines already posted stand)"));
            RailChanged();
        }

        /// <summary>M5, as one rule both sides read: before the click EVERY cancel takes the run's queued
        /// lines back, and after it only the panic key and the window closing may - withdrawing the `%` line
        /// and the `/leave` once the runner is leader would leave the owner a plain member of the runner's
        /// party. HandoverRun.Cancelled decides the controller's half the same way; this is the window's.
        /// Static and pure so it can be read back in a test without a run, a sender or a window.</summary>
        internal static bool HandoverWithdraws(HandoverPhase phase, HandoverWhy why)
        {
            if (phase == HandoverPhase.BeforeClick) return true;
            return why == HandoverWhy.Panic || why == HandoverWhy.Closing;
        }

        // What the strip says after a cancel. The same three cases HandoverRun.Cancelled uses, and the same
        // words: a cancelled countdown is a handover that happened, a cancelled watch is nothing at all, and
        // a cancel from the commit on is a failure - before the click by the owner, after it by the owner
        // with his lines already out (M5).
        private static HandoverView HandoverCancelled(HandoverView was, string why)
        {
            HandoverStep step = was == null ? HandoverStep.Watching : was.Step;
            HandoverPhase phase = was == null ? HandoverPhase.BeforeClick : was.Phase;
            HandoverView v = new HandoverView();
            v.Phase = phase;
            v.Since = was == null ? DateTime.UtcNow : was.Since;
            if (step == HandoverStep.NextRoundWaiting || step == HandoverStep.Done)
            {
                v.Step = HandoverStep.Done;
                v.Detail = "следующий набор отменён";
                return v;
            }
            if (step == HandoverStep.Off || step == HandoverStep.NotReady
                || step == HandoverStep.Watching || step == HandoverStep.Checking)
            {
                v.Step = HandoverStep.NotReady;
                v.NotReady = "запуск остановлен";
                v.Detail = "запуск остановлен";
                return v;
            }
            v.Step = HandoverStep.Failed;
            v.Why = string.Equals(why, "panic", StringComparison.OrdinalIgnoreCase)
                ? HandoverWhy.Panic
                : (phase == HandoverPhase.BeforeClick
                    ? HandoverWhy.StoppedByOwner : HandoverWhy.StoppedByOwnerAfterClick);
            v.Detail = why ?? "";
            return v;
        }

        // The thread. Nothing but the loop: every decision is the run's, every effect is this file's.
        private void HandoverLoop(HandoverRun run)
        {
            try
            {
                int ms;
                bool boxTold = false;
                while (true)
                {
                    // The box is read HERE, on this thread, before every tick - not only at the arm. He
                    // clears «Передать пати» while a run is walking and the run went on: measured, the
                    // very next tick typed `/invite <бегун>` 24 ms after the untick, because the only
                    // reader of `promoteOn` was HandoverReady at the arm. Cancelling on this thread (and
                    // not only through BeginInvoke) is the point: Walk takes the cancel before anything
                    // else of a tick, so after the untick NOTHING is typed and nothing is clicked. The
                    // window's own half of the cancel - the withdraw of the queued lines, the rail, the
                    // strip - is posted to the UI thread, where every other cancel of it runs.
                    if (!promoteOn && !boxTold)
                    {
                        boxTold = true;
                        run.Cancel(HandoverWhy.StoppedByOwner, HandoverBoxCleared);
                        PostHandoverBoxCleared(run);
                    }
                    ms = run.Tick();
                    if (ms < 0) break;
                    if (ms > 0) Thread.Sleep(ms);
                }
            }
            catch (Exception ex)
            {
                try { J(Journal.Error, "the handover thread died: " + ex.Message); }
                catch (Exception) { }
            }
            finally { PostHandoverEnd(run); }
        }

        /// <summary>What the journal, the rail and his phone call the untick. One string, so the run's own
        /// detail and the window's cancel line cannot drift apart.</summary>
        internal const string HandoverBoxCleared = "галочка «Передать пати» снята";

        // The UI half of the untick: the same CancelHandover every Stop uses, so the queued lines come back
        // by the one rule (HandoverWithdraws) and the strip is built by the one builder. Guarded on the run
        // still being ours, because by the time this lands his Start may already have armed another.
        private void PostHandoverBoxCleared(HandoverRun run)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try
            {
                BeginInvoke(new Action<HandoverRun>(delegate(HandoverRun r)
                {
                    if (IsDisposed || !ReferenceEquals(handoverRun, r)) return;
                    // Guard and call on one line, the way every other cancel site of this program is
                    // written: the suite sweeps them line by line.
                    if (HandoverRunning()) CancelHandover(HandoverBoxCleared);
                }), run);
            }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void PostHandoverEnd(HandoverRun run)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<HandoverRun>(HandoverThreadEnded), run); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void HandoverThreadEnded(HandoverRun run)
        {
            if (IsDisposed) return;
            if (!ReferenceEquals(handoverRun, run)) return;      // already cancelled and replaced
            handoverLast = run.View;
            handoverRun = null;
            handoverThread = null;
            handoverHearing = false;
            promoteBusy = false;
            if (handoverCommitted)
            {
                handoverCommitted = false;
                if (sender != null) sender.SetHandoverCommitted(false);
            }
            RailChanged();
        }

        // ============================================================ the UI's three answers (7.5)

        void IHandoverWorld.Commit(object token)
        {
            PostHandover(new Action<object>(HandoverCommit), token);
        }

        void IHandoverWorld.Ended(object token, HandoverView end)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<object, HandoverView>(HandoverEnded), token, end); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        void IHandoverWorld.StartNextRound(object token)
        {
            PostHandover(new Action<object>(StartNextRound), token);
        }

        private void PostHandover(Action<object> work, object token)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(work, token); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // The party is full and read twice: hold the owner's run, then answer. handoverCommitted is written
        // BEFORE the visible stop on purpose - StopMacro's own cancel hook asks HandoverOnlyWatching(), and
        // a commit must never cancel the run that asked for it.
        private void HandoverCommit(object token)
        {
            HandoverRun r = handoverRun;
            if (r == null || !ReferenceEquals(r.Token, token)) return;
            WriterView w = WriterNow();
            if (!runOn || w.Suspended)
            {
                J(Journal.Party, "handover commit refused: " + (runOn ? "печать остановлена" : "круг остановлен"));
                r.Acked(false, runOn ? "печать остановлена" : "круг остановлен");
                return;
            }

            handoverRunOnBefore = true;
            handoverSpamStopped = sender != null && sender.Spamming;
            handoverCommitted = true;
            runOn = false;
            if (sender != null) sender.SetHandoverCommitted(true);
            if (handoverSpamStopped) StopMacro("Пати полная - передаю лидерку");
            MirrorRun();
            J(Journal.Party, "handover committed: the owner's run is held"
                + (handoverSpamStopped ? " and the spam is stopped" : ""));
            SayPromote("пати полная - передаю лидерку бегуну");
            r.Acked(true, "");
            RailChanged();
        }

        // The run is over, one callback, current token only. It clears the committed window and wakes the
        // sender (the engine lines that waited through the commit are served now) - and it does NOT forget
        // the run: the object and its token stay until the thread reports Finished, which is what keeps the
        // next-round countdown inside HandoverRunning() (D2).
        private void HandoverEnded(object token, HandoverView end)
        {
            if (IsDisposed) return;
            HandoverRun r = handoverRun;
            if (r == null || !ReferenceEquals(r.Token, token)) return;

            handoverCommitted = false;
            if (sender != null) sender.SetHandoverCommitted(false);
            if (end != null) handoverLast = end;
            MirrorRun();

            HandoverStep step = end == null ? HandoverStep.Failed : end.Step;
            if (step == HandoverStep.Done)
            {
                // A promote-only press did not leave the party and may not have had a round at all, so it
                // closes nothing: the old button promoted, said what the game confirmed, and that was that.
                if (handoverPromoteOnly)
                {
                    handovers++;
                    J(Journal.Party, "handover done by the button (#" + handovers + "): promote only");
                    SayPromote("передал лидерство бегуну (#" + handovers + ") - игра подтвердила");
                    RailChanged();
                    return;
                }
                roundOpen = false;
                handovers++;
                J(Journal.Party, "handover done (#" + handovers + ")");
                SayPromote("передал пати бегуну и вышел"
                    + (autoNextRound ? " - следующий набор через " + nextRoundMinutes + " мин" : ""));
                RailChanged();
                return;
            }

            HandoverWhy why = end == null ? HandoverWhy.Error : end.Why;
            bool beforeClick = end == null || end.Phase == HandoverPhase.BeforeClick;
            J(Journal.Party, "handover ended " + step + " " + why + " (" + (beforeClick ? "before" : "after")
                + " the click): " + (end == null ? "" : end.Detail));

            if (beforeClick && why != HandoverWhy.Panic && handoverRunOnBefore && !WriterNow().Suspended)
            {
                HandoverGiveTheRoundBack(why);
                return;
            }
            if (!beforeClick)
            {
                // I7, the half that was only ever a journal word. The run appends " · silence typing until
                // Start" to its line on LeaderNotConfirmed, WrongLeader and DidNotLeave - the three cases
                // where PoE2's "Promote {0} to Party Leader?" dialog may be sitting over the chat box - and
                // nothing silenced anything: ChatSender.Silence had no caller in the whole of src\. So he
                // read, in tomorrow's journal, that typing had stopped while a queued Direct line (the
                // overlay's field, the phone's answer) went into whatever the dialog left of the chat box.
                // The list of reasons stays the run's own, so the word and the act cannot drift apart.
                if (HandoverRun.Silences(why) && sender != null)
                {
                    sender.Silence("передача пати не подтвердилась (" + why + ")");
                    J(Journal.Party, "handover silenced the typing until his Start (" + why + ")");
                }
                SayPromote("бегун уже лидер (или может быть) - ты ещё в пати, напиши и выйди сам");
            }
            else
                SayPromote("передача не вышла: " + (end == null ? why.ToString() : end.Detail));
            RailChanged();
        }

        // A give-up BEFORE the click: the party is still his, so the round goes back to work. B1, exactly:
        // the resume alone is not enough. During the commit `runOn` was false, so InviteEngine.SeeParty
        // swallowed the short count with PartyFull still latched and `Seen` already equal to it - so after
        // runOn comes back the engine emits neither a ResumeCycle on the short count nor a StopCycle when
        // the party fills again, and the round would advertise a full party for the rest of its life.
        //
        // ForgetPartyReading clears exactly those two (and WasFull with them) and nothing else. It used to
        // be NewRound, which clears them as part of rebasing the WHOLE round - and the party is still full
        // here, in the same round, which filled once and was already announced. The cost of the rebase, on
        // the next readable frame, every time: the fill re-announced with a span measured from the give-up,
        // his run clock back at 0:00, and a second «Пати собрана за 0:02» on his phone.
        private void HandoverGiveTheRoundBack(HandoverWhy why)
        {
            runOn = handoverRunOnBefore;
            lock (engineLock) { if (engine != null) engine.ForgetPartyReading(); }
            screenSeen = -1;
            if (handoverSpamStopped && sender != null)
            {
                if (sender.StartCycle(null))
                {
                    // Same rule as ResumeMacro's: anything that puts the spam back to work borrows the
                    // clipboard first, because the stop that preceded it gave the owner's back.
                    StashClipboard();
                    J(Journal.Cycle, "resume: the handover gave the round back");
                }
                else J(Journal.Cycle, "resume refused by the sender after the handover");
            }
            MirrorRun();
            // The per-round latch is spent, unless the reason was the party itself changing: arming again
            // when it is full again is right then.
            if (why == HandoverWhy.PartyChanged || why == HandoverWhy.RunnerBusy
                || why == HandoverWhy.RunnerDidNotJoin)
                handoverRearmOk = true;
            else
                handoverRearmOk = false;
            SayPromote("передача не вышла - круг продолжается");
            UpdateStatus("Передача не вышла - круг продолжается");
            RailChanged();
        }

        /// <summary>The countdown fired. By token, on the UI thread, and the ONE core call is
        /// StartCycle(cursor0, auto: true) - which is refused while the panic key has silenced the typing or
        /// a macro of his own is running. A refusal opens nothing and is journalled here: the run's call is
        /// void, so it can neither hear it nor fail on it (D3).</summary>
        private void StartNextRound(object token)
        {
            if (IsDisposed) return;
            HandoverRun r = handoverRun;
            if (r == null || !ReferenceEquals(r.Token, token))
            {
                J(Journal.Party, "next round dropped: the run it belongs to is gone");
                return;
            }
            if (handoverCommitted)
            {
                J(Journal.Party, "next round refused: a handover is committed");
                return;
            }
            J(Journal.Party, "next round starting (his " + nextRoundMinutes + " min are up)");
            handoverRearmOk = true;
            StartMacro(true);
        }

        // ============================================================ IHandoverWorld: the world itself

        DateTime IHandoverWorld.Now { get { return DateTime.UtcNow; } }

        bool IHandoverWorld.GameInFront() { return StillTheGame(); }

        bool IHandoverWorld.TypingHeld()
        {
            WriterView w = WriterNow();
            return w.Held || w.Suspended;
        }

        bool IHandoverWorld.PanicDown() { return PoeInput.PanicKeyDown(); }

        RowsReading IHandoverWorld.ReadRows(bool names)
        {
            IHandoverSeam scripted = handoverSeam;
            if (scripted != null) return scripted.ReadRows(names);
            IScreenText live = screenEyes;
            if (live == null)
            {
                RowsReading blind = new RowsReading();
                blind.Seen = RowsSeen.CannotSee;
                blind.Why = "глаза не загружены";
                blind.At = DateTime.UtcNow;
                return blind;
            }
            return PartyRows.Read(live, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight, names, DateTime.UtcNow);
        }

        NoticeReading IHandoverWorld.ReadNotices()
        {
            IHandoverSeam scripted = handoverSeam;
            if (scripted != null) return scripted.ReadNotices();
            IScreenText live = screenEyes;
            if (live == null)
            {
                NoticeReading blind = new NoticeReading();
                blind.Why = "глаза не загружены";
                blind.At = DateTime.UtcNow;
                return blind;
            }
            return PartyNotices.Read(live, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight, DateTime.UtcNow);
        }

        PromoteAim IHandoverWorld.Aim(int x, int y)
        {
            IHandoverSeam scripted = handoverSeam;
            if (scripted != null) return scripted.Aim(x, y);
            IScreenText live = screenEyes;
            if (live == null) return new PromoteAim { Reason = "глаза не загружены" };
            string who = runnerNick == null ? "" : runnerNick.Trim();
            PromoteAim aim = Promote.Aim(live, x, y, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight,
                promoteDy, who, delegate(string line) { J(Journal.Screen, "handover menu: " + line); });
            // The offset from the right-click to the plate: learnt once, so the next handover costs a
            // couple of readings instead of up to ninety.
            if (aim != null && aim.Found && promoteDy != aim.Dy)
            {
                promoteDy = aim.Dy;
                J(Journal.Screen, "handover: menu offset learned, dy=" + aim.Dy);
                try { BeginInvoke(new Action(SaveQuietly)); }
                catch (Exception) { }
            }
            return aim;
        }

        List<FeedParse> IHandoverWorld.TakeHeard()
        {
            lock (handoverHeardLock)
            {
                if (handoverHeard.Count == 0) return new List<FeedParse>();
                List<FeedParse> taken = new List<FeedParse>(handoverHeard);
                handoverHeard.Clear();
                return taken;
            }
        }

        /// <summary>Every line the watcher hears, handed to a live run. The watcher thread, so nothing here
        /// may throw into its loop and nothing here waits.</summary>
        private void HandoverHears(string raw)
        {
            if (!handoverHearing) return;
            try
            {
                FeedParse feed = ChatLog.ParseFeed(raw);
                if (feed.Channel != FeedChannel.System && feed.Channel != FeedChannel.Party) return;
                lock (handoverHeardLock)
                {
                    if (handoverHeard.Count >= HandoverHeardMax) handoverHeard.RemoveAt(0);
                    handoverHeard.Add(feed);
                }
            }
            catch (Exception) { }
        }

        // By TOKEN, exactly as Withdraw below is, and its own comment is the reason: the window lets a
        // cancelled run go at once (V8). Keyed on `handoverRun` this posted a line decided by a run the
        // window had already let go under the NEW run's owner - typed in the round he had just opened, and
        // out of reach of the old run's Withdraw(token). A token that is not the run we hold gets null,
        // which the controller reads as Refused and gives up on cleanly.
        LineTicket IHandoverWorld.Say(object token, string line)
        {
            HandoverRun r = handoverRun;
            if (sender == null || r == null) return null;
            if (!ReferenceEquals(r.Token, token)) return null;
            return sender.Post(line, LineSource.Handover, token);
        }

        // The run's own token, never `handoverRun`: a give-up that follows a cancel runs when the window has
        // already let that run go (CancelHandover, V8), and reading the current run for a token would make
        // the withdraw a no-op in exactly that case. A token only ever matches the lines its own run posted.
        void IHandoverWorld.Withdraw(object token, string why)
        {
            if (sender == null) return;
            sender.Withdraw(token, why);
        }

        InputLease IHandoverWorld.EnterInput(int timeoutMs)
        {
            return sender == null ? new InputLease((Action)null, false, "нет печати") : sender.EnterInput(timeoutMs);
        }

        bool IHandoverWorld.RightClick(int x, int y, out string error)
        {
            handoverHaveCursor = PoeMouse.Where(out handoverBackX, out handoverBackY);
            IHandoverSeam seam = handoverSeam;
            if (seam != null) return seam.RightClick(x, y, out error);
            return PoeMouse.ClickAt(x, y, true, out error);
        }

        bool IHandoverWorld.Click(int x, int y, out string error)
        {
            IHandoverSeam seam = handoverSeam;
            if (seam != null) return seam.Click(x, y, out error);
            return PoeMouse.ClickAt(x, y, false, out error);
        }

        void IHandoverWorld.Escape() { CloseMenu(); }

        void IHandoverWorld.CursorBack()
        {
            if (!handoverHaveCursor) return;
            string error;
            if (StillTheGame()) PoeMouse.MoveTo(handoverBackX, handoverBackY, out error);
        }

        // Evidence on a give-up (7.6, as far as this commit goes): shapes and counts, never a name read off
        // the screen. The whole-frame grab the design asks for is its own commit.
        void IHandoverWorld.Keep(string why)
        {
            WriterView w = WriterNow();
            J(Journal.Party, "handover keeps " + why + ": queued " + w.Queued
                + " (handover " + w.QueuedHandover + "), last typed \"" + (w.LastTyped ?? "") + "\"");
        }

        void IHandoverWorld.Journal(string line) { J(Journal.Party, line); }

        // ============================================================ the settings rows (section 9)

        // One row after another from the y the caller is at, between the runner's account and the overlay
        // box - beside chkPromote and inpRunner, which is where they belong (section 9). The design filed
        // this call at the very end of BuildSettingsParty; it goes here instead because nothing advances y
        // after the overlay row, so a block appended there would be laid out on top of it.
        private void BuildHandoverRows(Panel s, ref int y)
        {
            int right = Kit.SectionW;

            chkAutoHandover = Kit.Check(s, "Hand it over by itself when the party is full", 0, y);
            chkAutoHandover.Checked = autoHandover;
            chkAutoHandover.CheckedChanged += delegate
            {
                autoHandover = chkAutoHandover.Checked;
                if (autoHandover) ArmHandover("the box", false);
                // One line, guard and call together: the suite sweeps the cancel sites line by line, and a
                // guard one line above a call is a guard a reader has to go and look for. Clearing the box
                // is not the cancel K#9 is about, so ticking it again arms at once.
                else if (HandoverRunning()) { CancelHandover("the box was cleared"); handoverRearmOk = true; }
            };
            Kit.Help(s, chkAutoHandover,
                "Программа сама ждёт полную пати, зовёт бегуна, делает его "
                + "главой, пишет в чат и выходит из пати. По умолчанию "
                + "выключено.\r\n\r\n"
                + "Чтобы включилось, нужно всё это сразу:\r\n"
                + "- галочка \"Hand the party over to the runner\" выше;\r\n"
                + "- АККАУНТ бегуна (Имя#1234) и его НИК персонажа в полях ниже;\r\n"
                + "- мест в пати не больше четырёх (четверо покупателей + бегун "
                + "+ ты = шесть, больше игра не даёт);\r\n"
                + "- строка в пати начинается с % (или пустая - тогда ничего не "
                + "пишет);\r\n"
                + "- чтение экрана работает (есть model.bin), экран 1920x1080;\r\n"
                + "- автоинвайт включён и читается лог игры;\r\n"
                + "- режим \"по кнопке\" выключен;\r\n"
                + "- это окно не стоит над строками пати, над оповещениями и "
                + "по центру экрана - иначе оно попадёт в собственный снимок.\r\n\r\n"
                + "Чего не хватает - написано под кнопками и в строке пати в "
                + "оверлее.\r\n\r\n"
                + HandoverFieldsHelp + "\r\n\r\n"
                + "Полная пати - это ДВА чтения ников подряд с разницей больше "
                + "семи секунд, которые сошлись. Живьём восемь \"полных\" из "
                + "девяти опровергались в течение пары секунд, поэтому по "
                + "одному чтению она не делает ничего.\r\n\r\n"
                + "Передача подтверждается только чтением: ник бегуна в строке "
                + "пати, аккаунт бегуна в шапке меню, надпись ровно PROMOTE TO "
                + "LEADER, и оповещение игры \"... has become a leader of your "
                + "party\". По позиции не кликает никогда.\r\n\r\n"
                + "Stop, F9, F8 и клавиша-паника отменяют её в любой момент.",
                470);
            y += Kit.ListPitch;

            // Two field rows laid out exactly like the account row above them: the caption at the left, the
            // field against the section's right edge, and into partyPinned so it steps left of the scroll
            // bar when the section grows one. No help badge on a field row - a badge sits after the ink of
            // what it hangs on, which on a right-aligned row is off the section or on top of the field; what
            // the two fields are for is in the box's own bubble above.
            Kit.Caption(s, "Runner's character (for /invite)", 0, y);
            inpRunnerChar = Kit.Input(s, right - RunnerFieldW, y, RunnerFieldW, null);
            inpRunnerChar.Text = runnerChar;
            inpRunnerChar.Inner.TextChanged += delegate { runnerChar = inpRunnerChar.Text; };
            partyPinned.Add(inpRunnerChar);
            y = Kit.Bottom(inpRunnerChar) + Kit.Gap8;

            // The one field here that is a SENTENCE and not a nick, so it gets a row of its own under its
            // caption and keeps the whole of its default in view (SayFieldW says what was measured). It is
            // not in partyPinned: it starts at the section's left edge and ends where the scroll bar begins,
            // so there is nothing for PinPartyRight to step left of.
            Control saysWhat = Kit.Caption(s, "Say in party chat", 0, y);
            y = Kit.Bottom(saysWhat) + Kit.Gap4;
            inpHandoverSay = Kit.Input(s, 0, y, SayFieldW, null);
            inpHandoverSay.Text = handoverSay == null ? HandoverSayDefault : handoverSay;
            inpHandoverSay.Inner.TextChanged += delegate { handoverSay = inpHandoverSay.Text; };
            y = Kit.Bottom(inpHandoverSay) + Kit.Gap8;

            chkAutoNextRound = Kit.Check(s, "Start the next round after leaving", 0, y);
            chkAutoNextRound.Checked = autoNextRound;
            chkAutoNextRound.CheckedChanged += delegate
            {
                autoNextRound = chkAutoNextRound.Checked;
                SyncNextRoundRow();
            };
            numNextRoundMinutes = Kit.Numeric(s, right - Kit.FieldW, y, Kit.FieldW, 0, NextRoundMinutesMax, 1);
            numNextRoundMinutes.Value = nextRoundMinutes;
            numNextRoundMinutes.ValueChanged += delegate { nextRoundMinutes = numNextRoundMinutes.Value; };
            partyPinned.Add(numNextRoundMinutes);
            Kit.Help(s, chkAutoNextRound,
                "Передал пати и вышел - через сколько минут начинать следующий "
                + "набор. По умолчанию выключено.\r\n\r\n"
                + "Минуты настоящие, по часам, а не \"пока игра впереди\": ты в "
                + "это время не за игрой, и \"через 4 минуты\" должно значить "
                + "четыре минуты.\r\n\r\n"
                + "0 минут - начать сразу после выхода из пати.\r\n\r\n"
                + "Пока идёт отсчёт, он виден на планке и в строке пати в "
                + "оверлее. Stop, F9, F8, клавиша-паника, загрузка профиля и "
                + "закрытие окна его ОТМЕНЯЮТ: стоп - значит стоп. Твой Start, "
                + "нажатый во время отсчёта, отменяет его и открывает круг "
                + "сразу.\r\n\r\n"
                + "Отсчёт не переживает перезапуск программы: закрыл окно - "
                + "отсчёта нет.",
                470);
            SyncNextRoundRow();
            y = Kit.Bottom(numNextRoundMinutes) + Kit.Gap8;
        }

        // The two fields of the handover, in the bubble of the box that needs them - a right-aligned field
        // row has nowhere to put a badge of its own.
        private const string HandoverFieldsHelp =
            "НИК ПЕРСОНАЖА - тот, что стоит в строке пати и в оповещениях игры: "
            + "им она зовёт бегуна (/invite <ник>), по нему узнаёт его строку на "
            + "панели и его оповещение о лидерке. Это не аккаунт из поля выше - "
            + "аккаунт (Имя#1234) она читает в шапке меню участника перед кликом. "
            + "Нужны оба.\r\n\r\n"
            + "СТРОКА В ПАТИ пишется перед выходом; {runner} заменяется на ник "
            + "бегуна. Начинаться должна с % - это префикс канала пати. Пустое "
            + "поле значит \"ничего не писать\". Программа ждёт, пока игра сама "
            + "покажет эту строку в канале пати, и только потом выходит.";

        // The number box means nothing while the switch is clear, so it is not pressable then.
        private void SyncNextRoundRow()
        {
            if (numNextRoundMinutes == null) return;
            numNextRoundMinutes.Enabled = autoNextRound;
        }

    }
}
