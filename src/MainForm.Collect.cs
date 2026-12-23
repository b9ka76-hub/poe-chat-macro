// The form's side of the collecting loop (payment design, section 11 - stage 2).
//
// src\Collector.cs is the controller: a state machine over injected seams and an injected clock. This file
// IS its world. It runs the machine on one background thread -
//
//     while ((ms = run.Tick()) >= 0) Sleep(ms);
//
// - and answers it over the real program: src\ChatSender.cs for every typed line and for the input lease
// each click is taken inside, PoeMouse for the clicks, Client.txt (MainForm.LogEngine.cs HearLine) for the
// game's own `Trade accepted.` / `Trade cancelled.`, and src\Ledger.cs for the rows.
//
// It is written exactly like MainForm.Handover.cs, and for the same reasons: one predicate decides whether a
// run is alive, every cancel path is keyed on that predicate, and the ledger is edited on the UI thread
// only - the controller thread never touches a control, a file or the clipboard.
//
// The EYES and the ITEM READER are not here. They are the two sibling cores of this stage
// (src\TradeSight.cs and the Ctrl+C reader), and this file only holds the fields they are plugged into:
// while either is null the bind refuses to start and says which one is missing, which is the honest answer
// in a half-wired tree and the only one that cannot press ACCEPT by accident.
//
// What the owner asked for, and where it is:
//   «нажимать кнопку аццепт нужно только если ты видишь что тебе положили в трейд дивайны» - Collector A1.
//   «если нам кидают трейд тогда это по очереди встает на первое место» - Collector A4, over CollectPlates.
//   «аццепт это тоже говорит о том что трейд состоялся но лучше доп подтверждение чатом» - CollectHears
//   feeds the run the game's own line, and nothing is credited until the click and the line agree.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal sealed partial class MainForm : ICollectWorld
    {
        // ============================================================ the bind and the settings

        // Its own hotkey id, beside HK_START (1), HK_STOP (2) and HK_MACRO_BASE (10).
        private const int HK_COLLECT = 3;

        private Keys collectKey = Keys.None;          // none = the bind is off, which is the default
        private int collectRounds = 3;
        private int collectWindowS = 12;
        private int collectItemsS = 25;
        private int collectAcceptS = 30;
        private string collectRemind;                 // null = the built-in line; "" = say nothing

        private HotkeyBox hkCollect;
        private ShadNumeric numCollectRounds;
        private ShadInput inpCollectRemind;

        /// <summary>The one whisper an underpaid buyer gets, when the owner has not written his own. A
        /// whisper, so it starts with `@`; {name}, {price}, {paid} and {left} are filled in.</summary>
        internal const string CollectRemindDefault = "@{name} закинул {paid} из {price} div, добрось {left}";

        internal const int CollectRoundsMax = 20;

        // ============================================================ the run (UI thread, except where said)

        private Collector collectRun;
        private Thread collectThread;
        private volatile CollectView collectLast;

        // The two sibling cores of this stage, and the plate reader. Null until they are wired; the
        // readiness check below refuses the bind by name while any of them is.
        private volatile ITradeEyes collectEyes;
        private volatile IItemReader collectReader;
        private volatile ITradePlates collectPlates;

        // Client.txt, as the watcher hears it. Appended on the watcher thread, drained on the controller's.
        private readonly List<FeedParse> collectHeard = new List<FeedParse>();
        private readonly object collectHeardLock = new object();
        private volatile bool collectHearing;
        private const int CollectHeardMax = 200;

        // Where the cursor was before a click block, so it can be put back.
        private int collectBackX, collectBackY;
        private bool collectHaveCursor;

        // The party ledger this run walks is NOT kept here. It is the round's own one - payLedger in
        // src\OverlayHost.cs, under payLock - which is what the invite paths fill and what the overlay's
        // player list is built from. This file used to hold a second field of its own and only the
        // handover ever set it, so after an ordinary round the bind found nothing to collect; and a copy
        // of the round's ledger would have been worse, because a payment credited into the copy would
        // never show up in the list he is watching. Reached through PayLedgerNow / PayLedgerIs /
        // PayCredited / PayMarked, which are the only writers and all take payLock.

        // ============================================================ the predicate

        /// <summary>A run exists and has not finished. EVERY cancel path is keyed on this one.</summary>
        internal bool CollectRunning()
        {
            Collector r = collectRun;
            return r != null && !r.Finished;
        }

        /// <summary>What the panel and the rail read: the live run's view, else the last one, else off.</summary>
        /// <summary>The profile into the form. A key of 0 is Keys.None - the bind off, which is the
        /// default; rounds of 0 is a profile that predates this page and means 3.</summary>
        private void ReadCollectSettings(Settings cfg)
        {
            if (cfg == null) return;
            collectKey = (Keys)cfg.CollectKey;
            collectRounds = cfg.CollectRounds > 0 && cfg.CollectRounds <= CollectRoundsMax
                          ? cfg.CollectRounds : 3;
            collectRemind = cfg.CollectRemind;
        }

        internal int CollectKeySaved { get { return (int)(hkCollect != null ? hkCollect.Key : collectKey); } }
        internal int CollectRoundsSaved { get { return collectRounds; } }
        internal string CollectRemindSaved { get { return collectRemind; } }

        internal CollectView CollectNow()
        {
            Collector r = collectRun;
            if (r != null) return r.View;
            CollectView last = collectLast;
            if (last != null) return last;
            CollectView off = new CollectView();
            off.Step = CollectStep.NotReady;
            off.Detail = "сбор не запускался";
            return off;
        }

        internal Ledger CollectLedgerNow() { return PayLedgerNow(); }

        /// <summary>Hand the program the ledger to collect on. The invite paths own the filling of it;
        /// this file only walks it and writes back what the trades say. It writes THROUGH to the round's
        /// own store, so a ledger taken over from a runner becomes the one the overlay's list shows as
        /// well as the one the collector walks - one ledger, not two.</summary>
        internal void CollectLedgerIs(Ledger ledger)
        {
            PayLedgerIs(ledger);
            if (ledger != null) Ledger.Save(DecisionLogDir, ledger);
        }

        // ============================================================ readiness

        private CollectSettings CollectSettingsNow()
        {
            CollectSettings s = new CollectSettings();
            s.Rounds = collectRounds;
            s.WindowMs = Math.Max(1, collectWindowS) * 1000;
            s.ItemsMs = Math.Max(1, collectItemsS) * 1000;
            s.AcceptMs = Math.Max(1, collectAcceptS) * 1000;
            s.InputWaitMs = Collector.InputRetryMs * 20;
            s.Remind = collectRemind == null ? CollectRemindDefault : collectRemind;
            return s;
        }

        // ============================================================ the live seams

        /// <summary>Plug the three cores into the real program, or unplug them. Called before every readiness
        /// question and before every start, so the answer is about the world as it is NOW: the eyes are the
        /// ones loaded once in MainForm.ScreenParty.cs, the item reader takes the ONE ChatSender lease, and
        /// the plate reader re-reads the notice area (src\TradeLive.cs). Never while a run is alive - the
        /// controller holds the references it was handed, and the plate reader is read live.
        ///
        /// "Off" is every way the program cannot read: no model.bin, eyes that failed to load, no sender.
        /// Then all three go null and the bind refuses by name, which is the only answer that cannot press
        /// ACCEPT blind.</summary>
        private void CollectWire()
        {
            if (CollectRunning()) return;

            ScreenEyes live = screenEyes;
            bool on = sender != null && live != null && live.Model != null && live.Model.Available;
            if (!on)
            {
                collectEyes = null;
                collectReader = null;
                collectPlates = null;
                return;
            }

            // Built fresh, not patched: the screen size is part of the eyes, and a resolution the owner
            // changed between two collections must not be carried over from the last one.
            collectEyes = new TradeEyes(live, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight);
            collectReader = new ItemReader(new LiveItemWorld(sender, StillTheGame,
                delegate(string line) { J(Journal.Screen, "collect item: " + line); }));
            collectPlates = new LiveTradePlates(live,
                delegate(string line) { J(Journal.Screen, line); });
        }

        /// <summary>"" when the bind may start a run, else the FIRST thing missing, in his words. The two
        /// rows this core cannot see - the eyes of the trade window and the Ctrl+C reader - are named
        /// outright: a collection that cannot read cannot decide whether to press ACCEPT, and his rule is
        /// that it must never press it blind.</summary>
        internal string CollectReady(CollectSettings s)
        {
            CollectWire();
            string why = CollectSettings.Ready(s);
            if (why.Length > 0) return why;
            if (sender == null) return "нет своей печати";
            if (collectEyes == null) return "окно трейда ещё не читается";
            if (collectReader == null) return "предметы в трейде ещё не читаются";
            // The round's own ledger: after an ordinary round this is where the rows are.
            Ledger l = PayLedgerNow();
            if (l == null || l.Count == 0) return "тетрадь пуста - некого собирать";
            if (l.Incomplete().Length == 0) return "все уже заплатили";
            if (!StillTheGame()) return "окна игры нет";
            return "";
        }

        // Every row that still owes, in invite order, as a snapshot: the ledger itself stays in the one
        // store. A row that LEFT THE AREA is in here - Ledger.Incomplete keeps it, because a party walks
        // through rooms and a buyer comes back - and that is unchanged by this file.
        private CollectRow[] CollectRowsNow()
        {
            Ledger l = PayLedgerNow();
            if (l == null) return new CollectRow[0];
            LedgerRow[] rows = l.Incomplete();
            List<CollectRow> list = new List<CollectRow>();
            for (int i = 0; i < rows.Length; i++)
            {
                CollectRow r = new CollectRow();
                r.Name = rows[i].Name;
                r.Price = rows[i].Price;
                r.Paid = rows[i].Paid;
                list.Add(r);
            }
            return list.ToArray();
        }

        // ============================================================ the bind

        /// <summary>The bind. A press with a run alive STOPS it - the second press is the stop, exactly as
        /// the panic key and the game window going away are (section 11).</summary>
        internal void CollectPressed()
        {
            if (CollectRunning()) { CancelCollect("the bind, pressed again"); return; }
            StartCollect("the bind");
        }

        private void StartCollect(string why)
        {
            if (collectThread != null && !collectThread.IsAlive) collectThread = null;
            if (CollectRunning()) return;

            CollectSettings s = CollectSettingsNow();
            string missing = CollectReady(s);
            if (missing.Length > 0)
            {
                CollectView not = new CollectView();
                not.Step = CollectStep.NotReady;
                not.NotReady = missing;
                not.Detail = "сбор не готов: " + missing;
                collectLast = not;
                J(Journal.Party, "collect not started (" + why + "): " + missing);
                UpdateStatus("сбор оплаты не готов: " + missing);
                RailChanged();
                return;
            }

            CollectRow[] rows = CollectRowsNow();
            Collector run = new Collector(this, collectEyes, collectReader, s, rows, new object(),
                DateTime.UtcNow);
            lock (collectHeardLock) collectHeard.Clear();
            collectRun = run;
            collectLast = run.View;
            collectHearing = true;

            Thread t = new Thread(delegate() { CollectLoop(run); });
            t.IsBackground = true;
            t.Name = "collect";
            // STA, because this thread reads an item: ItemReader presses Ctrl+C and then reads the clipboard
            // back through LiveItemWorld, and Clipboard refuses an MTA thread. On an MTA thread every read
            // would come back empty, every cell would be Unread, and the loop would never see a divine - so
            // it would never press ACCEPT and the whole feature would look dead instead of broken.
            try { t.SetApartmentState(ApartmentState.STA); }
            catch (Exception ex) { J(Journal.Error, "the collect thread would not go STA: " + ex.Message); }
            collectThread = t;
            J(Journal.Party, "collect started (" + why + "): rows " + rows.Length
                + ", rounds " + s.Rounds);
            try { t.Start(); }
            catch (Exception ex)
            {
                collectRun = null;
                collectThread = null;
                collectHearing = false;
                J(Journal.Error, "the collect thread would not start: " + ex.Message);
            }
            RailChanged();
        }

        /// <summary>Every owner action that stops: Stop, F9, the panic key, a profile load, the window
        /// closing. Safe to call with nothing running. A trade window that is open is NOT cancelled - it is
        /// left to him, which is the whole of rule A2.</summary>
        internal void CollectStopIfRunning(string why)
        {
            if (CollectRunning()) CancelCollect(why);
        }

        private void CancelCollect(string why)
        {
            Collector r = collectRun;
            if (r == null) return;
            CollectWhy reason = string.Equals(why, "panic", StringComparison.OrdinalIgnoreCase)
                ? CollectWhy.Panic
                : (string.Equals(why, "closing", StringComparison.OrdinalIgnoreCase)
                    ? CollectWhy.Closing : CollectWhy.StoppedByOwner);
            r.Cancel(reason, why);
            // By TOKEN, like the handover's: the run is let go on the next line, so a withdraw that read
            // `collectRun` for its token would find nothing and take nothing back.
            if (sender != null) sender.Withdraw(r.Token, why);

            CollectView was = r.View;
            CollectView end = new CollectView();
            end.Step = CollectStep.Failed;
            end.Why = reason;
            end.Round = was == null ? 1 : was.Round;
            end.Rounds = was == null ? 1 : was.Rounds;
            end.WindowOpen = was != null && was.WindowOpen;
            end.Detail = end.WindowOpen ? "сбор остановлен, окно трейда оставлено тебе" : "сбор остановлен";
            collectLast = end;
            collectRun = null;
            collectHearing = false;
            J(Journal.Party, "collect cancelled: " + why
                + (end.WindowOpen ? " (a trade window is left open for you)" : ""));
            RailChanged();
        }

        private void CollectLoop(Collector run)
        {
            try
            {
                int ms;
                while ((ms = run.Tick()) >= 0)
                    if (ms > 0) Thread.Sleep(ms);
            }
            catch (Exception ex)
            {
                try { J(Journal.Error, "the collect thread died: " + ex.Message); }
                catch (Exception) { }
            }
            finally { PostCollectEnd(run); }
        }

        private void PostCollectEnd(Collector run)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<Collector>(CollectThreadEnded), run); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        private void CollectThreadEnded(Collector run)
        {
            if (IsDisposed) return;
            if (!ReferenceEquals(collectRun, run)) return;        // already cancelled and replaced
            collectLast = run.View;
            collectRun = null;
            collectThread = null;
            collectHearing = false;
            RailChanged();
        }

        // ============================================================ ICollectWorld: the world itself

        DateTime ICollectWorld.Now { get { return DateTime.UtcNow; } }

        bool ICollectWorld.GameInFront() { return StillTheGame(); }

        bool ICollectWorld.TypingHeld()
        {
            WriterView w = WriterNow();
            return w.Held || w.Suspended;
        }

        bool ICollectWorld.PanicDown() { return PoeInput.PanicKeyDown(); }

        TradePlate[] ICollectWorld.Requests()
        {
            ITradePlates plates = collectPlates;
            if (plates == null) return new TradePlate[0];
            try
            {
                TradePlate[] rs = plates.Read();
                return rs == null ? new TradePlate[0] : rs;
            }
            catch (Exception) { return new TradePlate[0]; }
        }

        void ICollectWorld.TookRequest(TradePlate request)
        {
            // The plate disappears off the screen the moment it is clicked, so the live reader needs no
            // telling; a reader that keeps a list of its own clears it here.
            ITradePlates plates = collectPlates;
            ITradePlateSink sink = plates as ITradePlateSink;
            if (sink != null) sink.Took(request);
        }

        List<FeedParse> ICollectWorld.TakeHeard()
        {
            lock (collectHeardLock)
            {
                if (collectHeard.Count == 0) return new List<FeedParse>();
                List<FeedParse> taken = new List<FeedParse>(collectHeard);
                collectHeard.Clear();
                return taken;
            }
        }

        /// <summary>Every line the watcher hears, handed to a live run. The watcher thread, so nothing here
        /// may throw into its loop and nothing here waits.</summary>
        private void CollectHears(string raw)
        {
            if (!collectHearing) return;
            try
            {
                FeedParse feed = ChatLog.ParseFeed(raw);
                if (feed.Channel != FeedChannel.System) return;
                lock (collectHeardLock)
                {
                    if (collectHeard.Count >= CollectHeardMax) collectHeard.RemoveAt(0);
                    collectHeard.Add(feed);
                }
            }
            catch (Exception) { }
        }

        LineTicket ICollectWorld.Say(string line)
        {
            Collector r = collectRun;
            if (sender == null || r == null) return null;
            // LineSource.Handover: the one source the sender never ages out and never gates behind a
            // desire, which is what a /tradewith needs after the boss is dead and the spam cycle is off.
            return sender.Post(line, LineSource.Handover, r.Token);
        }

        void ICollectWorld.Withdraw(object token, string why)
        {
            if (sender == null) return;
            sender.Withdraw(token, why);
        }

        InputLease ICollectWorld.EnterInput(int timeoutMs)
        {
            return sender == null ? new InputLease((Action)null, false, "нет печати") : sender.EnterInput(timeoutMs);
        }

        bool ICollectWorld.Click(int x, int y, out string error)
        {
            if (!collectHaveCursor) collectHaveCursor = PoeMouse.Where(out collectBackX, out collectBackY);
            return PoeMouse.ClickAt(x, y, false, out error);
        }

        void ICollectWorld.CursorBack()
        {
            if (!collectHaveCursor) return;
            string error;
            if (StillTheGame()) PoeMouse.MoveTo(collectBackX, collectBackY, out error);
        }

        void ICollectWorld.Credit(string name, int divines)
        {
            PostCollect(new Action<object>(CollectCredit), new object[] { name, divines });
        }

        void ICollectWorld.Mark(string name, PayState state)
        {
            PostCollect(new Action<object>(CollectMark), new object[] { name, state });
        }

        void ICollectWorld.Ended(object token, CollectView end)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(new Action<CollectView>(CollectEnded), end); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        void ICollectWorld.Journal(string line) { J(Journal.Party, line); }

        private void PostCollect(Action<object> work, object arg)
        {
            if (IsDisposed || !IsHandleCreated) return;
            try { BeginInvoke(work, arg); }
            catch (ObjectDisposedException) { }
            catch (InvalidOperationException) { }
        }

        // ------------------------------------------------- the ledger, on the UI thread only
        //
        // The collecting thread never touches the ledger itself: it posts here (PostCollect ->
        // BeginInvoke) and these run on the UI thread. The read-modify-write happens inside payLock in
        // src\OverlayHost.cs, so it cannot tear against the watcher thread's own PayInvited / PaySeen,
        // and the row it changes is the row the overlay's list is built from - which is the whole point
        // of a collection: the owner watches the list empty as the money comes in.

        private void CollectCredit(object arg)
        {
            object[] a = arg as object[];
            if (a == null) return;
            Ledger led = PayCredited((string)a[0], (int)a[1]);
            if (led == null) return;
            Ledger.Save(DecisionLogDir, led);
            RailChanged();
        }

        private void CollectMark(object arg)
        {
            object[] a = arg as object[];
            if (a == null) return;
            Ledger led = PayMarked((string)a[0], (PayState)a[1]);
            if (led == null) return;
            Ledger.Save(DecisionLogDir, led);
            RailChanged();
        }

        private void CollectEnded(CollectView end)
        {
            if (IsDisposed) return;
            collectLast = end;
            if (end != null && end.WindowOpen)
                UpdateStatus("сбор остановлен: окно трейда осталось открытым - закрой его сам");
            RailChanged();
        }

        // ============================================================ the hotkey

        /// <summary>Called from RebindHotkeys, after the Start and Stop keys. A key the owner cleared is not
        /// a fault: RegisterHotKey is never called for Keys.None.</summary>
        private bool RebindCollectHotkey()
        {
            if (!IsHandleCreated) return true;
            UnregisterHotKey(Handle, HK_COLLECT);
            Keys k = hkCollect != null ? hkCollect.Key : collectKey;
            collectKey = k;
            if (k == Keys.None) return true;
            return RegisterHotKey(Handle, HK_COLLECT, HotkeyBox.ModifiersOf(k), HotkeyBox.VirtualKeyOf(k));
        }

        /// <summary>WndProc's one line: true when this press was ours and has been handled.</summary>
        internal bool CollectHotkey(int id)
        {
            if (id != HK_COLLECT) return false;
            CollectPressed();
            return true;
        }

        // ============================================================ the settings rows

        // One row after another from the y the caller is at, in Settings -> Party and screen, under the
        // handover's own rows. Add-only: nothing above it moves.
        private void BuildCollectRows(Panel s, ref int y)
        {
            int right = Kit.SectionW;

            // The badge goes on the CAPTION, not on the field: the field ends on the section's own
            // right edge, so a badge after it lands outside the section (x 383 of 344 once the bar
            // takes its column) and the window-clipping check catches it. Page.Settings.cs:153 makes
            // the same move for the same reason.
            // ...and the field is narrower than two fields for the same reason: pinned, it is pulled
            // left to bar.Left - Gap4 = 340, so at 192 wide it started at 148 and sat on the badge
            // that ends around 160. 160 wide starts at 180 and clears it. A key name is short.
            const int CollectBindW = 160;
            Label collectCaption = Kit.Caption(s, "Collect payment (bind)", 0, y);
            hkCollect = Kit.Hotkey(s, right - CollectBindW, y, CollectBindW);
            hkCollect.Key = collectKey;
            hkCollect.KeyChanged += delegate { RebindHotkeys(); };
            partyPinned.Add(hkCollect);
            Kit.Help(s, collectCaption,
                "Одна клавиша собирает оплату со всей пати: программа сама шлёт "
                + "/tradewith по тетради сверху вниз, смотрит, что положили в "
                + "чужую половину окна, читает каждый предмет через Ctrl+C и "
                + "жмёт ACCEPT - но только если увидела там дивайны.\r\n\r\n"
                + "Если не увидела - ждёт время и жмёт CANCEL. Если увидела, а "
                + "подтверждения нет - НЕ отменяет: окно остаётся тебе. Отменить "
                + "трейд, в который человек уже положил деньги, дороже всего "
                + "остального.\r\n\r\n"
                + "Трейд, который кидают НАМ, встаёт в очереди первым - даже "
                + "если их прилетело три подряд.\r\n\r\n"
                + "Кто уже торговал, второго трейда не получит: строка так и "
                + "останется \"2/4\", галочки у неё нет.\r\n\r\n"
                + "Второе нажатие той же клавиши, клавиша-паника и уход окна "
                + "игры останавливают сбор. Открытое окно трейда она при этом "
                + "не закрывает - закрой его сам.\r\n\r\n"
                + "По умолчанию клавиша не назначена: пока она пуста, ничего из "
                + "этого не происходит.",
                470);
            y += Kit.ListPitch;

            Kit.Caption(s, "Rounds", 0, y);
            numCollectRounds = Kit.Numeric(s, right - Kit.FieldW, y, Kit.FieldW, 1, CollectRoundsMax, 1);
            numCollectRounds.Value = collectRounds;
            numCollectRounds.ValueChanged += delegate { collectRounds = numCollectRounds.Value; };
            partyPinned.Add(numCollectRounds);
            y = Kit.Bottom(numCollectRounds) + Kit.Gap8;

            Kit.Caption(s, "Remind an underpaid buyer", 0, y);
            inpCollectRemind = Kit.Input(s, right - Kit.FieldW * 2, y, Kit.FieldW * 2, null);
            inpCollectRemind.Text = collectRemind == null ? CollectRemindDefault : collectRemind;
            inpCollectRemind.Inner.TextChanged += delegate { collectRemind = inpCollectRemind.Text; };
            partyPinned.Add(inpCollectRemind);
            y = Kit.Bottom(inpCollectRemind) + Kit.Gap8;
        }
    }

    /// <summary>A plate reader that keeps a list of its own and wants telling what has been taken. Optional:
    /// a reader that re-reads the screen every time needs none of it.</summary>
    internal interface ITradePlateSink { void Took(TradePlate request); }
}
