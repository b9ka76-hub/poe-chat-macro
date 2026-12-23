using System;
using System.Collections.Generic;
using System.Globalization;

namespace PoeChatMacro
{
    // Offers and the haggle rule (payment-collection design, section 6).
    //
    // Pure and deterministic: no clock, no global Random, no settings fields.
    // The four numbers of section 13 are constructor arguments and the dice come
    // from an injected source, so a test decides every outcome.
    //
    // NOT stateless, though: an instance remembers who it has rolled for, which
    // is per-ledger state. The engine must therefore hold exactly ONE instance
    // per ledger and call NewLedger() when a round starts - a fresh instance per
    // whisper would re-roll everybody, and a shared instance that never hears
    // about a new round would carry old losers into it.
    //
    // Only whole Divine Orbs are a price (design section 5). An offer that mixes
    // in another currency, that is not a whole number, or that is a bare number
    // the message does not pin down is never taken by the rule: it goes to the
    // owner, exactly as a too-large discount does today.
    //
    // The shapes recognised here were counted in the owner's real log, never
    // copied from it: of 1451 incoming whispers, 42 write "N div" or "N див",
    // 3 write "N d", 8 name chaos, 2 put the unit before the number, 34 name a
    // bare number after "за", and 1 writes a fractional amount.
    internal sealed class Haggle
    {
        // Where the chance comes from. The engine passes a Random-backed source;
        // a test passes a fixed sequence.
        public interface IChance
        {
            // 0..99.
            int Next100();
        }

        public sealed class RandomChance : IChance
        {
            private readonly Random _rng;
            public RandomChance(Random rng) { _rng = rng == null ? new Random() : rng; }
            public int Next100() { return _rng.Next(100); }
        }

        public enum OfferKind
        {
            None,        // the message names no price we can read
            Divines,     // a whole number of divine orbs
            Fractional,  // divines, but not a whole number
            Mixed,       // another currency is named as well, or instead
            Ambiguous    // bare numbers that could mean several things
        }

        // What a message offered. Immutable.
        public sealed class Offer
        {
            private readonly OfferKind _kind;
            private readonly double _divines;

            public Offer(OfferKind kind, double divines)
            {
                _kind = kind;
                _divines = divines;
            }

            public OfferKind Kind { get { return _kind; } }

            // Only meaningful for Divines and Fractional.
            public double Divines { get { return _divines; } }
        }

        public enum HaggleAction
        {
            NoOffer,      // nothing to decide - the message named no price
            NotHaggling,  // the asking price or more; not our business
            TakeNow,      // invite at the offered price
            TakeLater,    // lost the roll; taken on the next whisper after N minutes
            TooCheap,     // discount larger than allowed - show the owner, no invite
            NotTaken      // mixed / fractional / ambiguous - show the owner, no invite
        }

        // The rule's answer for one whisper. Immutable.
        public sealed class Decision
        {
            private readonly HaggleAction _action;
            private readonly int _priceDiv;
            private readonly string _reason;

            public Decision(HaggleAction action, int priceDiv, string reason)
            {
                _action = action;
                _priceDiv = priceDiv;
                _reason = reason;
            }

            public HaggleAction Action { get { return _action; } }

            // What the player owes if invited: the offered price for a taken
            // haggler, the base price everywhere else.
            public int PriceDiv { get { return _priceDiv; } }

            public string Reason { get { return _reason; } }
        }

        private readonly int _basePriceDiv;
        private readonly int _allowedDiscountDiv;
        private readonly double _takeAfterMinutes;
        private readonly int _chancePercent;
        private readonly IChance _dice;

        // Players whose dice have been rolled for this ledger, lower-cased.
        // The only mutable state: section 6 rolls once per player per ledger.
        private readonly Dictionary<string, bool> _rolled =
            new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        public Haggle(int basePriceDiv, int allowedDiscountDiv,
            double takeAfterMinutes, int chancePercent, IChance dice)
        {
            if (basePriceDiv < 0) basePriceDiv = 0;
            if (allowedDiscountDiv < 0) allowedDiscountDiv = 0;
            if (takeAfterMinutes < 0.0) takeAfterMinutes = 0.0;
            if (chancePercent < 0) chancePercent = 0;
            if (chancePercent > 100) chancePercent = 100;

            _basePriceDiv = basePriceDiv;
            _allowedDiscountDiv = allowedDiscountDiv;
            _takeAfterMinutes = takeAfterMinutes;
            _chancePercent = chancePercent;
            _dice = dice == null ? new RandomChance(new Random()) : dice;
        }

        // A new ledger forgets who has already been rolled for.
        public void NewLedger()
        {
            _rolled.Clear();
        }

        // recruitingMinutes: how long recruiting has run for THIS ledger,
        // stopped time excluded. The caller measures it; this class never reads
        // a clock.
        public Decision Decide(string name, string message, double recruitingMinutes)
        {
            Offer offer = ReadOffer(message);

            if (offer.Kind == OfferKind.None)
                return new Decision(HaggleAction.NoOffer, _basePriceDiv, "no price in the message");

            if (offer.Kind == OfferKind.Mixed)
                return new Decision(HaggleAction.NotTaken, _basePriceDiv, "another currency named");
            if (offer.Kind == OfferKind.Fractional)
                return new Decision(HaggleAction.NotTaken, _basePriceDiv, "not whole divines");
            if (offer.Kind == OfferKind.Ambiguous)
                return new Decision(HaggleAction.NotTaken, _basePriceDiv, "the number is ambiguous");

            int offered = Whole(offer.Divines);
            if (offered >= _basePriceDiv)
                return new Decision(HaggleAction.NotHaggling, _basePriceDiv, "the asking price or more");

            int discount = _basePriceDiv - offered;
            if (discount > _allowedDiscountDiv)
                return new Decision(HaggleAction.TooCheap, _basePriceDiv,
                    "discount " + discount + " over the allowed " + _allowedDiscountDiv);

            if (recruitingMinutes > _takeAfterMinutes)
                return new Decision(HaggleAction.TakeNow, offered,
                    "recruiting longer than " + Num(_takeAfterMinutes) + " min");

            // One roll per player per ledger - but only a named player can be
            // remembered. A nameless caller is rolled for without being written
            // down, so the first unnamed whisper cannot burn the dice for every
            // later one by collapsing them all to the same empty key.
            string key = name == null ? "" : name.Trim();
            bool named = key.Length > 0;
            if (named)
            {
                if (_rolled.ContainsKey(key))
                    return new Decision(HaggleAction.TakeLater, _basePriceDiv,
                        "already rolled for this ledger");
                _rolled[key] = true;
            }
            if (_dice.Next100() < _chancePercent)
                return new Decision(HaggleAction.TakeNow, offered,
                    "won the " + _chancePercent + "% roll");

            return new Decision(HaggleAction.TakeLater, _basePriceDiv,
                "lost the " + _chancePercent + "% roll");
        }

        // The price for a player the owner invites by hand after such a whisper
        // (design section 5): the offer, a fractional offer rounded up to a whole
        // divine, and the base price when there is nothing usable to go on.
        public static int PriceForHand(Offer offer, int basePriceDiv)
        {
            if (offer == null) return basePriceDiv;
            if (offer.Kind != OfferKind.Divines && offer.Kind != OfferKind.Fractional)
                return basePriceDiv;
            if (offer.Divines <= 0.0) return basePriceDiv;
            // A number that does not fit in a price is not a price: a pasted or
            // troll amount above int range used to wrap to -2147483648 here and
            // in Decide (measured 2026-12-23), and a row refused for price < 1
            // means a player invited owing nothing, on no panel and in no
            // debtors file. Nothing usable to go on -> the base price.
            if (offer.Divines > int.MaxValue) return basePriceDiv;
            return (int)Math.Ceiling(offer.Divines - 0.0000001);
        }

        // The offered sum as a price. The cast is the whole point: (int) of a
        // double past int range wraps to int.MinValue, and the discount
        // subtraction below it then overflows straight past the TooCheap guard.
        private static int Whole(double divines)
        {
            if (divines <= 0.0) return 0;
            if (divines >= int.MaxValue) return int.MaxValue;
            return (int)divines;
        }

        // ------------------------------------------------------------------
        // Reading the offer

        private static readonly string[] Prepositions = { "за", "za", "for", "fo" };

        // The sum a message offers. Never throws; an unreadable message is None.
        public static Offer ReadOffer(string message)
        {
            if (string.IsNullOrEmpty(message)) return new Offer(OfferKind.None, 0.0);
            string low = message.ToLowerInvariant();

            double divines = 0.0;
            bool anyDivine = false;
            bool anyOther = false;
            bool anyFraction = false;
            int bareCount = 0;
            double firstBare = 0.0;
            bool hasPreposition = false;

            string prevWord = "";
            int i = 0;
            while (i < low.Length)
            {
                char c = low[i];

                if (char.IsLetter(c))
                {
                    int ws = i;
                    while (i < low.Length && char.IsLetter(low[i])) i++;
                    prevWord = low.Substring(ws, i - ws);
                    if (IsPreposition(prevWord)) hasPreposition = true;
                    continue;
                }

                if (!char.IsDigit(c)) { i++; continue; }

                int start = i;
                while (i < low.Length && char.IsDigit(low[i])) i++;
                bool fraction = false;
                if (i + 1 < low.Length && (low[i] == '.' || low[i] == ',') && char.IsDigit(low[i + 1]))
                {
                    fraction = true;
                    i++;
                    while (i < low.Length && char.IsDigit(low[i])) i++;
                }

                double n;
                if (!double.TryParse(low.Substring(start, i - start).Replace(',', '.'),
                        NumberStyles.Float, CultureInfo.InvariantCulture, out n))
                    continue;

                // The unit written after the number, if any.
                int j = i;
                while (j < low.Length && low[j] == ' ') j++;
                int us = j;
                while (j < low.Length && char.IsLetter(low[j])) j++;
                string unitAfter = low.Substring(us, j - us);

                int kind = UnitKind(unitAfter);
                if (kind == 0) kind = UnitKind(prevWord);

                if (kind == 1)
                {
                    divines += n;
                    anyDivine = true;
                    if (fraction) anyFraction = true;
                    i = j;
                    prevWord = unitAfter;
                    continue;
                }
                if (kind == 2)
                {
                    anyOther = true;
                    i = j;
                    prevWord = unitAfter;
                    continue;
                }

                // A number that measures something which is not money: «за 3
                // часа», «за 3 ходки», "for 3 hours". The bare-number rule used
                // to read those as an offer of three divines and, inside the
                // discount window, auto-invite a man at a price he never named
                // (measured 2026-12-23). The word right after the number is what
                // decides, so a real offer elsewhere in the line still counts.
                if (MeasuresSomethingElse(unitAfter))
                {
                    i = j;
                    prevWord = unitAfter;
                    continue;
                }

                // No unit on either side: a bare number. It is a price only if the
                // message names one somewhere ("за 2", "for 2").
                bareCount++;
                if (bareCount == 1)
                {
                    firstBare = n;
                    if (fraction) anyFraction = true;
                }
            }

            if (anyOther) return new Offer(OfferKind.Mixed, 0.0);

            if (anyDivine)
            {
                if (anyFraction || divines != Math.Floor(divines))
                    return new Offer(OfferKind.Fractional, divines);
                return new Offer(OfferKind.Divines, divines);
            }

            if (!hasPreposition || bareCount == 0) return new Offer(OfferKind.None, 0.0);
            if (bareCount > 1) return new Offer(OfferKind.Ambiguous, 0.0);
            if (anyFraction || firstBare != Math.Floor(firstBare))
                return new Offer(OfferKind.Fractional, firstBare);
            return new Offer(OfferKind.Divines, firstBare);
        }

        private static bool IsPreposition(string word)
        {
            for (int i = 0; i < Prepositions.Length; i++)
                if (word == Prepositions[i]) return true;
            return false;
        }

        // Words that count something other than money, as stems: the time and
        // the number of runs are what buyers ask about in the same shape a price
        // is offered in («за 3 часа» against «за 3 дива»). Kept deliberately
        // short - a word NOT in this list is still read as a bare number, which
        // is the shape the measurement found 34 times in 1451 whispers, so
        // «за 2 возьмешь?» is an offer as it always was.
        private static readonly string[] OtherUnits =
        { "час", "мин", "ход", "раз", "попыт", "заход", "прогон", "круг", "трай",
          "hour", "min", "run", "map", "try", "tries", "time", "day", "week", "attempt" };

        private static bool MeasuresSomethingElse(string word)
        {
            if (string.IsNullOrEmpty(word)) return false;
            for (int i = 0; i < OtherUnits.Length; i++)
                if (word.StartsWith(OtherUnits[i], StringComparison.Ordinal)) return true;
            return false;
        }

        // 0 = not a currency, 1 = divine orbs, 2 = some other currency.
        // The divine spellings match the classifier's own (Classifier.IsUnderAsk).
        private static int UnitKind(string word)
        {
            if (string.IsNullOrEmpty(word)) return 0;
            if (word == "d" || word == "д"
                || word.StartsWith("div", StringComparison.Ordinal)
                || word.StartsWith("див", StringComparison.Ordinal)) return 1;
            if (word == "c" || word == "хс"
                || word.StartsWith("chaos", StringComparison.Ordinal)
                || word.StartsWith("хао", StringComparison.Ordinal)
                || word.StartsWith("хаус", StringComparison.Ordinal)
                || word.StartsWith("ex", StringComparison.Ordinal)
                || word.StartsWith("экз", StringComparison.Ordinal)) return 2;
            return 0;
        }

        private static string Num(double v)
        {
            return v.ToString("0.##", CultureInfo.InvariantCulture);
        }
    }
}
