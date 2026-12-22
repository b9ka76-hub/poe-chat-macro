using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;

namespace PoeChatMacro
{
    // The payment panel: the lines it shows, and the window that shows them.
    //
    // The model is pure text, so every state is checked without a screen. The
    // window is only ever constructed - never shown, never given a handle, and
    // never put on a real desktop; its shield registration is driven through
    // the seam that OnHandleCreated uses, with fake handles.
    //
    // Design: docs\superpowers\specs\2026-12-23-payment-collection-design.md,
    // sections 9 and 14 (stage 1, task 6).
    internal static class PayPanelTests
    {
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

            TestKit.Suite("Pay panel: the window");
            TheWindowIsDisplayOnly();
            TheWindowNeverTakesTheGame();
            ItRegistersWithTheShield();
            ItFollowsItsOwnBoundsAndLeavesOnClose();
            TheHandleSeamIsTheOneTheFormUses();

            TestKit.Suite("Pay panel: where it sits");
            TheDefaultClearsEveryBand();
            BandsAreTheOnesTheProgramReads();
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

        // ---- the window ----------------------------------------------------

        private static string Thrown(Action act)
        {
            try { act(); return ""; }
            catch (Exception ex) { return ex.GetType().Name + ": " + ex.Message; }
        }

        private sealed class FakeShield
        {
            public readonly List<string> Calls = new List<string>();

            public PayPanel.Shielding Ops()
            {
                return new PayPanel.Shielding(
                    delegate(IntPtr h, Rectangle b) { Calls.Add("register " + h.ToInt64() + " " + R(b)); },
                    delegate(IntPtr h, Rectangle b) { Calls.Add("update " + h.ToInt64() + " " + R(b)); },
                    delegate(IntPtr h) { Calls.Add("unregister " + h.ToInt64()); });
            }
        }

        private static string R(Rectangle r)
        {
            return r.X + "," + r.Y + "," + r.Width + "," + r.Height;
        }

        private static void TheWindowIsDisplayOnly()
        {
            PayPanel p = new PayPanel();
            try
            {
                TestKit.Eq(p.Controls.Count, 0, "no controls: nothing to click");
                TestKit.Ok(p.Interactive == null, "no client points are interactive");
                TestKit.Eq(p.Lines.Count, 0, "it starts with nothing to say");
                p.Say(PayPanelModel.Panel(PayPhase.Recruiting, 1, 5, 0, 0, 0, false,
                    new List<PayRowView> { Row("Name1", 4, 0, PayState.Invited) }));
                TestKit.Eq(p.Lines.Count, 2, "the lines it was handed are the lines it holds");
                TestKit.Eq(p.Lines[0], "Набор · 1 из 5", "the head line");
                TestKit.Ok(Thrown(delegate { p.Say(null); }).Contains("ArgumentNullException"),
                    "no lines at all is refused");
                TestKit.Ok(!p.IsHandleCreated, "and none of this made a window");
            }
            finally { p.Dispose(); }
        }

        private static void TheWindowNeverTakesTheGame()
        {
            PayPanel p = new PayPanel();
            try
            {
                TestKit.Ok(!ScreenGrab.LooksLike(p.Text, "Path of Exile"),
                    "the title is not mistaken for the game");
                TestKit.Ok(p.Text.Length > 0, "but there is a title, for the journal");
                TestKit.Ok(p is OverlayForm, "it is an overlay window: no focus, no border, no taskbar");
                TestKit.Ok(p.Owner == null, "nobody owns it");
                TestKit.Ok(!p.TopMost, "the TopMost property is NOT set: that is what steals the focus on Show");
                TestKit.Ok(!p.IsHandleCreated, "no handle");
            }
            finally { p.Dispose(); }
        }

        private static void ItRegistersWithTheShield()
        {
            FakeShield fake = new FakeShield();
            PayPanel p = new PayPanel();
            try
            {
                Rectangle b = new Rectangle(1392, 40, 500, 300);
                p.Bounds = b;
                p.Attach(fake.Ops());
                TestKit.Eq(TestKit.Join(fake.Calls), "", "attaching alone registers nothing: there is no window yet");
                p.Shield(new IntPtr(7));
                TestKit.Eq(TestKit.Join(fake.Calls), "register 7 " + R(b),
                    "once there is a handle it is registered with its bounds");
                TestKit.Ok(!p.IsHandleCreated, "driven through the seam: still no real window");
            }
            finally { p.Dispose(); }
        }

        private static void ItFollowsItsOwnBoundsAndLeavesOnClose()
        {
            FakeShield fake = new FakeShield();
            PayPanel p = new PayPanel();
            try
            {
                p.Attach(fake.Ops());
                p.Shield(new IntPtr(7));
                fake.Calls.Clear();

                Rectangle moved = new Rectangle(1300, 20, 400, 200);
                p.Bounds = moved;
                TestKit.Eq(TestKit.Join(fake.Calls), "update 7 " + R(moved),
                    "a move tells the shield where the window is now");

                fake.Calls.Clear();
                p.Unshield(new IntPtr(7));
                TestKit.Eq(TestKit.Join(fake.Calls), "unregister 7", "and closing takes it off the register");

                fake.Calls.Clear();
                p.Bounds = new Rectangle(0, 0, 300, 120);
                TestKit.Eq(TestKit.Join(fake.Calls), "", "a move after that says nothing");
            }
            finally { p.Dispose(); }
        }

        // The seam above is only worth anything if the form itself goes through
        // it; that cannot be shown without a real window, so it is pinned in the
        // source, the way the wiring suite pins the form's own wiring.
        private static void TheHandleSeamIsTheOneTheFormUses()
        {
            string src = Source("PayPanel.cs");
            if (src == null) { TestKit.Skip("the form uses the seam", "src\\PayPanel.cs not found"); return; }
            TestKit.Ok(src.Contains("OnHandleCreated") && src.Contains("Shield(Handle)"),
                "OnHandleCreated calls Shield(Handle)");
            TestKit.Ok(src.Contains("OnHandleDestroyed") && src.Contains("Unshield(Handle)"),
                "OnHandleDestroyed calls Unshield(Handle)");
            TestKit.Ok(!src.Contains("TopMost = true"), "and it never sets the TopMost property");
        }

        private static string Source(string name,
            [System.Runtime.CompilerServices.CallerFilePath] string here = "")
        {
            string path = Path.Combine(Path.Combine(Path.GetDirectoryName(here), ".." + Path.DirectorySeparatorChar + "src"), name);
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        // ---- where it sits ---------------------------------------------------

        // The bands of section 9, on the owner's screen, written out: the party
        // count band, the member menu right of it, the notice stack and the chat
        // box. The panel's default must touch none of them.
        private static List<Rectangle> DesignBands()
        {
            List<Rectangle> bands = new List<Rectangle>();
            bands.Add(Rectangle.FromLTRB(0, 0, 160, 900));          // party count
            bands.Add(Rectangle.FromLTRB(0, 0, 620, 900));          // member menu, worst-case cursor
            bands.Add(Rectangle.FromLTRB(1330, 595, 1890, 809));    // notice stack
            bands.Add(Rectangle.FromLTRB(0, 560, 702, 830));        // chat box
            return bands;
        }

        private static void TheDefaultClearsEveryBand()
        {
            Rectangle d = PayPanel.DefaultBounds(1920, 1080);
            TestKit.Eq(R(d), "1392,40,500,300", "the default place on his screen");
            foreach (Rectangle b in DesignBands())
                TestKit.Check(!d.IntersectsWith(b), "clear of " + R(b),
                    d.IntersectsWith(b) ? "overlaps" : "");
            TestKit.Ok(d.Right <= 1920 && d.Bottom <= 1080 && d.X >= 0 && d.Y >= 0,
                "and it is on the screen");
            TestKit.Ok(Placement.Allowed(d, DesignBands()), "Placement agrees it is allowed");
        }

        // The same bands, computed the way the program computes them, so a band
        // that moves moves here too.
        private static void BandsAreTheOnesTheProgramReads()
        {
            PanelShape shape = new PanelShape();
            shape.Y0 = 0; shape.Pitch = 150; shape.X0 = 0; shape.X1 = 160; shape.Edge = 1;
            IList<Rectangle> live = PayPanel.Banned(1920, 1080, shape, 5);
            TestKit.Eq(live.Count, 4, "four bands: party rows, member menu, notice stack, chat box");
            TestKit.Eq(R(live[0]), R(Placement.PartyRows(shape, 5)), "the party rows are Placement's");
            TestKit.Eq(R(live[2]), R(Placement.NoticeStack(1920, 1080)), "the notice stack is Promote's");
            TestKit.Ok(live[1].Left == 0 && live[1].Right >= 160,
                "the member menu reaches right of the portraits");
            Rectangle d = PayPanel.DefaultBounds(1920, 1080);
            foreach (Rectangle b in live)
                TestKit.Check(!d.IntersectsWith(b), "the default clears the live band " + R(b),
                    d.IntersectsWith(b) ? "overlaps" : "");
            TestKit.Eq(PayPanel.Banned(0, 0, shape, 5).Count, 4,
                "an unknown screen still answers, with empty bands");
        }
    }
}
