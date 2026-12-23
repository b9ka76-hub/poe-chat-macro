// Collector.cs - stage 2 of the payment design: the program takes the trades.
//
// Section 11 of docs\superpowers\specs\2026-12-23-payment-collection-design.md,
// as the owner corrected it on 2026-12-23 (his frames and his words are in the
// evidence note): the PROGRAM presses ACCEPT, and it may press it only when it
// has SEEN divines in the partner's half.
//
// Written exactly as src\HandoverRun.cs is, and for the same reason: a
// controller that is TICKED, over seams it is handed. Nothing here types,
// clicks, grabs the screen, touches the clipboard or starts a thread - every
// effect goes through ICollectWorld, the eyes through ITradeEyes and the item
// text through IItemReader, which the form implements over the one sender. The
// form runs it on a background thread of its own:
//
//     while ((ms = run.Tick()) >= 0) Thread.Sleep(ms);
//
// so the whole of this file is driven in tests off a fake clock, and a limit is
// never a sleep: it is a time checked between ticks.
//
// The four rules it exists to keep, in his own words:
//
//   A1  «нажимать кнопку аццепт нужно только если ты видишь что тебе положили в
//       трейд дивайны» - ACCEPT is pressed only when a cell of HIS half has been
//       read and the text named a Divine Orb. An unread cell is not a divine; a
//       reading that refused is not a divine either.
//
//   A2  CANCEL is the cautious click, not the dangerous one. «это самый не
//       опасный клик мы не тратим свои деньги» is about ACCEPT: our half is
//       empty, so accepting can only RECEIVE. The expensive mistake is
//       cancelling a trade the buyer has already paid into - so no cancel is
//       ever sent while the last reading still showed something in his half.
//       When the two rules meet (his orbs are there and nothing confirms the
//       trade) the run STOPS with the window open and says so: a window left
//       open is the owner's, and it is never closed behind his back.
//
//   A3  «аццепт это тоже говорит о том что трейд состоялся но лучше доп
//       подтверждение чатом» - the click says a trade happened and the game's
//       own `Trade accepted.` confirms it independently. Both must agree before
//       a row is credited; neither alone credits anything.
//
//   A4  «если нам кидают трейд тогда это по очереди встает на первое место» - a
//       request somebody sends US jumps the queue, is taken as soon as no window
//       is open, and a pending outgoing request is abandoned. «бывает по 3
//       трейда вряд кидают»: the pile is drained one after another, in the order
//       it arrived, and none of it is lost.
//
// And his ruling that overrides the spec: a man who has already traded is never
// sent another trade, however little he paid - his row keeps saying `2/4`, and
// it does not become a tick. (Section 11's "the row stays in the queue for the
// next round" is read as "stays incomplete and visible", not "gets another
// request"; he can still pay by sending US a trade, which the queue takes.)
//
// Time: every limit counts OBSERVABLE time only - time with the game in front
// and typing not held. Losing the game window stops the run, as the bind's
// second press and the panic key do.
//
// Privacy: nothing read off the screen or out of the clipboard is journalled.
// Shapes, counts and row numbers only - never a name the eyes read, never a
// line of item text.

using System;
using System.Collections.Generic;

namespace PoeChatMacro
{
    // =====================================================================
    // STAND-IN TYPES - DELETE THIS BLOCK WHEN src\TradeSight.cs LANDS.
    //
    // The eyes (TradeSeen, TradeCell, TradeView, ITradeEyes) and the item
    // reader (ItemText, IItemReader) are owned by the two sibling cores of this
    // same stage and are built in parallel with this file. Until they land this
    // file carries the agreed declarations verbatim, so it can be built and
    // driven on its own - exactly as HandoverRun.cs carried its siblings' types
    // before PartyRows.cs and PartyNotices.cs arrived. When src\TradeSight.cs
    // is added to the build, delete everything between this banner and the
    // "END OF THE STAND-INS" banner, unread, and change nothing else.
    // =====================================================================

    internal enum TradeSeen { Closed, Open, CannotSee }

    /// <summary>A cell of the partner's half, in screen pixels.</summary>
    internal sealed class TradeCell { public int X0, Y0, X1, Y1; }

    internal sealed class TradeView
    {
        public TradeSeen Seen;
        public string Why;                 // why CannotSee; never a player's text
        public bool OurSideEmpty;          // true ONLY when the "place items here" placeholder is present
        public TradeCell[] TheirFilled;    // cells of THEIR half that hold something; never null when Open
        public TradeCell Accept, Cancel;   // where to click; null when not found
        public string PartnerName;         // null when it could not be read - never guessed
    }

    internal interface ITradeEyes { TradeView Look(); }

    internal sealed class ItemText
    {
        public bool Unread;                // the clipboard gave nothing, twice
        public bool IsDivine;              // the text names a Divine Orb
        public int Stack;                  // the first number of "Stack Size: N/M"; 0 when unknown
        public string Why;
    }

    internal interface IItemReader { ItemText Read(TradeCell cell); }

    // ===================================================================== END OF THE STAND-INS

    /// <summary>An incoming trade-request plate: who sent it and where its ACCEPT is. The plate carries
    /// both the account and, on its second line, the character - so an incoming trade is tied to a row
    /// without guessing. Sender is the CHARACTER, because that is what the ledger holds.</summary>
    internal sealed class TradeRequest
    {
        public string Sender;
        public TradeCell Accept;
    }

    /// <summary>Who reads the request plates out of the notice area. A seam of its own, because the plate
    /// is not part of the trade window and is read by the same eyes on another band of the screen; null in
    /// the form until that reader lands, and then an empty list means "no plate" - never "cannot tell".</summary>
    internal interface ITradePlates { TradeRequest[] Read(); }

    internal enum CollectStep
    {
        NotReady, Picking, Asking, Opening, Waiting, Reading, Confirming, Cancelling, Done, Failed
    }

    internal enum CollectWhy
    {
        None, StoppedByOwner, Panic, Closing, NoGame, InputBusy, NotReady, NothingToCollect,
        NotTyped, OurSideNotEmpty, EyesRefused, NotConfirmed, NoButton, ClickFailed, Error
    }

    /// <summary>One row of the ledger as the loop needs it: who, how much, how much is in already. A
    /// snapshot - the ledger itself stays the form's, and every change travels back through
    /// ICollectWorld.Credit / Mark.</summary>
    internal sealed class CollectRow
    {
        public string Name;
        public int Price;
        public int Paid;
    }

    internal sealed class CollectSettings
    {
        public int Rounds = 3;
        public int WindowMs = 12000;       // wait for the trade window after /tradewith
        public int ItemsMs = 25000;        // wait for something to appear in his half
        public int AcceptMs = 30000;       // wait for the game's own line after a click
        public int InputWaitMs = 10000;    // wait for the sender's input lease
        public string Remind = "";         // "" = say nothing; {name} {price} {paid} {left}

        /// <summary>"" when the settings are usable, else the first thing missing, in his words.</summary>
        public static string Ready(CollectSettings s)
        {
            if (s == null) return "нет настроек";
            if (s.Rounds < 1) return "кругов не задано";
            if (s.Rounds > 20) return "кругов больше двадцати";
            if (s.WindowMs < 1000) return "нет времени ожидания окна";
            if (s.ItemsMs < 1000) return "нет времени ожидания валюты";
            if (s.AcceptMs < 1000) return "нет времени ожидания подтверждения";
            if (Collector.RemindLine(s.Remind, "Name", 1, 0) == null) return "напоминание не похоже на шёпот";
            return "";
        }
    }

    /// <summary>What the panel, the rail and the journal read. Published whole on every change: the run
    /// never writes to an instance it has handed out.</summary>
    internal sealed class CollectView
    {
        public CollectStep Step;
        public CollectWhy Why;
        public DateTime Since;
        public double Waited;              // observable seconds in the step
        public bool WaitingForGame;
        public bool Held;
        public bool WindowOpen;
        public int Round;                  // from 1
        public int Rounds;
        public int Seen;                   // divines read in the window in hand
        public bool Unread;                // a cell of it gave nothing
        public string NotReady = "";
        public string Detail = "";
    }

    /// <summary>Everything the loop may do to the world outside it. The form implements this over the one
    /// sender, the eyes and its own UI thread.</summary>
    internal interface ICollectWorld
    {
        DateTime Now { get; }
        bool GameInFront();
        bool TypingHeld();
        bool PanicDown();

        /// <summary>The request plates standing on the screen, oldest first; empty when there are none or
        /// they cannot be read. Never null.</summary>
        TradeRequest[] Requests();

        /// <summary>This plate has been clicked: drop it, so the pile cannot be taken twice.</summary>
        void TookRequest(TradeRequest request);

        List<FeedParse> TakeHeard();
        LineTicket Say(string line);
        void Withdraw(object token, string why);
        InputLease EnterInput(int timeoutMs);
        bool Click(int x, int y, out string error);
        void CursorBack();
        void Journal(string line);

        /// <summary>Divines into this row, and into no other. Called once per confirmed trade, and only
        /// when the click and the game's own line agree (A3).</summary>
        void Credit(string name, int divines);

        /// <summary>Where the row stands, for the panel and the ledger file.</summary>
        void Mark(string name, PayState state);

        void Ended(object token, CollectView end);
    }

    internal sealed class Collector
    {
        public const int ReadEveryMs = 500, WaitTickMs = 250, TypedMs = 20000, InputRetryMs = 500;

        private readonly ICollectWorld world;
        private readonly ITradeEyes eyes;
        private readonly IItemReader reader;
        private readonly CollectSettings cfg;
        private readonly object tokenValue;
        private readonly string missing;
        private readonly object gate = new object();
        private readonly Slot[] slots;

        private volatile CollectView view;
        private volatile bool finished;

        // Written by any thread under the gate, read on the controller's.
        private bool cancelAsked;
        private CollectWhy cancelWhy;
        private string cancelDetail = "";

        // The controller's own state. Touched on its thread only.
        private CollectStep step;
        private DateTime stepSince, lastTickAt, nextLookAt;
        private double stepWaited, markWaited, windowWaited;
        private bool lastSeen, inFront, held, endedCalled;
        private int round, cursor;
        private readonly List<int> queue = new List<int>();
        private int current = -1;             // the slot the window in hand belongs to, -1 = none
        private bool fromPlate;               // the window in hand was asked for by HIS plate, not by us
        private LineTicket asked;             // the /tradewith in flight
        private DateTime askedTypedAt;
        private bool heardOk, heardNo;        // the game's own two lines, not yet consumed
        private int seenSum;                  // divines read in the window in hand
        private bool seenUnread, strangerSaid;
        private string readShape = "";        // the grid as it was when it was last read
        private TradeView last;               // the newest reading

        private sealed class Slot
        {
            public string Name;
            public int Price;
            public int Paid;
            public bool Traded;               // a trade with him has been confirmed
            public bool Reminded;             // his one whisper has gone out
            public bool Complete { get { return Price > 0 && Paid >= Price; } }
        }

        public Collector(ICollectWorld world, ITradeEyes eyes, IItemReader reader, CollectSettings settings,
                         CollectRow[] rows, object token, DateTime now)
        {
            if (world == null) throw new ArgumentNullException("world");
            if (eyes == null) throw new ArgumentNullException("eyes");
            if (reader == null) throw new ArgumentNullException("reader");
            this.world = world;
            this.eyes = eyes;
            this.reader = reader;
            cfg = settings ?? new CollectSettings();
            tokenValue = token;
            slots = Take(rows);
            string why = CollectSettings.Ready(cfg);
            if (why.Length == 0 && slots.Length == 0) why = "некого собирать";
            missing = why;
            round = 1;
            step = missing.Length > 0 ? CollectStep.NotReady : CollectStep.Picking;
            stepSince = now;
            lastTickAt = now;
            nextLookAt = now;
            if (missing.Length == 0) Fill();
            view = Build(step, CollectWhy.None,
                missing.Length > 0 ? "не готово: " + missing : "сбор оплаты");
        }

        private static Slot[] Take(CollectRow[] rows)
        {
            List<Slot> list = new List<Slot>();
            if (rows == null) return list.ToArray();
            for (int i = 0; i < rows.Length; i++)
            {
                CollectRow r = rows[i];
                if (r == null || r.Name == null) continue;
                string name = r.Name.Trim();
                if (name.Length == 0 || r.Price < 1) continue;
                bool twice = false;
                for (int j = 0; j < list.Count; j++)
                    if (string.Equals(list[j].Name, name, StringComparison.OrdinalIgnoreCase)) twice = true;
                if (twice) continue;
                Slot s = new Slot();
                s.Name = name;
                s.Price = r.Price;
                s.Paid = r.Paid < 0 ? 0 : r.Paid;
                list.Add(s);
            }
            return list.ToArray();
        }

        public CollectView View { get { return view; } }

        public object Token { get { return tokenValue; } }

        public bool Finished { get { return finished; } }

        /// <summary>Any thread, any number of times: the first one wins.</summary>
        public void Cancel(CollectWhy why, string detail)
        {
            lock (gate)
            {
                if (cancelAsked) return;
                cancelAsked = true;
                cancelWhy = why == CollectWhy.None ? CollectWhy.StoppedByOwner : why;
                cancelDetail = detail == null ? "" : detail;
            }
        }

        /// <summary>Milliseconds until the next tick is wanted; -1 when the run is over.</summary>
        public int Tick()
        {
            if (finished) return -1;
            try { return Walk(); }
            catch (Exception ex) { return Crashed(ex); }
        }

        /// <summary>The one whisper an underpaid buyer gets. "" = say nothing, the line to whisper, or null
        /// when what the owner wrote is not a whisper the game would take. Static and pure, so the settings
        /// row can check it without a run.</summary>
        public static string RemindLine(string raw, string name, int price, int paid)
        {
            if (raw == null) return "";
            string line = Flatten(raw);
            if (line.Length == 0) return "";
            int left = price - paid > 0 ? price - paid : 0;
            line = line.Replace("{name}", name == null ? "" : name.Trim())
                       .Replace("{price}", price.ToString(System.Globalization.CultureInfo.InvariantCulture))
                       .Replace("{paid}", paid.ToString(System.Globalization.CultureInfo.InvariantCulture))
                       .Replace("{left}", left.ToString(System.Globalization.CultureInfo.InvariantCulture));
            if (line.Length == 0) return "";
            if (line[0] != '@') return null;                         // a reminder is a whisper or nothing
            int sp = line.IndexOf(' ');
            if (sp < 0 || sp + 1 >= line.Length) return null;        // a whisper with no words in it
            if (line.Substring(sp + 1).TrimStart().StartsWith("/", StringComparison.Ordinal)) return null;
            if (line.Length > 200) return null;
            return line;
        }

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

        // ================================================================ the walk

        private int Walk()
        {
            DateTime now = world.Now;
            double gone = (now - lastTickAt).TotalMilliseconds;
            if (gone > 0 && lastSeen) { stepWaited += gone; markWaited += gone; windowWaited += gone; }
            lastTickAt = now;
            inFront = world.GameInFront();
            held = world.TypingHeld();
            lastSeen = inFront && !held;

            bool panic = world.PanicDown();
            CollectWhy why;
            string detail;
            if (TakeCancel(out why, out detail)) return Stopped(why, detail);
            if (panic) return Stopped(CollectWhy.Panic, "panic key");
            // Losing the game window stops it, as the bind's second press does: a trade window the owner is
            // now looking at by himself is his, and nothing of ours may go on clicking into it.
            if (!inFront) return Stopped(CollectWhy.NoGame, "окно игры ушло");

            Hear();

            switch (step)
            {
                case CollectStep.NotReady:
                    world.Journal("collect not ready: " + missing);
                    return Stop(Build(CollectStep.NotReady, CollectWhy.NotReady, "не готово: " + missing), true);
                case CollectStep.Picking: return Picking(now);
                case CollectStep.Asking: return Asking(now);
                case CollectStep.Opening: return Opening(now);
                case CollectStep.Waiting: return Waiting(now);
                case CollectStep.Reading: return Reading(now);
                case CollectStep.Confirming: return Confirming(now);
                case CollectStep.Cancelling: return Cancelling(now);
                default:
                    return Stop(Build(step, CollectWhy.Error, "collect reached " + step), true);
            }
        }

        // The hub: a window in hand is taken up, then a plate, then the queue.
        private int Picking(DateTime now)
        {
            // A line heard with nothing in flight belongs to nothing: the owner's own trade in another
            // window, or an echo of the one we have already counted. It credits nobody (A3).
            heardOk = false;
            heardNo = false;

            if (!lastSeen) { Show(CollectStep.Picking, Paused()); return WaitTickMs; }
            if (now < nextLookAt) return Due(now);
            nextLookAt = now.AddMilliseconds(ReadEveryMs);

            TradeView v = Look();
            if (v.Seen == TradeSeen.CannotSee)
            {
                // Nothing of ours is open, so a blind reading costs nothing yet - but it must not go on for
                // ever: a collection that cannot see the window cannot collect.
                if (stepWaited >= Math.Max(1000, cfg.WindowMs))
                    return GaveUp(CollectWhy.EyesRefused, "окно трейда не читается");
                Show(CollectStep.Picking, "окно трейда не читается");
                return ReadEveryMs;
            }

            if (v.Seen == TradeSeen.Open)
            {
                int who = Named(v.PartnerName);
                if (who < 0)
                {
                    // His own trade with somebody the ledger does not know, or a name the eyes could not
                    // read. We touch nothing: no accept, no cancel, no credit (section 11, and the
                    // anti-goal "a payment credited to the wrong player").
                    if (!strangerSaid)
                    {
                        strangerSaid = true;
                        world.Journal("collect: a trade window it cannot attribute - left alone");
                    }
                    Show(CollectStep.Picking, "чужое окно трейда - не трогаем");
                    return ReadEveryMs;
                }
                strangerSaid = false;
                if (slots[who].Complete) { Show(CollectStep.Picking, "окно с тем, кто уже заплатил"); return ReadEveryMs; }
                return Opened(who, now);
            }

            strangerSaid = false;
            int plate = TakePlate(now);
            if (plate != 0) return plate;

            // Nobody is at the window: the next row of this round, then the next round.
            while (cursor < queue.Count)
            {
                int i = queue[cursor];
                if (Sendable(i)) return Ask(i, now);
                cursor++;
            }
            if (round >= Math.Max(1, cfg.Rounds)) return Done(now);
            round++;
            Fill();
            if (queue.Count == 0) return Done(now);
            world.Journal("collect round " + round + " of " + cfg.Rounds + ", rows " + queue.Count);
            Show(CollectStep.Picking, "круг " + round);
            return WaitTickMs;
        }

        // A4: a plate jumps the queue. Returns 0 when there was nothing to take.
        private int TakePlate(DateTime now)
        {
            TradeRequest[] rs = world.Requests();
            if (rs == null || rs.Length == 0) return 0;
            for (int i = 0; i < rs.Length; i++)
            {
                TradeRequest r = rs[i];
                if (r == null || r.Accept == null) continue;
                int who = Named(r.Sender);
                if (who < 0 || slots[who].Complete) continue;        // not in the ledger: ignored, as the design says

                // A pending outgoing request is abandoned: his trade is in front of us now.
                if (asked != null)
                {
                    world.Withdraw(tokenValue, "an incoming trade jumped the queue");
                    asked = null;
                }

                InputLease lease = world.EnterInput(cfg.InputWaitMs);
                try
                {
                    if (lease == null || !lease.Ok)
                    {
                        if (stepWaited >= Math.Max(1000, cfg.InputWaitMs))
                            return GaveUp(CollectWhy.InputBusy, lease == null ? "нет аренды ввода" : lease.Why);
                        Show(CollectStep.Picking, "печать занята");
                        return InputRetryMs;
                    }
                    int stop = StoppingInside();
                    if (stop != 0) return stop;
                    string error;
                    if (!world.Click(Mid(r.Accept, true), Mid(r.Accept, false), out error))
                        return GaveUp(CollectWhy.ClickFailed, "плашка трейда не нажалась: " + error);
                    world.TookRequest(r);
                    world.Journal("collect took an incoming trade (row " + who + ")");
                    // The window does not exist the instant the plate is clicked: wait for it, exactly as
                    // after a /tradewith. Treating its absence as "the window closed" would drop the very
                    // trade he threw at us.
                    return Await(who, now, true);
                }
                finally { if (lease != null) lease.Dispose(); }
            }
            return 0;
        }

        private int Ask(int i, DateTime now)
        {
            current = i;
            fromPlate = false;
            Enter(CollectStep.Asking, now);
            asked = world.Say("/tradewith " + slots[i].Name);
            askedTypedAt = DateTime.MinValue;
            world.Mark(slots[i].Name, PayState.RequestSent);
            world.Journal("collect asked row " + i + " (round " + round + ")");
            return WaitTickMs;
        }

        // The window is coming (our request was typed, or his plate was clicked): wait for it.
        private int Await(int who, DateTime now, bool plate)
        {
            current = who;
            asked = null;
            fromPlate = plate;
            Enter(CollectStep.Opening, now);
            windowWaited = 0;
            return ReadEveryMs;
        }

        private int Asking(DateTime now)
        {
            TicketState st = asked == null ? TicketState.Refused : asked.State;
            if (st == TicketState.Typed && askedTypedAt == DateTime.MinValue)
            {
                askedTypedAt = now;
                Enter(CollectStep.Opening, now);
                windowWaited = 0;
                return ReadEveryMs;
            }
            if (Dead(st)) return GaveUp(CollectWhy.NotTyped, "трейд не напечатан: " + st);
            if (markWaited >= TypedMs) return GaveUp(CollectWhy.NotTyped, "трейд так и не напечатан");
            Show(CollectStep.Asking, lastSeen ? "зову на трейд" : Paused());
            return WaitTickMs;
        }

        private int Opening(DateTime now)
        {
            if (!lastSeen) { Show(CollectStep.Opening, Paused()); return WaitTickMs; }
            if (now < nextLookAt) return Due(now);
            nextLookAt = now.AddMilliseconds(ReadEveryMs);

            // Even while OUR OWN request is in the air, a plate he threw at us goes first (A4) - but a
            // window we are waiting for because we took a plate is a trade already in flight, and only one
            // trade window exists at a time. Clicking the next plate here took all three of his at once and
            // lost two of them, which is the exact thing «эту кучу трейдов мы должны уметь быстро
            // разбирать» forbids.
            if (!fromPlate)
            {
                int plate = TakePlate(now);
                if (plate != 0) return plate;
            }

            TradeView v = Look();
            if (v.Seen == TradeSeen.Open)
            {
                // The name on the window when it can be read; otherwise the last thing the program did,
                // which is the request we have just sent (section 11, "where facts come from").
                int who = Named(v.PartnerName);
                return Opened(who >= 0 ? who : current, now);
            }
            if (stepWaited >= Math.Max(1000, cfg.WindowMs))
            {
                if (current >= 0)
                {
                    world.Mark(slots[current].Name, PayState.NoAnswer);
                    world.Journal("collect: row " + current + " did not answer");
                }
                asked = null;
                return Next(now);
            }
            Show(CollectStep.Opening, "жду окно трейда");
            return ReadEveryMs;
        }

        // The window is open and attributed. Everything about the previous one is dropped here.
        private int Opened(int who, DateTime now)
        {
            current = who;
            asked = null;
            seenSum = 0;
            seenUnread = false;
            readShape = "";
            heardOk = false;
            heardNo = false;
            windowWaited = 0;
            world.Mark(slots[who].Name, PayState.TradeOpen);
            world.Journal("collect: a trade window with row " + who);
            Enter(CollectStep.Waiting, now);
            return WaitTickMs;
        }

        // His half is empty: wait out the limit, then cancel. Nothing has been seen, so a cancel here is
        // the safe click it is meant to be (A2).
        private int Waiting(DateTime now)
        {
            if (!lastSeen) { Show(CollectStep.Waiting, Paused()); return WaitTickMs; }
            if (now < nextLookAt) return Due(now);
            nextLookAt = now.AddMilliseconds(ReadEveryMs);

            TradeView v = Look();
            if (v.Seen == TradeSeen.Closed) return Closed(now);
            if (v.Seen == TradeSeen.CannotSee) return Blind(v);
            if (Shape(v) != readShape && v.TheirFilled != null && v.TheirFilled.Length > 0)
            {
                Enter(CollectStep.Reading, now);
                return InputRetryMs;
            }
            // Observable time, like every other limit here: a wait that ran on while the typing was held
            // or the game was behind another window would cancel a trade the program never once looked at.
            if (windowWaited >= Math.Max(1000, cfg.ItemsMs) && seenSum == 0)
            {
                world.Journal("collect: nothing in his half - cancelling");
                Enter(CollectStep.Cancelling, now);
                return InputRetryMs;
            }
            Show(CollectStep.Waiting, seenSum > 0 ? "жду его accept" : "жду валюту в окне");
            return ReadEveryMs;
        }

        // Hover, Ctrl+C and ACCEPT, all inside ONE input lease, so no chat line and no other click can come
        // between the reading and the click - and so the cursor is never left on his half with the lease
        // given back.
        private int Reading(DateTime now)
        {
            if (!lastSeen) { Show(CollectStep.Reading, Paused()); return InputRetryMs; }
            InputLease lease = world.EnterInput(cfg.InputWaitMs);
            try
            {
                if (lease == null || !lease.Ok)
                {
                    if (stepWaited >= Math.Max(1000, cfg.InputWaitMs))
                        return GaveUp(CollectWhy.InputBusy, lease == null ? "нет аренды ввода" : lease.Why);
                    Show(CollectStep.Reading, "печать занята");
                    return InputRetryMs;
                }
                return Inside(now);
            }
            finally { if (lease != null) lease.Dispose(); }
        }

        private int Inside(DateTime now)
        {
            int stop = StoppingInside();
            if (stop != 0) return stop;

            TradeView v = Look();                       // fresh, inside the lease
            if (v.Seen == TradeSeen.Closed) return Closed(now);
            if (v.Seen == TradeSeen.CannotSee) return Blind(v);
            if (v.TheirFilled == null || v.TheirFilled.Length == 0)
            {
                Enter(CollectStep.Waiting, now);
                return ReadEveryMs;
            }

            int sum = 0;
            bool unread = false;
            for (int i = 0; i < v.TheirFilled.Length; i++)
            {
                stop = StoppingInside();
                if (stop != 0) return stop;
                TradeCell cell = v.TheirFilled[i];
                if (cell == null) continue;
                ItemText t = reader.Read(cell);
                if (t == null || t.Unread) { unread = true; continue; }
                if (!t.IsDivine) continue;              // accepted with the trade, never counted
                if (t.Stack > 0) sum += t.Stack;
                else unread = true;                     // a divine whose stack did not read is not a number
            }
            world.CursorBack();
            readShape = Shape(v);
            seenSum = sum;
            seenUnread = unread;
            world.Journal("collect read " + v.TheirFilled.Length + " cell(s): divines " + sum
                + (unread ? ", 1 or more unread" : ""));

            // A1: nothing seen, nothing pressed. The wait runs on and the cancel at the end of it is safe,
            // because nothing was ever read in his half.
            if (sum <= 0)
            {
                Enter(CollectStep.Waiting, now);
                return ReadEveryMs;
            }

            // The task's own rule, kept even though he waved it away: our half is empty because nobody ever
            // fills it, and the placeholder line PROVES it. Without that proof we neither accept (his rule)
            // nor cancel (A2, his money is in there) - we stop and leave the window to him.
            if (!v.OurSideEmpty)
                return GaveUp(CollectWhy.OurSideNotEmpty,
                    "на нашей половине что-то лежит - окно оставлено тебе");

            if (v.Accept == null)
                return GaveUp(CollectWhy.NoButton, "кнопку accept не нашли - окно оставлено тебе");

            stop = StoppingInside();
            if (stop != 0) return stop;

            string error;
            if (!world.Click(Mid(v.Accept, true), Mid(v.Accept, false), out error))
                return GaveUp(CollectWhy.ClickFailed, "accept не нажался: " + error);
            world.Journal("collect pressed accept on row " + current + " for " + sum + " div");
            Enter(CollectStep.Confirming, now);
            heardOk = false;
            heardNo = false;
            return WaitTickMs;
        }

        // A3: the click has happened, now the game's own line must agree.
        private int Confirming(DateTime now)
        {
            if (heardOk) return Paid(now);
            if (heardNo)
            {
                heardNo = false;
                world.Journal("collect: the game says cancelled - row " + current + " goes back in the queue");
                if (current >= 0) world.Mark(slots[current].Name, PayState.Queued);
                return Next(now);
            }
            if (!lastSeen) { Show(CollectStep.Confirming, Paused()); return WaitTickMs; }
            if (now >= nextLookAt)
            {
                nextLookAt = now.AddMilliseconds(ReadEveryMs);
                last = Look();
                // His half changed under our accept: read it again before anything is credited (section 11,
                // "a sum is credited only from a read made after the last change of the grid").
                if (last.Seen == TradeSeen.Open && last.TheirFilled != null && last.TheirFilled.Length > 0
                    && Shape(last) != readShape)
                {
                    Enter(CollectStep.Reading, now);
                    return InputRetryMs;
                }
            }
            if (stepWaited >= Math.Max(1000, cfg.AcceptMs))
            {
                // A2 in one line: his orbs are still in there, so the window is NOT closed behind his back.
                // The run stops with it open and tells the owner; a cancel here is the one mistake that
                // costs real money.
                if (StillHolding())
                    return GaveUp(CollectWhy.NotConfirmed,
                        "он не подтвердил, а валюта в окне - окно оставлено тебе");
                if (last != null && last.Seen == TradeSeen.Open)
                {
                    world.Journal("collect: he took the currency back - cancelling");
                    Enter(CollectStep.Cancelling, now);
                    return InputRetryMs;
                }
                return Next(now);
            }
            Show(CollectStep.Confirming, "жду \"Trade accepted.\"");
            return WaitTickMs;
        }

        private int Paid(DateTime now)
        {
            heardOk = false;
            int i = current;
            if (i < 0) return Next(now);
            Slot s = slots[i];
            s.Traded = true;
            if (seenSum > 0)
            {
                s.Paid += seenSum;
                world.Credit(s.Name, seenSum);
                world.Journal("collect credited row " + i + " with " + seenSum + " div"
                    + (seenUnread ? " (one cell unread)" : ""));
            }
            else world.Journal("collect: a confirmed trade on row " + i + " with nothing read");

            if (!s.Complete && !s.Reminded)
            {
                string line = RemindLine(cfg.Remind, s.Name, s.Price, s.Paid);
                if (line != null && line.Length > 0)
                {
                    s.Reminded = true;                 // ONE reminder, ever - set before the post, not after
                    world.Say(line);
                    world.Journal("collect reminded row " + i + " once");
                }
                else s.Reminded = true;
            }
            return Next(now);
        }

        // A2: the cautious click. Taken only after a fresh reading says there is nothing of his to lose.
        private int Cancelling(DateTime now)
        {
            if (!lastSeen) { Show(CollectStep.Cancelling, Paused()); return InputRetryMs; }
            InputLease lease = world.EnterInput(cfg.InputWaitMs);
            try
            {
                if (lease == null || !lease.Ok)
                {
                    if (stepWaited >= Math.Max(1000, cfg.InputWaitMs))
                        return GaveUp(CollectWhy.InputBusy, lease == null ? "нет аренды ввода" : lease.Why);
                    Show(CollectStep.Cancelling, "печать занята");
                    return InputRetryMs;
                }
                int stop = StoppingInside();
                if (stop != 0) return stop;

                TradeView v = Look();
                if (v.Seen == TradeSeen.Closed) return Closed(now);
                if (v.Seen == TradeSeen.CannotSee) return Blind(v);
                // Something NEW appeared while we were on our way to the cancel: read that instead. The test
                // is the SHAPE, not "his half holds something" - a cell we have already read and found not
                // to be a divine (an unread one included) stays in his half for ever, and keyed on its mere
                // presence the loop read it, found nothing, came back to cancel, saw it again... and never
                // cancelled at all. An unread cell is not a divine (A1), so it does not hold the cancel.
                if (Shape(v) != readShape && v.TheirFilled != null && v.TheirFilled.Length > 0)
                {
                    world.Journal("collect: currency appeared before the cancel - reading it instead");
                    Enter(CollectStep.Reading, now);
                    return InputRetryMs;
                }
                if (v.Cancel == null)
                    return GaveUp(CollectWhy.NoButton, "кнопку cancel не нашли - окно оставлено тебе");

                string error;
                if (!world.Click(Mid(v.Cancel, true), Mid(v.Cancel, false), out error))
                    return GaveUp(CollectWhy.ClickFailed, "cancel не нажался: " + error);
                world.CursorBack();
                world.Journal("collect cancelled the window of row " + current);
                if (current >= 0 && !slots[current].Traded) world.Mark(slots[current].Name, PayState.NoAnswer);
                return Next(now);
            }
            finally { if (lease != null) lease.Dispose(); }
        }

        // ================================================================ small change

        // Back to the hub, with nothing of the last window left behind.
        private int Next(DateTime now)
        {
            // The queue moves on only when the row we were working IS the one the cursor points at. A
            // window that came from a plate, or one he opened by hand, must not step over a row that was
            // never asked - it would be silently dropped from this round.
            if (current >= 0 && cursor < queue.Count && queue[cursor] == current) cursor++;
            fromPlate = false;
            current = -1;
            asked = null;
            seenSum = 0;
            seenUnread = false;
            readShape = "";
            Enter(CollectStep.Picking, now);
            return WaitTickMs;
        }

        private int Closed(DateTime now)
        {
            world.Journal("collect: the window closed");
            return Next(now);
        }

        // A reading that refuses while a window is open answers nothing: not "empty", not "his money is
        // gone". So neither click is allowed, and the run stops saying why.
        private int Blind(TradeView v)
        {
            return GaveUp(CollectWhy.EyesRefused, "окно трейда не читается - окно оставлено тебе");
        }

        // The newest reading still shows something in his half - or, with no reading newer than the last
        // one we read, the last read itself found divines. Either way: do not cancel.
        private bool StillHolding()
        {
            if (last != null && last.Seen == TradeSeen.Open)
                return last.TheirFilled != null && last.TheirFilled.Length > 0;
            return seenSum > 0 && (last == null || last.Seen == TradeSeen.CannotSee);
        }

        private TradeView Look()
        {
            TradeView v = eyes.Look();
            if (v == null)
            {
                v = new TradeView();
                v.Seen = TradeSeen.CannotSee;
                v.Why = "глаза ничего не ответили";
                v.TheirFilled = new TradeCell[0];
            }
            if (v.TheirFilled == null) v.TheirFilled = new TradeCell[0];
            last = v;
            return v;
        }

        // What the grid looked like, as a string: a read is only ever credited against the shape it was
        // taken from, so a change in his half is always noticed.
        private static string Shape(TradeView v)
        {
            if (v == null || v.TheirFilled == null) return "";
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < v.TheirFilled.Length; i++)
            {
                TradeCell c = v.TheirFilled[i];
                if (c == null) continue;
                sb.Append(c.X0).Append(',').Append(c.Y0).Append(';');
            }
            return sb.ToString();
        }

        private static int Mid(TradeCell c, bool x)
        {
            return x ? c.X0 + (c.X1 - c.X0) / 2 : c.Y0 + (c.Y1 - c.Y0) / 2;
        }

        // The row this name is, or -1. Exact, trimmed, case-insensitive - and, when nothing matches
        // exactly, a name within ONE character of exactly one row (section 11).
        private int Named(string name)
        {
            if (name == null) return -1;
            string n = name.Trim();
            if (n.Length == 0) return -1;
            for (int i = 0; i < slots.Length; i++)
                if (string.Equals(slots[i].Name, n, StringComparison.OrdinalIgnoreCase)) return i;
            int found = -1;
            for (int i = 0; i < slots.Length; i++)
            {
                if (!WithinOne(slots[i].Name, n)) continue;
                if (found >= 0) return -1;                 // two rows are one letter away: guess nothing
                found = i;
            }
            return found;
        }

        // One substitution, one insertion or one deletion apart. Deliberately not a full edit distance:
        // "within one character of exactly one row" is all the design allows.
        private static bool WithinOne(string a, string b)
        {
            if (a == null || b == null) return false;
            int la = a.Length, lb = b.Length;
            if (Math.Abs(la - lb) > 1) return false;
            if (la == lb)
            {
                int bad = 0;
                for (int i = 0; i < la; i++)
                    if (char.ToLowerInvariant(a[i]) != char.ToLowerInvariant(b[i]) && ++bad > 1) return false;
                return bad == 1;
            }
            string longer = la > lb ? a : b, shorter = la > lb ? b : a;
            int j = 0;
            bool skipped = false;
            for (int i = 0; i < longer.Length; i++)
            {
                if (j < shorter.Length
                    && char.ToLowerInvariant(longer[i]) == char.ToLowerInvariant(shorter[j])) { j++; continue; }
                if (skipped) return false;
                skipped = true;
            }
            return j == shorter.Length;
        }

        // Rule 9: a man who has already traded is never sent another trade, however little he paid.
        private bool Sendable(int i)
        {
            Slot s = slots[i];
            return !s.Complete && !s.Traded;
        }

        private void Fill()
        {
            queue.Clear();
            cursor = 0;
            for (int i = 0; i < slots.Length; i++)
                if (Sendable(i)) queue.Add(i);
        }

        // ================================================================ ends

        private int Done(DateTime now)
        {
            CollectView end = Build(CollectStep.Done, CollectWhy.None, "сбор окончен");
            world.Journal("collect finished after " + round + " round(s)");
            return Stop(end, true);
        }

        private bool TakeCancel(out CollectWhy why, out string detail)
        {
            lock (gate)
            {
                why = cancelWhy;
                detail = cancelDetail;
                return cancelAsked;
            }
        }

        // Inside a lease: read before every click and between every two readings of his half.
        private int StoppingInside()
        {
            if (world.PanicDown()) return Stopped(CollectWhy.Panic, "panic key");
            CollectWhy why;
            string detail;
            if (TakeCancel(out why, out detail)) return Stopped(why, detail);
            if (!world.GameInFront()) return Stopped(CollectWhy.NoGame, "окно игры ушло");
            return 0;
        }

        // A stop the owner asked for (or the panic key, or the game window going away). A trade window that
        // is open stays open: it is his to finish, and cancelling it behind his back is the expensive
        // mistake. The queued /tradewith, which he never wanted typed, is taken back.
        private int Stopped(CollectWhy why, string detail)
        {
            if (asked != null) { world.Withdraw(tokenValue, why.ToString()); asked = null; }
            bool open = last != null && last.Seen == TradeSeen.Open;
            world.Journal("collect stopped (" + why + ")" + (open ? ", a trade window is left open for you" : ""));
            return Stop(Build(CollectStep.Failed, why, detail == null || detail.Length == 0
                ? why.ToString() : detail), true);
        }

        private int GaveUp(CollectWhy why, string detail)
        {
            if (asked != null) { world.Withdraw(tokenValue, why.ToString()); asked = null; }
            world.Journal("collect gave up " + why + ": " + detail);
            return Stop(Build(CollectStep.Failed, why, detail), true);
        }

        private int Stop(CollectView end, bool callEnded)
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
            try { return GaveUp(CollectWhy.Error, "collect crashed: " + ex.Message); }
            catch (Exception) { finished = true; return -1; }
        }

        // ================================================================ hearing

        // Only the game's OWN lines count. A buyer typing "Trade accepted." in a whisper arrives on another
        // channel and is not heard here at all.
        private void Hear()
        {
            List<FeedParse> lines = world.TakeHeard();
            if (lines == null) return;
            for (int i = 0; i < lines.Count; i++)
            {
                FeedParse f = lines[i];
                if (f.Channel != FeedChannel.System || f.Text == null) continue;
                string t = f.Text.Trim();
                if (string.Equals(t, "Trade accepted.", StringComparison.Ordinal)) heardOk = true;
                else if (string.Equals(t, "Trade cancelled.", StringComparison.Ordinal)) heardNo = true;
            }
        }

        private static bool Dead(TicketState st)
        {
            return st == TicketState.Failed || st == TicketState.Stale
                || st == TicketState.Withdrawn || st == TicketState.Refused;
        }

        private int Due(DateTime now)
        {
            double left = (nextLookAt - now).TotalMilliseconds;
            return (int)Math.Max(1, Math.Min(left, ReadEveryMs));
        }

        private string Paused()
        {
            return !inFront ? "жду окно игры" : "печать удержана";
        }

        private void Enter(CollectStep s, DateTime now)
        {
            step = s;
            stepSince = now;
            stepWaited = 0;
            markWaited = 0;
            nextLookAt = now;
            Show(s, Words(s));
        }

        private static string Words(CollectStep s)
        {
            switch (s)
            {
                case CollectStep.Picking: return "сбор оплаты";
                case CollectStep.Asking: return "зову на трейд";
                case CollectStep.Opening: return "жду окно трейда";
                case CollectStep.Waiting: return "жду валюту в окне";
                case CollectStep.Reading: return "читаю, что положили";
                case CollectStep.Confirming: return "жду подтверждение";
                case CollectStep.Cancelling: return "отменяю трейд";
                default: return s.ToString();
            }
        }

        private void Show(CollectStep s, string detail)
        {
            view = Build(s, CollectWhy.None, detail);
        }

        private CollectView Build(CollectStep s, CollectWhy why, string detail)
        {
            CollectView v = new CollectView();
            v.Step = s;
            v.Why = why;
            v.Since = stepSince;
            v.Waited = stepWaited / 1000.0;
            v.WaitingForGame = !inFront;
            v.Held = held;
            v.WindowOpen = last != null && last.Seen == TradeSeen.Open;
            v.Round = round;
            v.Rounds = Math.Max(1, cfg.Rounds);
            v.Seen = seenSum;
            v.Unread = seenUnread;
            v.NotReady = s == CollectStep.NotReady ? missing : "";
            v.Detail = detail == null ? "" : detail;
            return v;
        }
    }
}
