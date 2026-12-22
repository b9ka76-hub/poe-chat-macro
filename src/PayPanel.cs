using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The payment panel over the game: who owes what, and who has paid.
    //
    // Display only. It holds no control, nothing in it is clickable, and it
    // takes no input at all - the owner reads it, the program keeps it right.
    // It is an OverlayForm, so it never activates and never wears the game's
    // title; it is registered with the shield, so it never turns up in the
    // program's own screen grabs or under its own clicks.
    //
    // Design: docs\superpowers\specs\2026-12-23-payment-collection-design.md,
    // sections 9 and 14 (stage 1, task 6). The lines come from PayPanelModel;
    // this file only paints them and stays out of the way.
    internal sealed class PayPanel : OverlayForm
    {
        public const string Title = "Pay panel";
        public const int RefW = 1920;
        public const int RefH = 1080;
        public const int DefaultW = 500;        // at 1920x1080
        public const int DefaultH = 300;
        public const int MarginRight = 28;      // clear of the screen edge
        public const int MarginTop = 40;
        public const int Pad = 10;              // inside the window
        public const int LineH = 18;
        public const int HeadGap = 6;           // under the head line

        // The member menu opens beside the portrait the cursor is on, so the
        // band it can cover is the party rows grown by Promote's own search
        // band (Promote.BandLeft / BandRight).
        public const int ChatX1 = 702;          // the chat box, 1920x1080
        public const int ChatY0 = 560;
        public const int ChatY1 = 830;

        // What the shield is asked to do, as delegates, so the tests run it on
        // fakes - the same shape OverlayShield.Ops uses.
        internal sealed class Shielding
        {
            public readonly Action<IntPtr, Rectangle> Register;
            public readonly Action<IntPtr, Rectangle> Update;
            public readonly Action<IntPtr> Unregister;

            public Shielding(Action<IntPtr, Rectangle> register, Action<IntPtr, Rectangle> update,
                             Action<IntPtr> unregister)
            {
                if (register == null) throw new ArgumentNullException("register");
                if (update == null) throw new ArgumentNullException("update");
                if (unregister == null) throw new ArgumentNullException("unregister");
                Register = register;
                Update = update;
                Unregister = unregister;
            }

            public static Shielding Of(OverlayShield shield)
            {
                if (shield == null) throw new ArgumentNullException("shield");
                return new Shielding(shield.Register, shield.Update, shield.Unregister);
            }
        }

        private static readonly ReadOnlyCollection<string> None =
            new ReadOnlyCollection<string>(new List<string>());

        private Shielding shielding;
        private bool registered;
        private ReadOnlyCollection<string> lines = None;

        public PayPanel()
        {
            Text = Title;
            BackColor = Theme.P.Ground;
            ForeColor = Theme.P.Ink;
            Interactive = null;        // nothing in here is a control
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint, true);
            Bounds = DefaultBounds(RefW, RefH);
        }

        // The lines it is showing, head line first.
        public ReadOnlyCollection<string> Lines { get { return lines; } }

        // What to show. Handed whole, because a half-updated panel is exactly
        // the thing the owner must not have to correct by hand.
        public void Say(IList<string> what)
        {
            if (what == null) throw new ArgumentNullException("what");
            lines = new ReadOnlyCollection<string>(new List<string>(what));
            if (IsHandleCreated) Invalidate();
        }

        // ---- the shield ----------------------------------------------------

        public void Attach(Shielding how)
        {
            if (how == null) throw new ArgumentNullException("how");
            shielding = how;
            if (IsHandleCreated) Shield(Handle);
        }

        public void Attach(OverlayShield shield)
        {
            Attach(Shielding.Of(shield));
        }

        // Driven by OnHandleCreated; taken apart in the tests with a fake
        // handle, so the suite never makes a real window.
        internal void Shield(IntPtr hwnd)
        {
            if (shielding == null || registered || hwnd == IntPtr.Zero) return;
            registered = true;
            shieldHandle = hwnd;
            shielding.Register(hwnd, Bounds);
        }

        internal void Unshield(IntPtr hwnd)
        {
            if (shielding == null || !registered || hwnd == IntPtr.Zero) return;
            registered = false;
            shieldHandle = IntPtr.Zero;
            shielding.Unregister(hwnd);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Shield(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Unshield(Handle);
            base.OnHandleDestroyed(e);
        }

        // The shield hides the windows a grab or a click lands in, so it has to
        // know where this one is after every move and resize.
        protected override void SetBoundsCore(int x, int y, int width, int height,
                                              BoundsSpecified specified)
        {
            base.SetBoundsCore(x, y, width, height, specified);
            if (shielding != null && registered && shieldHandle != IntPtr.Zero)
                shielding.Update(shieldHandle, Bounds);
        }

        // The handle the seam registered. A real window has exactly one; the
        // tests hand in their own, so no window is ever made.
        private IntPtr shieldHandle;

        // ---- where it sits ---------------------------------------------------

        // The default place: the top right of the screen, clear of the party
        // rows and the member menu on the left, of the chat box and the notice
        // stack at the bottom, and of the middle, where a trade window opens.
        public static Rectangle DefaultBounds(int screenW, int screenH)
        {
            int w = Promote.Scale(DefaultW, RefW, screenW);
            int h = Promote.Scale(DefaultH, RefH, screenH);
            int right = Promote.Scale(MarginRight, RefW, screenW);
            int top = Promote.Scale(MarginTop, RefH, screenH);
            int x = (screenW > 0 ? screenW : RefW) - right - w;
            return new Rectangle(x < 0 ? 0 : x, top, w, h);
        }

        // Everything the program reads off the screen and cannot read through a
        // window, in the order section 9 lists it. Empty rectangles mean "not
        // calibrated"; Placement.Allowed skips those.
        public static List<Rectangle> Banned(int screenW, int screenH, PanelShape shape, int rows)
        {
            List<Rectangle> bands = new List<Rectangle>();
            Rectangle party = Placement.PartyRows(shape, rows);
            bands.Add(party);
            bands.Add(MemberMenu(party, screenW));
            bands.Add(Placement.NoticeStack(screenW, screenH));
            bands.Add(ChatBox(screenW, screenH));
            return bands;
        }

        // The member menu, worst case: it opens beside whichever portrait was
        // right-clicked, and Promote searches BandLeft..BandRight around the
        // cursor for the caption.
        public static Rectangle MemberMenu(Rectangle partyRows, int screenW)
        {
            if (partyRows.Width <= 0 || partyRows.Height <= 0) return Rectangle.Empty;
            int left = partyRows.Left - Promote.Scale(Promote.BandLeft, Promote.RefW, screenW);
            int right = partyRows.Right + Promote.Scale(Promote.BandRight, Promote.RefW, screenW);
            if (left < 0) left = 0;
            return Rectangle.FromLTRB(left, partyRows.Top, right, partyRows.Bottom);
        }

        public static Rectangle ChatBox(int screenW, int screenH)
        {
            if (screenW <= 0 || screenH <= 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(0,
                Promote.Scale(ChatY0, RefH, screenH),
                Promote.Scale(ChatX1, RefW, screenW),
                Promote.Scale(ChatY1, RefH, screenH));
        }

        // ---- the paint ---------------------------------------------------

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Ground);
            using (Pen edge = new Pen(Theme.P.Line))
                g.DrawRectangle(edge, 0, 0, Width - 1, Height - 1);

            ReadOnlyCollection<string> now = lines;      // a change mid-paint keeps the old list
            int y = Pad;
            for (int i = 0; i < now.Count; i++)
            {
                bool head = i == 0;
                Font font = head ? Theme.FontHead : Theme.FontDigits;
                using (Brush ink = new SolidBrush(head ? Theme.P.Hi : Theme.P.Ink))
                    g.DrawString(now[i], font, ink, Pad, y);
                y += LineH + (head ? HeadGap : 0);
                if (y > Height - Pad) break;
            }
        }
    }
}
