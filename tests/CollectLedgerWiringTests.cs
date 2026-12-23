// ONE ledger: the wire between the round that FILLS the notebook and the collection that WALKS it.
// Subject: src\OverlayHost.cs (payLedger under payLock, PayLedgerIs / PayCredited / PayMarked) and
// src\MainForm.Collect.cs (CollectReady, CollectRowsNow, CollectCredit, CollectLedgerIs).
//
// The defect these were written against: the collection kept a ledger field of its OWN and the only
// thing that ever set it was the handover's take-over, so after an ordinary round the bind answered
// "тетрадь пуста - некого собирать" and did nothing. Every test here fails on that code, by name.
//
// Nothing is launched, nothing is typed, nothing is clicked and no screen is grabbed: the form is made
// without its constructor, the sender is an inert stub whose StartThread refuses, and the eyes are
// asked for nothing but their presence. Every player name is invented.

using System;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class CollectLedgerWiringTests
    {
        private const string Alpha = "Testy_Alpha";
        private const string Beta = "Testy_Beta";
        private const string Haggler = "Testy_Haggler";
        private const int Ask = 4;

        // ---------------------------------------------------------------- plumbing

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

        private static MainForm Form()
        {
            return (MainForm)Activator.CreateInstance(typeof(MainForm), true);
        }

        // Everything CollectReady asks about EXCEPT the ledger, so the one clause under repair is the
        // one that decides the answer. The rounds setting, the game being in front (the suites' own
        // gameProbe seam), a sender that exists, and eyes that are loaded. CollectWire then builds the
        // three cores - constructors only: nothing grabs, reads or types here.
        private static string Ready(MainForm f)
        {
            SetF(f, "collectRounds", 3);
            SetF(f, "gameProbe", new Func<bool>(delegate { return true; }));
            SetF(f, "sender", new ChatSender(new QuietHost()));
            SetF(f, "screenEyes", new ScreenEyes(TheEyes(), delegate { return true; }));
            object s = Call(f, "CollectSettingsNow");
            return (string)Call(f, "CollectReady", s);
        }

        // model.bin as the suites find it: POE_MODEL, else beside this exe. A station without it cannot
        // answer the eyes clause at all, and says so instead of pretending.
        private static GameEyes TheEyes()
        {
            string path = Environment.GetEnvironmentVariable("POE_MODEL");
            return GameEyes.Load(string.IsNullOrEmpty(path) ? null : path);
        }

        private static bool EyesAreHere(MainForm f)
        {
            GameEyes e = TheEyes();
            if (e.Available) return true;
            TestKit.Skip("CollectReady's own answer", "model.bin is not on this station: " + e.Why);
            return false;
        }

        // A round of his own, as the real invite path makes it: PayNewRound on Start, a row per invite,
        // then the game's own "has joined". priceDiv 0 = the asking price, which is every invite but a
        // haggler's.
        private static void Round(MainForm f, DateTime at, params string[] names)
        {
            SetF(f, "askPriceDiv", (double)Ask);
            Call(f, "PayNewRound", at);
            foreach (string name in names)
            {
                Call(f, "PayInvited", name, at, 0);
                Call(f, "PaySeen", name, true, at);
            }
        }

        private static CollectRow[] Rows(MainForm f)
        {
            return (CollectRow[])Call(f, "CollectRowsNow");
        }

        private static CollectRow Row(MainForm f, string name)
        {
            CollectRow[] rows = Rows(f);
            for (int i = 0; i < rows.Length; i++)
                if (string.Equals(rows[i].Name, name, StringComparison.OrdinalIgnoreCase)) return rows[i];
            return null;
        }

        // What the owner SEES: the overlay's player list, built by ReadPay off the one store.
        private static PayRowView? Shown(MainForm f, string name)
        {
            PayView v = (PayView)Call(f, "ReadPay", new StripFacts());
            if (v.Rows == null) return null;
            for (int i = 0; i < v.Rows.Length; i++)
                if (string.Equals(v.Rows[i].Name, name, StringComparison.OrdinalIgnoreCase)) return v.Rows[i];
            return null;
        }

        private static void Run(string suite, Action test)
        {
            TestKit.Suite(suite);
            try { test(); }
            catch (Exception ex)
            {
                Exception cause = ex is TargetInvocationException && ex.InnerException != null
                    ? ex.InnerException : ex;
                TestKit.Check(false, "the test ran to its end",
                    cause.GetType().Name + ": " + cause.Message);
            }
        }

        public static int RunAll()
        {
            Run("One ledger: an ordinary round fills the bind's notebook", AnOrdinaryRoundFillsTheNotebook);
            Run("One ledger: a haggler's row carries HIS price", AHagglerCarriesHisOwnPrice);
            Run("One ledger: a payment the collector records reaches the list", APaymentReachesTheList);
            Run("One ledger: everybody has paid", EverybodyHasPaid);
            Run("One ledger: the handover's take-over still collects", TheTakeOverStillCollects);
            Run("One ledger: a buyer who left is still collected from", ALeaverIsStillCollectedFrom);
            return TestKit.Fails;
        }

        // ---------------------------------------------------------------- the tests

        // THE DEFECT. No handover anywhere: two buyers invited by the round's own path and seen walking
        // in. On the broken code CollectRowsNow was empty and CollectReady said "тетрадь пуста - некого
        // собирать", because the invites went into payLedger and the bind read a field nothing filled.
        private static void AnOrdinaryRoundFillsTheNotebook()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 0, 0, DateTimeKind.Utc);
                Round(f, at, Alpha, Beta);

                CollectRow[] rows = Rows(f);
                TestKit.Eq(rows.Length, 2, "after an ordinary round the bind has a row per unpaid buyer");
                CollectRow a = Row(f, Alpha);
                CollectRow b = Row(f, Beta);
                TestKit.Ok(a != null, "the first buyer is in the notebook");
                TestKit.Ok(b != null, "and so is the second");
                if (a == null || b == null) return;
                TestKit.Eq(a.Price, Ask, "at the price he was promised");
                TestKit.Eq(a.Paid, 0, "and nothing paid yet");
                TestKit.Eq(b.Price, Ask, "the second at his price too");

                if (!EyesAreHere(f)) return;
                TestKit.Eq(Ready(f), "", "and the bind may start: nothing is missing");
            }
            finally { f.Dispose(); }
        }

        // The haggle rule takes a buyer at the price HE named (design section 6) and PayInvited writes
        // that number, not the asking one. The collection must ask him for his own.
        private static void AHagglerCarriesHisOwnPrice()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 5, 0, DateTimeKind.Utc);
                Round(f, at, Alpha);
                Call(f, "PayInvited", Haggler, at, 3);
                Call(f, "PaySeen", Haggler, true, at);

                CollectRow h = Row(f, Haggler);
                CollectRow a = Row(f, Alpha);
                TestKit.Ok(h != null, "the haggler is in the notebook");
                if (h == null || a == null) return;
                TestKit.Eq(a.Price, Ask, "the ordinary buyer owes the asking price");
                TestKit.Eq(h.Price, 3, "the haggler owes HIS price, not the asking one");
            }
            finally { f.Dispose(); }
        }

        // The point of a collection run: the owner watches the list empty. The credit goes in the way the
        // collecting thread really sends it - ICollectWorld.Credit posts to the UI thread - and is read
        // back off the overlay's own player list. On the broken code the credit landed in the collection's
        // private copy and the list went on showing 0 paid for ever.
        private static void APaymentReachesTheList()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 10, 0, DateTimeKind.Utc);
                Round(f, at, Alpha, Beta);

                // A handle, no window: PostCollect refuses to post without one, exactly as it does in the
                // shipped program. Nothing is shown - the form is never made visible.
                IntPtr handle = f.Handle;
                GC.KeepAlive(handle);

                ((ICollectWorld)f).Credit(Alpha, Ask);

                // Waited on the CONDITION, not on a clock: the post is drained by the pump.
                DateTime limit = DateTime.UtcNow.AddSeconds(5);
                while (DateTime.UtcNow < limit)
                {
                    Application.DoEvents();
                    PayRowView? seen = Shown(f, Alpha);
                    if (seen.HasValue && seen.Value.Paid > 0) break;
                    Thread.Sleep(10);
                }

                PayRowView? shown = Shown(f, Alpha);
                TestKit.Ok(shown.HasValue, "the buyer still has a row in the overlay's list");
                if (!shown.HasValue) return;
                TestKit.Eq(shown.Value.Paid, Ask, "and the list shows what the collector took from him");
                TestKit.Eq(shown.Value.State, PayState.Paid, "the row is marked paid where he can see it");

                TestKit.Ok(Row(f, Alpha) == null, "the paid buyer is off the collection's list");
                TestKit.Eq(Rows(f).Length, 1, "and only the one who still owes is left to ask");

                PayRowView? other = Shown(f, Beta);
                TestKit.Ok(other.HasValue && other.Value.Paid == 0,
                    "nobody else was credited: a payment goes to the named row and no other");
            }
            finally { f.Dispose(); }
        }

        private static void EverybodyHasPaid()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 15, 0, DateTimeKind.Utc);
                Round(f, at, Alpha, Beta);
                // The UI-thread handler the collecting thread's Credit posts to, called straight.
                Call(f, "CollectCredit", (object)new object[] { Alpha, Ask });
                Call(f, "CollectCredit", (object)new object[] { Beta, Ask });

                TestKit.Eq(Rows(f).Length, 0, "nobody is left to ask");
                if (!EyesAreHere(f)) return;
                TestKit.Eq(Ready(f), "все уже заплатили", "and the bind says so instead of starting");
            }
            finally { f.Dispose(); }
        }

        // The rarer case that was the ONLY working one, and must keep working: a `pay>` whisper from a
        // name on his "accept ledgers from" list hands this copy somebody else's round. It must become the
        // ledger the collection walks AND the one the overlay's list shows - one ledger, not two.
        private static void TheTakeOverStillCollects()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 20, 0, DateTimeKind.Utc);
                SetF(f, "ledgerFrom", "Testy_Runner");

                // The whisper as the recruiter's own copy would have written it.
                Ledger his = Ledger.Begin("k7", at)
                    .WithInvite(Alpha, Ask, JoinWay.Engine, at)
                    .WithInvite(Haggler, 3, JoinWay.Haggle, at);
                string[] lines = MainForm.LedgerAskLines(his);
                TestKit.Ok(lines.Length > 0, "the recruiter's copy has a line to whisper");
                if (lines.Length == 0) return;

                bool taken = (bool)Call(f, "HandoverLedgerHeard", "Testy_Runner", lines[0]);
                TestKit.Ok(taken, "the line from a listed name is taken");

                CollectRow a = Row(f, Alpha);
                CollectRow h = Row(f, Haggler);
                TestKit.Ok(a != null && h != null, "both of the other man's rows are there to collect");
                if (a == null || h == null) return;
                TestKit.Eq(a.Price, Ask, "at the price the whisper named");
                TestKit.Eq(h.Price, 3, "the haggler's row at his own, which is why the price travels");

                PayRowView? shown = Shown(f, Alpha);
                TestKit.Ok(shown.HasValue, "and the taken-over rows are in the overlay's list too");

                Ledger one = (Ledger)Call(f, "PayLedgerNow");
                TestKit.Ok(ReferenceEquals(one, Call(f, "CollectLedgerNow")),
                    "the collection and the round name the SAME ledger, not a copy of one");
                TestKit.Eq(one.Id, "k7", "the party's own id came across with it");
            }
            finally { f.Dispose(); }
        }

        // Pinned, NOT changed: Ledger.Incomplete keeps a row that left the area, because a party walks
        // through rooms and a buyer comes back. So the collection still has him on its list, wearing
        // LeftArea. This test exists so that stays a decision and not an accident.
        private static void ALeaverIsStillCollectedFrom()
        {
            MainForm f = Form();
            try
            {
                DateTime at = new DateTime(2026, 12, 24, 20, 25, 0, DateTimeKind.Utc);
                Round(f, at, Alpha, Beta);
                Call(f, "PaySeen", Beta, false, at.AddMinutes(1));

                CollectRow b = Row(f, Beta);
                TestKit.Ok(b != null, "the buyer who left is STILL on the collection's list");
                if (b == null) return;
                TestKit.Eq(b.Price, Ask, "owing what he owed");
                TestKit.Eq(Rows(f).Length, 2, "both buyers are still to be asked");

                PayRowView? shown = Shown(f, Beta);
                TestKit.Ok(shown.HasValue && shown.Value.State == PayState.LeftArea,
                    "and the list says where he went");
            }
            finally { f.Dispose(); }
        }

        // ---------------------------------------------------------------- the inert sender
        //
        // CollectReady asks only whether a sender EXISTS. This one can do nothing: StartThread refuses,
        // so no thread of it can ever be launched, and Type throws if anything ever reached it.
        private sealed class QuietHost : ISenderHost
        {
            public SenderConfig ReadConfig() { return null; }
            public bool InFront(bool strict) { return false; }
            public bool PanicDown() { return false; }
            public string StepText(SenderCursor at) { return ""; }
            public string Expand(string raw) { return raw; }
            public void Type(string text, bool fromJob)
            {
                throw new InvalidOperationException("the suites never type");
            }
            public void Typed(string text, LineSource? source, DateTime at) { }
            public void ShowStop(string reason, int seq, StopOrigin origin) { }
            public void PostWake() { }
            public void PostIdleAfterHold() { }
            public void AdvancePool() { }
            public void AliveChanged(bool alive) { }
            public void StopPendingChanged() { }
            public bool StartThread(ThreadStart body) { return false; }
            public void Borrow() { }
            public void GiveBack() { }
            public void Journal(string kind, string text) { }
            public void Staled(int count) { }
            public DateTime Now { get { return DateTime.UtcNow; } }
            public int Jitter(int maxMs) { return 0; }
            public void Sleep(int ms) { }
        }
    }
}
