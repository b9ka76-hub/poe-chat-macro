using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace PoeChatMacro
{
    // The overlay's PLAYER LIST: the lines it shows, and where each one sits.
    //
    // The model is pure text, so every state is checked without a screen. The geometry is pure too
    // - PayList.Build takes the calibration and a text measurer and hands back rectangles - so the
    // anchoring is checked against the owner's OWN measured panel and not against whatever screen
    // the suite happens to run on. No window is made anywhere in this file.
    //
    // Design: docs\superpowers\specs\2026-12-23-payment-collection-design.md section 9, and the
    // owner's own shape in the scratchpad's ONE-OVERLAY.md.
    internal static class PayPanelTests
    {
        // The owner's own screen, measured (tests\PartyPanelTests.cs: MeasuredY0 / MeasuredPitch,
        // and OverlayHostTests' "his measured panel"): 1920x1080, first row 204, pitch 70, the
        // portraits in x 0..120.
        private const int HisY0 = 204, HisPitch = 70, HisX0 = 0, HisX1 = 120;
        private const int ScreenW = 1920, ScreenH = 1080;

        public static void RunAll()
        {
            TestKit.Suite("Pay panel: the head line");
            RecruitingHead();
            CollectingHead();
            HeadNotes();
            HeadRefusesNonsense();

            TestKit.Suite("Pay panel: a row for every state");
            StateWords();
            RowColumns();
            RowsAlignOnTheWidestName();
            RowRefusesNonsense();
            PanelIsHeadThenRows();

            TestKit.Suite("Pay list: the line beside a member");
            AnchoredRowsCarryNoName();
            TheClockCountsUp();
            TheLinesUnderTheBlock();

            TestKit.Suite("Pay list: anchored to his measured panel");
            RowsSitBesideTheirMembers();
            TheBlockClearsEveryBandTheProgramReads();
            DraggingMovesTheBlockAndNotTheSpacing();

            TestKit.Suite("Pay list: what it refuses to guess");
            NoCalibrationNoRows();
            TheGamesOrderDecides();
            AnUnreadOrderSaysSo();
            OnlyOneRowCarriesAClock();
            NothingAtAllWhenItIsOff();
        }

        // ---- the model -----------------------------------------------------

        private static PayRowView Row(string name, int price, int paid, PayState state)
        {
            return new PayRowView(name, price, paid, state);
        }

        private static void RecruitingHead()
        {
            TestKit.Eq(PayPanelModel.Head(PayPhase.Recruiting, 3, 5, 0, 0, 0, false),
                "Набор · 3 из 5", "recruiting: the owner's own words and his two counts");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Recruiting, 0, 5, 0, 0, 0, false),
                "Набор · 0 из 5", "an empty party still has a head line");
        }

        private static void CollectingHead()
        {
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 0, false),
                "Сбор оплаты · круг 1 из 3", "collecting: the round, not the party count");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 3, 3, 0, false),
                "Сбор оплаты · круг 3 из 3", "the last round");
        }

        // Stage 1 cannot attribute a trade the owner took by hand, and a
        // whisper can fail to send; both are said on the head line (section 10).
        private static void HeadNotes()
        {
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 1, false),
                "Сбор оплаты · круг 1 из 3 · 1 трейд не распознан", "one unattributed trade");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 2, false),
                "Сбор оплаты · круг 1 из 3 · 2 трейда не распознано", "two of them");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 5, false),
                "Сбор оплаты · круг 1 из 3 · 5 трейдов не распознано", "five of them");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 11, false),
                "Сбор оплаты · круг 1 из 3 · 11 трейдов не распознано", "eleven, not 'трейд'");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 21, false),
                "Сбор оплаты · круг 1 из 3 · 21 трейд не распознан", "twenty-one");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, 0, true),
                "Сбор оплаты · круг 1 из 3 · шёпот не дошёл", "a whisper that would not send");
            TestKit.Eq(PayPanelModel.Head(PayPhase.Recruiting, 3, 5, 0, 0, 1, true),
                "Набор · 3 из 5 · 1 трейд не распознан · шёпот не дошёл",
                "both notes, in order, while recruiting");
        }

        private static void HeadRefusesNonsense()
        {
            TestKit.Ok(Thrown(delegate { PayPanelModel.Head(PayPhase.Recruiting, -1, 5, 0, 0, 0, false); })
                .Contains("ArgumentOutOfRangeException"), "a negative party count is refused");
            TestKit.Ok(Thrown(delegate { PayPanelModel.Head(PayPhase.Collecting, 5, 5, 1, 3, -1, false); })
                .Contains("ArgumentOutOfRangeException"), "a negative count of unattributed trades is refused");
        }

        private static void StateWords()
        {
            object[][] table = new object[][]
            {
                new object[] { Row("A", 4, 0, PayState.Invited),     "приглашён" },
                new object[] { Row("A", 4, 0, PayState.InParty),     "в пати" },
                new object[] { Row("A", 4, 0, PayState.Queued),      "☐ в очереди" },
                new object[] { Row("A", 4, 0, PayState.RequestSent), "… запрос отправлен" },
                new object[] { Row("A", 4, 0, PayState.TradeOpen),   "… трейд открыт" },
                new object[] { Row("A", 4, 4, PayState.Paid),        "✓ 4/4" },
                new object[] { Row("A", 4, 5, PayState.Paid),        "✓ 5/4" },
                new object[] { Row("A", 4, 0, PayState.Traded),      "✓ трейд" },
                new object[] { Row("A", 4, 2, PayState.Underpaid),   "2/4 недоплатил" },
                new object[] { Row("A", 4, 0, PayState.NoAnswer),    "✗ нет ответа" },
                new object[] { Row("A", 4, 0, PayState.LeftArea),    "✗ ушёл из зоны" },
            };
            foreach (object[] r in table)
                TestKit.Eq(PayPanelModel.StateText((PayRowView)r[0]), (string)r[1],
                    "state word: " + (string)r[1]);
        }

        // The look the owner approved: name, price in divines, state.
        private static void RowColumns()
        {
            TestKit.Eq(PayPanelModel.Row(Row("Name1", 4, 4, PayState.Paid), 5, 5),
                " Name1    4 div   ✓ 4/4", "a paid row, exactly as approved");
            TestKit.Eq(PayPanelModel.Row(Row("Name3", 4, 0, PayState.Invited), 5, 5),
                " Name3    4 div   приглашён", "an invited row");
        }

        private static void RowsAlignOnTheWidestName()
        {
            List<PayRowView> rows = new List<PayRowView>();
            rows.Add(Row("Al", 4, 0, PayState.InParty));
            rows.Add(Row("Berenice", 13, 0, PayState.Queued));
            IList<string> got = PayPanelModel.Rows(rows);
            TestKit.Eq(got.Count, 2, "a line per row");
            TestKit.Eq(got[0], " Al          4 div    в пати", "the short name is padded to the longest");
            TestKit.Eq(got[1], " Berenice    13 div   ☐ в очереди", "and the price column to the widest price");
            TestKit.Eq(PayPanelModel.Rows(new List<PayRowView>()).Count, 0, "no rows, no lines");
        }

        private static void RowRefusesNonsense()
        {
            TestKit.Ok(Thrown(delegate { Row(null, 4, 0, PayState.InParty); }).Contains("Argument"),
                "a row without a name is refused");
            TestKit.Ok(Thrown(delegate { Row("  ", 4, 0, PayState.InParty); }).Contains("Argument"),
                "a blank name is refused");
            TestKit.Ok(Thrown(delegate { Row("A", -1, 0, PayState.InParty); }).Contains("ArgumentOutOfRange"),
                "a negative price is refused");
            TestKit.Ok(Thrown(delegate { Row("A", 4, -1, PayState.InParty); }).Contains("ArgumentOutOfRange"),
                "a negative paid sum is refused");
            TestKit.Ok(Thrown(delegate { PayPanelModel.Rows(null); }).Contains("ArgumentNullException"),
                "no list at all is refused");
        }

        private static void PanelIsHeadThenRows()
        {
            List<PayRowView> rows = new List<PayRowView>();
            rows.Add(Row("Name1", 4, 4, PayState.Paid));
            rows.Add(Row("Name2", 3, 0, PayState.TradeOpen));
            IList<string> lines = PayPanelModel.Panel(PayPhase.Collecting, 5, 5, 1, 3, 0, false, rows);
            TestKit.Eq(lines.Count, 3, "the head line and a line per row");
            TestKit.Eq(lines[0], "Сбор оплаты · круг 1 из 3", "the head line comes first");
            TestKit.Eq(lines[1], " Name1    4 div   ✓ 4/4", "then the rows, in the order given");
            TestKit.Eq(lines[2], " Name2    3 div   … трейд открыт", "the second row");
        }

        // ---- the line beside a member ---------------------------------------

        private static string Thrown(Action act)
        {
            try { act(); return ""; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }

        private static string R(Rectangle r)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        }

        // Exactly the five lines the owner approved («да все так», 2026-12-23). The name is NOT in
        // them: the game's own panel already shows it, and a row that repeated it would be the one
        // thing the overlay does not need to say.
        private static void AnchoredRowsCarryNoName()
        {
            object[][] table = new object[][]
            {
                new object[] { Row("Buyer1", 4, 4, PayState.Paid),      "4 div  ✓ 4/4" },
                new object[] { Row("Buyer2", 3, 0, PayState.TradeOpen), "3 div  … трейд открыт" },
                new object[] { Row("Buyer3", 4, 2, PayState.Underpaid), "4 div  2/4 недоплатил" },
                new object[] { Row("Buyer4", 4, 0, PayState.Queued),    "4 div  ☐ в очереди" },
                new object[] { Row("Buyer5", 4, 0, PayState.LeftArea),  "4 div  ✗ ушёл из зоны" },
            };
            foreach (object[] r in table)
            {
                PayRowView row = (PayRowView)r[0];
                string want = (string)r[1];
                TestKit.Eq(PayPanelModel.AnchoredRow(row), want, "beside the member: " + want);
                TestKit.Ok(PayPanelModel.AnchoredRow(row).IndexOf(row.Name, StringComparison.Ordinal) < 0,
                    "and his name is not in it");
            }
            // Overpayment is shown as given, never clamped: he has to see it to give the rest back.
            TestKit.Eq(PayPanelModel.AnchoredRow(Row("Buyer6", 4, 5, PayState.Paid)), "4 div  ✓ 5/4",
                "5 div on a 4 div price reads 5/4");
        }

        private static void TheClockCountsUp()
        {
            TestKit.Eq(PayPanelModel.ClockText(PayStep.WaitingWindow, TimeSpan.FromSeconds(4)),
                "… жду окно 0:04", "/tradewith typed, the window has not opened yet");
            TestKit.Eq(PayPanelModel.ClockText(PayStep.TradeOpen, TimeSpan.FromSeconds(7)),
                "… трейд 0:07", "the window is open with him");
            TestKit.Eq(PayPanelModel.ClockText(PayStep.TradeOpen, TimeSpan.FromSeconds(75)),
                "… трейд 1:15", "and it keeps counting past a minute");
            TestKit.Eq(PayPanelModel.Mmss(TimeSpan.FromSeconds(-3)), "0:00",
                "a clock the owner cannot believe is worse than none: never negative");
            TestKit.Eq(PayPanelModel.ClockRow(Row("Buyer2", 3, 0, PayState.TradeOpen),
                PayStep.TradeOpen, TimeSpan.FromSeconds(7)), "3 div  … трейд 0:07",
                "the clock replaces the state, and the price stays");
        }

        private static void TheLinesUnderTheBlock()
        {
            TestKit.Eq(PayPanelModel.InvitedLine(Row("Buyer5", 4, 0, PayState.Invited)),
                "позван Buyer5 · 4 div",
                "invited and not arrived: no member to sit beside, so the name IS needed");
            TestKit.Eq(PayPanelModel.AwayLine(Row("Buyer5", 4, 0, PayState.LeftArea)),
                "Buyer5 · 4 div · ✗ ушёл из зоны",
                "in the ledger, in the party, and not on the panel the program just read");
        }

        // ---- where it sits ---------------------------------------------------

        private static PanelShape His()
        {
            PanelShape p = new PanelShape();
            p.Y0 = HisY0; p.Pitch = HisPitch; p.X0 = HisX0; p.X1 = HisX1; p.Edge = 2300;
            return p;
        }

        // A measurer with no font in it: 7 px a character is the mono face's own figure advance, so
        // the widths here are the shape of the real ones without a Graphics anywhere.
        private static int Measure(string s)
        {
            return (s == null ? 0 : s.Length) * 7;
        }

        private static PayView View(PanelShape panel, string[] order, params PayRowView[] rows)
        {
            PayView v = new PayView();
            v.On = true;
            v.Phase = PayPhase.Recruiting;
            v.Panel = panel;
            v.Slots = 5;
            v.Target = 5;
            v.InParty = 0;
            v.Round = 1;
            v.Rounds = 3;
            v.Order = order;
            v.Rows = rows;
            return v;
        }

        private static PayBlock Build(PayView v)
        {
            return PayList.Build(v, new DateTime(2026, 12, 23, 22, 0, 0), Measure, 0, 0,
                                 ScreenW, ScreenH, Placement.ChatBox(ScreenW, ScreenH).Top);
        }

        private static PayBlockLine Slot(PayBlock block, int slot)
        {
            foreach (PayBlockLine l in block.Lines) if (l.Slot == slot) return l;
            throw new Exception("no line for slot " + slot);
        }

        // THE rule: row 1 beside the first member, row 2 beside the second. The spacing is the
        // game's - Y0 and Pitch of the calibration - so a row's centre is its member's centre and
        // the two cannot drift apart at any UI scale.
        private static void RowsSitBesideTheirMembers()
        {
            PayView v = View(His(), new string[] { "Buyer1", "Buyer2", "Buyer3" },
                Row("Buyer1", 4, 4, PayState.Paid),
                Row("Buyer2", 4, 0, PayState.InParty),
                Row("Buyer3", 4, 0, PayState.Queued));
            PayBlock b = Build(v);

            TestKit.Ok(b.Shown && b.Anchored, "a calibrated panel anchors the rows");
            for (int i = 0; i < 3; i++)
            {
                int member = HisY0 + HisPitch * i + HisPitch / 2;      // his portrait's own centre
                Rectangle rect = Slot(b, i).Rect;
                TestKit.Eq(rect.Top + rect.Height / 2, member,
                    "row " + (i + 1) + " is centred on member " + (i + 1) + " (y " + member + ")");
            }
            TestKit.Eq(Slot(b, 1).Rect.Top - Slot(b, 0).Rect.Top, HisPitch,
                "and the step between two rows is the GAME'S pitch, not the font's");
            TestKit.Eq(Slot(b, 0).Text, "4 div  ✓ 4/4", "the first member's own line");
            TestKit.Eq(Slot(b, 2).Text, "4 div  ☐ в очереди", "and the third's");
            TestKit.Ok(b.Lines[0].Slot < 0 && b.Lines[0].Text == "Набор · 0 из 5",
                "the head line comes first and changes with the phase");
            TestKit.Ok(b.Lines[0].Rect.Bottom <= Slot(b, 0).Rect.Top,
                "and it sits over the first row, never in it");
        }

        // The block's own rectangle, against every band the program reads off the screen on its own
        // clock. This is the test that would catch a default that blinds the party count.
        private static void TheBlockClearsEveryBandTheProgramReads()
        {
            // The worst case for the block's height: the party and the invites together can never be
            // more than the slots, so every k of 0..5 members is tried with the rest invited.
            for (int members = 0; members <= 5; members++)
            {
                List<PayRowView> rows = new List<PayRowView>();
                List<string> order = new List<string>();
                for (int i = 0; i < members; i++)
                {
                    rows.Add(Row("Buyer" + (i + 1), 4, 0, PayState.InParty));
                    order.Add("Buyer" + (i + 1));
                }
                for (int i = members; i < 5; i++) rows.Add(Row("Buyer" + (i + 1), 4, 0, PayState.Invited));

                PayBlock b = Build(View(His(), order.ToArray(), rows.ToArray()));
                Rectangle block = b.Rect;
                TestKit.Ok(block.Width > 0 && block.Height > 0,
                    members + " in the party: the block is a real rectangle " + R(block));
                foreach (Rectangle band in Placement.ReadBands(ScreenW, ScreenH))
                    TestKit.Check(!block.IntersectsWith(band),
                        members + " in the party: " + R(block) + " clears " + R(band),
                        block.IntersectsWith(band) ? "OVERLAPS" : "");
                TestKit.Ok(Placement.Allowed(block, Placement.ReadBands(ScreenW, ScreenH)),
                    members + " in the party: Placement agrees");
                TestKit.Ok(block.Right <= ScreenW && block.Top >= 0,
                    members + " in the party: and it is on the screen");
            }

            // The one band it CANNOT clear, pinned here so nobody is surprised by it: the panel's
            // names are read from the very column the list sits beside, so a list that is beside the
            // portraits is inside that grab by construction. It is read only when the owner asks for
            // a handover (and once per party change, for the order), and the shield hides the window
            // for the length of the reading - which is what keeps the reading clean.
            PayBlock three = Build(View(His(), new string[] { "Buyer1", "Buyer2", "Buyer3" },
                Row("Buyer1", 4, 0, PayState.InParty),
                Row("Buyer2", 4, 0, PayState.InParty),
                Row("Buyer3", 4, 0, PayState.InParty)));
            TestKit.Eq(three.Rect.IntersectsWith(Placement.PartyGrab()), true,
                "the list is inside the band the panel's NAMES are read from, and must be: "
                + R(three.Rect) + " in " + R(Placement.PartyGrab()));
            TestKit.Eq(three.Rect.IntersectsWith(Placement.CountBand()), false,
                "but not inside the band the party COUNT is read from every two seconds");

            // The bands themselves, so a band that moves moves this test with it.
            TestKit.Eq(R(Placement.CountBand()), "0,0,160,900",
                "the band the party count is grabbed from, every two seconds");
            TestKit.Eq(R(Placement.ChatBox(ScreenW, ScreenH)), "0,560,702,270", "the game's chat box");
            TestKit.Ok(Placement.NoticeStack(ScreenW, ScreenH).Height > 0,
                "the leader-notice stack is a real band at 1080p");
            TestKit.Ok(Placement.PlateBand(ScreenW, ScreenH).Width > 0,
                "and so is the invite plate's");
        }

        // He drags the list; the OFFSET moves and the spacing never does, because the spacing is the
        // game's.
        private static void DraggingMovesTheBlockAndNotTheSpacing()
        {
            PayView v = View(His(), new string[] { "Buyer1", "Buyer2" },
                Row("Buyer1", 4, 0, PayState.InParty),
                Row("Buyer2", 4, 0, PayState.InParty));
            PayBlock home = Build(v);
            PayBlock moved = PayList.Build(v, new DateTime(2026, 12, 23, 22, 0, 0), Measure, 60, -24,
                                           ScreenW, ScreenH, 0);

            TestKit.Eq(Slot(moved, 0).Rect.Left - Slot(home, 0).Rect.Left, 60, "dragged 60 px right");
            TestKit.Eq(Slot(moved, 0).Rect.Top - Slot(home, 0).Rect.Top, -24, "and 24 px up");
            TestKit.Eq(Slot(moved, 1).Rect.Top - Slot(moved, 0).Rect.Top, HisPitch,
                "the rows are still a pitch apart: a drag never changes the spacing");
            TestKit.Eq(PayList.AnchorX(ScreenW), 168,
                "the anchor is 8 px right of the 160 px band the party count is read from");
        }

        // ---- what it refuses to guess ----------------------------------------

        private static void NoCalibrationNoRows()
        {
            PanelShape blank = new PanelShape();            // Pitch 0: never calibrated
            PayBlock b = Build(View(blank, null, Row("Buyer1", 4, 0, PayState.InParty)));

            TestKit.Ok(b.Shown, "it still says something");
            TestKit.Eq(b.Anchored, false, "but nothing is anchored: nothing could line up");
            TestKit.Eq(R(b.Rect), R(Rectangle.Empty), "so it claims no place on the screen");
            foreach (PayBlockLine l in b.Lines)
                TestKit.Eq(l.Slot, -1, "and no line claims a member: \"" + l.Text + "\"");
            string all = "";
            foreach (PayBlockLine l in b.Lines) all += l.Text + "|";
            TestKit.Ok(all.Contains(PayList.NotCalibrated), "it says the panel is not calibrated");
            TestKit.Ok(all.Contains("Calibrate"), "and offers Calibrate   [" + all + "]");
        }

        // The order is the GAME'S, which is a different thing from the order they were invited in:
        // a leave and a re-join shuffle the panel but not the log.
        private static void TheGamesOrderDecides()
        {
            PayView v = View(His(), new string[] { "Buyer3", "Buyer1" },
                Row("Buyer1", 4, 4, PayState.Paid),
                Row("Buyer3", 7, 0, PayState.Queued));
            PayBlock b = Build(v);
            TestKit.Eq(Slot(b, 0).Text, "7 div  ☐ в очереди",
                "the panel's first row is the ledger's second, and the panel wins");
            TestKit.Eq(Slot(b, 1).Text, "4 div  ✓ 4/4", "and its second row is the ledger's first");

            // A member the ledger has never heard of (he invited somebody by hand) still gets a row,
            // so no row below him slips by one - and no debt is invented for him.
            PayView hand = View(His(), new string[] { "Buyer1", "Stranger", "Buyer3" },
                Row("Buyer1", 4, 0, PayState.InParty),
                Row("Buyer3", 4, 0, PayState.InParty));
            PayBlock h = Build(hand);
            TestKit.Eq(Slot(h, 1).Text, PayList.OutsideList, "the stranger gets a row of his own");
            TestKit.Ok(Slot(h, 1).Text.IndexOf("div", StringComparison.Ordinal) < 0,
                "with no price in it: nothing invents a debt");
            TestKit.Eq(Slot(h, 2).Rect.Top, HisY0 + HisPitch * 2 + HisPitch / 2 - PayList.RowH / 2,
                "and the member under him is still beside HIS portrait");

            // Invited and not arrived has no member to sit beside: a line of its own, under the block.
            PayView waiting = View(His(), new string[] { "Buyer1" },
                Row("Buyer1", 4, 0, PayState.InParty),
                Row("Buyer5", 4, 0, PayState.Invited));
            PayBlock w = Build(waiting);
            PayBlockLine last = w.Lines[w.Lines.Count - 1];
            TestKit.Eq(last.Slot, -1, "the invited line claims no member");
            TestKit.Eq(last.Text, "позван Buyer5 · 4 div", "and says who it is waiting for");
            TestKit.Ok(last.Rect.Top >= Slot(w, 0).Rect.Bottom, "it is UNDER the anchored block");
        }

        private static void AnUnreadOrderSaysSo()
        {
            PayView v = View(His(), null,
                Row("Buyer1", 4, 0, PayState.InParty),
                Row("Buyer2", 4, 0, PayState.InParty));
            v.OrderWhy = "кадр чёрный";
            PayBlock b = Build(v);
            string all = "";
            foreach (PayBlockLine l in b.Lines) all += l.Text + "|";
            TestKit.Ok(all.Contains(PayList.OrderUnread),
                "with no reading of the panel the list SAYS the order is not the game's");
            TestKit.Ok(all.Contains("кадр чёрный"), "and why   [" + all + "]");
            TestKit.Eq(Slot(b, 0).Text, "4 div  в пати",
                "the rows are still drawn, in the order they were invited in");
        }

        // The program trades with one player at a time, so a second clock would mean a second trade.
        private static void OnlyOneRowCarriesAClock()
        {
            PayView v = View(His(), new string[] { "Buyer1", "Buyer2", "Buyer3" },
                Row("Buyer1", 4, 0, PayState.TradeOpen),
                Row("Buyer2", 4, 0, PayState.TradeOpen),
                Row("Buyer3", 4, 0, PayState.Queued));
            DateTime now = new DateTime(2026, 12, 23, 22, 0, 0);
            v.Clock = PayClock.On("Buyer2", PayStep.TradeOpen, now.AddSeconds(-7));
            PayBlock b = PayList.Build(v, now, Measure, 0, 0, ScreenW, ScreenH, 0);

            TestKit.Eq(b.Clocks, 1, "exactly one line is ticking");
            TestKit.Eq(Slot(b, 1).Text, "4 div  … трейд 0:07", "and it is the one being traded with");
            TestKit.Eq(Slot(b, 1).Ticking, true, "marked as the ticking line");
            TestKit.Eq(Slot(b, 0).Text, "4 div  … трейд открыт",
                "the other row keeps its ordinary state, with no clock of its own");

            // The overlay draws it, so the number moves with nothing else happening at all.
            PayBlock later = PayList.Build(v, now.AddSeconds(5), Measure, 0, 0, ScreenW, ScreenH, 0);
            TestKit.Eq(Slot(later, 1).Text, "4 div  … трейд 0:12",
                "a second later the same model reads a second later: the overlay counts, not the collector");

            // A clock for somebody who is not on the panel attaches to nothing.
            v.Clock = PayClock.On("Nobody_Here", PayStep.TradeOpen, now.AddSeconds(-7));
            TestKit.Eq(PayList.Build(v, now, Measure, 0, 0, ScreenW, ScreenH, 0).Clocks, 0,
                "a clock on a player with no row of his own ticks nowhere");
        }

        private static void NothingAtAllWhenItIsOff()
        {
            PayView off = View(His(), new string[] { "Buyer1" }, Row("Buyer1", 4, 0, PayState.InParty));
            off.On = false;
            PayBlock b = Build(off);
            TestKit.Eq(b.Shown, false, "the list switched off says nothing");
            TestKit.Eq(b.Lines.Count, 0, "and builds no lines");
            TestKit.Eq(R(b.Rect), R(Rectangle.Empty), "and claims no place");
            TestKit.Eq(Build(null).Shown, false, "no view at all is the same answer");
            // And it appears with the FIRST INVITE, not before: a head line alone over his party
            // panel would be the program taking screen for nothing.
            TestKit.Eq(Build(View(His(), new string[0])).Shown, false,
                "an empty ledger draws nothing at all, calibrated or not");
            TestKit.Eq(Build(View(new PanelShape(), null)).Shown, false,
                "and an empty ledger does not nag about the calibration either");
            TestKit.Ok(Thrown(delegate
                {
                    PayList.Build(View(His(), null), DateTime.UtcNow, null, 0, 0, ScreenW, ScreenH, 0);
                }).Contains("ArgumentNullException"), "and it refuses to guess its own widths");
        }
    }
}
