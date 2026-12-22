// The decision feed: an owner-drawn list, one 18 px row per decision, four columns
// (time / who / what they said / what was done). Contract: docs/REDESIGN.md section 10.
// Reference pixels: tools/mock/Mock.cs FeedRow().
//
// Rows come from DecisionLog.Entries (FromDecisions). The engine's English action words are shown in
// Russian by a display-only mapper (ShowAction / ShowGameAction); the engine, the formatted line, the
// decisions file and every test that compares them are untouched. Each row keeps that line as Raw, and
// copying hands exactly those lines back. Copying is the only clipboard use, and only on his own
// Ctrl+C or double-click.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal enum FeedTone
    {
        Normal,   // the action in Ink
        Hi,       // wants a second look ("нужен ответ"): SemiBold, Theme.P.Hi
        Faint     // nothing happened ("пропущен"): Faint
    }

    /// <summary>One row as it is shown. Raw is the original formatted line, used for copying.</summary>
    internal struct FeedRow
    {
        public string Time;      // "21:04:12"
        public string Who;       // the player, or "игра" for a game event
        public bool Game;        // true: Who is drawn Dim
        public string Said;      // the whisper, already in guillemets: «беру»
        public string Action;    // what was done, in Russian: "приглашён"
        public string Digits;    // digits after the action, "3/5"; null for none
        public FeedTone Tone;
        public string Raw;
        public string Tail;      // after the digits, in the action's face: ", стоп: пати полная"; null for none
    }

    internal sealed class FeedList : Control
    {
        // ---- geometry, relative to the list (Mock.cs FeedRow: the pane is 528 x 9 rows + 12)
        public const int LineH = Kit.LineH;    // 18: one row
        public const int PadTop = 6;           // above the first row, and below the last
        public const int BaselineY = 13;       // a row's text baseline, from the row's top
        public const int TimeX = 10;
        public const int WhoX = 76, WhoW = 104;
        public const int SaidX = 188, SaidW = 170;
        public const int ActionX = 370;
        public const int PadRight = 10;
        public const int WheelRows = 3;        // one notch of the wheel
        private const int BarW = 3, BarInset = 4;

        public const string GameWho = "игра";

        private readonly List<FeedRow> rows = new List<FeedRow>();

        /// <summary>Shown in Faint when there are no rows.</summary>
        public string EmptyText = "";

        /// <summary>Keep the newest row in view (the Auto-scroll check box drives this).</summary>
        public bool Follow = true;

        /// <summary>Raised when the list itself turns Follow off: he scrolled up to read.
        /// Not raised by SetFollow, so a check box can mirror it without a loop.</summary>
        public event EventHandler FollowChanged;

        /// <summary>Raised when Ctrl+C or a double-click could not reach the clipboard
        /// (another program held it through the retries).</summary>
        public event EventHandler CopyFailed;

        private int top;                         // the first visible row while Follow is off
        private int anchor = -1;                 // where a shift-click extends from
        private int selFrom = -1, selTo = -1;    // the selected rows, inclusive; -1 = none
        private int wheelRest;                   // a wheel delta short of a notch, kept for the next one
        private int paintedFirst = -1;           // the first row the last paint showed

        public FeedList()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        }

        public int Count { get { return rows.Count; } }

        /// <summary>Rows that fit the pane whole.</summary>
        public int VisibleRows { get { return Math.Max(1, (Height - 2 * PadTop) / LineH); } }

        /// <summary>The first row on screen: the newest page while Follow is on.</summary>
        public int FirstVisible
        {
            get
            {
                int max = Math.Max(0, rows.Count - VisibleRows);
                if (Follow) return max;
                return top < 0 ? 0 : (top > max ? max : top);
            }
        }

        /// <summary>The selected rows, inclusive; both -1 when nothing is selected.</summary>
        public int SelectionFirst { get { return selFrom; } }
        public int SelectionLast { get { return selTo; } }

        /// <summary>Replace every row. Cheap to call on every refresh: it repaints only when something changed.
        /// When the new rows continue the old ones (the oldest dropped at the cap, new ones appended), the view
        /// and the selection stay on the same decisions.</summary>
        public void SetRows(IList<FeedRow> next)
        {
            if (SameAs(next))
            {
                // A Follow assigned straight to the field shows here, at the next refresh.
                if (paintedFirst != FirstVisible) Invalidate();
                return;
            }
            int was = FirstVisible;
            int shift = ShiftOf(rows, next);
            rows.Clear();
            if (next != null) rows.AddRange(next);
            if (shift < 0)
            {
                top = 0;
                ClearSelection();
            }
            else
            {
                top = Math.Max(0, was - shift);
                MoveSelection(-shift);
            }
            Invalidate();
        }

        /// <summary>For the Auto-scroll check box. On jumps to the newest row at once; off freezes the view
        /// where it is. Does not raise FollowChanged.</summary>
        public void SetFollow(bool on)
        {
            if (!on && Follow) top = FirstVisible;
            Follow = on;
            Invalidate();
        }

        /// <summary>Scroll by n rows; negative is up, towards older rows. Scrolling up turns Follow off.</summary>
        public void ScrollRows(int n)
        {
            int max = Math.Max(0, rows.Count - VisibleRows);
            int from = FirstVisible;
            int to = Math.Max(0, Math.Min(max, from + n));
            if (to == from) return;
            top = to;
            if (to < from && Follow)
            {
                Follow = false;
                EventHandler h = FollowChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
            Invalidate();
        }

        /// <summary>Select rows first..last (any order, clamped to the rows there are).</summary>
        public void SelectRows(int first, int last)
        {
            if (rows.Count == 0) { ClearSelection(); Invalidate(); return; }
            int a = Clamp(first, 0, rows.Count - 1), b = Clamp(last, 0, rows.Count - 1);
            anchor = a;
            selFrom = Math.Min(a, b);
            selTo = Math.Max(a, b);
            Invalidate();
        }

        /// <summary>The selected rows' original formatted lines, oldest first, CRLF between them.
        /// Empty when nothing is selected.</summary>
        public string SelectedText()
        {
            if (selFrom < 0 || rows.Count == 0) return "";
            var sb = new StringBuilder();
            int last = Math.Min(selTo, rows.Count - 1);
            for (int i = selFrom; i <= last; i++)
            {
                if (i > selFrom) sb.Append("\r\n");
                sb.Append(rows[i].Raw ?? "");
            }
            return sb.ToString();
        }

        /// <summary>Copy the selected rows' original lines. The only clipboard write in the feed, and it runs
        /// only from his Ctrl+C or double-click. False when nothing was selected or the clipboard was held.</summary>
        public bool CopySelection()
        {
            string text = SelectedText();
            if (text.Length == 0) return false;
            try
            {
                // Another program can hold the clipboard for a moment: retry briefly, then give up out loud.
                Clipboard.SetDataObject(text, true, 5, 40);
                return true;
            }
            catch (ExternalException)
            {
                EventHandler h = CopyFailed;
                if (h != null) h(this, EventArgs.Empty);
                return false;
            }
        }

        /// <summary>The row under a point in control coordinates, or -1.</summary>
        public int RowAt(Point p)
        {
            if (p.Y < PadTop || p.X < 0 || p.X >= Width) return -1;
            int i = (p.Y - PadTop) / LineH;
            if (i >= VisibleRows) return -1;
            int r = FirstVisible + i;
            return r < rows.Count ? r : -1;
        }

        // ------------------------------------------------------------------ rows in, rows out

        /// <summary>The rows of a decision log, mapped for display.</summary>
        public static List<FeedRow> FromDecisions(DecisionLog log)
        {
            var list = new List<FeedRow>();
            if (log == null) return list;
            DecisionEntry[] entries = log.Entries;
            for (int i = 0; i < entries.Length; i++) list.Add(FromEntry(entries[i]));
            return list;
        }

        /// <summary>One decision as a row: who, what they said and what was done, in Russian.</summary>
        public static FeedRow FromEntry(DecisionEntry e)
        {
            if (e == null) return new FeedRow { Time = "", Who = "", Said = "", Action = "", Raw = "" };
            FeedRow r = e.Game ? ShowGameAction(e.Action) : ShowAction(e.Action);
            r.Time = e.When.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
            r.Game = e.Game;
            r.Raw = e.Line;
            string said = DecisionLog.OneLine(e.Whisper);
            if (e.Game)
            {
                r.Who = GameWho;
                r.Said = GameSource(said);
            }
            else
            {
                r.Who = DecisionLog.OneLine(e.Name);
                r.Said = said.Length > 0 ? "«" + said + "»" : "";
            }
            return r;
        }

        // A game row's source is data and keeps the engine's word ("telegram", "invite-back", "promote",
        // "party full"); only the screen reads as "экран", as the approved mockup shows it.
        private static string GameSource(string source)
        {
            return source == "screen" ? "экран" : source;
        }

        /// <summary>A whisper row's action as shown (Action, Digits, Tail, Tone; the other fields empty).
        /// Display only: "invite 3/5" -> "приглашён" + "3/5", "answer ru" -> "ответил, ru", "needs answer" ->
        /// "нужен ответ" (Hi), "queued" -> "в очередь", "ignore" -> "пропущен" (Faint), ", stop - party full" ->
        /// ", стоп: пати полная"; a trailing " [+K ctx]" is not shown. A word it does not know stays as it is.</summary>
        public static FeedRow ShowAction(string action)
        {
            var r = new FeedRow { Tone = FeedTone.Normal };
            string bare = DecisionEntry.WithoutContext(DecisionLog.OneLine(action));
            if (bare.Length == 0) { r.Action = ""; return r; }

            // DescribeActions joins its parts with ", ". The first part that carries digits splits the row:
            // what comes before it and its own word is Action, its digits are Digits, the rest is Tail.
            string[] parts = bare.Split(new[] { ", " }, StringSplitOptions.None);
            var before = new List<string>();
            var after = new List<string>();
            bool hi = false, onlyIgnored = true;
            for (int i = 0; i < parts.Length; i++)
            {
                string word, digits;
                MapPart(parts[i], out word, out digits);
                if (parts[i] == "needs answer") hi = true;
                if (parts[i] != "ignore") onlyIgnored = false;
                if (r.Digits == null)
                {
                    before.Add(word);
                    if (digits != null) r.Digits = digits;
                }
                else after.Add(word);
            }
            r.Action = string.Join(", ", before.ToArray());
            r.Tail = after.Count > 0 ? ", " + string.Join(", ", after.ToArray()) : null;
            r.Tone = hi ? FeedTone.Hi : (onlyIgnored ? FeedTone.Faint : FeedTone.Normal);
            return r;
        }

        /// <summary>A game row's action as shown. The screen's "N in the party" reads "в пати" + N (the approved
        /// mockup's row); everything else the game, Telegram or the screen says stays as the engine wrote it.</summary>
        public static FeedRow ShowGameAction(string action)
        {
            var r = new FeedRow { Tone = FeedTone.Normal, Action = DecisionLog.OneLine(action) };
            const string inParty = " in the party";
            if (r.Action.EndsWith(inParty, StringComparison.Ordinal))
            {
                string n = r.Action.Substring(0, r.Action.Length - inParty.Length);
                if (IsCount(n))
                {
                    r.Action = "в пати";
                    r.Digits = n;
                }
            }
            return r;
        }

        private static void MapPart(string part, out string word, out string digits)
        {
            digits = null;
            const string invite = "invite ";
            if (part.StartsWith(invite, StringComparison.Ordinal) && IsFraction(part.Substring(invite.Length)))
            {
                word = "приглашён";
                digits = part.Substring(invite.Length);
                return;
            }
            switch (part)
            {
                case "answer ru": word = "ответил, ru"; return;
                case "answer en": word = "ответил, en"; return;
                case "needs answer": word = "нужен ответ"; return;
                case "queued": word = "в очередь"; return;
                case "ignore": word = "пропущен"; return;
                case "stop - party full": word = "стоп: пати полная"; return;
            }
            word = part;
        }

        // "3/5": digits, one slash, digits.
        private static bool IsFraction(string s)
        {
            int slash = s.IndexOf('/');
            return slash > 0 && IsCount(s.Substring(0, slash)) && IsCount(s.Substring(slash + 1));
        }

        private static bool IsCount(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > 4) return false;
            for (int i = 0; i < s.Length; i++) if (s[i] < '0' || s[i] > '9') return false;
            return true;
        }

        // ------------------------------------------------------------------ change detection

        internal static bool Same(FeedRow a, FeedRow b)
        {
            return a.Game == b.Game && a.Tone == b.Tone
                && string.Equals(a.Raw, b.Raw, StringComparison.Ordinal)
                && string.Equals(a.Time, b.Time, StringComparison.Ordinal)
                && string.Equals(a.Who, b.Who, StringComparison.Ordinal)
                && string.Equals(a.Said, b.Said, StringComparison.Ordinal)
                && string.Equals(a.Action, b.Action, StringComparison.Ordinal)
                && string.Equals(a.Digits, b.Digits, StringComparison.Ordinal)
                && string.Equals(a.Tail, b.Tail, StringComparison.Ordinal);
        }

        private bool SameAs(IList<FeedRow> next)
        {
            int n = next == null ? 0 : next.Count;
            if (n != rows.Count) return false;
            for (int i = 0; i < n; i++) if (!Same(rows[i], next[i])) return false;
            return true;
        }

        /// <summary>How many rows dropped off the front when next continues old (the log is capped, so the
        /// oldest go as new ones come); 0 when nothing dropped; -1 when next is a different list.</summary>
        internal static int ShiftOf(IList<FeedRow> old, IList<FeedRow> next)
        {
            int o = old == null ? 0 : old.Count, n = next == null ? 0 : next.Count;
            if (o == 0) return 0;
            if (n == 0) return -1;
            for (int k = 0; k < o; k++)
            {
                if (!Same(old[k], next[0])) continue;
                int overlap = Math.Min(o - k, n);
                bool all = true;
                for (int i = 1; i < overlap && all; i++) all = Same(old[k + i], next[i]);
                if (all) return k;
            }
            return -1;
        }

        private void ClearSelection()
        {
            anchor = -1;
            selFrom = -1;
            selTo = -1;
        }

        private void MoveSelection(int by)
        {
            if (selFrom < 0 || by == 0) return;
            selFrom += by;
            selTo += by;
            anchor += by;
            if (selTo < 0 || rows.Count == 0) { ClearSelection(); return; }
            int last = rows.Count - 1;
            selFrom = Clamp(selFrom, 0, last);
            selTo = Clamp(selTo, 0, last);
            anchor = Clamp(anchor, 0, last);
        }

        private static int Clamp(int v, int lo, int hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }

        // ------------------------------------------------------------------ mouse and keys

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            if (CanFocus) Focus();
            int r = RowAt(e.Location);
            if (r < 0)
            {
                if (selFrom >= 0) { ClearSelection(); Invalidate(); }
                return;
            }
            bool extend = (ModifierKeys & Keys.Shift) == Keys.Shift && anchor >= 0 && anchor < rows.Count;
            if (!extend) anchor = r;
            selFrom = Math.Min(anchor, r);
            selTo = Math.Max(anchor, r);
            Invalidate();
        }

        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            base.OnMouseDoubleClick(e);
            if (e.Button != MouseButtons.Left) return;
            int r = RowAt(e.Location);
            if (r < 0) return;
            SelectRows(r, r);
            CopySelection();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            base.OnMouseWheel(e);
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
            int notch = SystemInformation.MouseWheelScrollDelta;
            if (notch <= 0) notch = 120;
            wheelRest += e.Delta;
            int notches = wheelRest / notch;
            if (notches == 0) return;
            wheelRest -= notches * notch;
            ScrollRows(-notches * WheelRows);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            Keys k = keyData & Keys.KeyCode;
            if (k == Keys.PageUp || k == Keys.PageDown || k == Keys.Home || k == Keys.End) return true;
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            base.OnKeyDown(e);
            if (e.Handled) return;
            if (e.Control && (e.KeyCode == Keys.C || e.KeyCode == Keys.Insert))
            {
                CopySelection();
                e.Handled = true;
                return;
            }
            int page = Math.Max(1, VisibleRows - 1);
            switch (e.KeyCode)
            {
                case Keys.PageUp: ScrollRows(-page); break;
                case Keys.PageDown: ScrollRows(page); break;
                case Keys.Home: ScrollRows(-rows.Count); break;
                case Keys.End: ScrollRows(rows.Count); break;
                default: return;
            }
            e.Handled = true;
        }

        // ------------------------------------------------------------------ paint

        // OnPaint covers every pixel: the corners outside the rounded pane are Ground.
        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Ground);
            Theme.Smooth(g);
            Theme.FillRound(g, ClientRectangle, Kit.Radius, Theme.P.Well);

            int first = FirstVisible;
            paintedFirst = first;
            top = first;
            if (rows.Count == 0)
            {
                PaintEmpty(g);
                return;
            }
            int last = Math.Min(rows.Count, first + VisibleRows);
            for (int i = first; i < last; i++)
                PaintRow(g, rows[i], PadTop + (i - first) * LineH, selFrom >= 0 && i >= selFrom && i <= selTo);
            PaintBar(g, first);
        }

        private void PaintRow(Graphics g, FeedRow r, int y, bool selected)
        {
            if (selected)
                using (var b = new SolidBrush(Theme.P.Raised)) g.FillRectangle(b, 0, y, Width, LineH);

            int bl = y + BaselineY;
            Draw(g, r.Time, Theme.FontStamp, Theme.P.Faint, TimeX, bl, 0);
            Draw(g, r.Who, Theme.FontBodyMedium, r.Game ? Theme.P.Dim : Theme.P.Ink, WhoX, bl, WhoW);
            Draw(g, r.Said, Theme.FontBodyMedium, Theme.P.Dim, SaidX, bl, SaidW);

            Font face;
            Color ink;
            ActionLook(r.Tone, out face, out ink);
            int right = Width - PadRight;
            int x = ActionX;
            x += Draw(g, r.Action, face, ink, x, bl, right - x);
            if (!string.IsNullOrEmpty(r.Digits) && x < right)
                x += Draw(g, " " + r.Digits, Theme.FontDigits, Theme.P.Ledger, x, bl, right - x);
            if (!string.IsNullOrEmpty(r.Tail) && x < right)
                Draw(g, r.Tail, face, ink, x, bl, right - x);
        }

        /// <summary>The face and colour of the action column for a tone.</summary>
        internal static void ActionLook(FeedTone tone, out Font face, out Color ink)
        {
            switch (tone)
            {
                case FeedTone.Hi: face = Theme.FontBodySemi; ink = Theme.P.Hi; return;
                case FeedTone.Faint: face = Theme.FontBodyMedium; ink = Theme.P.Faint; return;
                default: face = Theme.FontBody; ink = Theme.P.Ink; return;
            }
        }

        private void PaintEmpty(Graphics g)
        {
            if (string.IsNullOrEmpty(EmptyText)) return;
            const TextFormatFlags flags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding
                                        | TextFormatFlags.WordBreak | TextFormatFlags.HorizontalCenter;
            int w = Width - TimeX - PadRight;
            Size sz = TextRenderer.MeasureText(g, EmptyText, Theme.FontBodyMedium, new Size(w, int.MaxValue), flags);
            int y = Math.Max(PadTop, (Height - sz.Height) / 2);
            TextRenderer.DrawText(g, EmptyText, Theme.FontBodyMedium,
                                  new Rectangle(TimeX, y, w, Math.Max(sz.Height, LineH)), Theme.P.Faint, flags);
        }

        // A thin position bar, only while there are more rows than the pane shows. It is a read-out, not a
        // handle: the wheel and Page Up / Page Down / Home / End move the view.
        private void PaintBar(Graphics g, int first)
        {
            int vis = VisibleRows;
            if (rows.Count <= vis) return;
            int trackH = Height - 2 * PadTop;
            int contentH = rows.Count * LineH, viewH = vis * LineH;
            int thumb = ShadScroll.ThumbHeight(trackH, contentH, viewH);
            if (thumb <= 0) return;
            int y = PadTop + ShadScroll.ThumbTop(trackH, contentH, viewH, first * LineH);
            Theme.FillRound(g, new Rectangle(Width - BarInset - BarW, y, BarW, thumb), 1, Theme.P.LineHi);
        }

        // ------------------------------------------------------------------ text on a baseline

        private const TextFormatFlags Flat = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        // Draws s with its baseline at y, cut to max px with "..." when max > 0; returns the width drawn.
        // A shared baseline is what lines up the mono time stamp with the body text beside it.
        private static int Draw(Graphics g, string s, Font f, Color c, int x, int baseline, int max)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            string t = max > 0 ? Fit(g, s, f, max) : s;
            TextRenderer.DrawText(g, t, f, new Point(x, baseline - Ascent(g, f)), c, Flat);
            return TextWidth(g, t, f);
        }

        private static int TextWidth(Graphics g, string s, Font f)
        {
            return TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), Flat).Width;
        }

        /// <summary>s, or its longest head that fits max px with "..." after it.</summary>
        internal static string Fit(Graphics g, string s, Font f, int max)
        {
            if (string.IsNullOrEmpty(s) || TextWidth(g, s, f) <= max) return s ?? "";
            const string more = "...";
            int lo = 1, hi = s.Length - 1, best = 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (TextWidth(g, Head(s, mid) + more, f) <= max) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return Head(s, best) + more;
        }

        // The first n chars, never splitting a surrogate pair, without trailing spaces.
        private static string Head(string s, int n)
        {
            if (n > 1 && n < s.Length && char.IsHighSurrogate(s[n - 1])) n--;
            return s.Substring(0, n).TrimEnd();
        }

        // The font's cell ascent in pixels, rounded as GDI rounds the em: what TextRenderer puts above the baseline.
        private static readonly Dictionary<Font, int> ascents = new Dictionary<Font, int>();

        private static int Ascent(Graphics g, Font f)
        {
            int a;
            if (ascents.TryGetValue(f, out a)) return a;
            FontFamily ff = f.FontFamily;
            FontStyle st = ff.IsStyleAvailable(f.Style) ? f.Style : FontStyle.Regular;
            int px = (int)Math.Ceiling(f.SizeInPoints * g.DpiY / 72.0 - 0.0001);
            a = (int)Math.Round((double)px * ff.GetCellAscent(st) / ff.GetEmHeight(st));
            ascents[f] = a;
            return a;
        }
    }
}
