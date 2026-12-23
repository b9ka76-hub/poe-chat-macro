using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace PoeChatMacro
{
    // The party ledger: every invited player, the price that player owes, what
    // has been paid, and a state. Design:
    // docs\superpowers\specs\2026-12-23-payment-collection-design.md sections 5,
    // 7, 8 and 11-12; stage-1 tasks 3 and 5 of section 14.
    //
    // It is a pure class - no window, no typing, no screen grab, no thread of
    // its own. Every edit returns a NEW ledger, so a ledger already handed to
    // the panel or to another thread never changes under it; an edit that
    // changes nothing returns the same instance.
    //
    // Two rules it exists to keep:
    //   * a payment is never credited to a row that was not addressed by name -
    //     an unknown name credits nobody and creates nothing here (rows are
    //     made only by an explicit invite from the caller);
    //   * what the program cannot know is a STATE, never a guess. A trade the
    //     program saw but could not read the amount of is Traded, not Paid.
    //
    // The file (Save/Load) sits beside the journal, is plain text, and holds
    // only character names, prices and times - nothing secret, and never the
    // settings file.

    // Where a row stands. Order is the stage-1 and stage-2 flow of section 5.
    internal enum PayState
    {
        Invited = 0,      // the invite was made, the player has not been seen
        InParty = 1,      // seen joining the area, or counted on the panel
        Queued = 2,       // collection started, waiting its turn
        RequestSent = 3,  // /tradewith was typed for this row
        TradeOpen = 4,    // a trade window with this player is open
        Paid = 5,         // paid >= price
        Underpaid = 6,    // something was paid, less than the price
        NoAnswer = 7,     // asked, nothing came back
        LeftArea = 8,     // left the area; still in the queue for later rounds
        Traded = 9        // a trade happened, the amount was not read (stage 1)
    }

    // How the player got into the party. Kept per row because the price rule
    // and the panel both read it.
    internal enum JoinWay
    {
        Engine = 0,      // the engine's own invite after a Buy verdict
        Haggle = 1,      // taken by the haggle rule, at the price they named
        Hand = 2,        // the owner's own invite (overlay [+] or typed)
        InviteBack = 3,  // the plate flow
        Runner = 4,      // a row of a received pay> line
        Trade = 5        // appeared on a trade request during collection
    }

    // One player's row. Immutable.
    internal sealed class LedgerRow
    {
        private readonly string _name;
        private readonly int _price;
        private readonly int _paid;
        private readonly PayState _state;
        private readonly int _attempts;
        private readonly DateTime _invitedAt;
        private readonly JoinWay _way;
        private readonly bool _tradeDone;

        private LedgerRow(string name, int price, int paid, PayState state,
                          int attempts, DateTime invitedAt, JoinWay way, bool tradeDone)
        {
            _name = name;
            _price = price;
            _paid = paid;
            _state = state;
            _attempts = attempts;
            _invitedAt = invitedAt;
            _way = way;
            _tradeDone = tradeDone;
        }

        // The name as the game wrote it the first time we saw it. Compared
        // case-insensitively everywhere; a name that cannot be written to the
        // ledger file (tab, newline) is refused instead of being mangled.
        public string Name { get { return _name; } }
        public int Price { get { return _price; } }
        public int Paid { get { return _paid; } }
        public PayState State { get { return _state; } }
        // How many trade requests this row has had. The rounds are judged on it.
        public int Attempts { get { return _attempts; } }
        public DateTime InvitedAt { get { return _invitedAt; } }
        public JoinWay Way { get { return _way; } }

        // A trade with this player happened, whatever it was worth. Kept apart
        // from the sum on purpose (the owner's answer, 2026-12-23): "never send
        // him another trade" and "has paid in full" are two different facts. A
        // man who traded and is still 2 of 4 keeps saying «2/4 недоплатил», and
        // the 2 div he still owes reach the debtors file - he is simply never
        // asked for another trade.
        public bool TradeDone { get { return _tradeDone; } }

        // The invite was made and nothing has been seen of the player since -
        // not in the party, not in the zone, not on a trade. A man who never
        // came never owed anything, so such a row is not a debtor (the owner's
        // answer, 2026-12-23): the program stops inviting him, and that is all.
        public bool NeverCame { get { return _state == PayState.Invited; } }

        // Nothing more is owed: the money is in, or a trade the program saw
        // but could not read the amount of closed it with nothing paid.
        public bool Complete
        {
            get { return _state == PayState.Traded || (_price > 0 && _paid >= _price); }
        }

        // Nothing more will be ASKED of this player. Wider than Complete: a row
        // that part-paid and then traded still owes, and still says so, but the
        // collector must never send it a second trade request.
        public bool AsksNothingMore { get { return Complete || _tradeDone; } }

        public int Left { get { return _price - _paid > 0 ? _price - _paid : 0; } }

        // Null when the row could not be defended: no name, a name the file
        // cannot hold, or a price that is not a whole number of divines >= 1.
        //
        // Price 0 is REFUSED. Every invite path of the design (section 5) hands
        // over either the base price or the price the player named, rounded up
        // to a whole divine, so a 0 here is a caller's bug - an unread setting
        // or an unparsed offer - never a real price. Taking it would make a row
        // that Complete can never satisfy (price > 0 && paid >= price): it
        // would sit in the queue for ever and then reach the debtors file owing
        // 0. Refusing it loses the invite at the one place that can still see
        // why, instead of writing a real debt off as paid.
        public static LedgerRow Make(string name, int price, JoinWay way, DateTime at)
        {
            string n = Clean(name);
            if (n == null) return null;
            if (price < 1) return null;
            if (way < JoinWay.Engine || way > JoinWay.Trade) return null;
            return new LedgerRow(n, price, 0, PayState.Invited, 0, Storable(at), way, false);
        }

        // Only for Load, which has already read the stored fields. The trade
        // mark is stored with the row: without it a restart would forget that
        // this player has already traded and the collector would send him a
        // second request, which is the one thing he must never get.
        internal static LedgerRow Restore(string name, int price, int paid, PayState state,
                                          int attempts, DateTime at, JoinWay way, bool tradeDone)
        {
            string n = Clean(name);
            if (n == null) return null;
            // Same price rule as Make: a stored 0-price row could never
            // complete, so it is dropped like any other unreadable row.
            if (price < 1 || paid < 0 || attempts < 0) return null;
            if (state < PayState.Invited || state > PayState.Traded) return null;
            if (way < JoinWay.Engine || way > JoinWay.Trade) return null;
            return new LedgerRow(n, price, paid, state, attempts, at, way, tradeDone);
        }

        private static string Clean(string name)
        {
            if (name == null) return null;
            string n = name.Trim();
            if (n.Length == 0) return null;
            if (n.IndexOf('\t') >= 0 || n.IndexOf('\r') >= 0 || n.IndexOf('\n') >= 0) return null;
            return n;
        }

        // Whole milliseconds, so a live row and its reloaded copy read the same.
        private static DateTime Storable(DateTime at)
        {
            return new DateTime(at.Ticks - at.Ticks % TimeSpan.TicksPerMillisecond, at.Kind);
        }

        public LedgerRow WithState(PayState state)
        {
            if (state == _state) return this;
            return new LedgerRow(_name, _price, _paid, state, _attempts, _invitedAt, _way, _tradeDone);
        }

        public LedgerRow WithAttempt()
        {
            return new LedgerRow(_name, _price, _paid, PayState.RequestSent,
                _attempts + 1, _invitedAt, _way, _tradeDone);
        }

        // A trade happened against this row. The mark always goes on; the STATE
        // changes only when there is no sum to show for it. A row with divines
        // on it keeps saying what they are - «2/4 недоплатил» while it is short,
        // «✓ 4/4» once it is paid - and only a row with nothing read at all says
        // «✓ трейд», which is the stage-1 "a trade we could not read" the
        // program is allowed to state. Before this the mark settled the row
        // outright: an underpaid player showed a tick, left the queue and never
        // reached the debtors file (the owner's answer, 2026-12-23).
        public LedgerRow WithTraded()
        {
            PayState state = _paid > 0 ? _state : PayState.Traded;
            if (_tradeDone && state == _state) return this;
            return new LedgerRow(_name, _price, _paid, state, _attempts, _invitedAt, _way, true);
        }

        // divines > 0 only; the state follows the sum, never the other way.
        //
        // Completion is sticky. A row that is already complete still takes the
        // divines - the sum is what happened - but keeps its state, so a part
        // payment landing on a Traded row cannot turn it back into Underpaid
        // and lose its "paid by trade" mark. Without this, a row completed by
        // WithTraded (paid 0) and then credited 1 of 3 divines would go back
        // into the queue and be asked for money it has already handed over.
        public LedgerRow WithPayment(int divines)
        {
            if (divines <= 0) return this;
            int paid = _paid + divines;
            PayState state = Complete
                ? _state
                : ((_price > 0 && paid >= _price) ? PayState.Paid : PayState.Underpaid);
            return new LedgerRow(_name, _price, paid, state, _attempts, _invitedAt, _way, _tradeDone);
        }
    }

    // One ledger per party. Immutable; rows keep the order they were invited in.
    internal sealed class Ledger
    {
        // A ledger older than this with no collection run is a leftover, not
        // the party being recruited now (section 5, "Lifetime").
        public const int StaleMinutes = 60;

        private const string FileName = "ledger-open.txt";
        // 2: the row line gained the trade mark and the file gained its end
        // line. A version-1 file reads as no ledger, which is what it is now -
        // nothing in a shipped build ever wrote one (this class has no caller
        // yet), so there is nothing to migrate.
        private const int Version = 2;

        private readonly string _id;
        private readonly DateTime _started;
        private readonly int _round;
        private readonly bool _handedOver;
        private readonly LedgerRow[] _rows;

        private Ledger(string id, DateTime started, int round, bool handedOver, LedgerRow[] rows)
        {
            _id = id;
            _started = started;
            _round = round;
            _handedOver = handedOver;
            _rows = rows;
        }

        // The short id a pay> / paid> line is matched on, so a late result can
        // never be applied to a different party (section 8).
        public string Id { get { return _id; } }
        public DateTime Started { get { return _started; } }
        // The collection round the panel's head line shows, from 1.
        public int Round { get { return _round; } }
        // Handed to a runner: collection is his, so this ledger writes no
        // debtors of its own (section 8).
        public bool IsHandedOver { get { return _handedOver; } }
        public int Count { get { return _rows.Length; } }

        public static Ledger Begin(string id, DateTime at)
        {
            string s = id == null ? "" : id.Trim();
            if (s.Length == 0) s = MakeId(at);
            return new Ledger(s, new DateTime(at.Ticks - at.Ticks % TimeSpan.TicksPerMillisecond, at.Kind),
                1, false, new LedgerRow[0]);
        }

        private const string Base36 = "0123456789abcdefghijklmnopqrstuvwxyz";

        // Two lower-case base-36 characters off the minute: short enough for a
        // chat line, and it repeats only every 1296 minutes (21.6 h), so no two
        // ledgers of one evening collide through the wrap.
        //
        // They DO collide inside one minute, and that is a real case: a handover
        // archives a ledger and the next round's first invite can follow in the
        // same minute (his after-handover timer allows it at 0 minutes). A caller
        // that still holds an open id passes it as `avoid` and gets the next slot
        // instead. Seeding from the seconds was the other way out and is worse:
        // it would wrap every 21.6 minutes, which breaks the evening promise
        // this one keeps.
        public static string MakeId(DateTime at)
        {
            return MakeId(at, null);
        }

        public static string MakeId(DateTime at, string avoid)
        {
            long minutes = at.Ticks / TimeSpan.TicksPerMinute;
            int n = (int)(minutes % (36 * 36));
            if (n < 0) n += 36 * 36;
            string id = Two(n);
            if (avoid != null && string.Equals(id, avoid.Trim(), StringComparison.OrdinalIgnoreCase))
                id = Two((n + 1) % (36 * 36));
            return id;
        }

        private static string Two(int n)
        {
            return new string(new char[] { Base36[n / 36], Base36[n % 36] });
        }

        public LedgerRow[] Rows()
        {
            LedgerRow[] copy = new LedgerRow[_rows.Length];
            Array.Copy(_rows, copy, _rows.Length);
            return copy;
        }

        public LedgerRow Row(string name)
        {
            int i = IndexOf(name);
            return i < 0 ? null : _rows[i];
        }

        private int IndexOf(string name)
        {
            if (name == null) return -1;
            string n = name.Trim();
            if (n.Length == 0) return -1;
            for (int i = 0; i < _rows.Length; i++)
                if (string.Equals(_rows[i].Name, n, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // Rows that still owe, in invite order. A player who left the area
        // stays here: a party walks through rooms and a buyer comes back.
        public LedgerRow[] Incomplete()
        {
            List<LedgerRow> left = new List<LedgerRow>();
            for (int i = 0; i < _rows.Length; i++)
                if (!_rows[i].Complete) left.Add(_rows[i]);
            return left.ToArray();
        }

        // Who the collector may still ask: rows that owe AND have not already
        // traded. Incomplete() answers "who owes", which is what the panel and
        // the debtors file want; this answers "who gets a trade request", which
        // is never the same question for a row that part-paid and then traded.
        public LedgerRow[] ToAsk()
        {
            List<LedgerRow> ask = new List<LedgerRow>();
            for (int i = 0; i < _rows.Length; i++)
                if (!_rows[i].AsksNothingMore) ask.Add(_rows[i]);
            return ask.ToArray();
        }

        // There is nobody left to ask. An empty ledger is not finished - there
        // was nothing to collect, and the panel has nothing to say. It is ToAsk
        // and not Incomplete, or a row that traded while still short would keep
        // the collection open for ever on a player nobody may ask again.
        public bool Finished
        {
            get { return _rows.Length > 0 && ToAsk().Length == 0; }
        }

        // What goes to the debtors file when this ledger closes. Three kinds of
        // row are not debts:
        //   * every row of a handed-over ledger - "unknown" is not "did not
        //     pay" (section 8);
        //   * a row that is complete - it owes nothing;
        //   * a player who was invited and never came. The program stops
        //     inviting him and that is all; a man who never joined never owed
        //     anything (the owner's answer, 2026-12-23).
        // A row that traded while still short IS here, with what it still owes.
        public LedgerRow[] Debtors()
        {
            if (_handedOver) return new LedgerRow[0];
            List<LedgerRow> owing = new List<LedgerRow>();
            for (int i = 0; i < _rows.Length; i++)
                if (!_rows[i].Complete && !_rows[i].NeverCame) owing.Add(_rows[i]);
            return owing.ToArray();
        }

        // Whole minutes since the ledger began; 0 if the clock went backwards.
        public int MinutesOld(DateTime now)
        {
            double m = (now - _started).TotalMinutes;
            if (m <= 0) return 0;
            return (int)m;
        }

        // ------------------------------------------------------------ edits

        // A row per invite, at the moment it is made. A player already in the
        // ledger keeps the row and the price they were invited at.
        public Ledger WithInvite(string name, int price, JoinWay way, DateTime at)
        {
            if (IndexOf(name) >= 0) return this;
            LedgerRow row = LedgerRow.Make(name, price, way, at);
            if (row == null) return this;
            LedgerRow[] rows = new LedgerRow[_rows.Length + 1];
            Array.Copy(_rows, rows, _rows.Length);
            rows[_rows.Length] = row;
            return new Ledger(_id, _started, _round, _handedOver, rows);
        }

        public Ledger WithJoined(string name, DateTime at)
        {
            return Replace(name, InParty);
        }

        public Ledger WithLeft(string name, DateTime at)
        {
            return Replace(name, Left);
        }

        public Ledger WithQueued(string name) { return Replace(name, Queued); }
        public Ledger WithTradeOpen(string name) { return Replace(name, Open); }
        public Ledger WithNoAnswer(string name) { return Replace(name, NoAnswer); }

        public Ledger WithRequestSent(string name, DateTime at)
        {
            return Replace(name, Attempt);
        }

        // Credits divines to the named row and to no other. An unknown name
        // changes nothing at all: creating a row for a stranger who pays is the
        // caller's explicit decision (section 5), not a silent side effect.
        public Ledger WithPayment(string name, int divines)
        {
            return Replace(name, divines <= 0 ? (Change)null : new Change(Pay(divines)));
        }

        // Stage 1: a trade happened against this row and the amount could not
        // be read. Complete, with no divines invented.
        public Ledger WithTraded(string name) { return Replace(name, TradedMark); }

        public Ledger WithRound(int round)
        {
            if (round < 1 || round == _round) return this;
            return new Ledger(_id, _started, round, _handedOver, _rows);
        }

        public Ledger WithHandover()
        {
            if (_handedOver) return this;
            return new Ledger(_id, _started, _round, true, _rows);
        }

        // ------------------------------------------------- the edit plumbing
        //
        // C# 5 has no local functions; each edit is a small static that takes a
        // row and gives a row, so Replace can do the "one row, same ledger when
        // nothing changed" bookkeeping once.

        private sealed class Change
        {
            private readonly Func<LedgerRow, LedgerRow> _f;
            public Change(Func<LedgerRow, LedgerRow> f) { _f = f; }
            public LedgerRow Apply(LedgerRow r) { return _f(r); }
        }

        private static readonly Change InParty = new Change(ToInParty);
        private static readonly Change Left = new Change(ToLeft);
        private static readonly Change Queued = new Change(ToQueued);
        private static readonly Change Open = new Change(ToTradeOpen);
        private static readonly Change NoAnswer = new Change(ToNoAnswer);
        private static readonly Change Attempt = new Change(ToAttempt);
        private static readonly Change TradedMark = new Change(ToTraded);

        private static LedgerRow ToInParty(LedgerRow r)
        {
            return r.Complete ? r : r.WithState(PayState.InParty);
        }

        // A paid row is not dragged backwards by a leave: the money is in.
        private static LedgerRow ToLeft(LedgerRow r)
        {
            return r.Complete ? r : r.WithState(PayState.LeftArea);
        }

        private static LedgerRow ToQueued(LedgerRow r)
        {
            return r.Complete ? r : r.WithState(PayState.Queued);
        }

        // A settled row is not re-opened by a trade window, and takes no
        // further request: Replace refuses any edit that would unsettle a
        // complete row, so these two need no guard of their own.
        private static LedgerRow ToTradeOpen(LedgerRow r)
        {
            return r.WithState(PayState.TradeOpen);
        }

        private static LedgerRow ToNoAnswer(LedgerRow r)
        {
            return r.Complete ? r : r.WithState(PayState.NoAnswer);
        }

        private static LedgerRow ToAttempt(LedgerRow r) { return r.WithAttempt(); }

        // ANSWERED (2026-12-23): a trade mark on a row that is already UNDERPAID
        // is a second part payment whose amount we could not read, not a
        // settlement. He is never sent another trade - that is the mark - but
        // the row keeps saying «2/4 недоплатил» and the 2 div still reach the
        // debtors file. See LedgerRow.WithTraded.
        private static LedgerRow ToTraded(LedgerRow r) { return r.WithTraded(); }

        private static Func<LedgerRow, LedgerRow> Pay(int divines)
        {
            return delegate(LedgerRow r) { return r.WithPayment(divines); };
        }

        // Nothing more is owed AND the state says so. A row can be Complete by
        // the sum while wearing a mid-collection state (TradeOpen, RequestSent)
        // - which is exactly the regression Replace refuses, so the test for it
        // must look at the state, not only at Complete.
        private static bool Settled(LedgerRow r)
        {
            return r.Complete && (r.State == PayState.Paid || r.State == PayState.Traded);
        }

        private Ledger Replace(string name, Change change)
        {
            if (change == null) return this;
            int i = IndexOf(name);
            if (i < 0) return this;
            LedgerRow row = change.Apply(_rows[i]);
            if (row == null || ReferenceEquals(row, _rows[i])) return this;
            // Completion is sticky, for every edit there is and every edit
            // added later: nothing may turn a settled row back into one the
            // collector will chase, or into one the panel shows mid-collection.
            // This is the wrong-player class of bug the design's anti-goals
            // name - a player who has paid being asked again, and a ✓
            // disappearing off the panel.
            if (_rows[i].Complete && !Settled(row)) return this;
            LedgerRow[] rows = Rows();
            rows[i] = row;
            return new Ledger(_id, _started, _round, _handedOver, rows);
        }

        // ------------------------------------------------------------- file

        // Beside the journal and the decision log, in its own plain-text file.
        public static string FileFor(string dir)
        {
            return Path.Combine(dir, FileName);
        }

        // Best effort, like the journal: a ledger that stops a run because a
        // folder is read-only is worse than one that misses a save. The file is
        // rewritten whole every time, so it always holds exactly the open
        // ledger. Returns false instead of throwing.
        //
        // Written to a temp file and then moved over the live one, because the
        // one File.WriteAllText this used to be could be interrupted half way
        // and leave a SHORTER party on disk - rows silently gone, and at some
        // cut lengths a remnant that reports Finished == true, which is the
        // panel's "collection done" standing over the rows that were deleted
        // (measured 2026-12-23). A move either happens or does not.
        public static bool Save(string dir, Ledger ledger)
        {
            if (string.IsNullOrEmpty(dir) || ledger == null) return false;
            try
            {
                StringBuilder sb = new StringBuilder();
                sb.Append("ledger\t").Append(Version.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(ledger._id)
                  .Append('\t').Append(ledger._started.Ticks.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(ledger._round.ToString(CultureInfo.InvariantCulture))
                  .Append('\t').Append(ledger._handedOver ? "1" : "0")
                  .Append("\r\n");
                for (int i = 0; i < ledger._rows.Length; i++)
                {
                    LedgerRow r = ledger._rows[i];
                    sb.Append("row\t").Append(r.Name)
                      .Append('\t').Append(r.Price.ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(r.Paid.ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(((int)r.State).ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(r.Attempts.ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(r.InvitedAt.Ticks.ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(((int)r.Way).ToString(CultureInfo.InvariantCulture))
                      .Append('\t').Append(r.TradeDone ? "1" : "0")
                      .Append("\r\n");
                }
                // The last line says the file ends here. A file cut short loses
                // it, and Load then refuses the remnant instead of reading it as
                // a smaller party.
                sb.Append(EndLine).Append("\r\n");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                return WriteWhole(FileFor(dir), sb.ToString());
            }
            catch (Exception) { return false; }
        }

        private const string EndLine = "end";

        // Write to a temp file beside the real one, then move it over. Nothing
        // ever sees a half-written ledger: either the old file or the new one.
        // (Debtors.Save does the same for its own file; the two classes share no
        // helper because they share no file.)
        private static bool WriteWhole(string path, string text)
        {
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllText(tmp, text, new UTF8Encoding(false));
                if (File.Exists(path)) File.Replace(tmp, path, null, true);
                else File.Move(tmp, path);
                return true;
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); }
                catch (Exception) { }
                return false;
            }
        }

        // Null when there is no file, when the head line is not ours, when the
        // file does not end where it says it does, or when the folder cannot be
        // read. A single unreadable ROW is dropped and the rest of the party is
        // kept: losing one row beats losing the evening - but a file that was
        // CUT SHORT is refused outright, because a shorter party is not a
        // smaller truth, it is a lie about who still owes.
        public static Ledger Load(string dir)
        {
            if (string.IsNullOrEmpty(dir)) return null;
            try
            {
                string path = FileFor(dir);
                if (!File.Exists(path)) return null;
                string[] lines = File.ReadAllLines(path, new UTF8Encoding(false));
                if (lines.Length == 0) return null;

                int last = lines.Length - 1;
                while (last > 0 && lines[last].Trim().Length == 0) last--;
                if (lines[last].Trim() != EndLine) return null;

                string[] head = lines[0].Split('\t');
                if (head.Length < 6 || head[0] != "ledger") return null;
                int version, round;
                long startTicks;
                if (!int.TryParse(head[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out version)
                    || version != Version) return null;
                if (head[2].Trim().Length == 0) return null;
                if (!long.TryParse(head[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out startTicks)
                    || startTicks < 0 || startTicks > DateTime.MaxValue.Ticks) return null;
                if (!int.TryParse(head[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out round)
                    || round < 1) return null;
                bool handedOver = head[5] == "1";

                List<LedgerRow> rows = new List<LedgerRow>();
                for (int i = 1; i < lines.Length; i++)
                {
                    LedgerRow r = ReadRow(lines[i]);
                    if (r != null) rows.Add(r);
                }
                return new Ledger(head[2].Trim(),
                    new DateTime(startTicks, DateTimeKind.Utc), round, handedOver, rows.ToArray());
            }
            catch (Exception) { return null; }
        }

        private static LedgerRow ReadRow(string line)
        {
            if (line == null) return null;
            string[] f = line.Split('\t');
            if (f.Length < 9 || f[0] != "row") return null;
            int price, paid, state, attempts, way;
            long ticks;
            if (!int.TryParse(f[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out price)) return null;
            if (!int.TryParse(f[3], NumberStyles.Integer, CultureInfo.InvariantCulture, out paid)) return null;
            if (!int.TryParse(f[4], NumberStyles.Integer, CultureInfo.InvariantCulture, out state)) return null;
            if (!int.TryParse(f[5], NumberStyles.Integer, CultureInfo.InvariantCulture, out attempts)) return null;
            if (!long.TryParse(f[6], NumberStyles.Integer, CultureInfo.InvariantCulture, out ticks)) return null;
            if (!int.TryParse(f[7], NumberStyles.Integer, CultureInfo.InvariantCulture, out way)) return null;
            if (ticks < 0 || ticks > DateTime.MaxValue.Ticks) return null;
            return LedgerRow.Restore(f[1], price, paid, (PayState)state, attempts,
                new DateTime(ticks, DateTimeKind.Utc), (JoinWay)way, f[8] == "1");
        }
    }
}
