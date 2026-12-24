// PayList.cs - the overlay's PLAYER LIST: the line that sits BESIDE each party member.
//
// The payment design drew this as a window of its own (src\PayPanel.cs). The owner asked for ONE
// overlay («нужно как то комбинировать оверлей из оплаты с верхнем оверлеем»), so the window is gone
// and this is what is left of it: the lines, and where each line sits on the screen. Nothing here is
// a control, a font or a colour - OverlayChatWindow paints it, and every state is checked without a
// screen. Contract: scratchpad ONE-OVERLAY.md and
// docs\superpowers\specs\2026-12-23-payment-collection-design.md, section 9.
//
// The one rule that shapes all of it: row 1 belongs to the FIRST member of the game's own party
// panel, row 2 to the second, and so on. The spacing is therefore the GAME'S - it comes from
// PanelShape.Y0 and .Pitch, the calibration - and never from the font. A row's centre is its
// member's centre, so the two cannot drift apart at any UI scale.
//
// What a row does NOT hold is the player's name: the game's panel already shows it. Beside each
// member there is only what the game does not say - what he owes and whether he has paid.
//
// A row is seated when, and only when, the panel's own reading NAMES that player at a slot - his
// ledger state decides the WORDS in his line and never whether he gets one. A row the reading does
// not name goes on its own line UNDER the block: somebody invited who has not arrived yet, and a row
// of the ledger the panel does not show.

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;

namespace PoeChatMacro
{
    // What the program is doing with ONE player right now, and since when. The clock the owner asked
    // for counts up from Since; the overlay draws it, so a frozen number is itself the sign that the
    // collector is stuck. Only one player can carry it - the program trades with one at a time.
    internal enum PayStep
    {
        None = 0,
        WaitingWindow = 1,   // /tradewith typed, the window has not opened yet
        TradeOpen = 2        // the trade window is open with him
    }

    internal struct PayClock
    {
        public string Name;
        public PayStep Step;
        public DateTime Since;

        public static PayClock On(string name, PayStep step, DateTime since)
        {
            PayClock c = new PayClock();
            c.Name = name;
            c.Step = step;
            c.Since = since;
            return c;
        }

        // A clock with no step or no name is no clock at all.
        public bool Running
        {
            get { return Step != PayStep.None && !string.IsNullOrEmpty(Name); }
        }
    }

    // One painted line of the list.
    internal struct PayBlockLine
    {
        public int Slot;        // 0.. = anchored beside that member of the panel; -1 = under the block
        public string Text;
        public RunRole Role;    // the painter turns this into a colour, never the other way round
        public bool Ticking;    // this line carries the live clock
        public Rectangle Rect;  // screen pixels
    }

    // What the list says and where it sits. Immutable: a half-updated list is exactly the thing the
    // owner must not have to correct by hand.
    internal sealed class PayBlock
    {
        public static readonly PayBlock Nothing =
            new PayBlock(false, false, Rectangle.Empty, new List<PayBlockLine>());

        private readonly bool _shown;
        private readonly bool _anchored;
        private readonly Rectangle _rect;
        private readonly ReadOnlyCollection<PayBlockLine> _lines;

        public PayBlock(bool shown, bool anchored, Rectangle rect, IList<PayBlockLine> lines)
        {
            _shown = shown;
            _anchored = anchored;
            _rect = rect;
            _lines = new ReadOnlyCollection<PayBlockLine>(new List<PayBlockLine>(lines));
        }

        // There is something to draw at all.
        public bool Shown { get { return _shown; } }

        // The rows really are beside their members. False means the panel is not calibrated: nothing
        // can line up, so the list says so and offers Calibrate instead of drawing rows in the wrong
        // places - and the painter puts those lines inside the window it already has.
        public bool Anchored { get { return _anchored; } }

        // Where the anchored block sits, in screen pixels; Empty when it is not anchored.
        public Rectangle Rect { get { return _rect; } }

        public ReadOnlyCollection<PayBlockLine> Lines { get { return _lines; } }

        // How many lines carry a clock. One at most, ever: a second clock would mean a second trade.
        public int Clocks
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _lines.Count; i++) if (_lines[i].Ticking) n++;
                return n;
            }
        }
    }

    // Everything the list is built from. A plain snapshot: the painter never reads live state, and
    // the form fills one of these under the locks it already holds.
    internal sealed class PayView
    {
        public bool On;                 // the overlay is open and the list is wanted
        public PayPhase Phase;
        public int InParty, Target;     // "Набор · 3 из 5"
        public int Round, Rounds;       // "Сбор оплаты · круг 1 из 3"
        public int Unattributed;
        public bool WhisperFailed;

        public PanelShape Panel;        // the calibration: Pitch <= 0 means "not calibrated"
        public int Slots;

        // The game's own party order, top to bottom, as PartyRows read it off the panel. Null means
        // no reading: the list then orders by the ledger and SAYS it is doing that, because a leave
        // and a re-join shuffle the panel but not the log. An ENTRY may be null too - the panel says
        // somebody is standing there and the reader could not name him (a greyed row).
        public string[] Order;
        // Which panel SLOT each of those names was read at, parallel to Order; null means 0, 1, 2...
        // RowsReading returns the member rows only and drops a slot it cannot call a member, keeping
        // the true slot on the rows it does return - so "the third name" and "the third portrait" are
        // not the same thing, and seating by position would move every row below a missed slot one
        // portrait up, beside somebody else's name, with nothing to show for it.
        public int[] OrderSlots;
        public string OrderWhy = "";    // why there is no reading, in the owner's language

        public PayRowView[] Rows = new PayRowView[0];   // the ledger, in invite order
        public PayClock Clock;
    }

    internal static class PayList
    {
        public const int RefW = 1920, RefH = 1080;
        public const int RowH = 16;        // one line of the list; always <= the panel's pitch
        public const int Pad = 6;          // inside the block, left and right
        public const int MinW = 96;

        // Where the block sits before he ever drags it: the first column PAST everything the program
        // reads off the party panel, and past the names the game itself draws there.
        //
        // It was 168 - 8 px right of the 160 px party-count band (MainForm.ScreenBandW x ScreenBandH
        // = 160 x 900, grabbed every two seconds). That cleared the COUNT and covered the NAMES: the
        // game draws each member's name from x 96 into a band that runs to x 424 (PartyRows.NameX +
        // NameBandW), which is the one thing a row deliberately does not repeat - and the first render
        // showed "Demo_Buyer_One" cut to "Demo_Buy" (2026-12-23). PartyRows grabs x 0..424 to find the
        // rows AND read those names, so one number clears both: the right edge of that grab, spelled
        // as the grab's own so a change to the reader moves the block with it. The rows are still
        // beside their members - the anchoring is the panel's pitch, never this column.
        public const int DefaultX = PartyRows.GrabX0 + PartyRows.GrabW;

        // What a calibration has to look like before any row is anchored to it. Pitch <= 0 is "never
        // calibrated"; the bounds are for the calibration that LATCHED ONTO SOMETHING ELSE and came
        // back confident and wrong - PartyRows.cs's own note: on real panels it anchored on the
        // SECOND row in 14 of 24 tries, or onto the chat window, where live it reported five false
        // "full" parties in a minute. The panel's measured geometry at 1080p is the first row at 200
        // with a pitch of 70 (PartyRows.SlotTop0 / SlotPitch2); his own calibration reads 204 / 70. A
        // chat line is 14-20 px apart and its rows start past 560, so a calibration that latched onto
        // it falls outside these and the list says "не откалибрована" instead of drawing rows beside
        // nobody. Deliberately wide: a bound that refuses a panel he really has is worse than none.
        public const int PitchMin = 40, PitchMax = 120, Y0Min = 150, Y0Max = 300;

        public const string NotCalibrated = "панель пати не откалибрована";
        public const string CalibrateHint = "нажми Calibrate - иначе строки встанут не напротив тех";
        public const string OrderUnread = "порядок пати не прочитан";
        public const string OutsideList = "вне списка";
        public const string NameUnread = "имя не прочиталось";
        public const string MoreWord = "и ещё";
        public const string CalledWord = "позван";

        /// <summary>The block's own left edge on this screen, before the owner's offset.</summary>
        public static int AnchorX(int screenW)
        {
            return Promote.Scale(DefaultX, RefW, screenW);
        }

        /// <summary>The calibration can be believed: it is there, and it looks like the party panel
        /// rather than like whatever else was on the screen when Calibrate was pressed.</summary>
        public static bool Believable(PanelShape p)
        {
            return p.Pitch >= PitchMin && p.Pitch <= PitchMax && p.Y0 >= Y0Min && p.Y0 <= Y0Max;
        }

        /// <summary>The centre of the row that belongs to member `slot`, in screen pixels: the
        /// calibration's own first row and pitch, and nothing of the font's.</summary>
        public static int SlotCentre(PanelShape p, int slot, int offsetY)
        {
            return p.Y0 + offsetY + p.Pitch * slot + p.Pitch / 2;
        }

        /// <summary>The whole list: the lines and where each one goes. `measure` is the painter's own
        /// text measurer, so the block is exactly as wide as the words in it; `floorY` is the first y
        /// the block may not reach (the game's chat box, which the overlay's feed sits over), or 0 for
        /// no limit.</summary>
        public static PayBlock Build(PayView view, DateTime now, Func<string, int> measure,
                                     int offsetX, int offsetY, int screenW, int screenH, int floorY)
        {
            if (view == null || !view.On) return PayBlock.Nothing;
            if (measure == null) throw new ArgumentNullException("measure");
            // "It appears with the first invite" (PayPhase, payment design 9): with nobody in the
            // ledger there is nothing to put beside anybody, and a head line alone over his party
            // panel would be the program taking screen for no reason.
            if (view.Rows == null || view.Rows.Length == 0) return PayBlock.Nothing;

            string head = PayPanelModel.Head(view.Phase, view.InParty, Target(view), view.Round,
                                             view.Rounds, view.Unattributed, view.WhisperFailed);

            // Not calibrated, or calibrated onto something that is not the party panel: nothing can
            // line up, so nothing is anchored. The three lines go back unplaced and the window draws
            // them where it already is.
            if (!Believable(view.Panel))
            {
                List<PayBlockLine> said = new List<PayBlockLine>();
                said.Add(Line(-1, head, RunRole.Ink, false));
                said.Add(Line(-1, NotCalibrated, RunRole.Fault, false));
                said.Add(Line(-1, CalibrateHint, RunRole.Faint, false));
                return new PayBlock(true, false, Rectangle.Empty, said);
            }

            List<Seated> seated = new List<Seated>();
            List<PayBlockLine> under = new List<PayBlockLine>();
            Seat(view, seated, under);

            List<PayBlockLine> lines = new List<PayBlockLine>();
            lines.Add(Line(-1, head, RunRole.Ink, false));
            bool clockUsed = false;
            for (int i = 0; i < seated.Count; i++)
            {
                Seated seat = seated[i];
                if (seat.Kind == SeatKind.Unread)
                { lines.Add(Line(seat.Slot, NameUnread, RunRole.Faint, false)); continue; }
                if (seat.Kind == SeatKind.Outside)
                { lines.Add(Line(seat.Slot, OutsideList, RunRole.Faint, false)); continue; }

                PayRowView row = seat.Row;
                bool ticking = !clockUsed && Ticks(view.Clock, row.Name);
                if (ticking) clockUsed = true;
                lines.Add(Line(seat.Slot, ticking
                    ? PayPanelModel.ClockRow(row, view.Clock.Step, now - view.Clock.Since)
                    : PayPanelModel.AnchoredRow(row), Ink(row, ticking), ticking));
            }
            if (view.Order == null)
                under.Add(Line(-1, OrderUnread + (view.OrderWhy.Length > 0
                    ? PayPanelModel.Dot + view.OrderWhy : ""), RunRole.Faint, false));

            return Place(lines, under, view.Panel, offsetX, offsetY, screenW, screenH, floorY, measure);
        }

        // ---- who sits where ---------------------------------------------------
        //
        // Invited-and-not-arrived has no member to sit beside; everybody else does. With the panel
        // read, the slots ARE the panel's rows, so a member the ledger does not know still gets a row
        // and the rows below him cannot slip by one. Without a reading the ledger's own order is used
        // and the list says so.

        // What the list knows about the man standing at one slot of the panel.
        private enum SeatKind
        {
            Member,     // the ledger knows him: his own line
            Outside,    // the panel named somebody the ledger has never heard of
            Unread      // the panel says somebody is there and the reader could not name him
        }

        // One line before it is measured, with the PANEL SLOT it belongs to - never its position in
        // the reading, which is a different number as soon as one slot does not read.
        private struct Seated
        {
            public int Slot;
            public SeatKind Kind;
            public PayRowView Row;          // only when Kind == Member

            public static Seated Of(int slot, SeatKind kind)
            {
                Seated s = new Seated();
                s.Slot = slot;
                s.Kind = kind;
                return s;
            }

            public static Seated Of(int slot, PayRowView row)
            {
                Seated s = Of(slot, SeatKind.Member);
                s.Row = row;
                return s;
            }
        }

        private static void Seat(PayView view, List<Seated> seated, List<PayBlockLine> under)
        {
            // EVERY ledger row is a candidate for a seat, Invited included. It used to be that a row
            // still reading Invited went under the block before the panel's own reading was looked at
            // - and that is what the owner saw all of 2026-12-24: «позван кто-то за 4 дивайна» under
            // the block and not one amount beside a portrait. A row only leaves Invited when the game
            // writes a join line into the chat log that the program attributes, and in his journal of
            // that day the panel held 3, 4 and 5 men while the log had attributed 0 to 2 of them
            // (logs\journal, 00:36-00:37, «count=4 arrived=1»). So the men standing in his party were
            // in the ledger, with their price, in state Invited, and by construction could never be
            // seated.
            //
            // The panel NAMING a man at a slot is stronger evidence that he is standing there than
            // the chat log is: it is the picture of the panel itself. So the reading decides the seat
            // and the ledger state decides only the words in it. A row the reading does not name is
            // still never seated - the rule that a label beside the wrong man is worse than no label
            // is the name match, and that is untouched.
            List<PayRowView> rows = new List<PayRowView>();
            for (int i = 0; i < view.Rows.Length; i++) rows.Add(view.Rows[i]);

            if (view.Order == null)
            {
                // No reading at all: nothing says who stands where, so only the rows the GAME has
                // already been seen to hold are seated, in the ledger's own order, and the list says
                // overhead that the order is not the panel's. An invite that has not arrived has no
                // portrait to sit beside under any reading, so it goes under either way.
                int slot = 0;
                for (int i = 0; i < rows.Count; i++)
                {
                    if (rows[i].State == PayState.Invited) under.Add(Waiting(rows[i]));
                    else seated.Add(Seated.Of(slot++, rows[i]));
                }
                return;
            }

            // By SLOT, never by position in the reading: PartyRows returns the member rows only and
            // drops the slots it could not call a member, so one missed slot in the middle would move
            // every row below it one portrait up - beside somebody else's name, and silently. Never
            // more rows than the game's panel can hold either: a reading that somehow came back with
            // six would put a row under the panel, where no member is.
            bool[] taken = new bool[rows.Count];
            for (int i = 0; i < view.Order.Length; i++)
            {
                int slot = view.OrderSlots != null && i < view.OrderSlots.Length ? view.OrderSlots[i] : i;
                if (slot < 0 || slot >= PoeChatMacro.PartyRows.SlotCount) continue;

                // A greyed row: the panel has him, nobody could name him. He is NOT "вне списка" -
                // that wording, with his own ledger row under the block, tells the owner a man who is
                // standing right there has left.
                if (view.Order[i] == null) { seated.Add(Seated.Of(slot, SeatKind.Unread)); continue; }

                int at = IndexOf(rows, view.Order[i], taken);
                if (at < 0) { seated.Add(Seated.Of(slot, SeatKind.Outside)); continue; }
                taken[at] = true;
                seated.Add(Seated.Of(slot, rows[at]));
            }
            // Not named anywhere in the reading. Said under the block rather than dropped, or the
            // owner would lose a debt without being told: an invite that has not walked in yet reads
            // «позван X · 4 div», and a man the ledger has seen but the panel has not reads his own
            // row - he is somewhere else now.
            for (int i = 0; i < rows.Count; i++)
            {
                if (taken[i]) continue;
                under.Add(rows[i].State == PayState.Invited
                    ? Waiting(rows[i])
                    : Line(-1, PayPanelModel.AwayLine(rows[i]), Ink(rows[i], false), false));
            }
        }

        // Invited and not named by the panel: his own line under the block, where the NAME is needed
        // because nothing else on screen shows it.
        private static PayBlockLine Waiting(PayRowView row)
        {
            return Line(-1, PayPanelModel.InvitedLine(row), RunRole.Ink, false);
        }

        // The first row of that name that is not seated already. Two slots that read the SAME name -
        // one of the panel's names misread into another's - would otherwise both get the one ledger
        // row, and the real member of the other slot would be reported under the block as gone.
        private static int IndexOf(List<PayRowView> rows, string name, bool[] taken)
        {
            if (name == null) return -1;
            string want = name.Trim();
            if (want.Length == 0) return -1;
            for (int i = 0; i < rows.Count; i++)
            {
                if (taken != null && i < taken.Length && taken[i]) continue;
                if (string.Equals(rows[i].Name, want, StringComparison.OrdinalIgnoreCase)) return i;
            }
            return -1;
        }

        private static bool Ticks(PayClock clock, string name)
        {
            return clock.Running && string.Equals(clock.Name, name, StringComparison.OrdinalIgnoreCase);
        }

        // The colour law: Live only while something of ours is really happening to that player, Fault
        // only while something is wrong, Dim for what is settled and needs nothing.
        private static RunRole Ink(PayRowView row, bool ticking)
        {
            if (ticking) return RunRole.Live;
            switch (row.State)
            {
                case PayState.RequestSent:
                case PayState.TradeOpen: return RunRole.Live;
                case PayState.Paid:
                case PayState.Traded: return RunRole.Dim;
                case PayState.Underpaid:
                case PayState.NoAnswer:
                case PayState.LeftArea: return RunRole.Fault;
                default: return RunRole.Ink;
            }
        }

        private static int Target(PayView view)
        {
            return view.Target > 0 ? view.Target : view.Slots;
        }

        private static PayBlockLine Line(int slot, string text, RunRole role, bool ticking)
        {
            PayBlockLine l = new PayBlockLine();
            l.Slot = slot;
            l.Text = text;
            l.Role = role;
            l.Ticking = ticking;
            return l;
        }

        // ---- where it sits ------------------------------------------------------

        private static PayBlock Place(List<PayBlockLine> anchored, List<PayBlockLine> under,
                                      PanelShape p, int offsetX, int offsetY,
                                      int screenW, int screenH, int floorY, Func<string, int> measure)
        {
            int w = MinW;
            for (int i = 0; i < anchored.Count; i++) w = Math.Max(w, measure(anchored[i].Text) + 2 * Pad);
            for (int i = 0; i < under.Count; i++) w = Math.Max(w, measure(under[i].Text) + 2 * Pad);

            int x = AnchorX(screenW) + offsetX;
            if (screenW > 0 && x + w > screenW) x = screenW - w;
            if (x < 0) x = 0;

            // The head line goes in the gap over the first row, and never into it: at a tight pitch
            // that gap is above the panel's own first line, which is still beside the party.
            int firstTop = anchored.Count > 1 ? SlotCentre(p, 0, offsetY) - RowH / 2 : p.Y0 + offsetY + RowH;
            int headTop = Math.Min(p.Y0 + offsetY, firstTop - RowH);

            List<PayBlockLine> all = new List<PayBlockLine>();
            int bottom = headTop + RowH;
            for (int i = 0; i < anchored.Count; i++)
            {
                PayBlockLine l = anchored[i];
                int top = l.Slot < 0 ? headTop : SlotCentre(p, l.Slot, offsetY) - RowH / 2;
                l.Rect = new Rectangle(x, top, w, RowH);
                all.Add(l);
                if (l.Rect.Bottom > bottom) bottom = l.Rect.Bottom;
            }

            // Under the block, as many as fit above the chat box. The rest are counted on one line:
            // a dropped line the owner is never told about is a debt that quietly vanishes.
            int room = floorY > 0 ? (floorY - bottom) / RowH : under.Count;
            if (room < 0) room = 0;
            int show = Math.Min(under.Count, room);
            if (show < under.Count && show > 0) show--;          // the last line says how many are left
            for (int i = 0; i < show; i++)
            {
                PayBlockLine l = under[i];
                l.Rect = new Rectangle(x, bottom, w, RowH);
                all.Add(l);
                bottom = l.Rect.Bottom;
            }
            // And it is drawn even when there is no room for it AT ALL - dragged far enough down,
            // `room` is zero and every under-line would go without a word. One line over the game's
            // chat box costs him a line he can read in the feed instead; a debt he is never told
            // about costs him the money.
            if (show < under.Count)
            {
                PayBlockLine more = Line(-1, MoreWord + " " + (under.Count - show), RunRole.Faint, false);
                more.Rect = new Rectangle(x, bottom, w, RowH);
                all.Add(more);
                bottom = more.Rect.Bottom;
            }

            Rectangle rect = all.Count == 0 ? Rectangle.Empty
                : Rectangle.FromLTRB(x, headTop, x + w, bottom);
            return new PayBlock(all.Count > 0, true, rect, all);
        }
    }
}
