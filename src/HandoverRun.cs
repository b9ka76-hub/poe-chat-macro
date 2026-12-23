// HandoverRun.cs - the automatic party handover, as a controller that is ticked.
//
// Core 4 of design v5 (section 10.4). It walks the table of section 7.2 row by
// row: watch the panel until the party is full, read it twice before believing
// it, ask the window to hold the run, invite the runner, wait for him, make him
// the leader by READING the menu, say so in party chat, leave - and, if the
// owner asked for it, count his minutes down and ask the window to open the
// next round.
//
// Nothing here types, clicks, reads the screen, touches the clipboard or starts
// a thread: every effect goes through IHandoverWorld, which the form
// implements. The form runs the controller on a background thread of its own:
//
//     while ((ms = run.Tick()) >= 0) Thread.Sleep(ms);
//
// so the whole of this file is testable off a fake clock, and a limit is never
// a sleep: it is a time checked between ticks.
//
// Three things this file is written to KEEP, because the window above it is
// built on them:
//
//   D2  Finished stays FALSE and Token keeps its value through
//       NextRoundWaiting. That is what makes the form's
//       HandoverRunning() (= handoverRun != null && !handoverRun.Finished) true
//       while the countdown ticks, so Stop, F9, F8, the panic key, a profile
//       load and closing all still reach the run and kill the countdown. A stop
//       means stop. (Keyed on "committed" instead, every one of those branches
//       is dead here - that was blocker B-2.)
//
//   D3  IHandoverWorld.StartNextRound is VOID on purpose. The run cannot hear
//       whether the form opened the round or refused it, so a refusal is the
//       form's to journal and is never turned into a Failed run here.
//
//   M-4 The countdown starts at the CONFIRMED leave - the notice or the System
//       line in Client.txt - and at nothing else. The empty-panel reading taken
//       beside it is journalled as corroboration, never a second gate: it reads
//       the same for a zone load as for a leave, and the owner counts his
//       minutes from the moment he left.
//
// Time: every limit of a step counts OBSERVABLE time only - time with the game
// in front and typing not held (GameInFront && !TypingHeld). The next-round
// countdown is the one exception and runs on the wall clock, because "через 4
// минуты" has to mean four real minutes while he is away from the game.
//
// Cancel and panic are checked at the start of every Tick, inside every wait,
// and inside the click block immediately before the right-click and again
// immediately before the promote click. Ended is called exactly once per run.
// After the promote click nothing is withdrawn on a time limit: the party line
// and /leave wait until they are typed or until he cancels.
//
// Privacy: nothing read off the screen or out of the log is journalled by name.
// Shapes and counts only.

using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    internal enum HandoverStep
    {
        Off, NotReady, Watching, Checking, Committing, Inviting, RunnerComing, Promoting,
        Leader, Announcing, Leaving, Done, NextRoundWaiting, Failed
    }

    internal enum HandoverPhase { BeforeClick, AfterClick }

    internal enum HandoverWhy
    {
        None, StoppedByOwner, Panic, Closing, RunStopped, NoSeat, PartyChanged, InviteNotTyped,
        RunnerOffline, NoSuchRunner, RunnerBusy, RunnerIgnoresYou, CrossplayBlocked,
        PartyFullForRunner, RunnerDidNotJoin, NamesUnreadable, NoticesNotReadable, RunnerNotOnPanel,
        MenuNotOpened, PromoteNotFound, WrongMenu, InputBusy, RateLimited, NotLeader, NotInParty,
        LeaderNotConfirmed, WrongLeader, NotAnnounced, DidNotLeave, StoppedByOwnerAfterClick, Error
    }

    // What the overlay's strip, the rail and the journal read. Published whole
    // on every change: the run never writes to an instance it has handed out,
    // so any thread may read the current one without a lock.
    internal sealed class HandoverView
    {
        public HandoverStep Step;
        public HandoverWhy Why;
        public HandoverPhase Phase;
        public DateTime Since;            // when the step began
        public double Waited;             // observable seconds in the step
        public bool WaitingForGame;
        public bool Held;
        public string NotReady = "";      // what is missing; "" when nothing is
        public string Detail = "";        // one line, for the journal and the phone
        public int NextRoundIn = -1;      // whole seconds left on the countdown, -1 = none
    }

    internal sealed class HandoverSettings
    {
        public string RunnerChar = "";
        public string RunnerAccount = "";
        public string Say = "";
        public int Slots = 4;
        public bool NextRound;
        public int NextRoundMinutes;              // wall-clock minutes after leaving; 0 = at once
        public int ReinviteBusyEveryMs = 30000;   // Q4 (b)
        public int ReinviteBusyForMs = 600000;
        public bool ShortPartyHandsOver;          // Q5 (a) = false: a buyer leaving gives the round back
        public int RunnerWaitMs = 120000;         // Q12 (c)

        // The old «передача лидерства» button, with the automatic box CLEAR: promote the runner and stop
        // there. Q6 (a) is about the box TICKED ("the manual button does promote, say and leave"), so with
        // it clear the button must do what it always did and no more - it never invited anybody, never
        // wrote in party chat and never left the party, and it never needed a round to be running. The run
        // then starts at the promote, skips the watch, the commit and the invite, and ends at the leader
        // notice. Everything else about it is the automatic run: the same reading, the same two clicks
        // inside the sender's input lease, the same cancel and panic checks.
        public bool PromoteOnly;

        // "" when the settings themselves are ready, else the FIRST missing
        // item of 7.1 rows 2-5, in the owner's own words. Rows 1 and 6-10 (the
        // box, the eyes, the screen, the log, Manual mode, the window's own
        // place) are the form's to check: this core cannot see them.
        public static string Ready(HandoverSettings s)
        {
            if (s == null) return "нет настроек";
            if (Trim(s.RunnerAccount).Length == 0) return "нет аккаунта бегуна";
            string ch = Trim(s.RunnerChar);
            // The by-hand press works from the ACCOUNT alone, as it did at 1.15.0. An updated 1.15.0
            // profile has no RunnerChar key at all and NormaliseInvite leaves it "", so requiring one here
            // refused the «Передать пати» he had always pressed - after AfterSwitchToGame, with him already
            // in the game, and into the Decisions feed where the rail says «Ожидание» and the strip carries
            // no handover item. Without a character the run finds his row by the one thing it can still
            // read, the ACCOUNT in the menu header, exactly as the old button did. The character is kept as
            // the better path - one right-click instead of up to six - and the automatic run still demands
            // it, because /invite, the panel row and the leader notice are all by character.
            //
            // The order of these rows is deliberate and is pinned by a test: the account comes first.
            if (ch.Length == 0 && !s.PromoteOnly) return "нет ника бегуна";
            if (ch.Length > 0 && !InviteNotice.LooksLikeAName(ch)) return "ник бегуна не похож на ник";
            // A promote-only press waits for nothing and says nothing, so the two rows that are about the
            // WATCH and about the party line cannot refuse it: refusing a bare promote because the next
            // round's line has a typo is not what the button ever did.
            if (s.PromoteOnly) return "";
            if (s.Slots < 1) return "мест в пати не задано";
            if (s.Slots > 4) return "мест в пати больше четырёх";
            if (SayLine(s.Say, ch) == null) return "строка в пати не годится";
            return "";
        }

        // "" = say nothing (the step is skipped), the line to type, or null when
        // the owner wrote something the game would not take as a party line.
        public static string SayLine(string raw, string runnerChar)
        {
            if (raw == null) return "";
            string line = Flatten(raw);
            if (line.Length == 0) return "";
            line = line.Replace("{runner}", Trim(runnerChar));
            if (line.Length == 0) return "";
            if (line[0] != '%') return null;
            if (line.StartsWith("%/", StringComparison.Ordinal)) return null;
            if (line.Length > 200) return null;
            return line;
        }

        private static string Trim(string s) { return s == null ? "" : s.Trim(); }

        // One line out of however many the owner typed: every run of blanks
        // becomes one space, the ends are dropped.
        private static string Flatten(string raw)
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder(raw.Length);
            bool gap = false;
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '\r' || c == '\n' || c == '\t' || c == ' ') { gap = sb.Length > 0; continue; }
                if (gap) { sb.Append(' '); gap = false; }
                sb.Append(c);
            }
            return sb.ToString();
        }
    }

    // Everything the controller may do to the world outside it. The form
    // implements this over the one sender, the eyes and its own UI thread.
    internal interface IHandoverWorld
    {
        DateTime Now { get; }
        bool GameInFront();
        bool TypingHeld();
        bool PanicDown();
        RowsReading ReadRows(bool names);
        NoticeReading ReadNotices();
        List<FeedParse> TakeHeard();

        // The run's OWN token, for exactly the reason Withdraw below takes one. Keyed on whatever run the
        // window currently holds, a line decided by a run the window has already let go is posted under the
        // NEW run's owner - eligible, typed in the round he has just opened, and beyond the reach of the
        // old run's Withdraw(token). The window answers null for a token that is not the run it holds, and
        // a null reads as Refused, which is the clean give-up this already expects.
        LineTicket Say(object token, string line);

        // The run's OWN token, not "whatever run the window is holding": the window lets a cancelled run go
        // at once (V8), so by the time the controller's tick reaches its own withdraw there may be no
        // current run to read a token off - and a withdraw keyed on that read is a no-op exactly when it
        // matters most, after a Stop. Withdrawing by token can never touch another run's lines either.
        void Withdraw(object token, string why);
        InputLease EnterInput(int timeoutMs);
        bool RightClick(int x, int y, out string error);
        PromoteAim Aim(int x, int y);
        bool Click(int x, int y, out string error);
        void Escape();
        void CursorBack();
        void Keep(string why);
        void Journal(string line);
        void Commit(object token);
        void Ended(object token, HandoverView end);

        // The countdown fired. Posted to the UI thread; the form checks the
        // token and makes its ONE core call, StartCycle(cursor0, auto: true).
        // VOID on purpose: the run cannot hear a refusal, so a refusal is the
        // form's to journal and never a Failed run here (D3).
        void StartNextRound(object token);
    }

    internal sealed class HandoverRun
    {
        public const int ReadEveryMs = 2000, FullApartMs = 7000, ChangedApartMs = 7000, InputRetryMs = 500,
                         AckMs = 5000, TypedMs = 20000, InviteAnswerMs = 5000, RunnerMs = 120000,
                         InputWaitMs = 10000, LeaderMs = 5000, LeaderPollMs = 500, EchoMs = 15000,
                         LeftMs = 10000, LeftApartMs = 1000, UnreadNamesShown = 5, PhonePingMs = 20000,
                         NextRoundTickMs = 1000, UndoWaitMs = 1000;

        // Added by the builder: how long to wait before looking again at a wait
        // that is NOT a reading - a ticket's state, a line heard, the window's
        // answer to Commit. The design fixes every reading interval and every
        // limit and leaves this one open.
        private const int WaitTickMs = 500;

        private readonly IHandoverWorld world;
        private readonly HandoverSettings cfg;
        private readonly object tokenValue;
        private readonly string say;              // "" = say nothing
        private readonly string sayEcho;          // the same line as the GAME echoes it: no channel marker
        private readonly string missing;          // "" = the settings are ready
        private readonly bool byAccountAlone;     // the by-hand press from a profile with no RunnerChar
        private readonly object gate = new object();

        private volatile HandoverView view;
        private volatile bool finished;

        // Written by any thread under the gate, read on the controller's.
        private bool cancelAsked;
        private HandoverWhy cancelWhy;
        private string cancelDetail = "";
        private bool ackSeen, ackOk;
        private string ackWhy = "";

        // The controller's own state. Touched on its thread only.
        private HandoverStep step;
        private HandoverPhase phase;
        private DateTime stepSince, lastTickAt, nextReadAt;
        private double stepWaited, markWaited;    // observable milliseconds
        private bool lastSeen, inFront, held;
        private int noticesThisRound, unreadReadings, noSeatSeen;
        private bool namesUnreadable;
        private RowsReading firstFull, lastShort;
        private bool runnerWasIn, rightClicked, clicked, menuRetried, endedCalled, pinged;
        private int leaderNamed, leaderAny, youLeftBefore;
        private PartyRow menuRow;                 // the row whose menu is open now
        private readonly List<int> triedSlots = new List<int>();   // slots whose menu named somebody else
        private LineTicket invite, said, leave;
        private DateTime invitedFirstAt, inviteTypedAt, sayTypedAt, leaveTypedAt, nextReinviteAt, dueAt;
        private ReplyKind reply;
        private bool heardLeft, heardEcho;
        private int knownMembers;
        private readonly List<string> knownRows = new List<string>();

        public HandoverRun(IHandoverWorld world, HandoverSettings settings, object token, DateTime now)
        {
            if (world == null) throw new ArgumentNullException("world");
            this.world = world;
            cfg = settings ?? new HandoverSettings();
            tokenValue = token;
            string line = HandoverSettings.SayLine(cfg.Say, cfg.RunnerChar);
            say = line == null ? "" : line;
            // What the GAME will show, which is not what we type. The leading `%` is the channel prefix the
            // chat box eats; ChatLog reads it as the channel and hands the text on without it ("%Name: text"
            // -> Channel Party, Text "text"). Comparing the typed line whole could therefore never match a
            // real log line, and the step would always end NotAnnounced after fifteen seconds.
            sayEcho = say.Length > 0 && say[0] == '%' ? say.Substring(1) : say;
            missing = HandoverSettings.Ready(cfg);
            // 1.15.0's button, read back: the account alone. Only a promote-only press may run this way -
            // Ready refuses an automatic run without a character, which /invite, the panel row and the
            // leader notice all need by name.
            byAccountAlone = cfg.PromoteOnly
                && (cfg.RunnerChar == null || cfg.RunnerChar.Trim().Length == 0);
            phase = HandoverPhase.BeforeClick;
            // A promote-only press starts AT the promote: it was asked for by hand, for the party that is
            // on the panel this second, so there is nothing to watch for and nothing to hold.
            step = missing.Length > 0
                ? HandoverStep.NotReady
                : (cfg.PromoteOnly ? HandoverStep.Promoting : HandoverStep.Watching);
            stepSince = now;
            lastTickAt = now;
            nextReadAt = now;
            view = Build(step, HandoverWhy.None,
                step == HandoverStep.NotReady ? "not ready: " + missing
                    : (cfg.PromoteOnly ? "making the runner leader" : "watching for a full party"), -1);
        }

        public HandoverView View { get { return view; } }

        public object Token { get { return tokenValue; } }

        // False until the run has really ended - and, by D2, still false all the
        // way through NextRoundWaiting, while the countdown ticks.
        public bool Finished { get { return finished; } }

        /// <summary>Any thread, any number of times: the first one wins.</summary>
        public void Cancel(HandoverWhy why, string detail)
        {
            lock (gate)
            {
                if (cancelAsked) return;
                cancelAsked = true;
                cancelWhy = why == HandoverWhy.None ? HandoverWhy.StoppedByOwner : why;
                cancelDetail = detail == null ? "" : detail;
            }
        }

        /// <summary>The window's answer to Commit.</summary>
        public void Acked(bool ok, string why)
        {
            lock (gate)
            {
                if (ackSeen) return;
                ackSeen = true;
                ackOk = ok;
                ackWhy = why == null ? "" : why;
            }
        }

        /// <summary>Milliseconds until the next tick is wanted; -1 when the run is over.</summary>
        public int Tick()
        {
            if (finished) return -1;
            try { return Walk(); }
            catch (Exception ex) { return Crashed(ex); }
        }

        // Every ReplyKind the game can answer an /invite with maps to exactly
        // one Why (I6). The enum of 10.4 has no NoCharacterGiven - readiness
        // makes it unreachable - so it reports as NoSuchRunner.
        internal static HandoverWhy WhyOf(ReplyKind kind)
        {
            switch (kind)
            {
                case ReplyKind.PartyFull: return HandoverWhy.PartyFullForRunner;
                case ReplyKind.AlreadyInParty: return HandoverWhy.RunnerBusy;
                case ReplyKind.NotOnline: return HandoverWhy.RunnerOffline;
                case ReplyKind.NoSuchCharacter: return HandoverWhy.NoSuchRunner;
                case ReplyKind.NoCharacterGiven: return HandoverWhy.NoSuchRunner;
                case ReplyKind.Ignored: return HandoverWhy.RunnerIgnoresYou;
                case ReplyKind.CrossplayBlocked: return HandoverWhy.CrossplayBlocked;
                case ReplyKind.RateLimited: return HandoverWhy.RateLimited;
                case ReplyKind.NotInParty: return HandoverWhy.NotInParty;
                case ReplyKind.NotLeader: return HandoverWhy.NotLeader;
                default: return HandoverWhy.None;
            }
        }

        // ================================================================ the walk

        private int Walk()
        {
            DateTime now = world.Now;
            double gone = (now - lastTickAt).TotalMilliseconds;
            if (gone > 0 && lastSeen) { stepWaited += gone; markWaited += gone; }
            lastTickAt = now;
            inFront = world.GameInFront();
            held = world.TypingHeld();
            lastSeen = inFront && !held;

            bool panic = world.PanicDown();
            HandoverWhy why;
            string detail;
            if (TakeCancel(out why, out detail)) return Cancelled(why, detail, now);
            if (panic) return Cancelled(HandoverWhy.Panic, "panic key", now);

            switch (step)
            {
                case HandoverStep.NotReady:
                    world.Journal("handover not ready: " + missing);
                    return Stop(Build(HandoverStep.NotReady, HandoverWhy.None, "not ready: " + missing, -1), true);
                case HandoverStep.Watching: return Watch(now);
                case HandoverStep.Checking: return Check(now);
                case HandoverStep.Committing: return Committed(now);
                case HandoverStep.Inviting: return Inviting(now);
                case HandoverStep.RunnerComing: return Coming(now);
                case HandoverStep.Promoting: return Promoting(now);
                case HandoverStep.Leader: return Leading(now);
                case HandoverStep.Announcing: return Saying(now);
                case HandoverStep.Leaving: return Going(now);
                case HandoverStep.NextRoundWaiting: return Counting(now);
                default:
                    return Stop(Build(step, HandoverWhy.Error, "handover reached " + step, -1), true);
            }
        }

        private int Watch(DateTime now)
        {
            Hear();
            reply = ReplyKind.None;                  // nothing is pending before the invite
            if (!lastSeen) { Show(HandoverStep.Watching, Paused()); return ReadEveryMs; }
            if (now < nextReadAt) return Due(now);
            nextReadAt = now.AddMilliseconds(ReadEveryMs);

            CountNotices(world.ReadNotices());
            RowsReading cheap = world.ReadRows(false);
            if (cheap != null && cheap.Seen == RowsSeen.Rows && cheap.Members >= cfg.Slots)
            {
                RowsReading full = world.ReadRows(true);
                Remember(full);
                if (Armed(full))
                {
                    firstFull = full;
                    world.Journal("handover party looks full (members " + Shape(full) + ")");
                    Enter(HandoverStep.Checking, now);
                    return ReadEveryMs;
                }
            }
            Show(HandoverStep.Watching, "watching for a full party");
            return ReadEveryMs;
        }

        private int Check(DateTime now)
        {
            Hear();
            if (!lastSeen) { Show(HandoverStep.Checking, Paused()); return ReadEveryMs; }
            if (now < nextReadAt) return Due(now);
            nextReadAt = now.AddMilliseconds(ReadEveryMs);

            CountNotices(world.ReadNotices());
            RowsReading again = world.ReadRows(true);
            Remember(again);
            if (!Armed(again))
            {
                world.Journal("handover full disagreed (" + Shape(again) + ")");
                firstFull = null;
                Enter(HandoverStep.Watching, now);
                return ReadEveryMs;
            }
            if (firstFull == null) { firstFull = again; Show(HandoverStep.Checking, "reading again"); return ReadEveryMs; }
            if ((again.At - firstFull.At).TotalMilliseconds < FullApartMs)
            {
                Show(HandoverStep.Checking, "reading again");
                return ReadEveryMs;
            }
            runnerWasIn = again.Find(cfg.RunnerChar) != null;
            Enter(HandoverStep.Committing, now);
            world.Journal("handover commit asked (" + Shape(again) + ")");
            world.Commit(tokenValue);
            return WaitTickMs;
        }

        private int Committed(DateTime now)
        {
            Hear();
            bool seen, ok;
            string why;
            lock (gate) { seen = ackSeen; ok = ackOk; why = ackWhy; }
            if (seen)
            {
                if (!ok) return GaveUp(HandoverWhy.RunStopped, why.Length > 0 ? why : "the window refused the commit", now, true);
                world.Journal("handover committed");
                return runnerWasIn ? Gate(now) : StartInvite(now);
            }
            if (stepWaited >= AckMs) return GaveUp(HandoverWhy.RunStopped, "no answer from the window", now, true);
            return WaitTickMs;
        }

        private int StartInvite(DateTime now)
        {
            Enter(HandoverStep.Inviting, now);
            invitedFirstAt = now;
            PostInvite();
            return WaitTickMs;
        }

        private void PostInvite()
        {
            invite = world.Say(tokenValue, "/invite " + cfg.RunnerChar.Trim());
            inviteTypedAt = DateTime.MinValue;
            markWaited = 0;
            nextReinviteAt = DateTime.MinValue;
            world.Journal("handover invite queued");
            Show(HandoverStep.Inviting, "calling the runner");
        }

        private int Inviting(DateTime now)
        {
            Hear();
            int stop = TakeReply(now);
            if (stop != 0) return stop;

            TicketState st = StateOf(invite);
            if (st == TicketState.Typed && inviteTypedAt == DateTime.MinValue)
            {
                inviteTypedAt = now;
                markWaited = 0;
                world.Journal("handover invite typed");
            }
            else if (Dead(st)) return GaveUp(HandoverWhy.InviteNotTyped, "the invite was " + st, now, true);

            if (inviteTypedAt == DateTime.MinValue)
            {
                if (markWaited >= TypedMs) return GaveUp(HandoverWhy.InviteNotTyped, "not typed in time", now, true);
                Show(HandoverStep.Inviting, lastSeen ? "calling the runner" : Paused());
                return WaitTickMs;
            }

            if (lastSeen)
            {
                NoticeReading nr = world.ReadNotices();
                CountNotices(nr);
                if (nr != null && nr.Count(NoticeKind.Invited, cfg.RunnerChar) > 0)
                {
                    world.Journal("handover invite notice read");
                    return Waiting(now);
                }
            }
            // While a re-invite is pending the run stays here: the runner is in
            // another party and the 30 s window is the wait (Q4 (b)).
            if (nextReinviteAt != DateTime.MinValue)
            {
                if (now >= nextReinviteAt) PostInvite();
                else Show(HandoverStep.Inviting, "the runner is in another party");
                return WaitTickMs;
            }
            if (markWaited >= InviteAnswerMs) return Waiting(now);
            Show(HandoverStep.Inviting, "calling the runner");
            return WaitTickMs;
        }

        private int Waiting(DateTime now)
        {
            Enter(HandoverStep.RunnerComing, now);
            return ReadEveryMs;
        }

        private int Coming(DateTime now)
        {
            Hear();
            int stop = TakeReply(now);
            if (stop != 0) return stop;
            if (stepWaited >= Math.Max(1000, cfg.RunnerWaitMs))
                return GaveUp(HandoverWhy.RunnerDidNotJoin, "the runner did not come", now, true);
            if (!lastSeen) { Show(HandoverStep.RunnerComing, Paused()); return ReadEveryMs; }
            if (now < nextReadAt) return Due(now);
            nextReadAt = now.AddMilliseconds(ReadEveryMs);

            NoticeReading nr = world.ReadNotices();
            CountNotices(nr);
            if (LeftNotice(nr) && !cfg.ShortPartyHandsOver)
                return GaveUp(HandoverWhy.PartyChanged, "a member left the party", now, true);

            RowsReading r = world.ReadRows(true);
            Remember(r);
            if (r == null || r.Seen == RowsSeen.CannotSee || (r.Seen == RowsSeen.None && knownMembers >= cfg.Slots))
            {
                world.Journal("handover cannot see the panel (" + Shape(r) + ")");
                Show(HandoverStep.RunnerComing, "cannot see the panel");
                return ReadEveryMs;
            }
            if (r.Find(cfg.RunnerChar) != null)
            {
                world.Journal("handover sees the runner on the panel");
                return Gate(now);
            }
            if (r.Members >= 5)
            {
                noSeatSeen++;
                if (noSeatSeen >= 2) return GaveUp(HandoverWhy.NoSeat, "no seat for the runner", now, true);
            }
            else noSeatSeen = 0;

            if (WentShort(r))
            {
                if (lastShort == null) lastShort = r;
                else if ((r.At - lastShort.At).TotalMilliseconds >= ChangedApartMs && Quiet()
                         && !cfg.ShortPartyHandsOver)
                    return GaveUp(HandoverWhy.PartyChanged, "the party went short twice over", now, true);
            }
            else lastShort = null;

            Show(HandoverStep.RunnerComing, "waiting for the runner");
            return ReadEveryMs;
        }

        // Gate step 7: at least one party notice parsed THIS round before any
        // click. The buyers' "joined" notices of the watch count, so an alt-tab
        // cannot fail it (I3).
        private int Gate(DateTime now)
        {
            Enter(HandoverStep.Promoting, now);
            if (noticesThisRound == 0 && lastSeen) CountNotices(world.ReadNotices());
            if (noticesThisRound == 0)
                return GaveUp(HandoverWhy.NoticesNotReadable, "no party notice was read this round", now, true);
            return InputRetryMs;
        }

        private int Promoting(DateTime now)
        {
            Hear();
            if (!lastSeen) { Show(HandoverStep.Promoting, Paused()); return InputRetryMs; }
            InputLease lease = world.EnterInput(InputWaitMs);
            try
            {
                if (lease == null || !lease.Ok)
                {
                    if (stepWaited >= InputWaitMs)
                        return GaveUp(HandoverWhy.InputBusy, lease == null ? "no lease" : lease.Why, now, true);
                    Show(HandoverStep.Promoting, "the typing is busy");
                    return InputRetryMs;
                }
                return Clicking(now);
            }
            finally { if (lease != null) lease.Dispose(); }
        }

        // Inside the lease, so no chat line and no other click can come between
        // the right-click and the click.
        private int Clicking(DateTime now)
        {
            int stop = StoppingInside(now);
            if (stop != 0) return stop;

            RowsReading r = world.ReadRows(true);
            Remember(r);
            // By character when we have one. Without one - the by-hand press from a 1.15.0 profile - by the
            // ACCOUNT in the menu header instead: the rows are tried one per tick, each struck off when its
            // menu names somebody else, and the click still only ever goes where a menu naming the runner's
            // own account was READ. That is the same proof the named path rests on; what it costs is up to
            // six right-clicks instead of one.
            PartyRow row = r == null ? null : (byAccountAlone ? NextUntriedRow(r) : r.Find(cfg.RunnerChar));
            if (row == null)
                return GaveUp(HandoverWhy.RunnerNotOnPanel,
                              byAccountAlone
                                  ? "no row left whose menu names the runner's account (" + triedSlots.Count
                                    + " tried)"
                                  : "the runner is not on this reading", now, true);
            menuRow = row;
            // The runner IS a member on this reading (row != null above), so the
            // threshold here is Slots-1 buyers - the arm rule read back, not
            // whatever the arm happened to see (WentShort / BuyersWanted).
            //
            // A promote-only press is not asked of a full party at all: the owner presses the button for
            // whatever party is in front of him, which is what the old by-hand button did, so "the party
            // went short" is not a thing that can be true of it.
            if (!cfg.PromoteOnly && !cfg.ShortPartyHandsOver && WentShort(r))
                return GaveUp(HandoverWhy.PartyChanged, "the party went short before the click", now, true);

            string error;
            if (!world.RightClick(row.ClickX, row.ClickY, out error))
                return GaveUp(HandoverWhy.MenuNotOpened, error, now, true);
            rightClicked = true;

            PromoteAim aim = world.Aim(row.ClickX, row.ClickY);
            if (aim == null || !aim.Found) return NoAim(aim, now);
            if (!SameName(aim.Who, cfg.RunnerAccount)) return NotHisMenu(now);

            stop = StoppingInside(now);
            if (stop != 0) return stop;

            // The counts are taken HERE, immediately before the click: Aim's own
            // search takes seconds, and a notice that arrives while it looks is
            // not the answer to our click (I5).
            NoticeReading before = world.ReadNotices();
            CountNotices(before);

            // And they are taken off a reading that covered the WHOLE stack, or not at all. A refusal
            // (Seen false) and a reading short of a row both answer Count(...) with 0, exactly as a
            // readable empty stack does - so a leader plate that was ALREADY on the stack would confirm a
            // click that changed nothing, and the run would announce «платите <бегуну>» to four paying
            // buyers and type /leave on a party whose leader never changed. Seen alone is not the test:
            // Read sets it as soon as one band of eight comes back (NoticeReading.Whole says why).
            //
            // A refusal is also EVIDENCE, and the cheapest kind: the band reads blind exactly when the
            // game is not in front. So this is a wait, not a failure - the step keeps its own ten
            // observable seconds (the same budget the lease above gets) and only then gives up.
            if (before == null || !before.Whole)
            {
                string stack = Shape(before);
                if (stepWaited >= InputWaitMs)
                    return GaveUp(HandoverWhy.NoticesNotReadable,
                                  "the notice stack never read whole before the click (" + stack + ")", now, true);
                world.Journal("handover notice baseline refused (" + stack + ")");
                Show(HandoverStep.Promoting, "reading the notices again");
                return InputRetryMs;
            }

            // The read above was measured at 338-700 ms on the owner's own frames, and the click below is
            // an absolute ClickAt with no front test of its own: ask for the game once more, or the click
            // is the first thing to notice he alt-tabbed and it lands in whatever window is in front now.
            stop = StoppingInside(now);
            if (stop != 0) return stop;

            leaderNamed = before.Count(NoticeKind.BecameLeader, cfg.RunnerChar);
            leaderAny = before.Count(NoticeKind.BecameLeader, "");

            if (!world.Click(aim.ClickX, aim.ClickY, out error))
                return GaveUp(HandoverWhy.Error, "the promote click failed: " + error, now, true);
            clicked = true;
            phase = HandoverPhase.AfterClick;
            world.Journal("handover promote clicked");
            Enter(HandoverStep.Leader, now);
            return LeaderPollMs;
        }

        private int NoAim(PromoteAim aim, DateTime now)
        {
            string who = aim == null || aim.Who == null ? "" : aim.Who;
            // NOT aim.Reason: Promote builds it out of the menu as it READ it -
            // the header account and the second frame's text are quoted into it
            // (Promote.cs:274, :295, :320) - and both exits below reach the
            // journal (the retry line here, the detail of GaveUp). Shape and
            // counts only, like Shape(RowsReading) (the invariant at the top).
            string shape = Shape(aim);
            if (who.Length > 0 && !SameName(who, cfg.RunnerAccount)) return NotHisMenu(now);
            if (!menuRetried)
            {
                menuRetried = true;
                if (world.GameInFront() && !world.PanicDown()) world.Escape();
                rightClicked = false;                 // our own menu is closed again
                world.Journal("handover menu retry (" + shape + ")");
                return InputRetryMs;
            }
            return GaveUp(HandoverWhy.PromoteNotFound, shape, now, true);
        }

        // The menu names another account. With the runner's CHARACTER known that is the end of the run: the
        // row was found by that very name, so a menu naming somebody else means the panel and the menu
        // disagree about who sits there and nothing may be clicked. Asked by the ACCOUNT alone there is
        // nothing wrong - reading the header is how the row is identified at all - so this row is struck
        // off, our own menu is closed (we are inside the lease here, so the Escape is gated) and the next
        // row is tried on the next tick.
        private int NotHisMenu(DateTime now)
        {
            if (!byAccountAlone)
                return GaveUp(HandoverWhy.WrongMenu, "the menu names another account", now, true);

            if (menuRow != null) triedSlots.Add(menuRow.Slot);
            if (world.GameInFront() && !world.PanicDown()) world.Escape();
            rightClicked = false;                      // our own menu is closed again
            menuRetried = false;                       // the next row gets its own retry
            world.Journal("handover menu belongs to another member (" + triedSlots.Count + " row(s) tried)");
            Show(HandoverStep.Promoting, "looking for the runner's row");
            return InputRetryMs;
        }

        // The next member row nobody has tried yet, top to bottom. A row with no readable name is tried
        // like any other: by account alone the name on the panel decides nothing.
        private PartyRow NextUntriedRow(RowsReading r)
        {
            for (int i = 0; i < r.Rows.Length; i++)
            {
                PartyRow row = r.Rows[i];
                if (!row.Member) continue;
                if (triedSlots.Contains(row.Slot)) continue;
                return row;
            }
            return null;
        }

        private int Leading(DateTime now)
        {
            Hear();
            if (!lastSeen) { Show(HandoverStep.Leader, Paused()); return LeaderPollMs; }
            if (now < nextReadAt) return Due(now);
            nextReadAt = now.AddMilliseconds(LeaderPollMs);

            // By character when we have one. Asked by the account alone (1.15.0's button) RunnerChar is "",
            // which Count reads as "anybody" - so what confirms the promote there is A new leader plate,
            // which is precisely what the old button confirmed on, and the WrongLeader branch below cannot
            // fire because nothing on the stack says the account. Who the lead went TO is still proven, one
            // step earlier and more strongly: the click only ever went into a menu whose header was READ to
            // name the runner's own account.
            NoticeReading nr = world.ReadNotices();
            CountNotices(nr);
            if (nr != null && nr.Count(NoticeKind.BecameLeader, cfg.RunnerChar) > leaderNamed)
            {
                world.Journal("handover leader confirmed");
                return StartSay(now);
            }
            if (nr != null && nr.Count(NoticeKind.BecameLeader, "") > leaderAny)
                return GaveUp(HandoverWhy.WrongLeader, "a leader notice names somebody else", now, false);
            if (stepWaited >= LeaderMs)
                return GaveUp(HandoverWhy.LeaderNotConfirmed, "no leader notice", now, false);
            Show(HandoverStep.Leader, "waiting for the leader notice");
            return LeaderPollMs;
        }

        private int StartSay(DateTime now)
        {
            // The old button's whole job, done: the runner is leader and the game said so. It never wrote
            // in party chat and never left the party, so with the automatic box clear neither does this.
            if (cfg.PromoteOnly)
            {
                HandoverView done = Build(HandoverStep.Done, HandoverWhy.None, "лидерка передана", -1);
                view = done;
                endedCalled = true;
                world.Ended(tokenValue, done);
                world.Journal("handover promoted only: the automatic box is clear, so nothing is said and "
                    + "the party is not left");
                finished = true;
                return -1;
            }
            if (say.Length == 0)
            {
                world.Journal("handover says nothing (the line is empty)");
                return StartLeave(now);
            }
            Enter(HandoverStep.Announcing, now);
            said = world.Say(tokenValue, say);
            sayTypedAt = DateTime.MinValue;
            pinged = false;
            return WaitTickMs;
        }

        private int Saying(DateTime now)
        {
            Hear();
            if (heardEcho) { world.Journal("handover party line echoed"); return StartLeave(now); }
            TicketState st = StateOf(said);
            if (st == TicketState.Typed && sayTypedAt == DateTime.MinValue)
            {
                sayTypedAt = now;
                markWaited = 0;
                world.Journal("handover party line typed");
            }
            else if (Dead(st)) return GaveUp(HandoverWhy.NotAnnounced, "the party line was " + st, now, false);
            if (sayTypedAt != DateTime.MinValue && markWaited >= EchoMs)
                return GaveUp(HandoverWhy.NotAnnounced, "no echo in the party channel", now, false);
            if (sayTypedAt == DateTime.MinValue) return Waits(HandoverStep.Announcing, now);
            Show(HandoverStep.Announcing, "writing to the party");
            return WaitTickMs;
        }

        private int StartLeave(DateTime now)
        {
            Enter(HandoverStep.Leaving, now);
            heardLeft = false;
            // The same baseline the promote step takes, for the same reason: Going believed
            // Count(YouLeft) > 0 outright, so a "You have left the party." already on the stack confirmed
            // the leave on the FIRST tick - before /leave had even been typed - and started his «через 4
            // минуты» from a leave that never happened, with him still in the party. Measured from a
            // reading that covered the whole stack or not at all; when the stack cannot be read the count
            // stays 0, which is no worse than before, and the leave then rests on the game's own line.
            youLeftBefore = 0;
            if (lastSeen)
            {
                NoticeReading nr = world.ReadNotices();
                CountNotices(nr);
                if (nr != null && nr.Whole) youLeftBefore = nr.Count(NoticeKind.YouLeft, "");
            }
            leave = world.Say(tokenValue, "/leave");
            leaveTypedAt = DateTime.MinValue;
            pinged = false;
            return WaitTickMs;
        }

        private int Going(DateTime now)
        {
            Hear();
            TicketState st = StateOf(leave);
            if (st == TicketState.Typed && leaveTypedAt == DateTime.MinValue)
            {
                leaveTypedAt = now;
                markWaited = 0;
                world.Journal("handover /leave typed");
            }
            else if (Dead(st)) return GaveUp(HandoverWhy.DidNotLeave, "the /leave was " + st, now, false);

            if (heardLeft) return Left(now);
            if (lastSeen)
            {
                NoticeReading nr = world.ReadNotices();
                CountNotices(nr);
                if (nr != null && nr.Whole && nr.Count(NoticeKind.YouLeft, "") > youLeftBefore)
                    return Left(now);
            }
            if (leaveTypedAt != DateTime.MinValue && markWaited >= LeftMs)
                return GaveUp(HandoverWhy.DidNotLeave, "no confirmation of the leave", now, false);
            if (leaveTypedAt == DateTime.MinValue) return Waits(HandoverStep.Leaving, now);
            Show(HandoverStep.Leaving, "leaving the party");
            return WaitTickMs;
        }

        // The confirmed leave: the only gate Done and the countdown start from
        // (M-4). The empty-panel reading beside it is corroboration in the
        // journal, nothing more.
        private int Left(DateTime now)
        {
            if (lastSeen && leaveTypedAt != DateTime.MinValue
                && (now - leaveTypedAt).TotalMilliseconds >= LeftApartMs)
            {
                RowsReading after = world.ReadRows(true);
                world.Journal("handover left, the panel reads " + Shape(after));
            }
            HandoverView end = Build(HandoverStep.Done, HandoverWhy.None, "handover done", -1);
            view = end;
            endedCalled = true;
            world.Ended(tokenValue, end);
            world.Journal("handover done");

            if (!cfg.NextRound)
            {
                finished = true;
                return -1;
            }
            int minutes = cfg.NextRoundMinutes < 0 ? 0 : cfg.NextRoundMinutes;
            dueAt = now.AddMinutes(minutes);
            world.Journal("next round in " + Clock(minutes * 60));
            Enter(HandoverStep.NextRoundWaiting, now);
            return Counting(now);
        }

        // The countdown. Not a sleep: the time left is recomputed from the WALL
        // clock each tick and the tick itself is never longer than
        // NextRoundTickMs, so Stop, F9, F8, the panic key, a profile load and
        // closing all cancel it like any other wait. Finished stays false and
        // Token keeps its value right up to the last tick (D2).
        private int Counting(DateTime now)
        {
            double left = (dueAt - now).TotalMilliseconds;
            if (left <= 0)
            {
                world.Journal("next round starting");
                view = Build(HandoverStep.NextRoundWaiting, HandoverWhy.None, "next round starting", 0);
                world.StartNextRound(tokenValue);
                finished = true;
                return -1;
            }
            int secs = (int)Math.Ceiling(left / 1000.0);
            view = Build(HandoverStep.NextRoundWaiting, HandoverWhy.None, "next round in " + Clock(secs), secs);
            return (int)Math.Max(1, Math.Min(left, NextRoundTickMs));
        }

        // ================================================================ ends

        private bool TakeCancel(out HandoverWhy why, out string detail)
        {
            lock (gate)
            {
                why = cancelWhy;
                detail = cancelDetail;
                if (!cancelAsked) return false;
                return true;
            }
        }

        private bool CancelPending() { lock (gate) { return cancelAsked; } }

        // Inside the click block: the flag is read before the right-click and
        // again before the click, and an Escape that closes our own menu is
        // still done afterwards (V13).
        private int StoppingInside(DateTime now)
        {
            if (world.PanicDown()) return Cancelled(HandoverWhy.Panic, "panic key", now);
            HandoverWhy why;
            string detail;
            if (TakeCancel(out why, out detail)) return Cancelled(why, detail, now);
            if (!world.GameInFront() || world.TypingHeld())
            {
                Show(HandoverStep.Promoting, Paused());
                return InputRetryMs;
            }
            return 0;
        }

        private int Cancelled(HandoverWhy why, string detail, DateTime now)
        {
            if (step == HandoverStep.NextRoundWaiting || step == HandoverStep.Done)
            {
                world.Journal("next round cancelled (" + why + ")");
                return Stop(Build(HandoverStep.Done, HandoverWhy.None, "следующий набор отменён", -1), false);
            }
            if (OnlyWatching())
            {
                world.Journal("handover watch stopped (" + why + ")");
                return Stop(Build(HandoverStep.NotReady, HandoverWhy.None, "запуск остановлен", -1), true);
            }
            if (phase == HandoverPhase.BeforeClick) return GaveUp(why, detail, now, true);
            bool takesTheLines = why == HandoverWhy.Panic || why == HandoverWhy.Closing;
            return GaveUp(takesTheLines ? why : HandoverWhy.StoppedByOwnerAfterClick, detail, now, takesTheLines);
        }

        private bool OnlyWatching()
        {
            return step == HandoverStep.Off || step == HandoverStep.NotReady
                || step == HandoverStep.Watching || step == HandoverStep.Checking;
        }

        private int GaveUp(HandoverWhy why, string detail, DateTime now, bool withdraw)
        {
            if (Keeps(why)) world.Keep(why.ToString());
            if (withdraw) world.Withdraw(tokenValue, why.ToString());
            UndoTheMenu();
            string line = detail == null || detail.Length == 0 ? why.ToString() : detail;
            if (Silences(why)) line += " · silence typing until Start";
            world.Journal("handover failed " + why + " (" + phase + "): " + line);
            return Stop(Build(HandoverStep.Failed, why, line, -1), true);
        }

        // Our own right-click undone: the menu closed and the cursor put back where it was. BOTH are input
        // into the game, so both go under the sender's gate - and until now neither did. The route there:
        // the game stops being foreground between the right-click and the promote click, so the lease is
        // disposed with the menu still open; the game comes back; the sender begins a line; he presses Stop
        // or F9 inside it. The Escape then lands mid-line, the chat box closes and the rest of the line goes
        // to the game as bare keystrokes - "two things typing at once", through the one path the design let
        // an Escape out after a cancel without saying it still needs the gate.
        //
        // Refused, the menu is left open and said so: a menu nobody closed is a cosmetic leftover the next
        // right-click replaces, while an Escape into somebody's line is not. The two conditions themselves
        // are what they were - the panic key stops the Escape and never the cursor.
        private void UndoTheMenu()
        {
            bool front = world.GameInFront();
            bool escape = rightClicked && !clicked && front && !world.PanicDown();
            bool cursor = rightClicked && front;
            if (!escape && !cursor) return;

            InputLease lease = world.EnterInput(UndoWaitMs);
            try
            {
                if (lease == null || !lease.Ok)
                {
                    world.Journal("handover leaves the menu alone: the typing is busy ("
                        + (lease == null ? "no lease" : lease.Why) + ")");
                    return;
                }
                if (escape) world.Escape();
                if (cursor) world.CursorBack();
            }
            finally { if (lease != null) lease.Dispose(); }
        }

        private int Stop(HandoverView end, bool callEnded)
        {
            view = end;
            if (callEnded && !endedCalled)
            {
                endedCalled = true;
                world.Ended(tokenValue, end);
            }
            finished = true;
            return -1;
        }

        private int Crashed(Exception ex)
        {
            try { return GaveUp(HandoverWhy.Error, "handover crashed: " + ex.Message, world.Now, phase == HandoverPhase.BeforeClick); }
            catch (Exception) { finished = true; return -1; }
        }

        // A failure the owner did not ask for keeps its evidence (7.6); his own
        // stop does not.
        private static bool Keeps(HandoverWhy why)
        {
            return why != HandoverWhy.StoppedByOwner && why != HandoverWhy.StoppedByOwnerAfterClick
                && why != HandoverWhy.Panic && why != HandoverWhy.Closing;
        }

        // A dialog may be open over the chat: the form silences typing until his
        // next Start (I7). Internal, so the form's HandoverEnded asks THIS list
        // rather than keeping a copy of it - the journal word and the act it
        // promises are then one thing and cannot drift apart.
        internal static bool Silences(HandoverWhy why)
        {
            return why == HandoverWhy.LeaderNotConfirmed || why == HandoverWhy.WrongLeader
                || why == HandoverWhy.DidNotLeave;
        }

        // ================================================================ hearing

        private void Hear()
        {
            List<FeedParse> lines = world.TakeHeard();
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
            {
                FeedParse f = lines[i];
                if (f.Channel == FeedChannel.System)
                {
                    ReplyKind k = GameReply.Classify(f);
                    if (k != ReplyKind.None && reply == ReplyKind.None) reply = k;
                    Notice n;
                    if (PartyNotices.Parse(f.Text, out n) && n.Kind == NoticeKind.YouLeft) heardLeft = true;
                }
                else if (f.Channel == FeedChannel.Party && say.Length > 0 && GameReply.IsEcho(f, sayEcho, null))
                    heardEcho = true;
            }
        }

        // The game's answer to an /invite, once. Returns 0 when the run goes on.
        private int TakeReply(DateTime now)
        {
            if (reply == ReplyKind.None) return 0;
            ReplyKind k = reply;
            reply = ReplyKind.None;
            HandoverWhy why = WhyOf(k);
            if (why == HandoverWhy.None) return 0;
            if (why == HandoverWhy.RunnerBusy)
            {
                if (cfg.ReinviteBusyEveryMs > 0 && cfg.ReinviteBusyForMs > 0
                    && (now - invitedFirstAt).TotalMilliseconds < cfg.ReinviteBusyForMs)
                {
                    nextReinviteAt = now.AddMilliseconds(cfg.ReinviteBusyEveryMs);
                    if (step != HandoverStep.Inviting) Enter(HandoverStep.Inviting, now);
                    world.Journal("handover runner is busy, inviting again in "
                        + (cfg.ReinviteBusyEveryMs / 1000) + " s");
                    Show(HandoverStep.Inviting, "the runner is in another party");
                    return WaitTickMs;
                }
                return GaveUp(HandoverWhy.RunnerBusy, "the runner stayed in another party", now, true);
            }
            return GaveUp(why, "the game answered " + k, now, true);
        }

        // ================================================================ readings

        private bool Armed(RowsReading r)
        {
            if (r == null || r.Seen != RowsSeen.Rows || !r.AllNamed) return false;
            if (r.Find(cfg.RunnerChar) != null) return r.Members >= cfg.Slots;   // B1: he is already in
            return r.Others(cfg.RunnerChar) >= cfg.Slots && r.Members < 5;
        }

        // How many buyers (members that are not the runner) a reading must still
        // show for the party to count as full. The design's own line, and the arm
        // rule above read back - never "whatever the arm happened to see":
        //
        //   the runner NOT a member -> Slots      (7.2: "buyers < Slots")
        //   the runner a member     -> Slots - 1  (7.5's B1: the arm rule is
        //                              "members >= Slots with the runner among
        //                              them", i.e. a party with Slots-1 buyers -
        //                              the honest consequence of Q5 (a))
        //
        // Keyed on the reading in hand, so the two sites that ask - RunnerComing,
        // where the runner is still outside, and the pre-click check inside the
        // lease, where he is in - need no state between them and cannot drift
        // apart.
        private int BuyersWanted(RowsReading r)
        {
            return r != null && r.Find(cfg.RunnerChar) != null ? cfg.Slots - 1 : cfg.Slots;
        }

        // A reading that says the party went short. Only a reading with every
        // name read can say it: an unread name is a member who is somebody,
        // never the runner (section 6), and a panel with no rows at all is a
        // zone load or a hidden panel, never a change (7.2).
        private bool WentShort(RowsReading r)
        {
            return r != null && r.Seen == RowsSeen.Rows && r.AllNamed
                && r.Others(cfg.RunnerChar) < BuyersWanted(r);
        }

        private void Remember(RowsReading r)
        {
            if (r == null) return;
            if (r.Seen == RowsSeen.Rows)
            {
                knownMembers = r.Members;
                if (r.Rows != null)
                    for (int i = 0; i < r.Rows.Length; i++)
                    {
                        string name = r.Rows[i].Name;
                        if (name != null && !knownRows.Contains(name)) knownRows.Add(name);
                    }
            }
            NoteUnread(r);
        }

        private void NoteUnread(RowsReading r)
        {
            if (r == null || r.Seen != RowsSeen.Rows) return;
            if (r.AllNamed) { unreadReadings = 0; namesUnreadable = false; return; }
            unreadReadings++;
            if (unreadReadings >= UnreadNamesShown && !namesUnreadable)
            {
                namesUnreadable = true;
                world.Journal("handover cannot read every name (" + unreadReadings + " readings)");
            }
        }

        private void CountNotices(NoticeReading nr)
        {
            if (nr == null || !nr.Seen || nr.Notices == null) return;
            noticesThisRound += nr.Notices.Count;
        }

        // A member we had READ is gone, said by the game itself.
        private bool LeftNotice(NoticeReading nr)
        {
            if (nr == null || nr.Notices == null) return false;
            for (int i = 0; i < nr.Notices.Count; i++)
            {
                Notice n = nr.Notices[i];
                bool gone = n.Kind == NoticeKind.Left || n.Kind == NoticeKind.Kicked
                    || n.Kind == NoticeKind.TimedOut || n.Kind == NoticeKind.ChangedCharacter;
                if (!gone || n.Name == null) continue;
                if (SameName(n.Name, cfg.RunnerChar)) continue;      // the runner is not a buyer
                for (int j = 0; j < knownRows.Count; j++)
                    if (SameName(knownRows[j], n.Name)) return true;
            }
            return false;
        }

        // ================================================================ small change

        private int Due(DateTime now)
        {
            double left = (nextReadAt - now).TotalMilliseconds;
            return (int)Math.Max(1, Math.Min(left, ReadEveryMs));
        }

        // After the click a line that is not typed yet never ages and is never
        // withdrawn: it waits for the game window. The phone is told once.
        private int Waits(HandoverStep s, DateTime now)
        {
            // Wall time, not observable time: the point of the ping is that the
            // game window has been away for 20 s.
            if (!pinged && (now - stepSince).TotalMilliseconds >= PhonePingMs)
            {
                pinged = true;
                world.Journal("handover waiting for the game window: 2 строки ждут окно игры");
            }
            Show(s, pinged ? "lines are waiting for the game window" : "waiting for the game window");
            return WaitTickMs;
        }

        private bool Quiet()
        {
            return !Live(invite) && !Live(said) && !Live(leave);
        }

        private static bool Live(LineTicket t)
        {
            if (t == null) return false;
            return t.State == TicketState.Queued || t.State == TicketState.Typing;
        }

        private static TicketState StateOf(LineTicket t)
        {
            return t == null ? TicketState.Refused : t.State;
        }

        private static bool Dead(TicketState st)
        {
            return st == TicketState.Failed || st == TicketState.Stale
                || st == TicketState.Withdrawn || st == TicketState.Refused;
        }

        private static bool SameName(string a, string b)
        {
            if (a == null || b == null) return false;
            return string.Equals(a.Trim(), b.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private string Paused()
        {
            return !inFront ? "waiting for the game window" : "typing is held";
        }

        private static string Clock(int seconds)
        {
            if (seconds < 0) seconds = 0;
            return (seconds / 60) + ":" + (seconds % 60).ToString("00");
        }

        // What a reading says, without a single name in it.
        private static string Shape(RowsReading r)
        {
            if (r == null) return "no reading";
            return r.Seen + " members=" + r.Members + (r.AllNamed ? " named" : " unread");
        }

        // The same for the notice stack: how much of it came back, and how much of what came back read.
        // Never a notice's text and never a name - a notice carries another player's handle.
        private static string Shape(NoticeReading nr)
        {
            if (nr == null) return "no reading";
            return (nr.Seen ? "seen" : "blind") + " " + nr.Grabbed + "/" + nr.Rows + " rows"
                 + ", lines=" + nr.Lines + ", unreadable=" + nr.Unreadable
                 + ", notices=" + (nr.Notices == null ? 0 : nr.Notices.Count);
        }

        // The same for what the menu reader answered. Its Reason quotes the menu
        // as it was read, so only its SHAPE travels: how many rectangles were
        // read, how long the reason is, and whether a header account was read at
        // all - never the letters of either.
        private static string Shape(PromoteAim aim)
        {
            if (aim == null) return "no aim at all";
            string why = aim.Reason == null ? "" : aim.Reason;
            return "looks=" + aim.Looks + " reason=" + why.Length + " chars"
                 + (aim.Who == null || aim.Who.Length == 0 ? " no header" : " header read");
        }

        private void Enter(HandoverStep s, DateTime now)
        {
            step = s;
            stepSince = now;
            stepWaited = 0;
            markWaited = 0;
            nextReadAt = now;
            Show(s, Words(s));            // the strip and the rail see every step, not only the ones that wait
        }

        private static string Words(HandoverStep s)
        {
            switch (s)
            {
                case HandoverStep.Watching: return "watching for a full party";
                case HandoverStep.Checking: return "reading the party again";
                case HandoverStep.Committing: return "holding the run";
                case HandoverStep.Inviting: return "calling the runner";
                case HandoverStep.RunnerComing: return "waiting for the runner";
                case HandoverStep.Promoting: return "handing the leader over";
                case HandoverStep.Leader: return "waiting for the leader notice";
                case HandoverStep.Announcing: return "writing to the party";
                case HandoverStep.Leaving: return "leaving the party";
                case HandoverStep.NextRoundWaiting: return "next round pending";
                default: return s.ToString();
            }
        }

        private void Show(HandoverStep s, string detail)
        {
            view = Build(s, HandoverWhy.None, detail, -1);
        }

        private HandoverView Build(HandoverStep s, HandoverWhy why, string detail, int nextIn)
        {
            HandoverView v = new HandoverView();
            v.Step = s;
            v.Why = why;
            v.Phase = phase;
            v.Since = stepSince;
            v.Waited = stepWaited / 1000.0;
            v.WaitingForGame = !inFront;
            v.Held = held;
            v.NotReady = s == HandoverStep.NotReady ? missing : (namesUnreadable ? "не читаются ники" : "");
            v.Detail = detail == null ? "" : detail;
            v.NextRoundIn = nextIn;
            return v;
        }
    }

    // The types this file works with - LineSource, TicketState, LineTicket, InputLease,
    // RowsSeen, PartyRow, RowsReading, NoticeKind, Notice, NoticeReading, PartyNotices,
    // ReplyKind, GameReply - are declared by the sibling cores of the same design
    // (src\ChatSender.cs, src\PartyRows.cs, src\PartyNotices.cs). Until they landed this
    // file carried stand-in copies so it could be built and run on its own; they were
    // deleted, unread, the moment the real ones arrived.
}
