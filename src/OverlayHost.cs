// The overlay the owner actually sees: ONE window over the game, with three parts in it - the player
// list anchored beside the game's own party panel, the party strip, and the chat feed over the game's
// chat box. Contract: handoff/OVERLAY-BRIEF.md, scratchpad ONE-OVERLAY.md («нужно как то
// комбинировать оверлей из оплаты с верхнем оверлеем»), docs/REDESIGN.md sections 4 and 8,
// docs/redesign/KIT.md section 6 (the drawing primitives).
//
// One window, not two: two would be two places to put, two things to keep out of the program's own
// grabs, two that could take the focus, and two places to look during a sale. The list and the feed
// are far apart on the screen, so the window is the union of the two and its REGION is the two parts
// themselves - the gap between them is not part of the window, the game shows through it, and a click
// there reaches the game. The list's lines come from src\PayList.cs; this file only paints them.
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
        public PayView Pay;        // the player list beside the party panel; null = no list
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
        private readonly List<PayBlockLine> noteLines = new List<PayBlockLine>();  // the list's notice
        private List<StripItem> strip = new List<StripItem>();

        private int scroll;                  // pixels hidden above the first line
        private bool follow = true;          // the newest line stays in view
        private bool barHot;                 // the cursor is on the scrollbar
        private bool dragging;
        private int dragFrom, dragScroll;

        // ---- the one window, two parts -------------------------------------------------------
        //
        // The player list is anchored BESIDE the game's party panel (y 204..554 on his screen) and
        // the feed sits over the game's chat box (y 560..830). One rectangle cannot be both without
        // covering 350 px of the game between them, so the window is the UNION of the two parts and
        // its REGION is the two parts themselves: the gap is not part of the window at all, the game
        // shows through it, and a click there reaches the game. With no list the region is dropped
        // and the window is exactly the rectangle it always was.
        private Rectangle feedScreen = Default();   // the feed's own rectangle, screen pixels
        private Rectangle blockScreen;              // the list's, screen pixels; Empty = no list
        private Rectangle feedBox;                  // the same two in client pixels, which is what
        private Rectangle blockBox;                 // every paint and hit test below works in
        private PayBlock pay = PayBlock.Nothing;

        private bool blockDrag;
        private Point blockFrom;
        private Rectangle gestureFrom, gestureFeed; // where a move or a resize started

        // The list was dragged, or let go. The host keeps the offset and saves it: the block is
        // anchored to the game's panel, so a drag moves the OFFSET and never the spacing.
        public Action<int, int> BlockDragged;
        public Action BlockDropped;

        public OverlayChatWindow()
        {
            DoubleBuffered = true;
            BackColor = Theme.P.Ground;
            MinimumSize = new Size(320, 120);
            Bounds = Default();
            Interactive = HitsControl;
            Boxes();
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

        public int StripHeight { get { return (noteLines.Count + stripLines.Count) * Kit.LineH; } }

        // The feed's own window: what is left of the feed's part of the client under the pinned
        // strip. With no player list the feed IS the whole client, which is what it always was.
        public int ViewTop { get { return feedBox.Top + StripHeight; } }

        public int ViewHeight { get { return Math.Max(0, feedBox.Height - StripHeight); } }

        // ---- the two parts ---------------------------------------------------------------------

        /// <summary>The feed's rectangle in screen pixels - what the owner drags, resizes and saves.
        /// With no list it is the window; with one it is the window's lower part.</summary>
        public Rectangle FeedScreen { get { return feedScreen; } }

        /// <summary>The player list's rectangle in screen pixels; Empty when there is none.</summary>
        public Rectangle BlockScreen { get { return blockScreen; } }

        /// <summary>The feed's rectangle in client pixels.</summary>
        public Rectangle FeedBox { get { return feedBox; } }

        /// <summary>The list's rectangle in client pixels; Empty when there is none.</summary>
        public Rectangle BlockBox { get { return blockBox; } }

        /// <summary>What the list is saying right now.</summary>
        public PayBlock Pay { get { return pay; } }

        /// <summary>The list, built by the host. Anchored lines put the window beside the party
        /// panel; the not-calibrated notice does not - it is drawn in the window the feed already
        /// has, because nothing can be lined up and rows in the wrong places are worse than none.
        /// </summary>
        public void SetPay(PayBlock block)
        {
            pay = block ?? PayBlock.Nothing;
            Rectangle want = pay.Anchored ? pay.Rect : Rectangle.Empty;
            if (want != blockScreen)
            {
                blockScreen = want;
                Place();
            }
            Relayout();
        }

        /// <summary>Where the feed goes. Repaired like any saved rectangle, then the window is put
        /// back over the union of the two parts.</summary>
        public void SetFeed(Rectangle at)
        {
            feedScreen = Repair(at);
            Place();
        }

        // The window is the union; the two parts keep their own places inside it. Boxes() runs
        // whatever Bounds did: a change of LOCATION alone raises OnMove and not OnResize, so relying
        // on the resize would leave the two parts measured against the window's old corner.
        private void Place()
        {
            Rectangle want = blockScreen.IsEmpty ? feedScreen : Rectangle.Union(feedScreen, blockScreen);
            if (Bounds != want) Bounds = want;
            Boxes();
        }

        // Where each part is in client pixels, and the region that makes the gap between them not
        // part of the window. With no list: no region at all, and the feed is the whole client.
        private void Boxes()
        {
            Rectangle b = Bounds;
            if (blockScreen.IsEmpty)
            {
                feedScreen = b;
                feedBox = new Rectangle(0, 0, ClientSize.Width, ClientSize.Height);
                blockBox = Rectangle.Empty;
                // Control.Region disposes whatever it held, so the old shape is not leaked.
                if (Region != null) Region = null;
                return;
            }
            feedBox = new Rectangle(feedScreen.X - b.X, feedScreen.Y - b.Y,
                                    feedScreen.Width, feedScreen.Height);
            blockBox = new Rectangle(blockScreen.X - b.X, blockScreen.Y - b.Y,
                                     blockScreen.Width, blockScreen.Height);
            Region made = new Region(feedBox);
            made.Union(blockBox);
            Region = made;
        }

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
            noteLines.Clear();
            int w = TextWidth();

            // A list that cannot be anchored says so HERE, over the feed, pinned above the strip:
            // there is nowhere else it could be, because without the calibration there is no anchor.
            if (pay.Shown && !pay.Anchored)
                for (int i = 0; i < pay.Lines.Count; i++) noteLines.Add(pay.Lines[i]);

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
            return Math.Max(40, feedBox.Width - 2 * Pad - BarW);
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
            return new Rectangle(feedBox.Right - BarW, ViewTop, BarW, ViewHeight);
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
            return new Rectangle(feedBox.Right - BarW + BarInset, ViewTop + top,
                                 BarW - 2 * BarInset, thumb);
        }

        private bool HitsBar(Point p)
        {
            return BarRect().Contains(p);
        }

        // What the window handles itself rather than letting the window manager drag or resize:
        // the scrollbar, and the player list - which is dragged by its own offset, not by moving
        // the whole window, because it is anchored to the game's party panel.
        private bool HitsControl(Point p)
        {
            return HitsBar(p) || (!blockBox.IsEmpty && blockBox.Contains(p));
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (blockDrag)
            {
                // In SCREEN pixels: the window itself moves under the drag (the block's anchor does
                // not), so a client delta would feed its own movement back in.
                Point now = PointToScreen(e.Location);
                int dx = now.X - blockFrom.X, dy = now.Y - blockFrom.Y;
                blockFrom = now;
                Action<int, int> moved = BlockDragged;
                if (moved != null && (dx != 0 || dy != 0)) moved(dx, dy);
                return;
            }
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
            if (e.Button != MouseButtons.Left) return;
            if (!blockBox.IsEmpty && blockBox.Contains(e.Location) && !HitsBar(e.Location))
            {
                blockDrag = true;
                blockFrom = PointToScreen(e.Location);
                return;
            }
            if (!HitsBar(e.Location)) return;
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
            if (!blockDrag) return;
            blockDrag = false;
            Action dropped = BlockDropped;
            if (dropped != null) dropped();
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
            // Mid-gesture the window is whatever the owner is dragging it to, and the feed has to
            // follow it live: without this the feed's painted part would stay its old size until he
            // let go, which looks like a window that resizes everything except what he is resizing.
            if (!gestureFrom.IsEmpty && !blockScreen.IsEmpty) feedScreen = Dragged();
            Boxes();
            Relayout();
        }

        // The feed, moved and resized by whatever the window has done at each of its four edges
        // since the gesture started.
        private Rectangle Dragged()
        {
            Rectangle now = Bounds;
            return Rectangle.FromLTRB(
                gestureFeed.Left + (now.Left - gestureFrom.Left),
                gestureFeed.Top + (now.Top - gestureFrom.Top),
                gestureFeed.Right + (now.Right - gestureFrom.Right),
                gestureFeed.Bottom + (now.Bottom - gestureFrom.Bottom));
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
            // A window-manager move or resize is a move or resize of the FEED: the list is anchored
            // to the game's party panel and goes back beside it when the gesture ends. Read before
            // the base handles it, applied after, so the drag loop is never fought mid-gesture.
            if (m.Msg == OverlayForm.WM_ENTERSIZEMOVE) { gestureFrom = Bounds; gestureFeed = feedScreen; }
            base.WndProc(ref m);
            if (m.Msg == OverlayForm.WM_EXITSIZEMOVE) AfterGesture();
        }

        // The gesture is over: the feed keeps what the drag gave it, and the union is taken again so
        // the list lands back on its anchor beside the party panel.
        private void AfterGesture()
        {
            if (gestureFrom.IsEmpty) return;
            Rectangle want = Dragged();
            gestureFrom = Rectangle.Empty;
            SetFeed(want);
        }

        // ------------------------------------------------------------------ paint

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            // Only the part the window really has. The gap between the two parts is not painted at
            // all, so it is a hole even where the window region is not applied - a PrintWindow of
            // this window, for one. With no list the feed IS the whole client, as it always was.
            Kit.FillRect(e.Graphics, feedBox.X, feedBox.Y, feedBox.Width, feedBox.Height,
                         Theme.P.Ground);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color edge = Banned ? Theme.P.Fault : Theme.P.Line;
            Kit.FillRect(g, feedBox.X, feedBox.Y, feedBox.Width, feedBox.Height, Theme.P.Ground);
            // While a drag is over a banned place (the party rows, the notice stack) the frame says so.
            Kit.StrokeRound(g, feedBox, 0, edge);

            // The feed first, the pinned header over it. The header's own fill is what hides the
            // line being scrolled under it - a clipping region would NOT: Kit.DrawAt puts its text
            // down with GDI (TextRenderer), which ignores the GDI+ clip, and the first render of
            // this window came back with a feed line printed straight across the strip.
            int top = ViewTop;
            int y = top + Pad - scroll;
            for (int i = 0; i < lines.Count; i++, y += Kit.LineH)
            {
                if (y + Kit.LineH < top) continue;
                if (y > feedBox.Bottom) break;
                PaintLine(g, lines[i], y);
            }
            PaintHeader(g);
            PaintBar(g);
            PaintBlock(g, edge);
        }

        // The player list, beside the game's own party panel. Its own well and frame, so it reads as
        // one block however far it sits from the feed, and one line per member at the GAME'S pitch.
        private void PaintBlock(Graphics g, Color edge)
        {
            if (blockBox.IsEmpty || !pay.Anchored) return;
            Kit.FillRect(g, blockBox.X, blockBox.Y, blockBox.Width, blockBox.Height, Theme.P.Well);
            Kit.StrokeRound(g, blockBox, 0, edge);
            Point at = Bounds.Location;
            for (int i = 0; i < pay.Lines.Count; i++)
            {
                PayBlockLine l = pay.Lines[i];
                int ly = l.Rect.Top - at.Y;
                bool head = l.Slot < 0 && i == 0;
                Font f = head ? Theme.FontBodyMedium : Theme.FontStripDigits;
                Kit.DrawAt(g, l.Text, f, head ? Theme.P.Hi : ColourOf(l.Role),
                           l.Rect.Left - at.X + PayList.Pad, Kit.Baseline(ly, PayList.RowH, f));
            }
        }

        // The pinned strip: always at the top, however long the feed grows, with a hairline under it
        // so the two parts read as two parts. The player list's notice, when it cannot be anchored,
        // is pinned above the strip - it is the one thing he must read before he trusts the rest.
        private void PaintHeader(Graphics g)
        {
            if (stripLines.Count == 0 && noteLines.Count == 0) return;
            int x = feedBox.X, w = feedBox.Width;
            int h = StripHeight;
            Kit.FillRect(g, x, feedBox.Y, w, h, Theme.P.Well);
            int row = 0;
            for (int i = 0; i < noteLines.Count; i++, row++)
            {
                int y = feedBox.Y + row * Kit.LineH;
                Kit.DrawAt(g, noteLines[i].Text, Theme.FontBodyMedium, ColourOf(noteLines[i].Role),
                           x + Pad, Kit.Baseline(y, Kit.LineH, Theme.FontBodyMedium));
            }
            for (int i = 0; i < stripLines.Count; i++, row++)
            {
                int y = feedBox.Y + row * Kit.LineH;
                PaintStrip(g, stripLines[i], Kit.Baseline(y, Kit.LineH, Theme.FontBody));
            }
            Kit.FillRect(g, x, feedBox.Y + h - 1, w, 1, Theme.P.Line);
        }

        private void PaintLine(Graphics g, OverlayLine line, int y)
        {
            int baseline = Kit.Baseline(y, Kit.LineH, Theme.FontBody);
            if (line.Kind == OverlayLineKind.Message)
            {
                Kit.DrawAt(g, line.Text, Theme.FontBody, Theme.P.Ink, feedBox.X + Pad, baseline);
                return;
            }

            // The verdict, and on a question line the buttons that are not wired yet.
            Kit.DrawAt(g, line.Text, Theme.FontBodyMedium, Theme.P.Dim, feedBox.X + Pad, baseline);
            if (line.Kind != OverlayLineKind.Question) return;

            int x = feedBox.Right - Pad - BarW - ButtonsW();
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
            int x = feedBox.X + Pad;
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

        // Where the FEED is, or was: a closed overlay still has a place to open at. The window may be
        // bigger than that - with a player list it is the union of the two parts - but what the owner
        // placed, and what the profile keeps, is the feed.
        public Rectangle Bounds
        {
            get { return window == null ? bounds : window.FeedScreen; }
        }

        // How far the owner has dragged the player list from its anchor beside the party panel, and
        // who to tell when it moves so the profile keeps it.
        public Point PayOffset;
        public Action<Point> PayOffsetChanged;

        // The screen the game is on. A seam, so the block's geometry can be driven at a known size
        // from a suite instead of at whatever the machine running it happens to have.
        internal static Func<Rectangle> ScreenNow =
            delegate { return Screen.PrimaryScreen.Bounds; };

        public void Show(Rectangle at)
        {
            if (window != null) { Refresh(); return; }
            bounds = OverlayChatWindow.Repair(at);
            window = new OverlayChatWindow();
            window.SetFeed(bounds);
            window.Allowed = Allowed;
            window.BannedChanged += delegate { if (window != null) window.Invalidate(); };
            window.FormClosed += delegate { Hide(); };
            // A drag of the list moves its OFFSET from the anchor, never the window: the rows have
            // to stay beside their members, which is the whole point of anchoring them.
            window.BlockDragged = delegate(int dx, int dy) { DragBlock(dx, dy); };
            window.BlockDropped = delegate
            {
                Action<Point> saved = PayOffsetChanged;
                if (saved != null) saved(PayOffset);
            };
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
            bounds = w.FeedScreen;
            feed.Changed -= onChanged;
            OverlayShield live = Shield;
            if (live != null && w.IsHandleCreated) live.Unregister(w.Handle);
            try { w.Close(); w.Dispose(); }
            catch (Exception ex) { Say("overlay close: " + ex.GetType().Name + ": " + ex.Message); }
        }

        // The strip and the player list, every half second, off the same clock as the rail. The
        // list's clock needs nothing else: the seconds are counted from the step's own start time
        // against this clock, so the number moves without the collector touching anything - and a
        // number that has stopped moving is itself the sign that the collector is stuck.
        public void Refresh()
        {
            if (window == null) return;
            OverlayState s = read();
            lastPay = s.Pay;
            window.SetStrip(OverlayModel.Items(s.Facts, s.Checks ?? StripChecks.Default));
            window.SetPay(BuildPay(s.Pay, DateTime.UtcNow));
            OverlayShield live = Shield;
            if (live != null && window.IsHandleCreated) live.Update(window.Handle, window.Bounds);
        }

        // The list as it was last read. A drag moves it with THIS, and reads nothing: ReadOverlay
        // takes engineLock on the UI thread, and a drag is one mouse-move event after another while
        // the round is typing - the whole world re-read per pixel.
        private PayView lastPay;

        /// <summary>The list dragged by (dx, dy): the OFFSET moves, never the window and never the
        /// spacing. A step that would put the block over something the program READS off the screen
        /// is refused - the party rows, the notice stack - which is the test a window move goes
        /// through and a drag of the list never did: it comes through OnMouseMove, not WM_MOVING, so
        /// nothing ever asked. Dragged 9 px left of the old anchor the block sat in the party-count
        /// band and 68 px left it covered the portraits, with the program still reading both.</summary>
        internal void DragBlock(int dx, int dy)
        {
            if (window == null) return;
            Point want = new Point(PayOffset.X + dx, PayOffset.Y + dy);
            PayBlock block = BuildPay(lastPay, DateTime.UtcNow, want);
            if (block.Anchored && !PlaceAllowed(block.Rect)) return;
            PayOffset = want;
            window.SetPay(block);
            OverlayShield live = Shield;
            if (live != null && window.IsHandleCreated) live.Update(window.Handle, window.Bounds);
        }

        // A ban test that throws bans nothing: the owner must still be able to move his list.
        private bool PlaceAllowed(Rectangle r)
        {
            Func<Rectangle, bool> ask = Allowed;
            if (ask == null) return true;
            try { return ask(r); }
            catch (Exception ex)
            {
                Say("overlay ban: " + ex.GetType().Name + ": " + ex.Message);
                return true;
            }
        }

        // The list, measured with the font it is painted in and kept clear of the game's chat box.
        internal PayBlock BuildPay(PayView view, DateTime now)
        {
            return BuildPay(view, now, PayOffset);
        }

        internal PayBlock BuildPay(PayView view, DateTime now, Point offset)
        {
            Rectangle screen = ScreenNow();
            int floor = Placement.ChatBox(screen.Width, screen.Height).Top;
            try
            {
                return PayList.Build(view, now, MeasurePay, offset.X, offset.Y,
                                     screen.Width, screen.Height, floor);
            }
            catch (Exception ex)
            {
                // A list that throws must not take the feed down with it: the feed is what he reads
                // while a sale is going on.
                Say("overlay list: " + ex.GetType().Name + ": " + ex.Message);
                return PayBlock.Nothing;
            }
        }

        private static int MeasurePay(string s)
        {
            return Kit.TextW(s, Theme.FontStripDigits);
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
        // How far he has dragged the player list from its anchor beside the game's party panel.
        private Point payOffset;

        internal bool OverlayOn { get { return overlayOn; } }
        internal OverlayHost Overlay { get { return overlay; } }

        internal Point PayOffset
        {
            get { return overlay != null && overlay.Open ? overlay.PayOffset : payOffset; }
        }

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
                overlay.PayOffsetChanged = delegate(Point at) { payOffset = at; SaveQuietly(); };
            }
            overlay.PayOffset = payOffset;
            SetFeedWanted(true);
            overlay.Show(overlayBounds);
        }

        private void CloseOverlay()
        {
            if (overlay == null) return;
            overlayBounds = overlay.Bounds;
            payOffset = overlay.PayOffset;
            overlay.Hide();
            if (overlayShield != null) { overlayShield.Stop(); overlayShield = null; }
            SetFeedWanted(false);
        }

        // The two places a window of ours would blind the program: the party rows it counts and the
        // leader-notice stack it reads. Called from the window's own drag AND from a drag of the
        // player list inside it, so the panel shape is read through PanelNow() under its lock, like
        // every other reader of it.
        private bool OverlayPlaceAllowed(Rectangle r)
        {
            var banned = new List<Rectangle>();
            int slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            banned.Add(Placement.PartyRows(PanelNow(), slots));
            Rectangle screen = Screen.PrimaryScreen.Bounds;
            banned.Add(Placement.NoticeStack(screen.Width, screen.Height));
            return Placement.Allowed(r, banned);
        }

        // ---- the ledger the player list shows ---------------------------------------------------
        //
        // Until the collecting loop exists (it needs the trade window read, which waits for a live
        // run) the ledger is fed by the engine's own round: who was invited, who walked in, who left.
        // The price is therefore the ASKING price for everybody - a price a buyer haggled down is the
        // collector's business and is not known here. The round's own numbers are real today; what
        // has been PAID is not, and nothing pretends otherwise: every row sits at 0 paid until the
        // collection is built.
        public const int PayRounds = 3;            // "круг 1 из 3", the design's own round cap

        private readonly object payLock = new object();
        private Ledger payLedger;
        private RowsReading payOrder;              // the panel's own order, as last read

        internal Ledger PayLedgerNow() { lock (payLock) { return payLedger; } }

        // A round of his own gets a ledger of its own: last round's debts never ride along.
        private void PayNewRound(DateTime at)
        {
            lock (payLock) { payLedger = Ledger.Begin(null, at); payOrder = null; }
        }

        // The asking price as a whole number of divines, which is the only thing a row takes.
        internal int PayPrice()
        {
            double ask = askPriceDiv > 0 ? askPriceDiv : Classifier.OwnerPriceDiv;
            int whole = (int)Math.Ceiling(ask - 0.0001);
            return whole < 1 ? 1 : whole;
        }

        private void PayInvited(string name, DateTime at)
        {
            lock (payLock)
            {
                // An invite before a Start (the plate flow, or his own) still belongs somewhere.
                if (payLedger == null) payLedger = Ledger.Begin(null, at);
                payLedger = payLedger.WithInvite(name, PayPrice(), JoinWay.Engine, at);
            }
        }

        private void PaySeen(string name, bool joined, DateTime at)
        {
            lock (payLock)
            {
                if (payLedger == null) return;
                payLedger = joined ? payLedger.WithJoined(name, at) : payLedger.WithLeft(name, at);
                // The game has just said who came or went, so the last reading of the panel is out of
                // date - and the COUNT alone would not notice: one man leaves and another walks in
                // between two polls, the count is the same, and the leaver's row stays anchored
                // beside the newcomer's portrait. Dropped, the list says "порядок пати не прочитан"
                // until PollPanel has read it again, which is the one thing it may say when it does
                // not know, and PayOrderStale is what asks for that reading.
                payOrder = null;
            }
        }

        /// <summary>The panel's order is not known: never read, or dropped by a join or a leave.</summary>
        private bool PayOrderStale()
        {
            lock (payLock) { return payOrder == null; }
        }

        // The order the rows are anchored in is the GAME'S, not the order they were invited in: a
        // leave and a re-join shuffle the panel and not the log. Read off the panel when the count
        // changes and when a join or a leave has dropped the last reading - that grab covers the name
        // boxes the list sits beside, so the shield hides the window for its length. Once per join or
        // leave is a blink he will not see; every two seconds would be a window that flickers.
        private void PayReadOrder(DateTime now)
        {
            ScreenEyes live = screenEyes;
            if (live == null || live.Blind.Length > 0) return;
            // Nobody has been invited yet, so there is no list to put in order and no reason to make
            // the overlay blink for a reading nothing would use.
            Ledger led = PayLedgerNow();
            if (led == null || led.Count == 0) return;
            RowsReading got = PartyRows.Read(live, ScreenGrab.ScreenWidth, ScreenGrab.ScreenHeight,
                                             true, now);
            lock (payLock) { payOrder = got; }
        }

        // What the list says, built under the same locks every other reader of this state uses.
        private PayView ReadPay(StripFacts f)
        {
            Ledger led;
            RowsReading order;
            lock (payLock) { led = payLedger; order = payOrder; }

            PayView v = new PayView();
            v.On = true;
            // The collecting loop is not built, so the phase is always the one that IS: recruiting.
            v.Phase = PayPhase.Recruiting;
            v.Slots = inviteSlots > 0 ? inviteSlots : Settings.DefaultSlots;
            v.Target = v.Slots;
            v.InParty = f.OnScreen > 0 ? f.OnScreen : 0;
            v.Round = led == null ? 1 : led.Round;
            v.Rounds = PayRounds;
            v.Panel = PanelNow();
            v.Rows = PayRowViews(led);
            if (order != null && (order.Seen == RowsSeen.Rows || order.Seen == RowsSeen.None))
            {
                // The name AND the slot it was read at. PartyRows returns the member rows only, so a
                // slot it could not call a member is missing from this list while the rows under it
                // keep their own slot numbers: seating by position would put every one of them beside
                // the portrait above its own.
                string[] names = new string[order.Rows.Length];
                int[] slots = new int[order.Rows.Length];
                for (int i = 0; i < names.Length; i++)
                {
                    names[i] = order.Rows[i].Name;
                    slots[i] = order.Rows[i].Slot;
                }
                v.Order = names;
                v.OrderSlots = slots;
                v.OrderWhy = "";
            }
            else
            {
                v.Order = null;
                v.OrderWhy = order == null ? "панель ещё не читалась" : order.Why;
            }
            return v;
        }

        private static PayRowView[] PayRowViews(Ledger led)
        {
            if (led == null) return new PayRowView[0];
            LedgerRow[] rows = led.Rows();
            PayRowView[] views = new PayRowView[rows.Length];
            for (int i = 0; i < rows.Length; i++)
                views[i] = new PayRowView(rows[i].Name, rows[i].Price, rows[i].Paid, rows[i].State);
            return views;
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
            s.Pay = ReadPay(f);
            return s;
        }
    }
}
