using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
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

        internal const int WS_EX_LAYERED = 0x80000;
        internal const int WS_THICKFRAME = 0x00040000;

        internal const int WM_PAINT = 0x0F;
        internal const int WM_ERASEBKGND = 0x14;
        internal const int WM_NCCALCSIZE = 0x83;
        internal const int WM_MOUSEMOVE = 0x200;
        internal const int WM_NCMOUSEMOVE = 0xA0;
        internal const int WM_MOUSELEAVE = 0x2A3;
        internal const int WM_NCMOUSELEAVE = 0x2A2;

        public const int Grip = 6;
        public const string DefaultTitle = "Overlay";

        // How see-through the window's BACKGROUNDS are. 100 = solid, as it was before; lower, and
        // the game shows through the fills while every pixel of text keeps full opacity (§2 below).
        public const int GlassMin = 20, GlassMax = 100;

        // How big the content is drawn. The feed's font and line height follow it.
        public const int ScaleMin = 60, ScaleMax = 200;

        // Where a place is allowed; null allows everything.
        public Func<Rectangle, bool> Allowed;

        // Which client points belong to a control; null means none do.
        public Func<Point, bool> Interactive;

        public event EventHandler BannedChanged;

        private bool banned;
        private Rectangle lastAllowed;

        // Translucent out of the box. Before this the overlay was one solid dark rectangle over the
        // game's chat and he could not see the game through it at all; 100 puts that back.
        public const int GlassDefault = 80;

        private int glass = GlassDefault;
        private int scale = 100;
        private bool hovered;
        private bool tracking;
        private Bitmap surface;                      // the layered window's own 32-bit surface
        private readonly Dictionary<string, Font> faces = new Dictionary<string, Font>();

        /// <summary>The cursor came onto the window, or left it. The scrollbar is lit by this and by
        /// nothing else: the owner's rule is "visible only while the cursor is over the overlay".</summary>
        public event EventHandler HoverChanged;

        /// <summary>Which painted colours count as BACKGROUND and are therefore made see-through.
        /// Read live on every redraw, so a theme change needs no re-registration.</summary>
        public Func<Color[]> GlassColors;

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
            GlassColors = delegate { return new Color[] { Theme.P.Ground, Theme.P.Well, Theme.P.Raised }; };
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
                // WS_EX_TRANSPARENT is deliberately NOT here: he drags this window, and a
                // click-through window cannot be dragged or have its scrollbar pulled.
                if (Glassy) cp.ExStyle |= WS_EX_LAYERED;
                // The frame is what makes a borderless window really resize. Reporting HTLEFT and
                // friends from WM_NCHITTEST only changes the cursor: without WS_THICKFRAME the
                // window manager has no sizing frame to start, so nothing moved. WM_NCCALCSIZE
                // below gives the frame back zero width, so the client still starts where the
                // window does - everything in this file and in OverlayHost measures that way.
                cp.Style |= WS_THICKFRAME;
                return cp;
            }
        }

        // ---------------------------------------------------------------- glass, scale, hover

        /// <summary>How see-through the backgrounds are, 20..100. 100 = solid, as before.</summary>
        public int Glass { get { return glass; } }

        /// <summary>How big the content is drawn, in per cent.</summary>
        public int ContentScale { get { return scale; } }

        /// <summary>The cursor is over this window (client or frame).</summary>
        public bool Hovered { get { return hovered; } }

        private bool Glassy { get { return glass < GlassMax; } }

        /// <summary>Make the window's backgrounds see-through; the text stays fully opaque.</summary>
        public void SetGlass(int percent)
        {
            int want = percent < GlassMin ? GlassMin : (percent > GlassMax ? GlassMax : percent);
            if (want == glass) return;
            bool was = Glassy;
            glass = want;
            if (IsHandleCreated && was != Glassy) Layered(Glassy);
            if (!Glassy) Drop();
            Invalidate();
            if (Glassy && IsHandleCreated) Redraw();
        }

        /// <summary>Scale the content: the feed's font size and line height follow this.</summary>
        public void SetScale(int percent)
        {
            int want = percent < ScaleMin ? ScaleMin : (percent > ScaleMax ? ScaleMax : percent);
            if (want == scale) return;
            scale = want;
            OnScaleChanged();
            Invalidate();
        }

        /// <summary>The painter rebuilds its layout here; the base only repaints.</summary>
        protected virtual void OnScaleChanged() { }

        /// <summary>One line of the feed at the current scale.</summary>
        public int ScaledLineH
        {
            get
            {
                int h = Kit.LineH * scale / 100;
                return h < 8 ? 8 : h;
            }
        }

        /// <summary>The same face at the current scale. Cached: a new Font per painted line would
        /// leak a GDI handle every half second.</summary>
        public Font Scaled(Font f)
        {
            if (f == null) return null;
            if (scale == 100) return f;
            float size = f.SizeInPoints * scale / 100f;
            if (size < 5f) size = 5f;
            string key = f.Name + "|" + (int)f.Style + "|" + ((int)(size * 100));
            Font made;
            if (faces.TryGetValue(key, out made)) return made;
            try { made = new Font(f.FontFamily, size, f.Style); }
            catch (Exception) { return f; }
            faces[key] = made;
            return made;
        }

        private void SetHover(bool now)
        {
            if (now == hovered) return;
            hovered = now;
            EventHandler h = HoverChanged;
            if (h != null) h(this, EventArgs.Empty);
            Invalidate();
        }

        // The window never takes the focus, so the usual mouse-leave never arrives on its own:
        // it has to be asked for, and for the frame as well as the client, because the body of
        // this window answers the hit test as a caption and so sends NC messages.
        private void Track()
        {
            if (tracking || !IsHandleCreated) return;
            TRACKMOUSEEVENT t = new TRACKMOUSEEVENT();
            t.cbSize = Marshal.SizeOf(typeof(TRACKMOUSEEVENT));
            t.dwFlags = TME_LEAVE | TME_NONCLIENT;
            t.hwndTrack = Handle;
            t.dwHoverTime = 0;
            tracking = TrackMouseEvent(ref t);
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
                case WM_NCCALCSIZE:
                    // The sizing frame takes no room: the whole window rectangle stays client, so
                    // the client's origin is the window's origin, which is what every measurement
                    // here and in OverlayHost assumes.
                    if (m.WParam != IntPtr.Zero) { m.Result = IntPtr.Zero; return; }
                    break;
                case WM_MOUSEMOVE:
                case WM_NCMOUSEMOVE:
                    Track();
                    SetHover(true);
                    break;
                case WM_MOUSELEAVE:
                case WM_NCMOUSELEAVE:
                    tracking = false;
                    SetHover(false);
                    break;
                case WM_ERASEBKGND:
                    if (Glassy) { m.Result = (IntPtr)1; return; }
                    break;
                case WM_PAINT:
                    if (Glassy)
                    {
                        Redraw();
                        ValidateRect(m.HWnd, IntPtr.Zero);
                        m.Result = IntPtr.Zero;
                        return;
                    }
                    break;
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

        // ---------------------------------------------------------------- the layered surface
        //
        // The window used to paint one solid dark rectangle over the game's chat, and he could not
        // see anything through it. A form cannot be part see-through: Form.Opacity fades the TEXT
        // with the fill, and a colour key makes holes with hard edges. So when glass is asked for,
        // the content is drawn into a 32-bit bitmap and handed to the window manager per pixel
        // (UpdateLayeredWindow): every pixel that came out one of the BACKGROUND colours gets the
        // glass alpha, every other pixel - all the text, the hairlines, the button outlines - keeps
        // alpha 255. So the fills go see-through and the letters stay crisp and fully opaque.
        //
        // Alpha is decided AFTER the paint and from the colour alone, which is what makes this work
        // with Kit.DrawAt: it puts text down with GDI (TextRenderer), and GDI writes nothing into
        // the alpha channel at all.

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Drop();
            Invalidate();
        }

        /// <summary>Paints the content into g. The base runs the ordinary paint chain, so a derived
        /// window paints exactly the same whether it is layered or not.</summary>
        protected virtual void PaintTo(Graphics g)
        {
            using (PaintEventArgs e = new PaintEventArgs(g, new Rectangle(Point.Empty, ClientSize)))
            {
                OnPaintBackground(e);
                OnPaint(e);
            }
        }

        private void Redraw()
        {
            if (!IsHandleCreated || !Glassy) return;
            Size size = ClientSize;
            if (size.Width <= 0 || size.Height <= 0) return;
            try
            {
                if (surface == null || surface.Width != size.Width || surface.Height != size.Height)
                {
                    Drop();
                    surface = new Bitmap(size.Width, size.Height, PixelFormat.Format32bppArgb);
                }
                using (Graphics g = Graphics.FromImage(surface))
                {
                    // Every pixel starts as a background pixel: the gap between the window's two
                    // parts is never painted, and left at zero it would have come out opaque black.
                    g.Clear(Ground());
                    PaintTo(g);
                }
                Alpha(surface, glass, GroundColours());
                Push(surface);
            }
            catch (Exception ex)
            {
                Fault = ex.GetType().Name + ": " + ex.Message;
            }
        }

        private Color[] GroundColours()
        {
            Func<Color[]> ask = GlassColors;
            if (ask == null) return new Color[0];
            try { Color[] got = ask(); return got ?? new Color[0]; }
            catch (Exception ex) { Fault = ex.GetType().Name + ": " + ex.Message; return new Color[0]; }
        }

        private Color Ground()
        {
            Color[] all = GroundColours();
            return all.Length > 0 ? all[0] : Color.Black;
        }

        // Per-pixel alpha, then premultiplied, which is what UpdateLayeredWindow wants.
        internal static void Alpha(Bitmap bmp, int percent, Color[] grounds)
        {
            int a = 255 * percent / 100;
            if (a < 0) a = 0; else if (a > 255) a = 255;
            int[] keys = new int[grounds == null ? 0 : grounds.Length];
            for (int i = 0; i < keys.Length; i++)
                keys[i] = (grounds[i].R << 16) | (grounds[i].G << 8) | grounds[i].B;

            Rectangle all = new Rectangle(0, 0, bmp.Width, bmp.Height);
            BitmapData d = bmp.LockBits(all, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
            try
            {
                int count = bmp.Width * bmp.Height;
                int[] px = new int[count];
                Marshal.Copy(d.Scan0, px, 0, count);
                for (int i = 0; i < count; i++)
                {
                    int rgb = px[i] & 0xFFFFFF;
                    bool ground = false;
                    for (int k = 0; k < keys.Length; k++) if (keys[k] == rgb) { ground = true; break; }
                    if (!ground) { px[i] = unchecked((int)0xFF000000) | rgb; continue; }
                    int r = ((rgb >> 16) & 0xFF) * a / 255;
                    int gg = ((rgb >> 8) & 0xFF) * a / 255;
                    int b = (rgb & 0xFF) * a / 255;
                    px[i] = (a << 24) | (r << 16) | (gg << 8) | b;
                }
                Marshal.Copy(px, 0, d.Scan0, count);
            }
            finally { bmp.UnlockBits(d); }
        }

        private void Push(Bitmap bmp)
        {
            IntPtr screen = GetDC(IntPtr.Zero);
            IntPtr mem = CreateCompatibleDC(screen);
            IntPtr hbm = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hbm = bmp.GetHbitmap(Color.FromArgb(0));
                old = SelectObject(mem, hbm);
                Point at = new Point(Bounds.X, Bounds.Y);
                Size size = new Size(bmp.Width, bmp.Height);
                Point src = Point.Empty;
                BLENDFUNCTION blend = new BLENDFUNCTION();
                blend.BlendOp = AC_SRC_OVER;
                blend.BlendFlags = 0;
                blend.SourceConstantAlpha = 255;         // per-pixel alpha, not one for the lot
                blend.AlphaFormat = AC_SRC_ALPHA;
                UpdateLayeredWindow(Handle, screen, ref at, ref size, mem, ref src, 0,
                                    ref blend, ULW_ALPHA);
            }
            finally
            {
                if (old != IntPtr.Zero) SelectObject(mem, old);
                if (hbm != IntPtr.Zero) DeleteObject(hbm);
                DeleteDC(mem);
                ReleaseDC(IntPtr.Zero, screen);
            }
        }

        private void Layered(bool on)
        {
            int ex = (int)GetWindowLong(Handle, GWL_EXSTYLE);
            int want = on ? (ex | WS_EX_LAYERED) : (ex & ~WS_EX_LAYERED);
            if (want != ex) SetWindowLong(Handle, GWL_EXSTYLE, (IntPtr)want);
        }

        private void Drop()
        {
            if (surface == null) return;
            Bitmap old = surface;
            surface = null;
            try { old.Dispose(); }
            catch (Exception) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                Drop();
                foreach (Font f in faces.Values) { try { f.Dispose(); } catch (Exception) { } }
                faces.Clear();
            }
            base.Dispose(disposing);
        }

        // ---------------------------------------------------------------- interop

        private const int GWL_EXSTYLE = -20;
        private const int ULW_ALPHA = 2;
        private const byte AC_SRC_OVER = 0, AC_SRC_ALPHA = 1;
        private const int TME_LEAVE = 0x2, TME_NONCLIENT = 0x10;

        [StructLayout(LayoutKind.Sequential)]
        private struct BLENDFUNCTION
        {
            public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct TRACKMOUSEEVENT
        {
            public int cbSize, dwFlags;
            public IntPtr hwndTrack;
            public int dwHoverTime;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr hdcDst, ref Point dst,
            ref Size size, IntPtr hdcSrc, ref Point src, int key, ref BLENDFUNCTION blend, int flags);

        [DllImport("user32.dll")] private static extern IntPtr GetDC(IntPtr hwnd);
        [DllImport("user32.dll")] private static extern int ReleaseDC(IntPtr hwnd, IntPtr hdc);
        [DllImport("user32.dll")] private static extern bool ValidateRect(IntPtr hwnd, IntPtr rect);
        [DllImport("user32.dll")] private static extern bool TrackMouseEvent(ref TRACKMOUSEEVENT t);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtr")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtr")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hwnd, int index, IntPtr value);
        [DllImport("user32.dll", EntryPoint = "GetWindowLong")]
        private static extern IntPtr GetWindowLong32(IntPtr hwnd, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLong")]
        private static extern IntPtr SetWindowLong32(IntPtr hwnd, int index, IntPtr value);

        // The build is x64, but 32-bit is one flag away and the two entry points are not the same
        // symbol: GetWindowLongPtr does not exist in the 32-bit user32 at all.
        private static IntPtr GetWindowLong(IntPtr hwnd, int index)
        {
            return IntPtr.Size == 8 ? GetWindowLongPtr(hwnd, index) : GetWindowLong32(hwnd, index);
        }

        private static IntPtr SetWindowLong(IntPtr hwnd, int index, IntPtr value)
        {
            return IntPtr.Size == 8 ? SetWindowLongPtr(hwnd, index, value) : SetWindowLong32(hwnd, index, value);
        }

        [DllImport("gdi32.dll")] private static extern IntPtr CreateCompatibleDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern bool DeleteDC(IntPtr hdc);
        [DllImport("gdi32.dll")] private static extern IntPtr SelectObject(IntPtr hdc, IntPtr obj);
        [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr obj);
    }

    // The places an overlay window may not be put: what the program itself
    // reads off the screen and cannot read through a window.
    //
    // The four band shapes under PartyRows/NoticeStack came from src\PayPanel.cs, which was the
    // payment panel's own window until the owner asked for ONE overlay; the window is gone and the
    // geometry it knew lives here, with the rest of the bands, so there is one list and not two.
    internal static class Placement
    {
        // The chat box, measured off the owner's frames at Chat Box Height minimum and Font Small:
        // x 0..701, y 560..829. The overlay's FEED deliberately sits over it - he reads the feed
        // instead of the box - but the anchored player list must stay clear, or it would cover the
        // one place a line he has to read himself can appear.
        public const int ChatX1 = 702, ChatY0 = 560, ChatY1 = 830;

        public static Rectangle ChatBox(int screenW, int screenH)
        {
            if (screenW <= 0 || screenH <= 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(0,
                Promote.Scale(ChatY0, Promote.RefH, screenH),
                Promote.Scale(ChatX1, Promote.RefW, screenW),
                Promote.Scale(ChatY1, Promote.RefH, screenH));
        }

        // The band the party COUNT is grabbed from, every two seconds while a round is live
        // (MainForm.PollPanel). A window in it would be hidden by the shield twice a second, which
        // reads as a window that blinks.
        public static Rectangle CountBand()
        {
            return new Rectangle(0, 0, MainForm.ScreenBandW, MainForm.ScreenBandH);
        }

        // The band PartyRows grabs to read the panel's rows and names. Only at a handover, not on the
        // two-second clock - so a list anchored beside the portraits lives inside it and is hidden by
        // the shield for the length of that one reading.
        public static Rectangle PartyGrab()
        {
            // Spelled out: inside this class PartyRows is the method above, not the reader.
            return new Rectangle(global::PoeChatMacro.PartyRows.GrabX0,
                                 global::PoeChatMacro.PartyRows.GrabY0,
                                 global::PoeChatMacro.PartyRows.GrabW,
                                 global::PoeChatMacro.PartyRows.GrabH);
        }

        // The right-hand band the party-invite plate is hunted in (InviteNotice).
        public static Rectangle PlateBand(int screenW, int screenH)
        {
            if (screenW <= 0 || screenH <= 0) return Rectangle.Empty;
            return Rectangle.FromLTRB(
                Promote.Scale(InviteNotice.BandX0, Promote.RefW, screenW),
                Promote.Scale(InviteNotice.ScanY0, Promote.RefH, screenH),
                Promote.Scale(InviteNotice.BandX1 + 1, Promote.RefW, screenW),
                Promote.Scale(InviteNotice.ScanY1, Promote.RefH, screenH));
        }

        // Everything the program reads off the screen on its OWN clock, in one list: the party count
        // band, the leader-notice stack, the invite plate and the game's chat box.
        //
        // Two bands are deliberately NOT here, because both are read only when the owner asks for
        // something - a handover or a promote - and neither can be avoided by a list that is beside
        // the portraits: PartyGrab above (the names are read from the very column the list sits
        // beside) and the member menu, which opens at the cursor and is hunted around it
        // (Promote.BandLeft..BandRight). The shield is what keeps those two readings clean: it hides
        // the overlay for the length of the grab, at the cost of one blink nobody is looking at.
        public static List<Rectangle> ReadBands(int screenW, int screenH)
        {
            List<Rectangle> bands = new List<Rectangle>();
            bands.Add(CountBand());
            bands.Add(NoticeStack(screenW, screenH));
            bands.Add(PlateBand(screenW, screenH));
            bands.Add(ChatBox(screenW, screenH));
            return bands;
        }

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
