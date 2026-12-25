// Taking hagglers, as the PROGRAM does it (payment-collection design, section 6). HaggleTests.cs
// already pins the decider itself; this suite pins the chain around it, which is the part that was
// missing: the engine really asks the rule, the invite really goes out at the offered price, the
// ledger row really carries that price, the round really forgets the dice, and a profile written
// before these settings existed comes up at the design's defaults instead of at zero.
//
// Nothing is shown, typed or clicked. Every name and every message is INVENTED.

using System;
using System.Collections.Generic;
using System.Reflection;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal static class HaggleWiringTests
    {
        private static readonly DateTime T0 = new DateTime(2026, 12, 23, 20, 0, 0);
        private const string Haggler = "Testy_Haggler";

        // A fixed sequence of rolls, so no test depends on luck.
        private sealed class FixedChance : Haggle.IChance
        {
            private readonly int[] _rolls;
            private int _i;
            public int Taken { get { return _i; } }
            public FixedChance(params int[] rolls) { _rolls = rolls; }
            public int Next100()
            {
                int v = _i < _rolls.Length ? _rolls[_i] : 99;
                _i++;
                return v;
            }
        }

        public static void RunAll()
        {
            TestKit.Suite("Haggle wiring - the program takes a haggler");

            double was = Classifier.AskPriceDiv;
            try
            {
                TakenAfterTheWait();
                NotTakenBeforeTheWait();
                ARepeatDoesNotReRoll();
                TheLoserIsTakenAfterTheWait();
                TooBigADiscountIsNotTaken();
                TheRuleReadsTheLiveAskingPrice();
                TheLedgerRowCarriesTheOfferedPrice();
                AStartForgetsTheDice();
                ZeroesInAProfileMeanTheDefaults();
                TheInviteCarriesThePriceToTheLedger();
                TheSettingsRowsReachTheMirrors();
                TheJournalSaysWhy();
                EveryDecisionLeavesALine();
                ABlockedTakeSaysWhichGateStoppedIt();
            }
            finally
            {
                Classifier.AskPriceDiv = was;
            }
        }

        // ---- helpers -------------------------------------------------------

        private static InviteConfig Cfg()
        {
            InviteConfig cfg = new InviteConfig();
            cfg.Slots = 5;
            return cfg;
        }

        private static ChatLine Line(string body)
        {
            return ChatLog.Parse("2026/12/23 20:00:00 1 x [INFO Client 1] " + body);
        }

        // The round as the owner starts it: Start at T0, so Elapsed(now) is the
        // recruiting time the rule is told about.
        private static InviteEngine Started(InviteConfig cfg)
        {
            Classifier.AskPriceDiv = 4.0;
            InviteEngine e = new InviteEngine(cfg, Classifier.ByWords);
            e.NewRound(T0);
            return e;
        }

        private static List<InviteAction> Whisper(InviteEngine e, string text, double minutes)
        {
            return e.Feed(Line("@From " + Haggler + ": " + text), T0.AddMinutes(minutes));
        }

        private static InviteAction? FirstInvite(List<InviteAction> acts)
        {
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Invite) return acts[i];
            return null;
        }

        private static string FirstNote(List<InviteAction> acts)
        {
            for (int i = 0; i < acts.Count; i++)
                if (acts[i].Kind == ActionKind.Note) return acts[i].Text;
            return null;
        }

        // ---- every decision says itself, taken or not -------------------------

        // His own ask: the journal has to show WHY a haggler was taken early -
        // he won the roll - and why one was not - he lost it. Before this only a
        // taken haggler left a line and every refusal was silent, so there was no
        // way to see the dice working at all.
        private static void EveryDecisionLeavesALine()
        {
            InviteConfig cfg = Cfg();
            cfg.Dice = new FixedChance(99);                 // 99 >= 25: lost
            InviteEngine e = Started(cfg);

            string note = FirstNote(Whisper(e, "возьму за 3 дива", 1.0));
            TestKit.Ok(note != null, "a lost roll is written down too");
            if (note == null) return;
            TestKit.Ok(note.IndexOf(Haggler, StringComparison.Ordinal) >= 0, "the line names him");
            TestKit.Ok(note.IndexOf("not taken", StringComparison.Ordinal) >= 0,
                "and says he was not taken");
            TestKit.Ok(note.IndexOf("lost the 25% roll", StringComparison.Ordinal) >= 0,
                "and that the roll is what refused him, in the rule's own words");

            // A taken haggler is not noted twice: his line is the invite's own,
            // which already carries the price and the rule's reason. What matters
            // is that the two takes cannot be confused with each other.
            InviteConfig c2 = Cfg();
            c2.Dice = new FixedChance(0);                   // 0 < 25: won
            InviteEngine e2 = Started(c2);
            InviteAction? won = FirstInvite(Whisper(e2, "возьму за 3 дива", 1.0));
            TestKit.Ok(won.HasValue, "a won roll invites him");
            if (!won.HasValue) return;
            TestKit.Eq(won.Value.Why, "won the 25% roll",
                "and the journalled reason is the lottery, so an early take is readable as luck");
            TestKit.Eq(won.Value.PriceDiv, 3, "with the price he pays");
            TestKit.Eq(FirstNote(Whisper(e2, "возьму за 3 дива", 1.1)) != null, true,
                "while a second whisper from him is noted, not silently dropped");

            // After the wait the reason is the clock, so a normal take can never
            // be read as a lucky one.
            InviteConfig c3 = Cfg();
            c3.Dice = new FixedChance(99);
            InviteEngine e3 = Started(c3);
            InviteAction? late = FirstInvite(Whisper(e3, "возьму за 3 дива", 3.5));
            TestKit.Ok(late.HasValue, "a take after the wait invites him");
            if (!late.HasValue) return;
            TestKit.Ok(late.Value.Why.IndexOf("recruiting longer than", StringComparison.Ordinal) >= 0,
                "and says it was the clock that took him, not luck");
        }

        // A won roll the party rules then refuse: the note has to name the gate,
        // or the journal shows a man taken who never got an invite.
        private static void ABlockedTakeSaysWhichGateStoppedIt()
        {
            InviteConfig cfg = Cfg();
            cfg.Slots = 1;
            cfg.Dice = new FixedChance(0, 0);               // every roll won
            InviteEngine e = Started(cfg);

            // The single slot goes to somebody else, by an ordinary buy whisper.
            e.Feed(Line("@From Testy_Buyer: +"), T0.AddMinutes(0.5));

            List<InviteAction> acts = Whisper(e, "возьму за 3 дива", 1.0);
            TestKit.Eq(FirstInvite(acts).HasValue, false, "no room: the haggler is not invited");
            string note = FirstNote(acts);
            TestKit.Ok(note != null, "and the journal still says what became of him");
            if (note == null) return;
            TestKit.Ok(note.IndexOf("no room", StringComparison.Ordinal) >= 0,
                "naming the gate and not the dice - he won the roll and was refused anyway");
        }

        // ---- the rule, through the engine -----------------------------------

        // His own words: after more than three minutes of filling, take the ones
        // who write for less - and at THEIR price.
        private static void TakenAfterTheWait()
        {
            // Dice that would refuse, to prove the wait alone decides.
            InviteConfig cfg = Cfg();
            cfg.Dice = new FixedChance(99);
            InviteEngine e = Started(cfg);

            List<InviteAction> acts = Whisper(e, "возьму за 3 дива", 3.5);
            InviteAction? inv = FirstInvite(acts);
            TestKit.Ok(inv.HasValue, "3 div at 4 asked, after the three minutes: he is invited");
            if (!inv.HasValue) return;
            TestKit.Eq(inv.Value.Name, Haggler, "and the name comes from the log");
            TestKit.Eq(inv.Value.Text, "/invite " + Haggler, "the chat line is the ordinary one");
            TestKit.Eq(inv.Value.PriceDiv, 3, "the action carries HIS price, not the asking price");
            TestKit.Eq(e.InvitesSent, 1, "and it spends a slot like any other invite");
        }

        // Sooner than that it is a roll, and a lost roll invites nobody.
        private static void NotTakenBeforeTheWait()
        {
            InviteConfig cfg = Cfg();
            cfg.Dice = new FixedChance(99);                 // 99 >= 25: lost
            InviteEngine e = Started(cfg);

            List<InviteAction> acts = Whisper(e, "возьму за 3 дива", 1.0);
            TestKit.Eq(FirstInvite(acts).HasValue, false, "a lost roll at one minute: no invite");
            TestKit.Eq(e.InvitesSent, 0, "and no slot spent");
            TestKit.Ok(e.LastHaggle != null, "the engine did ask the rule");
            if (e.LastHaggle != null)
                TestKit.Eq(e.LastHaggle.Action, Haggle.HaggleAction.TakeLater,
                    "and the rule's answer was 'later', not 'no'");
        }

        // The dice are rolled ONCE per player per ledger: writing again before
        // the wait is over must not buy a second chance.
        private static void ARepeatDoesNotReRoll()
        {
            FixedChance dice = new FixedChance(99, 0, 0, 0);   // lose, then win three times
            InviteConfig cfg = Cfg();
            cfg.Dice = dice;
            InviteEngine e = Started(cfg);

            Whisper(e, "за 3 дива?", 1.0);
            List<InviteAction> again = Whisper(e, "ну за 3 дива", 1.5);
            List<InviteAction> third = Whisper(e, "3 div", 2.0);

            TestKit.Eq(dice.Taken, 1, "the dice were rolled exactly once for this player");
            TestKit.Eq(FirstInvite(again).HasValue, false, "the second whisper does not re-roll");
            TestKit.Eq(FirstInvite(third).HasValue, false, "nor the third");
            TestKit.Eq(e.InvitesSent, 0, "and nobody was invited on a roll he had already lost");
        }

        // "After N minutes a player who lost his roll is taken on their next whisper."
        private static void TheLoserIsTakenAfterTheWait()
        {
            FixedChance dice = new FixedChance(99);
            InviteConfig cfg = Cfg();
            cfg.Dice = dice;
            InviteEngine e = Started(cfg);

            TestKit.Eq(FirstInvite(Whisper(e, "за 3 дива?", 1.0)).HasValue, false,
                "he loses the roll at one minute");

            InviteAction? inv = FirstInvite(Whisper(e, "так что, 3 дива?", 4.0));
            TestKit.Ok(inv.HasValue, "at four minutes his next whisper takes him anyway");
            if (inv.HasValue) TestKit.Eq(inv.Value.PriceDiv, 3, "still at his own price");
            TestKit.Eq(dice.Taken, 1, "and the wait needed no second roll");
        }

        // A discount larger than the allowance is exactly as it was: no invite.
        private static void TooBigADiscountIsNotTaken()
        {
            InviteConfig cfg = Cfg();
            cfg.Dice = new FixedChance(0);                  // dice that would take him
            InviteEngine e = Started(cfg);

            List<InviteAction> acts = Whisper(e, "2 дива дам", 10.0);
            TestKit.Eq(FirstInvite(acts).HasValue, false,
                "2 div at 4 asked is 2 under the allowed 1: no invite, however long the round");
            TestKit.Eq(e.InvitesSent, 0, "no slot spent");
            TestKit.Ok(e.LastHaggle != null, "the rule was still asked");
            if (e.LastHaggle != null)
                TestKit.Eq(e.LastHaggle.Action, Haggle.HaggleAction.TooCheap,
                    "and it said too cheap - which is the owner's to answer");
        }

        // The asking price is the live field, never a number compiled in: at 3
        // asked, 3 div is not haggling at all, and 2 div is 1 under and taken.
        private static void TheRuleReadsTheLiveAskingPrice()
        {
            InviteConfig cfg = Cfg();
            cfg.Dice = new FixedChance(99);
            InviteEngine e = new InviteEngine(cfg, Classifier.ByWords);
            Classifier.AskPriceDiv = 3.0;
            e.NewRound(T0);

            InviteAction? inv = FirstInvite(
                e.Feed(Line("@From " + Haggler + ": за 2 дива"), T0.AddMinutes(5)));
            TestKit.Ok(inv.HasValue, "at 3 asked, 2 div is one under and is taken after the wait");
            if (inv.HasValue) TestKit.Eq(inv.Value.PriceDiv, 2, "at two, which is what he offered");
        }

        // The row the overlay's list and the collection read must hold the price
        // he was PROMISED, not the advertised one.
        private static void TheLedgerRowCarriesTheOfferedPrice()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                DateTime at = T0;
                Set(f, "askPriceDiv", 4.0);
                Call(f, "PayNewRound", at);
                Call(f, "PayInvited", "Testy_Full", at);          // the ordinary path
                Call(f, "PayInvited", Haggler, at, 3);            // the haggler's

                Ledger led = (Ledger)Call(f, "PayLedgerNow");
                LedgerRow full = led.Row("Testy_Full");
                LedgerRow cheap = led.Row(Haggler);
                TestKit.Ok(full != null && cheap != null, "both rows are in the round's ledger");
                if (full == null || cheap == null) return;
                TestKit.Eq(full.Price, 4, "an ordinary invite still owes the asking price");
                TestKit.Eq(cheap.Price, 3, "the haggler's row owes the three he was promised");
            }
            finally { f.Dispose(); }
        }

        // Pressing Start is a new ledger: last round's losers get a fresh roll.
        private static void AStartForgetsTheDice()
        {
            FixedChance dice = new FixedChance(99, 0);      // lose, then win
            InviteConfig cfg = Cfg();
            cfg.Dice = dice;
            InviteEngine e = Started(cfg);

            TestKit.Eq(FirstInvite(Whisper(e, "за 3 дива?", 1.0)).HasValue, false,
                "he loses the roll in the first round");

            e.NewRound(T0.AddMinutes(20));                  // Start again
            InviteAction? inv = FirstInvite(
                e.Feed(Line("@From " + Haggler + ": за 3 дива?"), T0.AddMinutes(21)));
            TestKit.Eq(dice.Taken, 2, "the new round rolled for him again");
            TestKit.Ok(inv.HasValue, "and this time he won it");
            if (inv.HasValue) TestKit.Eq(inv.Value.PriceDiv, 3, "taken at his own price");
        }

        // DataContractJsonSerializer skips field initialisers, so a profile saved
        // before these settings existed reads 0. Zero must mean the design's
        // default - never "no discount allowed", "no wait" or "never take one".
        private static void ZeroesInAProfileMeanTheDefaults()
        {
            Settings s = new Settings();
            s.HaggleDiscountDiv = 0;
            s.HaggleAfterMinutes = 0.0;
            s.HaggleChancePercent = 0;

            InviteConfig raw = s.ToInviteConfig();
            TestKit.Eq(raw.AllowedDiscountDiv, InviteConfig.DefaultHaggleDiscountDiv,
                "an un-normalised zero discount reads as the default 1 div");
            TestKit.Eq(raw.HaggleAfterMinutes, InviteConfig.DefaultHaggleAfterMinutes,
                "a zero wait reads as the default three minutes");
            TestKit.Eq(raw.HaggleChancePercent, InviteConfig.DefaultHaggleChancePercent,
                "a zero chance reads as the default 25%");

            s.NormaliseInvite();
            TestKit.Eq(s.HaggleDiscountDiv, InviteConfig.DefaultHaggleDiscountDiv,
                "and NormaliseInvite writes the default back into the profile");
            TestKit.Eq(s.HaggleAfterMinutes, InviteConfig.DefaultHaggleAfterMinutes, "the wait too");
            TestKit.Eq(s.HaggleChancePercent, InviteConfig.DefaultHaggleChancePercent, "the chance too");

            // His own numbers survive untouched.
            Settings his = new Settings();
            his.HaggleDiscountDiv = 2;
            his.HaggleAfterMinutes = 5.0;
            his.HaggleChancePercent = 70;
            his.NormaliseInvite();
            TestKit.Eq(his.HaggleDiscountDiv, 2, "his own discount is left alone");
            TestKit.Eq(his.HaggleAfterMinutes, 5.0, "his own wait is left alone");
            TestKit.Eq(his.HaggleChancePercent, 70, "his own chance is left alone");
        }

        // The one line of the chain no test may execute - it types into the game.
        // Read instead: the price the engine decided has to reach PayInvited.
        private static void TheInviteCarriesThePriceToTheLedger()
        {
            string src = TestKit.FormSource();
            if (src == null) { TestKit.Skip("the form's sources", "not next to the suite"); return; }
            TestKit.Ok(src.IndexOf("PayInvited(a.Name, DateTime.UtcNow, a.PriceDiv)",
                StringComparison.Ordinal) >= 0,
                "ApplyInviteAction hands the ledger the price the rule decided");
            TestKit.Ok(src.IndexOf("HaggleDetail(a.Name, a.PriceDiv, PayPrice(), a.Why)",
                StringComparison.Ordinal) >= 0,
                "and journals why that player was taken under the asking price");
        }

        // Control -> mirror field -> CaptureSettings. The three boxes are built
        // by BuildHaggleRows into whatever panel the Auto-invite section hands it.
        private static void TheSettingsRowsReachTheMirrors()
        {
            MainForm f = (MainForm)Activator.CreateInstance(typeof(MainForm), true);
            try
            {
                Panel section = new Panel();
                section.Width = Kit.SectionW;
                object[] args = new object[] { section, Kit.PadY };
                MethodInfo build = typeof(MainForm).GetMethod("BuildHaggleRows",
                    BindingFlags.Instance | BindingFlags.NonPublic);
                TestKit.Ok(build != null, "the Auto-invite section has haggle rows to build");
                if (build == null) return;
                build.Invoke(f, args);

                ShadNumeric discount = (ShadNumeric)Get(f, "numHaggleDiscount");
                ShadNumeric wait = (ShadNumeric)Get(f, "numHaggleWait");
                ShadNumeric chance = (ShadNumeric)Get(f, "numHaggleChance");
                TestKit.Ok(discount != null && wait != null && chance != null,
                    "all three boxes exist");
                if (discount == null || wait == null || chance == null) return;

                TestKit.Ok(TestKit.IsDescendant(discount, section), "and they sit in that section");
                TestKit.Eq(discount.Value, InviteConfig.DefaultHaggleDiscountDiv,
                    "the discount box opens at the default");
                TestKit.Eq(wait.Value, (int)InviteConfig.DefaultHaggleAfterMinutes,
                    "the wait box opens at three minutes");
                TestKit.Eq(chance.Value, InviteConfig.DefaultHaggleChancePercent,
                    "the chance box opens at 25");

                discount.Value = 2;
                wait.Value = 5;
                chance.Value = 60;
                TestKit.Eq(Get(f, "haggleDiscountDiv"), 2, "typing in the box writes the mirror field");
                TestKit.Eq(Get(f, "haggleAfterMinutes"), 5.0, "the wait reaches its mirror");
                TestKit.Eq(Get(f, "haggleChancePercent"), 60, "the chance reaches its mirror");

                Settings saved = (Settings)Call(f, "CaptureSettings");
                TestKit.Eq(saved.HaggleDiscountDiv, 2, "and the profile saves the discount");
                TestKit.Eq(saved.HaggleAfterMinutes, 5.0, "and the wait");
                TestKit.Eq(saved.HaggleChancePercent, 60, "and the chance");

                // Back the other way: loading a profile shows his numbers.
                InviteConfig cfg = saved.ToInviteConfig();
                TestKit.Eq(cfg.AllowedDiscountDiv, 2, "the engine's config takes the discount");
                TestKit.Eq(cfg.HaggleAfterMinutes, 5.0, "and the wait");
                TestKit.Eq(cfg.HaggleChancePercent, 60, "and the chance");
            }
            finally { f.Dispose(); }
        }

        // What he reads afterwards about a player invited at three.
        private static void TheJournalSaysWhy()
        {
            string line = MainForm.HaggleDetail(Haggler, 3, 4, "recruiting longer than 3 min");
            TestKit.Ok(line.IndexOf(Haggler, StringComparison.Ordinal) >= 0, "the journal names him");
            TestKit.Ok(line.IndexOf("3 div", StringComparison.Ordinal) >= 0, "and what he pays");
            TestKit.Ok(line.IndexOf("asking 4", StringComparison.Ordinal) >= 0, "and what was asked");
            TestKit.Ok(line.IndexOf("recruiting longer than 3 min", StringComparison.Ordinal) >= 0,
                "and the rule's own reason");
        }

        // ---- reflection ------------------------------------------------------

        private static object Get(object o, string name)
        {
            FieldInfo fi = o.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            if (fi == null) throw new Exception("no field " + name);
            return fi.GetValue(o);
        }

        private static void Set(object o, string name, object value)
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
    }
}
