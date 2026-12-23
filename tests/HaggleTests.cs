using System;

namespace PoeChatMacro
{
    // Offer parsing and the haggle rule (payment-collection design, sections 6
    // and 14 stage 1 task 4). Pure: no clock, no global Random, no settings
    // fields - every number is a constructor argument and the dice come from an
    // injected source.
    //
    // Every name and every message below is INVENTED. The shapes they cover were
    // counted in the owner's real client log (never copied): of 1451 incoming
    // whispers, 42 carry "N div / N див", 3 carry "N d", 8 name chaos, 2 put the
    // unit before the number, 34 name a bare number after "за" with no unit, and
    // 1 writes a fractional amount.
    internal static class HaggleTests
    {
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

        // base 3 div, allowed discount 1 div, take after 3 min, 25% chance.
        private static Haggle Rule(Haggle.IChance dice)
        {
            return new Haggle(3, 1, 3.0, 25, dice);
        }

        public static int RunAll()
        {
            TestKit.Suite("Haggle - offers and the haggle rule");
            Offers();
            Rule6();
            Dice();
            return 0;
        }

        private static void Offer(string message, Haggle.OfferKind kind, double divines, string what)
        {
            Haggle.Offer o = Haggle.ReadOffer(message);
            TestKit.Eq(o.Kind, kind, what + " - kind");
            if (kind == Haggle.OfferKind.Divines || kind == Haggle.OfferKind.Fractional)
                TestKit.Eq(o.Divines, divines, what + " - amount");
        }

        private static void Offers()
        {
            // The common shapes, as people really write them.
            Offer("2 div?", Haggle.OfferKind.Divines, 2.0, "digits then div");
            Offer("2div", Haggle.OfferKind.Divines, 2.0, "no space");
            Offer("2 дива пойдет?", Haggle.OfferKind.Divines, 2.0, "russian div stem");
            Offer("2d ok", Haggle.OfferKind.Divines, 2.0, "single letter d");
            Offer("2 д можно", Haggle.OfferKind.Divines, 2.0, "single letter russian d");
            Offer("2 DIVINE", Haggle.OfferKind.Divines, 2.0, "upper case full word");
            Offer("div 2", Haggle.OfferKind.Divines, 2.0, "unit before the number");

            // A bare number counted as divines only after a haggling preposition.
            Offer("za 2", Haggle.OfferKind.Divines, 2.0, "bare number after za");
            Offer("for 2", Haggle.OfferKind.Divines, 2.0, "bare number after for");
            Offer("za 2 voz", Haggle.OfferKind.Divines, 2.0, "bare number, a word after it");
            Offer("за 2 возьмешь?", Haggle.OfferKind.Divines, 2.0, "the shape counted 34 times in the log");

            // ...but a number that measures something else is not a price. The
            // bare-number rule used to read «за 3 часа» as an offer of three
            // divines and auto-invite a man who was asking about TIME at a price
            // he never named (review 43, 2026-12-23). "za 2 runs" above said the
            // same thing in English and is now what it always was: a count.
            Offer("за 3 часа пройдешь?", Haggle.OfferKind.None, 0.0, "hours are not divines");
            Offer("за 3 ходки", Haggle.OfferKind.None, 0.0, "runs are not divines");
            Offer("за 2 раза", Haggle.OfferKind.None, 0.0, "nor two goes at it");
            Offer("for 3 hours", Haggle.OfferKind.None, 0.0, "the same in English");
            Offer("za 2 runs", Haggle.OfferKind.None, 0.0, "and the English runs");
            // A real offer with a unit word elsewhere in the line still counts:
            // only the word right after the number decides.
            Offer("за 2 дива за 3 часа", Haggle.OfferKind.Divines, 2.0,
                "a named currency is the offer, whatever follows the other number");

            // Nothing to act on.
            Offer("invite pls", Haggle.OfferKind.None, 0.0, "no number at all");
            Offer("i have 2 chars", Haggle.OfferKind.None, 0.0, "a number with no preposition");

            // Shapes the rule must never take (design section 5).
            Offer("2 chaos", Haggle.OfferKind.Mixed, 0.0, "chaos alone is not divines");
            Offer("1 div 20 chaos", Haggle.OfferKind.Mixed, 0.0, "div mixed with chaos");
            Offer("2.5 div", Haggle.OfferKind.Fractional, 2.5, "fractional with a dot");
            Offer("2,5 div", Haggle.OfferKind.Fractional, 2.5, "fractional with a comma");
            Offer("za 2 or 3", Haggle.OfferKind.Ambiguous, 0.0, "two bare numbers, no unit");

            // Several divine amounts in one message add up, as IsUnderAsk does.
            Offer("1 div + 1 div", Haggle.OfferKind.Divines, 2.0, "two divine amounts add up");

            // Rounding up for the hand-invite path (section 5).
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("2,5 div"), 3), 3, "fractional rounds up");
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("2 div"), 3), 2, "whole offer is the price");
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("2 chaos"), 3), 3, "mixed falls back to base");
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("hi"), 3), 3, "no offer falls back to base");
        }

        private static void Rule6()
        {
            // Before the N minutes, a won roll takes the haggler at once.
            Haggle h = Rule(new FixedChance(0));
            Haggle.Decision d = h.Decide("Buyerone", "2 div", 0.5);
            TestKit.Eq(d.Action, Haggle.HaggleAction.TakeNow, "won roll early - take now");
            TestKit.Eq(d.PriceDiv, 2, "won roll early - at the offered price");

            // Past the N minutes the dice are not touched at all.
            FixedChance never = new FixedChance();
            h = Rule(never);
            d = h.Decide("Buyertwo", "2 div", 3.5);
            TestKit.Eq(d.Action, Haggle.HaggleAction.TakeNow, "past N minutes - take now");
            TestKit.Eq(d.PriceDiv, 2, "past N minutes - offered price");
            TestKit.Eq(never.Taken, 0, "past N minutes - no roll");

            // Exactly at N minutes is not yet past it.
            h = Rule(new FixedChance(99));
            d = h.Decide("Buyerthree", "2 div", 3.0);
            TestKit.Eq(d.Action, Haggle.HaggleAction.TakeLater, "exactly N minutes - still later");

            // A discount larger than allowed is shown to the owner, never invited.
            h = Rule(new FixedChance(0));
            d = h.Decide("Buyerfour", "1 div", 0.0);
            TestKit.Eq(d.Action, Haggle.HaggleAction.TooCheap, "discount over the allowance");
            TestKit.Eq(d.PriceDiv, 3, "too cheap - price stays the base");

            // The asking price itself is not haggling.
            h = Rule(new FixedChance(0));
            d = h.Decide("Buyerfive", "3 div", 0.0);
            TestKit.Eq(d.Action, Haggle.HaggleAction.NotHaggling, "the asking price is not an offer");
            TestKit.Eq(d.PriceDiv, 3, "not haggling - base price");
            d = h.Decide("Buyersix", "5 div", 0.0);
            TestKit.Eq(d.Action, Haggle.HaggleAction.NotHaggling, "over the asking price");

            // Mixed or fractional offers never reach the rule.
            h = Rule(new FixedChance(0));
            TestKit.Eq(h.Decide("Buyerseven", "2 chaos", 9.0).Action,
                Haggle.HaggleAction.NotTaken, "chaos offer - not taken by the rule");
            TestKit.Eq(h.Decide("Buyereight", "2,5 div", 9.0).Action,
                Haggle.HaggleAction.NotTaken, "fractional offer - not taken by the rule");
            TestKit.Eq(h.Decide("Buyernine", "za 2 or 3", 9.0).Action,
                Haggle.HaggleAction.NotTaken, "ambiguous offer - not taken by the rule");

            // No offer in the message is no decision of ours.
            TestKit.Eq(h.Decide("Buyerten", "invite pls", 9.0).Action,
                Haggle.HaggleAction.NoOffer, "no offer at all");

            // An allowance of zero takes nothing but the full price.
            Haggle strict = new Haggle(3, 0, 3.0, 25, new FixedChance(0));
            TestKit.Eq(strict.Decide("Buyereleven", "2 div", 9.0).Action,
                Haggle.HaggleAction.TooCheap, "zero allowance refuses any discount");

            // A pasted or troll number past int range used to come back as a
            // TAKE at -2147483648 div: the cast wrapped, the discount
            // subtraction overflowed straight past the TooCheap guard, and
            // LedgerRow.Make then refused the row - so the player was invited
            // owing nothing, with no row on the panel and no debt to follow
            // (review 44, 2026-12-23).
            Haggle big = Rule(new FixedChance(0));
            Haggle.Decision huge = big.Decide("Buyerseventeen", "дам 10000000000 див", 0.5);
            TestKit.Eq(huge.Action, Haggle.HaggleAction.NotHaggling,
                "an offer past int range is above the asking price, not a haggle");
            TestKit.Ok(huge.PriceDiv >= 1, "and never a price below one divine");
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("10000000000 div"), 3), 3,
                "the hand-invite price does not wrap either");
            TestKit.Eq(Haggle.PriceForHand(Haggle.ReadOffer("za 2"), 3), 2,
                "control: an ordinary offer is still the price");
        }

        private static void Dice()
        {
            // Rolled once per player per ledger: a repeated whisper does not re-roll.
            FixedChance dice = new FixedChance(99, 0);
            Haggle h = Rule(dice);
            TestKit.Eq(h.Decide("Buyertwelve", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeLater, "lost roll - later");
            TestKit.Eq(h.Decide("Buyertwelve", "2 div", 1.0).Action,
                Haggle.HaggleAction.TakeLater, "repeat whisper - still later");
            TestKit.Eq(dice.Taken, 1, "one roll per player per ledger");

            // A loser is taken on the next whisper once the N minutes have passed.
            TestKit.Eq(h.Decide("Buyertwelve", "2 div", 3.5).Action,
                Haggle.HaggleAction.TakeNow, "loser taken after N minutes");
            TestKit.Eq(dice.Taken, 1, "still no second roll");

            // Names are compared case-insensitively, like the ledger's rows.
            TestKit.Eq(h.Decide("BUYERTWELVE", "2 div", 1.0).Action,
                Haggle.HaggleAction.TakeLater, "same player in other case - no new roll");
            TestKit.Eq(dice.Taken, 1, "case does not buy a second roll");

            // A different player gets their own roll.
            TestKit.Eq(h.Decide("Buyerthirteen", "2 div", 1.0).Action,
                Haggle.HaggleAction.TakeNow, "second player rolls for himself");
            TestKit.Eq(dice.Taken, 2, "two players, two rolls");

            // A new ledger forgets the rolls - asserted on the SAME instance, so
            // emptying NewLedger's body fails here instead of landing on a fresh
            // object that had nothing to forget. Lose the roll, start a new
            // ledger, whisper again inside the N minutes with a winning die.
            FixedChance again = new FixedChance(99, 0);
            Haggle sameInstance = Rule(again);
            TestKit.Eq(sameInstance.Decide("Buyersixteen", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeLater, "new ledger - lost the first roll");
            sameInstance.NewLedger();
            TestKit.Eq(sameInstance.Decide("Buyersixteen", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeNow, "new ledger rolls the same player again");
            TestKit.Eq(again.Taken, 2, "new ledger took a second roll");

            // A nameless whisper is rolled for without being remembered, so it
            // cannot burn the dice for every later unnamed caller.
            FixedChance blank = new FixedChance(99, 0);
            Haggle anon = Rule(blank);
            TestKit.Eq(anon.Decide(null, "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeLater, "nameless whisper - lost its own roll");
            TestKit.Eq(anon.Decide("  ", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeNow, "blank name rolls for itself, not the first one's key");
            TestKit.Eq(blank.Taken, 2, "two nameless whispers, two rolls");

            // The chance bounds: 0% never takes early, 100% always does.
            Haggle none = new Haggle(3, 1, 3.0, 0, new FixedChance(0));
            TestKit.Eq(none.Decide("Buyerfourteen", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeLater, "0% never takes early");
            Haggle all = new Haggle(3, 1, 3.0, 100, new FixedChance(99));
            TestKit.Eq(all.Decide("Buyerfifteen", "2 div", 0.5).Action,
                Haggle.HaggleAction.TakeNow, "100% always takes early");
        }
    }
}
