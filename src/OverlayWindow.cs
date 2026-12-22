using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // The base of every window that lies over the game.
    //
    // The program decides "the game is in front" by the foreground window's
    // title, so a window that took the focus would mute typing, grabs and the
    // party handover. This one never activates: not when shown, not when
    // clicked, not when dragged. Its title never contains the game's name,
    // or the program would take it for the game and type into it.
    //
    // There is no border: the window manager is told that the edges resize,
    // the controls click and everything else drags. While a drag or a resize
    // is over a place that is banned (the party rows, the notice stack),
    // Banned says so for the painter; let go there, and the window goes back
    // to the last place that was allowed.
    //
    // Nobody owns it, so minimising the main window does not hide it.
    internal class OverlayForm : Form
    {
        internal const int WS_EX_TOPMOST = 0x8;
        internal const int WS_EX_TOOLWINDOW = 0x80;
        internal const int WS_EX_NOACTIVATE = 0x08000000;

        internal const int WM_MOUSEACTIVATE = 0x21;
        internal const int MA_NOACTIVATE = 3;
        internal const int WM_NCHITTEST = 0x84;
        internal const int WM_NCLBUTTONDBLCLK = 0xA3;
        internal const int WM_SIZING = 0x214;
        internal const int WM_MOVING = 0x216;
        internal const int WM_ENTERSIZEMOVE = 0x231;
        internal const int WM_EXITSIZEMOVE = 0x232;

        internal const int HTNOWHERE = 0;
        internal const int HTCLIENT = 1;
        internal const int HTCAPTION = 2;
        internal const int HTLEFT = 10, HTRIGHT = 11, HTTOP = 12, HTTOPLEFT = 13,
                           HTTOPRIGHT = 14, HTBOTTOM = 15, HTBOTTOMLEFT = 16, HTBOTTOMRIGHT = 17;

        public const int Grip = 6;
        public const string DefaultTitle = "Overlay";

        // Where a place is allowed; null allows everything.
        public Func<Rectangle, bool> Allowed;

        // Which client points belong to a control; null means none do.
        public Func<Point, bool> Interactive;

        public event EventHandler BannedChanged;

        private bool banned;
        private Rectangle lastAllowed;

        public OverlayForm()
        {
            Text = DefaultTitle;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            // Top-most only through WS_EX_TOPMOST in CreateParams. The TopMost
            // property would hand the window the focus on every Show:
            // Form.SetVisibleCore calls SetFocus on a TopMost form, which
            // activates it whatever ShowWithoutActivation and WS_EX_NOACTIVATE say.
            MaximizeBox = false;
            MinimizeBox = false;
            ControlBox = false;
            MinimumSize = new Size(160, 60);
            Fault = "";
            lastAllowed = Bounds;
        }

        // True while a drag or resize is over a banned place.
        public bool Banned { get { return banned; } }

        // The last throw from Allowed or Interactive, kept as text: an
        // exception out of WndProc would take the window down mid-game.
        public string Fault { get; private set; }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST;
                return cp;
            }
        }

        // Edges and corners resize, a control is clicked, the rest drags.
        // Points outside the client are nowhere.
        internal static int HitZone(Size client, Point p, int grip, Func<Point, bool> interactive)
        {
            if (p.X < 0 || p.Y < 0 || p.X >= client.Width || p.Y >= client.Height) return HTNOWHERE;
            bool left = p.X < grip;
            bool right = p.X >= client.Width - grip;
            bool top = p.Y < grip;
            bool bottom = p.Y >= client.Height - grip;

            if (top && left) return HTTOPLEFT;
            if (top && right) return HTTOPRIGHT;
            if (bottom && left) return HTBOTTOMLEFT;
            if (bottom && right) return HTBOTTOMRIGHT;
            if (left) return HTLEFT;
            if (right) return HTRIGHT;
            if (top) return HTTOP;
            if (bottom) return HTBOTTOM;
            if (interactive != null && interactive(p)) return HTCLIENT;
            return HTCAPTION;
        }

        protected override void WndProc(ref Message m)
        {
            switch (m.Msg)
            {
                case WM_MOUSEACTIVATE:
                    m.Result = (IntPtr)MA_NOACTIVATE;
                    return;
                case WM_NCHITTEST:
                    m.Result = (IntPtr)HitTest(m.LParam);
                    return;
                case WM_NCLBUTTONDBLCLK:
                    // The body is a caption: a double click would maximise it.
                    m.Result = IntPtr.Zero;
                    return;
                case WM_ENTERSIZEMOVE:
                    lastAllowed = Bounds;
                    break;
                case WM_MOVING:
                case WM_SIZING:
                    Placing(ReadRect(m.LParam));
                    break;
                case WM_EXITSIZEMOVE:
                    base.WndProc(ref m);
                    EndPlacing();
                    return;
            }
            base.WndProc(ref m);
        }

        // No border, so the client starts where the window does; reading it
        // off Bounds instead of PointToClient needs no handle.
        private int HitTest(IntPtr lParam)
        {
            long lp = lParam.ToInt64();
            int sx = (short)(lp & 0xFFFF);
            int sy = (short)((lp >> 16) & 0xFFFF);
            Rectangle b = Bounds;
            Point p = new Point(sx - b.X, sy - b.Y);
            try { return HitZone(b.Size, p, Grip, Interactive); }
            catch (Exception ex)
            {
                Fault = ex.GetType().Name + ": " + ex.Message;
                return HitZone(b.Size, p, Grip, null);
            }
        }

        private static Rectangle ReadRect(IntPtr rect)
        {
            if (rect == IntPtr.Zero) return Rectangle.Empty;
            int left = Marshal.ReadInt32(rect, 0);
            int top = Marshal.ReadInt32(rect, 4);
            int right = Marshal.ReadInt32(rect, 8);
            int bottom = Marshal.ReadInt32(rect, 12);
            return Rectangle.FromLTRB(left, top, right, bottom);
        }

        private void Placing(Rectangle proposed)
        {
            bool ok = IsAllowed(proposed);
            if (ok) lastAllowed = proposed;
            SetBanned(!ok);
        }

        private void EndPlacing()
        {
            if (banned) Bounds = lastAllowed;
            SetBanned(false);
        }

        // A ban test that throws bans nothing: the owner must still be able
        // to put his window somewhere.
        private bool IsAllowed(Rectangle r)
        {
            Func<Rectangle, bool> allowed = Allowed;
            if (allowed == null) return true;
            try { return allowed(r); }
            catch (Exception ex)
            {
                Fault = ex.GetType().Name + ": " + ex.Message;
                return true;
            }
        }

        private void SetBanned(bool now)
        {
            if (now == banned) return;
            banned = now;
            EventHandler h = BannedChanged;
            if (h != null) h(this, EventArgs.Empty);
        }
    }

    // The places an overlay window may not be put: what the program itself
    // reads off the screen and cannot read through a window.
    internal static class Placement
    {
        // The rows that hold party members, with half a row spare below: the
        // panel drifts down about half a row in the trial, and Count looks for
        // the grid around Y0. X1 is exclusive. Empty when not calibrated.
        public static Rectangle PartyRows(PanelShape p, int rows)
        {
            if (p.Pitch <= 0 || rows <= 0 || p.X1 <= p.X0) return Rectangle.Empty;
            return new Rectangle(p.X0, p.Y0, p.X1 - p.X0, rows * p.Pitch + p.Pitch / 2);
        }

        // The leader-notice stack at the bottom right, built from Promote's
        // own numbers and scaling, so it is exactly the bands Promote grabs.
        public static Rectangle NoticeStack(int screenW, int screenH)
        {
            if (screenW <= 0 || screenH <= 0) return Rectangle.Empty;
            int x0 = Promote.Scale(Promote.NoticeX0, Promote.RefW, screenW);
            int x1 = Promote.Scale(Promote.NoticeX1, Promote.RefW, screenW);
            int h = Promote.Scale(Promote.NoticeH, Promote.RefH, screenH);
            List<int> rows = Promote.NoticeRows(screenH);
            if (x1 < x0 || h <= 0 || rows.Count == 0) return Rectangle.Empty;

            int lowest = rows[0], highest = rows[0];
            for (int i = 1; i < rows.Count; i++)
            {
                if (rows[i] < highest) highest = rows[i];
                if (rows[i] > lowest) lowest = rows[i];
            }
            int top = highest - h / 2;
            int bottom = lowest - h / 2 + h;
            return Rectangle.FromLTRB(x0, top, x1 + 1, bottom);
        }

        // No overlap with any non-empty ban. Touching an edge is not overlap.
        public static bool Allowed(Rectangle r, IList<Rectangle> banned)
        {
            if (banned == null) return true;
            for (int i = 0; i < banned.Count; i++)
            {
                Rectangle b = banned[i];
                if (b.Width <= 0 || b.Height <= 0) continue;
                if (r.IntersectsWith(b)) return false;
            }
            return true;
        }
    }
}
