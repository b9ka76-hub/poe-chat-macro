// The overlay the owner actually sees: one window over the game's chat box, the chat feed scrolling
// in it, and the party strip pinned above the feed. Contract: handoff/OVERLAY-BRIEF.md,
// docs/REDESIGN.md sections 4 and 8, docs/redesign/KIT.md section 6 (the drawing primitives).
//
// Three things live here, in one file because they are one feature:
//   OverlayChatWindow  the painted window (an OverlayForm: never takes the game's focus),
//   OverlayHost        the one owner of that window - it subscribes to the ChatFeed, registers the
//                      window with the shield and tears everything down again,
//   MainForm's wiring  the switch, the settings mirror and the half-second refresh.
//
// Nothing here types, clicks or presses a key. The buttons on a question line are DRAWN DISABLED:
// their actions need the sender another wave is rewriting, and a line under them says so.
//
// There are no child controls on purpose. OverlayForm answers WM_NCHITTEST itself (the body drags,
// the edges resize), and a child window would take that hit test away from it - so the window paints
// its own header, feed and scrollbar, and the scrollbar measures the feed's own window (the client
// minus the pinned strip). One consequence is honest and documented: a window that never
// takes the focus is never sent WM_MOUSEWHEEL, so the wheel only reaches it when the system happens
// to deliver it; the scrollbar is dragged instead, and it is the scrollbar that is the contract.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace PoeChatMacro
{
    // What the host asks the form for, every refresh. A plain copy: the painter never reads live state.
    internal struct OverlayState
    {
        public StripFacts Facts;
        public StripChecks Checks;
        public FeedFilter Filter;
        public string MyName;
    }

    // One painted line of the window.
    internal enum OverlayLineKind { Strip, Message, Verdict, Question }

    internal struct OverlayLine
    {
        public OverlayLineKind Kind;
        public string Text;             // Message / Verdict / Question: already wrapped
        public List<StripItem> Items;   // Strip only
    }

    internal sealed class OverlayChatWindow : OverlayForm
    {
        // Where it opens, before he ever drags it. The game's chat box, with Chat Box Height at its
        // minimum and Font Small, is x 0..701, y 560..829 - measured off his frames. The overlay takes
        // the right-hand part of that box and leaves the first 160 columns alone, because those are
        // what the program reads off the screen:
        //   MainForm.ScreenBandW x ScreenBandH = 160 x 900 is the band the party count is grabbed
        //   from, every couple of seconds, and his measured panel's rows (Y0 204, pitch 70, x 0..120)
        //   reach y 589 - 29 px into the chat box.
        // Both can be true at once, so neither is given up: 160..701 is still the chat box, and the
        // shield no longer has to hide the window on every party read (a window that blinks twice a
        // second), nor does a wider calibration blind the count. Dragging it left is still his to do.
        public const int DefaultX = 160, DefaultY = 560, DefaultW = 542, DefaultH = 270;

        public const int Pad = 8;            // left and right of the text
        public const int BarW = 8;           // the scrollbar column, always reserved (D9)
        public const int BarInset = 2;
        public const int WheelPx = 3 * Kit.LineH;
        public const string ButtonsNote = "кнопки заработают в следующем обновлении";

        // The question line's buttons, in the Telegram card's order with the owner's own Reply first.
        public static readonly string[] Buttons = { "Reply", "Invite", "Reply and invite", "Skip" };

        private readonly List<RowView> rows = new List<RowView>();
        private readonly List<OverlayLine> lines = new List<OverlayLine>();        // the feed: scrolls
        private readonly List<OverlayLine> stripLines = new List<OverlayLine>();   // the strip: pinned
        private List<StripItem> strip = new List<StripItem>();

        private int scroll;                  // pixels hidden above the first line
        private bool follow = true;          // the newest line stays in view
        private bool barHot;                 // the cursor is on the scrollbar
        private bool dragging;
        private int dragFrom, dragScroll;

        public OverlayChatWindow()
        {
            DoubleBuffered = true;
            BackColor = Theme.P.Ground;
            MinimumSize = new Size(320, 120);
            Bounds = Default();
            Interactive = HitsBar;
        }

        public static Rectangle Default()
        {
            return new Rectangle(DefaultX, DefaultY, DefaultW, DefaultH);
        }

        // A saved rectangle, repaired: an old profile saves zeroes, and a window smaller than the
        // minimum or wider than every screen is not a window he can use.
        public static Rectangle Repair(Rectangle r)
        {
            if (r.Width < 320 || r.Height < 120) return Default();
            Rectangle all = Rectangle.Empty;
            foreach (Screen s in Screen.AllScreens) all = all.IsEmpty ? s.Bounds : Rectangle.Union(all, s.Bounds);
            if (!all.IsEmpty && !all.IntersectsWith(r)) return Default();
            return r;
        }

        public int LineCount { get { return lines.Count; } }
        public int ScrollOffset { get { return scroll; } }
        public bool BarHot { get { return barHot; } }

        public OverlayLine LineAt(int i) { return lines[i]; }

        // The pinned header. It is NOT part of the scrolling content: the party line is the one thing
        // he reads without looking for it, and as the feed's first line it scrolled away the moment
        // the feed overflowed.
        public int StripLineCount { get { return stripLines.Count; } }

        public OverlayLine StripLineAt(int i) { return stripLines[i]; }

        public int StripHeight { get { return stripLines.Count * Kit.LineH; } }

        // The feed's own window: what is left of the client under the pinned strip.
        public int ViewTop { get { return StripHeight; } }

        public int ViewHeight { get { return Math.Max(0, ClientSize.Height - StripHeight); } }

        // Oldest first, as the feed hands them over.
        public void SetRows(IList<RowView> next)
        {
            rows.Clear();
            if (next != null) foreach (RowView r in next) rows.Add(r);
            Relayout();
        }

        public void SetStrip(List<StripItem> items)
        {
            strip = items ?? new List<StripItem>();
            Relayout();
        }

        public int ContentHeight { get { return lines.Count * Kit.LineH + 2 * Pad; } }

        public int MaxScroll { get { return Math.Max(0, ContentHeight - ViewHeight); } }

        public void ScrollBy(int px)
        {
            SetScroll(scroll + px);
        }

        public void SetScroll(int px)
        {
            int max = MaxScroll;
            int want = px < 0 ? 0 : (px > max ? max : px);
            follow = want >= max;
            if (want == scroll) return;
            scroll = want;
            Invalidate();
        }

        // ------------------------------------------------------------------ layout

        // Two lists, because the window has two parts. The strip is the pinned header (its own line,
        // or lines when it wraps); the feed scrolls under it, one or more lines per row, with the
        // verdict under each judged dm as a grey line (question 1a) and the buttons on the question's
        // own line.
        private void Relayout()
        {
            lines.Clear();
            stripLines.Clear();
            int w = TextWidth();

            foreach (List<StripItem> one in OverlayModel.Wrap(strip, Measure, w, Kit.Gap12))
                stripLines.Add(new OverlayLine { Kind = OverlayLineKind.Strip, Items = one });

            foreach (RowView row in rows)
            {
                string head = Head(row);
                foreach (string piece in Wrap(head + row.Text, w, Theme.FontBody))
                    lines.Add(new OverlayLine { Kind = OverlayLineKind.Message, Text = piece });

                string verdict = Verdict(row);
                if (verdict.Length == 0) continue;
                bool question = IsQuestion(row);
                int room = question ? w - ButtonsW() - Kit.Gap8 : w;
                foreach (string piece in Wrap(verdict, Math.Max(40, room), Theme.FontBodyMedium))
                    lines.Add(new OverlayLine
                    {
                        Kind = question ? OverlayLineKind.Question : OverlayLineKind.Verdict,
                        Text = piece
                    });
                if (question)
                    lines.Add(new OverlayLine { Kind = OverlayLineKind.Verdict, Text = ButtonsNote });
            }

            if (follow) scroll = MaxScroll;
            else if (scroll > MaxScroll) scroll = MaxScroll;
            Invalidate();
        }

        public static string Head(RowView row)
        {
            string who = row.Name.Length > 0 ? row.Name + ": " : "";
            return row.Mark.Length > 0 ? row.Mark + " " + who : who;
        }

        // The verdict in the DECISIONS column's words: "BUY gw приглашён 3/5". Empty while nothing
        // has been decided - a line with no verdict gets no grey line under it.
        public static string Verdict(RowView row)
        {
            if (row.State == FeedVerdict.Decided)
            {
                FeedRow shown = FeedList.ShowAction(row.Action);
                string tail = shown.Action + (shown.Digits == null ? "" : " " + shown.Digits)
                            + (shown.Tail == null ? "" : shown.Tail);
                return (row.Label + " " + row.Source + " " + tail).Trim();
            }
            if (row.State == FeedVerdict.Dropped && row.Action.Length > 0) return row.Action;
            return "";
        }

        // A question is a dm the bot would not answer itself: the decision feed draws exactly those
        // in Hi, and it is the same test here, so the two windows never disagree about which line
        // is waiting for him.
        public static bool IsQuestion(RowView row)
        {
            return row.State == FeedVerdict.Decided
                && FeedList.ShowAction(row.Action).Tone == FeedTone.Hi;
        }

        public static int ButtonsW()
        {
            int w = 0;
            for (int i = 0; i < Buttons.Length; i++)
                w += Kit.TextW(Buttons[i], Theme.FontSmall) + 16 + (i > 0 ? Kit.Gap4 : 0);
            return w;
        }

        private int TextWidth()
        {
            return Math.Max(40, ClientSize.Width - 2 * Pad - BarW);
        }

        private static int Measure(string s)
        {
            return Kit.TextW(s, Theme.FontBodyMedium);
        }

        // Greedy word wrap; a word longer than the width stands on its own line uncut (the owner's
        // chat box is the only place left to read it, so nothing is thrown away).
        internal static List<string> Wrap(string text, int width, Font font)
        {
            var outLines = new List<string>();
            string s = (text ?? "").Replace("\r", " ").Replace("\n", " ");
            if (s.Length == 0) { outLines.Add(""); return outLines; }
            string[] words = s.Split(' ');
            string line = "";
            foreach (string word in words)
            {
                if (word.Length == 0) continue;
                string next = line.Length == 0 ? word : line + " " + word;
                if (line.Length > 0 && Kit.TextW(next, font) > width) { outLines.Add(line); line = word; }
                else line = next;
            }
            if (line.Length > 0) outLines.Add(line);
            if (outLines.Count == 0) outLines.Add("");
            return outLines;
        }

        // ------------------------------------------------------------------ the scrollbar

        // The bar belongs to the feed, so it starts under the pinned strip.
        public Rectangle BarRect()
        {
            return new Rectangle(ClientSize.Width - BarW, ViewTop, BarW, ViewHeight);
        }

        public Rectangle ThumbRect()
        {
            int h = ViewHeight;
            int content = Math.Max(h, ContentHeight);          // ContentHeight is never 0: 2 * Pad
            int thumb = Math.Max(24, (int)((long)h * h / content));
            if (thumb > h) thumb = h;
            int span = h - thumb;
            int max = MaxScroll;
            int top = max <= 0 ? 0 : (int)((long)span * scroll / max);
            return new Rectangle(ClientSize.Width - BarW + BarInset, ViewTop + top,
                                 BarW - 2 * BarInset, thumb);
        }

        private bool HitsBar(Point p)
        {
            return BarRect().Contains(p);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (dragging)
            {
                int span = Math.Max(1, ViewHeight - ThumbRect().Height);
                SetScroll(dragScroll + (int)((long)(e.Y - dragFrom) * MaxScroll / span));
                return;
            }
            SetBarHot(HitsBar(e.Location));
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || !HitsBar(e.Location)) return;
            if (ThumbRect().Contains(e.Location))
            {
                dragging = true;
                dragFrom = e.Y;
                dragScroll = scroll;
                return;
            }
            // A click above or below the thumb pages by a screen, as every list does.
            SetScroll(scroll + (e.Y < ThumbRect().Top ? -ViewHeight : ViewHeight));
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            dragging = false;
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            base.OnMouseLeave(e);
            if (!dragging) SetBarHot(false);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            ScrollBy(e.Delta > 0 ? -WheelPx : WheelPx);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            Relayout();
        }

        internal void SetBarHot(bool on)
        {
            if (on == barHot) return;
            barHot = on;
            Invalidate(BarRect());
        }

        protected override void WndProc(ref Message m)
        {
            // The body is a caption, so a cursor over it sends NC messages and OnMouseLeave never
            // comes: the bar would stay lit after the cursor walked off it.
            const int WM_NCMOUSEMOVE = 0xA0, WM_NCMOUSELEAVE = 0x2A2;
            if (m.Msg == WM_NCMOUSEMOVE || m.Msg == WM_NCMOUSELEAVE) SetBarHot(false);
            base.WndProc(ref m);
        }

        // ------------------------------------------------------------------ paint

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            e.Graphics.Clear(Theme.P.Ground);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int w = ClientSize.Width;
            Kit.FillRect(g, 0, 0, w, ClientSize.Height, Theme.P.Ground);
            // While a drag is over a banned place (the party rows, the notice stack) the frame says so.
            Kit.StrokeRound(g, new Rectangle(0, 0, w, ClientSize.Height), 0,
                            Banned ? Theme.P.Fault : Theme.P.Line);

            // The feed first, the pinned header over it. The header's own fill is what hides the
            // line being scrolled under it - a clipping region would NOT: Kit.DrawAt puts its text
            // down with GDI (TextRenderer), which ignores the GDI+ clip, and the first render of
            // this window came back with a feed line printed straight across the strip.
            int top = ViewTop;
            int y = top + Pad - scroll;
            for (int i = 0; i < lines.Count; i++, y += Kit.LineH)
            {
                if (y + Kit.LineH < top) continue;
                if (y > ClientSize.Height) break;
                PaintLine(g, lines[i], y);
            }
            PaintHeader(g);
            PaintBar(g);
        }

        // The pinned strip: always at the top, however long the feed grows, with a hairline under it
        // so the two parts read as two parts.
        private void PaintHeader(Graphics g)
        {
            if (stripLines.Count == 0) return;
            int w = ClientSize.Width;
            int h = StripHeight;
            Kit.FillRect(g, 0, 0, w, h, Theme.P.Well);
            for (int i = 0; i < stripLines.Count; i++)
            {
                int y = i * Kit.LineH;
                PaintStrip(g, stripLines[i], Kit.Baseline(y, Kit.LineH, Theme.FontBody));
            }
            Kit.FillRect(g, 0, h - 1, w, 1, Theme.P.Line);
        }

        private void PaintLine(Graphics g, OverlayLine line, int y)
        {
            int baseline = Kit.Baseline(y, Kit.LineH, Theme.FontBody);
            if (line.Kind == OverlayLineKind.Message)
            {
                Kit.DrawAt(g, line.Text, Theme.FontBody, Theme.P.Ink, Pad, baseline);
                return;
            }

            // The verdict, and on a question line the buttons that are not wired yet.
            Kit.DrawAt(g, line.Text, Theme.FontBodyMedium, Theme.P.Dim, Pad, baseline);
            if (line.Kind != OverlayLineKind.Question) return;

            int x = ClientSize.Width - Pad - BarW - ButtonsW();
            foreach (string caption in Buttons)
            {
                int bw = Kit.TextW(caption, Theme.FontSmall) + 16;
                Kit.StrokeRound(g, new Rectangle(x, y + 1, bw, Kit.LineH - 2), Kit.Radius, Theme.P.Line);
                Kit.DrawAt(g, caption, Theme.FontSmall, Theme.P.Faint, x + 8,
                           Kit.Baseline(y, Kit.LineH, Theme.FontSmall));
                x += bw + Kit.Gap4;
            }
        }

        // One line of the header. The background is the header's, not this line's.
        private void PaintStrip(Graphics g, OverlayLine line, int baseline)
        {
            int x = Pad;
            foreach (StripItem item in line.Items)
            {
                foreach (Run run in item.Runs)
                {
                    // DrawAt answers with the text's advance, not with the next x.
                    x += Kit.DrawAt(g, run.Text, FaceOf(run.Role), ColourOf(run.Role), x, baseline) + 4;
                }
                x += Kit.Gap12 - 4;
            }
        }

        // ONE optical size across the strip. The kit gives digits the mono face and words the body
        // face at the same 9 pt, but a point size is not an optical size: the mono face inks a figure
        // 10 px where the body face inks a capital 8, so the numbers stood a quarter taller than the
        // words beside them and the line read as noise ("цифры сильно больше букв", 2026-12-23).
        // Theme.FontStripDigits is the same mono face a size down - 9 px of ink, and the body face's
        // own 7 px figure advance, so nothing reflows. Emphasis here is colour and weight, never size.
        internal static Font FaceOf(RunRole role)
        {
            return role == RunRole.Ledger ? Theme.FontStripDigits : Theme.FontBodyMedium;
        }

        // The redesign's tokens, by name (OverlayModel chooses the name, never the colour).
        internal static Color ColourOf(RunRole role)
        {
            switch (role)
            {
                case RunRole.Ledger: return Theme.P.Ledger;
                case RunRole.Ink: return Theme.P.Ink;
                case RunRole.Live: return Theme.P.Live;
                case RunRole.Await: return Theme.P.Await;
                case RunRole.Fault: return Theme.P.Fault;
                case RunRole.Faint: return Theme.P.Faint;
                default: return Theme.P.Dim;
            }
        }

        // The column is always there (text must not jump), but the bar itself is drawn only while
        // the cursor is on it - the owner's own rule.
        private void PaintBar(Graphics g)
        {
            if (!barHot || MaxScroll <= 0) return;
            Rectangle thumb = ThumbRect();
            Kit.FillRound(g, thumb, Kit.Radius, Theme.P.LineHi);
        }
    }

    // The one owner of the one window. Nothing is created until Show().
    internal sealed class OverlayHost : IDisposable
    {
        private readonly ChatFeed feed;
        // The shield is asked for, never kept: MainForm stops and drops it when the overlay is
        // switched off, so a host holding the instance would register the next window with a dead
        // shield - hidden from neither the program's own screen grabs nor its own clicks.
        private readonly Func<OverlayShield> shieldNow;
        private readonly Func<OverlayState> read;
        private readonly Action<string> log;
        private readonly Action<FeedLine, bool> onChanged;

        // How a window is put on the screen. The suites swap it for one that only makes the handle,
        // so a test can prove the wiring without a window appearing on the owner's desktop while he
        // is playing. Nothing else ever changes it.
        internal static Action<Form> Shower = delegate(Form w) { w.Show(); };

        private OverlayChatWindow window;
        private Rectangle bounds = OverlayChatWindow.Default();

        public OverlayHost(ChatFeed feed, Func<OverlayShield> shield, Func<OverlayState> read, Action<string> log)
        {
            if (feed == null) throw new ArgumentNullException("feed");
            if (read == null) throw new ArgumentNullException("read");
            this.feed = feed;
            this.shieldNow = shield;
            this.read = read;
            this.log = log;
            onChanged = delegate { Reload(); };
        }

        // Whoever is shielding right now; null when nobody is. A throw out of the supplier would
        // take a close or a half-second refresh down with it, so it is caught and journaled.
        private OverlayShield Shield
        {
            get
            {
                Func<OverlayShield> ask = shieldNow;
                if (ask == null) return null;
                try { return ask(); }
                catch (Exception ex)
                {
                    Say("overlay shield: " + ex.GetType().Name + ": " + ex.Message);
                    return null;
                }
            }
        }

        // Where the window may NOT be put: the party rows and the notice stack, which the program
        // reads off the screen and cannot read through a window. Null allows everything.
        public Func<Rectangle, bool> Allowed;

        public bool Open { get { return window != null; } }

        public OverlayChatWindow Window { get { return window; } }

        // Where the window is, or was: a closed overlay still has a place to open at.
        public Rectangle Bounds
        {
            get { return window == null ? bounds : window.Bounds; }
        }

        public void Show(Rectangle at)
        {
            if (window != null) { Refresh(); return; }
            bounds = OverlayChatWindow.Repair(at);
            window = new OverlayChatWindow();
            window.Bounds = bounds;
            window.Allowed = Allowed;
            window.BannedChanged += delegate { if (window != null) window.Invalidate(); };
            window.FormClosed += delegate { Hide(); };
            feed.Changed += onChanged;
            Reload();
            Refresh();
            Shower(window);
            Register();
        }

        public void Hide()
        {
            if (window == null) return;
            OverlayChatWindow w = window;
            window = null;                      // before Close(): FormClosed comes back here
            bounds = w.Bounds;
            feed.Changed -= onChanged;
            OverlayShield live = Shield;
            if (live != null && w.IsHandleCreated) live.Unregister(w.Handle);
            try { w.Close(); w.Dispose(); }
            catch (Exception ex) { Say("overlay close: " + ex.GetType().Name + ": " + ex.Message); }
        }

        // The strip, every half second, off the same clock as the rail.
        public void Refresh()
        {
            if (window == null) return;
            OverlayState s = read();
            window.SetStrip(OverlayModel.Items(s.Facts, s.Checks ?? StripChecks.Default));
            OverlayShield live = Shield;
            if (live != null && window.IsHandleCreated) live.Update(window.Handle, window.Bounds);
        }

        // Every line the filter shows, oldest first. The whole tail is rebuilt rather than appended
        // to: a verdict changes a line that is already there, and 500 rows cost nothing.
        public void Reload()
        {
            if (window == null) return;
            OverlayState s = read();
            FeedFilter f = s.Filter ?? FeedFilter.AllOn();
            FeedLine[] snapshot = feed.Snapshot();
            var views = new List<RowView>(snapshot.Length);
            foreach (FeedLine line in snapshot)
                if (OverlayModel.Shows(f, line, s.MyName)) views.Add(RowView.Of(line));
            window.SetRows(views);
        }

        private void Register()
        {
            OverlayShield live = Shield;
            if (live == null || window == null || !window.IsHandleCreated) return;
            live.Register(window.Handle, window.Bounds);
            OverlayShield.TryExcludeFromCapture(window.Handle);
        }

        private void Say(string text)
        {
            Action<string> l = log;
            if (l != null) l(text);
        }

        public void Dispose()
        {
            Hide();
        }
    }

    internal sealed partial class MainForm : Form
    {
        // The owner's switch, and where he last put the window. Off on an old profile: a window that
        // appeared over his chat without being asked for would be the program taking his screen.
        private bool overlayOn;
        private Rectangle overlayBounds = OverlayChatWindow.Default();
        private OverlayHost overlay;
        private OverlayShield overlayShield;
        private ShadCheck chkOverlay;

        internal bool OverlayOn { get { return overlayOn; } }
        internal OverlayHost Overlay { get { return overlay; } }

        // Where the overlay is right now, for CaptureSettings: an open window has moved, a closed
        // one still remembers.
        internal Rectangle OverlayBounds
        {
            get { return overlay != null && overlay.Open ? overlay.Bounds : overlayBounds; }
        }

        // The switch itself. Creating the window is the only thing that reads the log for the
        // overlay (SetFeedWanted), and closing it gives that back.
        internal void SetOverlayOn(bool on)
        {
            overlayOn = on;
            if (chkOverlay != null && chkOverlay.Checked != on) chkOverlay.Checked = on;
            if (on) OpenOverlay(); else CloseOverlay();
        }

        private void OpenOverlay()
        {
            if (overlay != null && overlay.Open) return;
            if (overlayShield == null)
            {
                overlayShield = new OverlayShield(OverlayShield.Ops.Real(),
                                                  delegate(string s) { J(Journal.App, s); });
                // Somebody else holding the seam means the window would show up in the program's own
                // grabs: say so in the journal rather than find out from a wrong party count.
                if (!overlayShield.Start())
                    J(Journal.Error, "щит не встал: снимок или клик уже кем-то перехвачен");
            }
            if (overlay == null)
            {
                // The LIVE shield, read on every register: CloseOverlay drops the instance.
                overlay = new OverlayHost(feed, delegate() { return overlayShield; }, ReadOverlay,
                                          delegate(string s) { J(Journal.Error, s); });
                overlay.Allowed = OverlayPlaceAllowed;
            }
            SetFeedWanted(true);
            overlay.Show(overlayBounds);
        }

        private void CloseOverlay()
        {
            if (overlay == null) return;
            overlayBounds = overlay.Bounds;
            overlay.Hide();
            if (overlayShield != null) { overlayShield.Stop(); overlayShield = null; }
            SetFeedWanted(false);
        }

        // The two places a window of ours would blind the program: the party rows it counts and the
        // leader-notice stack it reads. Called from the window's own drag, so the panel shape is
        // read through PanelNow() under its lock, like every other reader of it.
        private bool OverlayPlaceAllowed(Rectangle r)
        {
            var banned = new List<Rectangle>();
            int slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            banned.Add(Placement.PartyRows(PanelNow(), slots));
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            banned.Add(Placement.NoticeStack(screen.Width, screen.Height));
            return Placement.Allowed(r, banned);
        }

        // What the strip reports, read exactly as the rail reads it (Shell.cs ReadRail): the engine
        // under its own lock, the questions under theirs, the whispers off a feed snapshot.
        private OverlayState ReadOverlay()
        {
            OverlayState s = new OverlayState();
            s.Checks = StripChecks.Default;
            s.Filter = FeedFilter.AllOn();
            s.MyName = characterName ?? "";

            StripFacts f = new StripFacts();
            double elapsed = -1.0;
            lock (engineLock)
            {
                if (engine != null)
                {
                    DateTime now = DateTime.UtcNow;
                    elapsed = engine.Elapsed(now);
                    f.Filled = engine.FillSeconds >= 0;
                    if (f.Filled) f.FilledIn = TimeSpan.FromSeconds(engine.FillSeconds);
                    f.RoundRunning = engine.ClockRunning;
                    f.Slots = engine.Config.Slots;
                    f.OnScreen = engine.ScreenFresh(now) ? engine.Seen : 0;
                    f.PartyFull = engine.PartyFull;
                }
            }
            if (elapsed >= 0) f.RoundElapsed = TimeSpan.FromSeconds(elapsed);
            f.Questions = questions.Expired(DateTime.MaxValue).Length;
            f.Spam = running ? SpamState.Sending
                   : (f.PartyFull ? SpamState.PartyFull
                   : (chkManual != null && chkManual.Checked ? SpamState.ByButton : SpamState.Idle));
            bool anyWhisper;
            TimeSpan lastWhisper;
            f.Whispers5m = OverlayModel.WhispersIn(feed.Snapshot(), DateTime.Now,
                                                   TimeSpan.FromMinutes(5), out anyWhisper, out lastWhisper);
            f.HasLastWhisper = anyWhisper;
            f.LastWhisperAgo = lastWhisper;
            // GatewayGate.Open means "shut out": the word list is deciding alone, which is exactly
            // what the strip calls "шлюз не отвечает".
            f.Gateway = !apiOn ? GatewayState.Off
                      : (gatewayGate.Open ? GatewayState.Down : GatewayState.Answering);
            s.Facts = f;
            return s;
        }
    }
}
