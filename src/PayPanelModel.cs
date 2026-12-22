using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;

namespace PoeChatMacro
{
    // What the payment panel says. Plain data and pure functions: no control,
    // no font, no colour, so every state is checked without a screen.
    //
    // The words are the owner's own, approved on 2026-12-23
    // (docs\superpowers\specs\2026-12-23-payment-collection-design.md, 9).
    // Nothing here decides anything: the ledger hands it rows, it hands back
    // lines.

    // Which head line the panel wears. It appears with the first invite and
    // changes when the collect bind is pressed.
    internal enum PayPhase
    {
        Recruiting,
        Collecting
    }

    // A row's state, from the invite to the end of collection (section 5).
    internal enum PayState
    {
        Invited,        // the invite is out
        InParty,        // seen in the party
        Queued,         // collection has started, this one's turn has not come
        RequestSent,    // a /tradewith went out
        TradeOpen,      // the trade window is open with this player
        Paid,           // paid >= price
        Traded,         // stage 1: a trade happened, the amount was never read
        Underpaid,      // paid something, less than the price
        NoAnswer,       // the request was never answered
        LeftArea        // walked out; not final, they may come back and pay
    }

    // One ledger row as the panel needs it. Immutable, and it refuses nonsense
    // at the boundary rather than painting it.
    internal struct PayRowView
    {
        public readonly string Name;
        public readonly int Price;      // whole Divine Orbs
        public readonly int Paid;       // whole Divine Orbs taken so far
        public readonly PayState State;

        public PayRowView(string name, int price, int paid, PayState state)
        {
            if (name == null) throw new ArgumentNullException("name");
            if (name.Trim().Length == 0) throw new ArgumentException("a row needs a name", "name");
            if (price < 0) throw new ArgumentOutOfRangeException("price", "a price is not negative");
            if (paid < 0) throw new ArgumentOutOfRangeException("paid", "a paid sum is not negative");
            Name = name;
            Price = price;
            Paid = paid;
            State = state;
        }
    }

    internal static class PayPanelModel
    {
        public const string RecruitWord = "Набор";
        public const string CollectWord = "Сбор оплаты";
        public const string RoundWord = "круг";
        public const string OfWord = "из";
        public const string WhisperFailed = "шёпот не дошёл";
        public const string Dot = " · ";
        public const int NameGap = 4;       // between the name column and the price
        public const int PriceGap = 3;      // between the price and the state

        // "Набор · 3 из 5" while recruiting, "Сбор оплаты · круг 1 из 3" during
        // collection, plus the two things stage 1 has to admit to: trades it
        // could not attribute, and a whisper the game would not send.
        public static string Head(PayPhase phase, int inParty, int target, int round, int rounds,
                                 int unattributed, bool whisperFailed)
        {
            if (inParty < 0) throw new ArgumentOutOfRangeException("inParty", "a party count is not negative");
            if (target < 0) throw new ArgumentOutOfRangeException("target", "a target is not negative");
            if (round < 0) throw new ArgumentOutOfRangeException("round", "a round is not negative");
            if (rounds < 0) throw new ArgumentOutOfRangeException("rounds", "a round count is not negative");
            if (unattributed < 0)
                throw new ArgumentOutOfRangeException("unattributed", "a count of trades is not negative");

            string head = phase == PayPhase.Collecting
                ? CollectWord + Dot + RoundWord + " " + N(round) + " " + OfWord + " " + N(rounds)
                : RecruitWord + Dot + N(inParty) + " " + OfWord + " " + N(target);
            if (unattributed > 0) head += Dot + Unattributed(unattributed);
            if (whisperFailed) head += Dot + WhisperFailed;
            return head;
        }

        // "1 трейд не распознан", "2 трейда не распознано", "5 трейдов не распознано".
        public static string Unattributed(int n)
        {
            if (n < 0) throw new ArgumentOutOfRangeException("n", "a count of trades is not negative");
            int hundred = n % 100;
            int ten = n % 10;
            if (hundred >= 11 && hundred <= 14) return N(n) + " трейдов не распознано";
            if (ten == 1) return N(n) + " трейд не распознан";
            if (ten >= 2 && ten <= 4) return N(n) + " трейда не распознано";
            return N(n) + " трейдов не распознано";
        }

        // The third column: what has happened to this player.
        public static string StateText(PayRowView row)
        {
            switch (row.State)
            {
                case PayState.Invited: return "приглашён";
                case PayState.InParty: return "в пати";
                case PayState.Queued: return "☐ в очереди";
                case PayState.RequestSent: return "… запрос отправлен";
                case PayState.TradeOpen: return "… трейд открыт";
                case PayState.Paid: return "✓ " + N(row.Paid) + "/" + N(row.Price);
                case PayState.Traded: return "✓ трейд";
                case PayState.Underpaid: return N(row.Paid) + "/" + N(row.Price) + " недоплатил";
                case PayState.NoAnswer: return "✗ нет ответа";
                case PayState.LeftArea: return "✗ ушёл из зоны";
                default: throw new ArgumentOutOfRangeException("row", "unknown state " + row.State);
            }
        }

        // The price column, whole divines only: "4 div".
        public static string PriceText(PayRowView row)
        {
            return N(row.Price) + " div";
        }

        // One line: a leading space, then the three columns, padded to the
        // widths the caller measured over the whole panel.
        public static string Row(PayRowView row, int nameWidth, int priceWidth)
        {
            if (nameWidth < 0) throw new ArgumentOutOfRangeException("nameWidth");
            if (priceWidth < 0) throw new ArgumentOutOfRangeException("priceWidth");
            return " " + row.Name.PadRight(nameWidth) + new string(' ', NameGap)
                 + PriceText(row).PadRight(priceWidth) + new string(' ', PriceGap)
                 + StateText(row);
        }

        // Every row, aligned on the widest name and the widest price.
        public static ReadOnlyCollection<string> Rows(IList<PayRowView> rows)
        {
            if (rows == null) throw new ArgumentNullException("rows");
            int nameWidth = 0, priceWidth = 0;
            for (int i = 0; i < rows.Count; i++)
            {
                if (rows[i].Name.Length > nameWidth) nameWidth = rows[i].Name.Length;
                int p = PriceText(rows[i]).Length;
                if (p > priceWidth) priceWidth = p;
            }
            List<string> lines = new List<string>(rows.Count);
            for (int i = 0; i < rows.Count; i++) lines.Add(Row(rows[i], nameWidth, priceWidth));
            return new ReadOnlyCollection<string>(lines);
        }

        // The whole panel: the head line, then the rows in the order given.
        public static ReadOnlyCollection<string> Panel(PayPhase phase, int inParty, int target,
                                                       int round, int rounds, int unattributed,
                                                       bool whisperFailed, IList<PayRowView> rows)
        {
            if (rows == null) throw new ArgumentNullException("rows");
            List<string> lines = new List<string>(rows.Count + 1);
            lines.Add(Head(phase, inParty, target, round, rounds, unattributed, whisperFailed));
            lines.AddRange(Rows(rows));
            return new ReadOnlyCollection<string>(lines);
        }

        // Digits never follow the machine's locale: the panel is read beside the
        // game's own numbers.
        private static string N(int n)
        {
            return n.ToString(CultureInfo.InvariantCulture);
        }
    }
}
