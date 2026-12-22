// The redesign's layout kit: the ONLY way page builders place controls.
// Contract: docs/REDESIGN.md section 4 (tokens, metrics) and docs/redesign/KIT.md (this API).
//
// Every coordinate a page passes in is relative to the panel it builds into. A row is RowH (28) tall
// and its top is the y you pass; a helper centres whatever it draws inside that row. Labels sit LEFT
// of their control on the same row. Nothing here stretches to fill leftover space.
//
// The signatures below were frozen for the sprint (do not change one without the coordinator); members
// may be ADDED. The drawing primitives at the end are the mock's own (tools/mock/Mock.cs): controls paint
// with them so the window draws the approved pixels. Text is placed by its BASELINE, the cap height
// centred in the box, exactly as Mock.cs Base() does - WinForms' own centring of the line box reads high.

using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PoeChatMacro
{
    /// <summary>A glyph a ShadButton draws before its caption (or alone when the caption is empty).</summary>
    internal enum ButtonGlyph { None, Play, Stop, ChevronUp, ChevronDown }

    internal enum KitButton
    {
        Quiet,   // the default: no fill, 1 px LineHi stroke, Ink Medium caption
        Text,    // no box at all, Dim Medium caption: low-stakes actions in a row (Duplicate, Copy, Reset counters)
        Lever    // Start only: Raised fill + LineHi stroke; lit = Live fill while the sender runs
    }

    internal static class Kit
    {
        // ---- window anatomy (docs/REDESIGN.md section 5)
        public const int ClientW = 560;
        public const int ClientH = 518;
        public const int ChromeH = 36;
        public const int RailH = 60;
        public const int StatusH = 24;
        public const int PageTop = ChromeH + RailH;                  // 96
        public const int PageH = ClientH - PageTop - StatusH;        // 398
        public const int CollapsedH = ChromeH + RailH;               // 96

        // ---- page metrics (section 4.4)
        public const int PadX = 16;
        public const int PadY = 12;
        public const int ContentW = ClientW - 2 * PadX;              // 528
        public const int RowH = 28;
        public const int Gap4 = 4, Gap8 = 8, Gap12 = 12, Gap16 = 16;
        public const int FormPitch = RowH + Gap8;                    // 36: rows of a form
        public const int ListPitch = RowH + 2;                       // 30: rows of a long settings list
        public const int HeadH = 20;                                 // a section head's own line
        public const int HeadStep = 24;                              // head top -> first row under it
        public const int LineH = 18;                                 // one line of a list pane (feed, queues)
        public const int MonoLineH = 16;                             // one line of a mono pane
        public const int Radius = 3;

        // ---- Settings: a section list on the left, one section on the right
        public const int NavX = PadX;                                // 16
        public const int NavW = 132;
        public const int SectionX = PadX + 148;                      // 164, in PAGE coordinates
        public const int SectionW = ClientW - PadX - SectionX;       // 380
        public const int FieldW = 96;                                // a numeric or short field, right-aligned in its column

        /// <summary>A button's caption sits this far inside its box on each side (every box is caption + 24).
        /// To line a TEXT button's caption up with an edge, put its box this far past the edge (Mock.cs: right + 12).</summary>
        public const int TextButtonInset = 12;

        private const TextFormatFlags Measure =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        // Measured on a 96 dpi device context, as Mock.cs Wd() does. TextRenderer's overloads WITHOUT a context
        // ignore NoPadding and return the advance + 7 px at 9 pt (measured: "Start" 35 vs 28, "F8" 21 vs 14),
        // which put every gap after a measured word 7 px off the mock.
        private static readonly Bitmap measureBmp = new Bitmap(1, 1);
        private static readonly Graphics measureG = Graphics.FromImage(measureBmp);

        /// <summary>The advance of s in f: where the next glyph would start (Mock.cs Wd()).</summary>
        public static int TextW(string s, Font f)
        {
            lock (measureG)
                return TextRenderer.MeasureText(measureG, s ?? "", f, new Size(int.MaxValue, int.MaxValue), Measure).Width;
        }

        /// <summary>The height s takes when it wraps inside w (word breaks, no padding).</summary>
        public static int WrappedH(string s, Font f, int w)
        {
            const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            lock (measureG)
                return TextRenderer.MeasureText(measureG, s ?? "", f, new Size(Math.Max(1, w), int.MaxValue), wrap).Height;
        }

        public static int Right(Control c) { return c.Left + c.Width; }
        public static int Bottom(Control c) { return c.Top + c.Height; }

        /// <summary>Where the INK of a control ends: a check box's or a label's caption, else its right edge.</summary>
        public static int InkRight(Control c)
        {
            if (c is ShadCheck) return c.Left + CheckGlyphW + TextW(c.Text, c.Font);
            if (c is Label) return c.Left + TextW(c.Text, c.Font);
            return Right(c);
        }

        // ------------------------------------------------------------------ text

        private static Label MakeLabel(Control parent, string text, Font f, Color c, int x, int y, int w, int h,
                                       ContentAlignment align, bool wrap, bool ellipsis)
        {
            var l = new KitLabel
            {
                Text = text ?? "",
                Font = f,
                ForeColor = c,
                TextAlign = align,
                Wrap = wrap,
                Ellipsis = ellipsis,
                Location = new Point(x, y),
                Size = new Size(w > 0 ? w : TextW(text, f) + 2, h)
            };
            parent.Controls.Add(l);
            return l;
        }

        /// <summary>A section head: 9.5 pt SemiBold Ink on its own 20 px line whose top is y.
        /// Sentence case, never ALL CAPS, no hairline under it.</summary>
        public static Label Head(Control parent, string text, int x, int y)
        {
            return MakeLabel(parent, text, Theme.FontHead, Theme.P.Ink, x, y, 0, HeadH, ContentAlignment.MiddleLeft,
                             false, false);
        }

        /// <summary>The label of a control on the same row: 9 pt Medium Dim, centred in the 28 px row whose top is y.</summary>
        public static Label Caption(Control parent, string text, int x, int y)
        {
            return MakeLabel(parent, text, Theme.FontBodyMedium, Theme.P.Dim, x, y, 0, RowH, ContentAlignment.MiddleLeft,
                             false, false);
        }

        /// <summary>A unit or connective after a control ("div", "to", "ms"): same look as Caption.</summary>
        public static Label Unit(Control parent, string text, int x, int y)
        {
            return Caption(parent, text, x, y);
        }

        /// <summary>A one-line value the program rewrites (a path, a version): 9 pt Ink, fixed width w,
        /// ellipsised by the kit when too long.</summary>
        public static Label Value(Control parent, string text, int x, int y, int w)
        {
            return MakeLabel(parent, text, Theme.FontBody, Theme.P.Ink, x, y, w, RowH, ContentAlignment.MiddleLeft,
                             false, true);
        }

        /// <summary>Prose the program writes (a status note that can grow to several lines): 9 pt Medium Dim,
        /// wraps inside w; h is its height now - the caller may grow it (Kit.NoteHeight says how tall).</summary>
        public static Label Note(Control parent, string text, int x, int y, int w, int h)
        {
            return MakeLabel(parent, text, Theme.FontBodyMedium, Theme.P.Dim, x, y, w, h, ContentAlignment.TopLeft,
                             true, false);
        }

        /// <summary>How tall a Note of width w must be to show all of text: at least one row, the first line on
        /// the row's baseline.</summary>
        public static int NoteHeight(string text, int w)
        {
            Font f = Theme.FontBodyMedium;
            int lines = WrappedH(text, f, w);
            int top = Baseline(0, RowH, f) - Ascent(f);
            return Math.Max(RowH, top + lines + top);
        }

        /// <summary>Words and digits on one line: parts alternate word, digits, word, digits ...
        /// Words are Dim Medium, digits are Ledger mono. Example: "позвано", "3/5", "зашло", "2".</summary>
        public static ReadoutView Readout(Control parent, int x, int y, int h, params string[] parts)
        {
            var r = new ReadoutView { Location = new Point(x, y) };
            r.Height = h;
            r.SetParts(parts);
            parent.Controls.Add(r);
            return r;
        }

        // ------------------------------------------------------------------ fields

        /// <summary>A single-line text field, 28 px. Subscribe to c.Inner.TextChanged, never c.TextChanged.
        /// Name its field with the inp prefix.</summary>
        public static ShadInput Input(Control parent, int x, int y, int w, string placeholder)
        {
            var c = new ShadInput(false) { Location = new Point(x, y), Size = new Size(w, RowH) };
            if (!string.IsNullOrEmpty(placeholder)) c.SetPlaceholder(placeholder);
            parent.Controls.Add(c);
            return c;
        }

        /// <summary>A multi-line pane. mono = chat templates and step lists; readOnly = a list the program fills.</summary>
        public static ShadInput Pane(Control parent, int x, int y, int w, int h, bool mono, bool readOnly)
        {
            var c = new ShadInput(true, mono) { Location = new Point(x, y), Size = new Size(w, h) };
            c.Inner.ReadOnly = readOnly;
            parent.Controls.Add(c);
            return c;
        }

        /// <summary>A numeric field, 28 px: digits right-aligned in Ledger mono.</summary>
        public static ShadNumeric Numeric(Control parent, int x, int y, int w, int min, int max, int step)
        {
            var c = new ShadNumeric { Location = new Point(x, y), Size = new Size(w, RowH) };
            c.Minimum = min;
            c.Maximum = max;
            c.Step = step;
            parent.Controls.Add(c);
            return c;
        }

        public static ShadSelect Select(Control parent, int x, int y, int w, string placeholder)
        {
            var c = new ShadSelect { Location = new Point(x, y), Size = new Size(w, RowH) };
            if (placeholder != null) c.Placeholder = placeholder;
            parent.Controls.Add(c);
            return c;
        }

        /// <summary>A check box with its caption, centred in the 28 px row whose top is y, sized to its caption.</summary>
        public static ShadCheck Check(Control parent, string caption, int x, int y)
        {
            var c = new ShadCheck { Text = caption };
            // Measured in both faces: a disabled caption is Faint and so drawn in Medium, which is wider.
            int tw = Math.Max(TextW(caption, Theme.FontBody), TextW(caption, Theme.FontBodyMedium));
            c.Size = new Size(CheckGlyphW + tw + 2, CheckH);
            c.Location = new Point(x, y + (RowH - CheckH) / 2);
            parent.Controls.Add(c);
            return c;
        }
        public const int CheckGlyphW = 22;   // 14 px box + 8 px to the caption
        public const int CheckH = 24;        // the hit target, centred in the row

        /// <summary>w &lt;= 0 sizes the button to its caption.</summary>
        public static ShadButton Button(Control parent, string caption, KitButton kind, int x, int y, int w)
        {
            var b = new ShadButton { Text = caption, Variant = VariantOf(kind), Location = new Point(x, y) };
            if (w <= 0) w = ButtonW(caption, kind);
            b.Size = new Size(w, RowH);
            parent.Controls.Add(b);
            return b;
        }

        /// <summary>The caption's width + 24 for every kind (Mock.cs Btn): a text button keeps the same 12 px of
        /// air each side as a boxed one, so its hit target is no narrower than its neighbours'.</summary>
        public static int ButtonW(string caption, KitButton kind)
        {
            Font f = kind == KitButton.Lever ? Theme.FontBodySemi : Theme.FontBodyMedium;
            return TextW(caption, f) + 2 * TextButtonInset;
        }

        /// <summary>The ShadVariant a kit button kind maps to. The kit agent owns this mapping.</summary>
        public static ShadVariant VariantOf(KitButton kind)
        {
            switch (kind)
            {
                case KitButton.Text: return ShadVariant.Ghost;
                case KitButton.Lever: return ShadVariant.Secondary;
                default: return ShadVariant.Outline;
            }
        }

        public static HotkeyBox Hotkey(Control parent, int x, int y, int w)
        {
            var h = new HotkeyBox { Location = new Point(x, y), Size = new Size(w, RowH) };
            parent.Controls.Add(h);
            return h;
        }

        /// <summary>A "?" badge after 'after' (a check box, a caption, a head), vertically centred on it: its circle
        /// starts 6 px after a check box's caption, 8 px after a label's text (Mock.cs). The badge is a 24 px hit
        /// target with the 14 px circle in its middle. The help text is shown in a bubble on hover - existing help
        /// texts are kept verbatim.</summary>
        public static HelpBadge Help(Control parent, Control after, string help, int bubbleW)
        {
            var b = new HelpBadge { Help = help ?? "", BubbleWidth = bubbleW };
            int gap = after is ShadCheck ? 6 : 8;
            int inset = (b.Width - HelpBadge.Circle) / 2;
            b.Location = new Point(InkRight(after) + gap - inset, after.Top + (after.Height - b.Height) / 2);
            // The owner's box is measured with slack (the wider of two faces); end it where the badge's hit
            // area begins, so the two never overlap - the circle still sits 6-8 px after the ink.
            if (after.Parent == parent && Right(after) > b.Left && b.Left > after.Left)
                after.Width = b.Left - after.Left;
            parent.Controls.Add(b);
            return b;
        }

        /// <summary>Two or more mutually exclusive views of one panel (Pool | Macros).</summary>
        public static ShadSegmented Segmented(Control parent, string[] items, int x, int y)
        {
            var s = new ShadSegmented(items) { Location = new Point(x, y) };
            parent.Controls.Add(s);
            return s;
        }

        /// <summary>The section list of the Settings page.</summary>
        public static NavList Nav(Control parent, string[] items, int x, int y, int w)
        {
            var n = new NavList(items) { Location = new Point(x, y) };
            n.Size = new Size(w, items.Length * RowH);
            parent.Controls.Add(n);
            return n;
        }

        // ------------------------------------------------------------------ drawing primitives
        // The mock's own (tools/mock/Mock.cs). Shapes are anti-aliased on half-pixel centres: a fill on integer
        // edges is crisp, and a 1 px stroke is drawn 0.5 px in so it lands on exactly one row of pixels (GDI+
        // at integer coordinates smears it over two). Text goes through TextRenderer (GDI, ClearType), the
        // pipeline every WinForms control uses. Controls paint with these; page builders never paint.

        /// <summary>A size in points as GDI rounds it to pixels at 96 dpi (8 pt = 11, 9 = 12, 9.5 = 13, 10.5 = 14).</summary>
        public static int Px(float pt) { return (int)Math.Ceiling(pt * 96.0 / 72.0 - 0.0001); }

        /// <summary>The cap height the layout centres: 0.70 em (Mock.cs Cap()).</summary>
        public static int Cap(Font f) { return (int)Math.Round(Px(f.SizeInPoints) * 0.70); }

        private static readonly Dictionary<Font, int> ascents = new Dictionary<Font, int>();

        /// <summary>How far below the top of its text cell the font's baseline sits, in pixels (Mock.cs Asc()).</summary>
        public static int Ascent(Font f)
        {
            int a;
            if (ascents.TryGetValue(f, out a)) return a;
            try
            {
                FontFamily ff = f.FontFamily;
                a = (int)Math.Round((double)Px(f.SizeInPoints) * ff.GetCellAscent(f.Style) / ff.GetEmHeight(f.Style));
            }
            catch { a = (int)Math.Round(Px(f.SizeInPoints) * 0.95); }
            ascents[f] = a;
            return a;
        }

        /// <summary>The baseline that centres f's cap height in the box top .. top + h (Mock.cs Base()).
        /// A 28 px row: 9 pt and 8 pt text sit on top + 18. A 20 px head line: top + 14.</summary>
        public static int Baseline(int top, int h, Font f) { return top + (int)Math.Round((h + Cap(f)) / 2.0); }

        /// <summary>Draws s with its baseline at y = baseline; returns its advance.</summary>
        public static int DrawAt(Graphics g, string s, Font f, Color c, int x, int baseline)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            TextRenderer.DrawText(g, s, f, new Point(x, baseline - Ascent(f)), c, Measure);
            return TextW(s, f);
        }

        /// <summary>Draws s so that it ends at right; returns its width.</summary>
        public static int DrawRight(Graphics g, string s, Font f, Color c, int right, int baseline)
        {
            int w = TextW(s, f);
            DrawAt(g, s, f, c, right - w, baseline);
            return w;
        }

        /// <summary>s, cut with "..." so it is at most max pixels wide (Mock.cs Fit()).</summary>
        public static string Fit(string s, Font f, int max)
        {
            s = s ?? "";
            if (TextW(s, f) <= max) return s;
            const string e = "...";
            int lo = 1, hi = s.Length - 1, best = 1;
            while (lo <= hi)
            {
                int mid = (lo + hi) / 2;
                if (TextW(s.Substring(0, mid).TrimEnd() + e, f) <= max) { best = mid; lo = mid + 1; }
                else hi = mid - 1;
            }
            return s.Substring(0, best).TrimEnd() + e;
        }

        private static void Crisp(Graphics g)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
        }

        /// <summary>A plain rectangle, no anti-aliasing (bars, ticks, underlines).</summary>
        public static void FillRect(Graphics g, int x, int y, int w, int h, Color c)
        {
            SmoothingMode sm = g.SmoothingMode;
            PixelOffsetMode pm = g.PixelOffsetMode;
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h);
            g.SmoothingMode = sm;
            g.PixelOffsetMode = pm;
        }

        private static GraphicsPath RoundPath(float x, float y, float w, float h, float r)
        {
            var p = new GraphicsPath();
            if (r <= 0f || w <= 0f || h <= 0f)
            {
                p.AddRectangle(new RectangleF(x, y, Math.Max(0f, w), Math.Max(0f, h)));
                return p;
            }
            float d = Math.Min(r * 2f, Math.Min(w, h));
            p.AddArc(x, y, d, d, 180, 90);
            p.AddArc(x + w - d, y, d, d, 270, 90);
            p.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            p.AddArc(x, y + h - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>A filled rounded box on the rectangle's integer edges (Mock.cs Round()).</summary>
        public static void FillRound(Graphics g, Rectangle r, int radius, Color c)
        {
            Crisp(g);
            using (GraphicsPath p = RoundPath(r.X, r.Y, r.Width, r.Height, radius))
            using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }

        /// <summary>A 1 px rounded stroke INSIDE the rectangle, on exactly one row of pixels (Mock.cs Stroke()).</summary>
        public static void StrokeRound(Graphics g, Rectangle r, int radius, Color c)
        {
            Crisp(g);
            using (GraphicsPath p = RoundPath(r.X + 0.5f, r.Y + 0.5f, r.Width - 1, r.Height - 1, Math.Max(0f, radius - 0.5f)))
            using (var pen = new Pen(c, 1f)) g.DrawPath(pen, p);
        }

        /// <summary>A line segment with round caps (glyph strokes: 1.3 px for chevrons, 1.5 px for the tick).</summary>
        public static void Seg(Graphics g, float x1, float y1, float x2, float y2, Color c, float width)
        {
            Crisp(g);
            using (var pen = new Pen(c, width))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, x1, y1, x2, y2);
            }
        }

        /// <summary>A filled polygon from x, y pairs (the Play triangle, the spinner arrows).</summary>
        public static void Poly(Graphics g, Color c, params float[] xy)
        {
            Crisp(g);
            var pts = new PointF[xy.Length / 2];
            for (int i = 0; i < pts.Length; i++) pts[i] = new PointF(xy[i * 2], xy[i * 2 + 1]);
            using (var b = new SolidBrush(c)) g.FillPolygon(b, pts);
        }

        /// <summary>A filled circle of diameter d centred on cx, cy (party pips).</summary>
        public static void Dot(Graphics g, float cx, float cy, float d, Color c)
        {
            Crisp(g);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - d / 2f, cy - d / 2f, d, d);
        }

        /// <summary>A 1 px circle of diameter d centred on cx, cy, inside that diameter (the help badge, empty pips).</summary>
        public static void Ring(Graphics g, float cx, float cy, float d, Color c)
        {
            Crisp(g);
            using (var pen = new Pen(c, 1f)) g.DrawEllipse(pen, cx - d / 2f + 0.5f, cy - d / 2f + 0.5f, d - 1f, d - 1f);
        }

        /// <summary>a moved t of the way to b (0 = a, 1 = b). Only ever between two tokens.</summary>
        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t),
                                  (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        /// <summary>The contract has no box rounder than Radius.</summary>
        public static int ClampRadius(int r) { return r < 0 ? 0 : (r > Radius ? Radius : r); }

        public const int GlyphW = 8;   // every button glyph is 8 px wide

        /// <summary>A button glyph whose left edge is x, centred on midY (Mock.cs Rail() and Chrome()):
        /// Play = a filled triangle 8 x 9, Stop = a filled 8 px square (radius 1), the chevrons 8 x 4 in 1.3 px.</summary>
        public static void DrawGlyph(Graphics g, ButtonGlyph glyph, int x, float midY, Color c)
        {
            float cx = x + GlyphW / 2f;
            switch (glyph)
            {
                case ButtonGlyph.Play:
                    Poly(g, c, x, midY - 4.5f, x, midY + 4.5f, x + GlyphW, midY);
                    break;
                case ButtonGlyph.Stop:
                    FillRound(g, new Rectangle(x, (int)(midY - 4), GlyphW, GlyphW), 1, c);
                    break;
                case ButtonGlyph.ChevronUp:
                    Seg(g, cx - 4, midY + 2, cx, midY - 2, c, 1.3f);
                    Seg(g, cx, midY - 2, cx + 4, midY + 2, c, 1.3f);
                    break;
                case ButtonGlyph.ChevronDown:
                    Seg(g, cx - 4, midY - 2, cx, midY + 2, c, 1.3f);
                    Seg(g, cx, midY + 2, cx + 4, midY - 2, c, 1.3f);
                    break;
            }
        }
    }

    /// <summary>The kit's label: a Label that draws its text on the mock's baseline (the cap height centred in its
    /// box) instead of WinForms' line-box centre, which reads 1-2 px high. One line unless Wrap; Ellipsis cuts
    /// a too-long text with "...". Horizontal TextAlign is honoured; vertically the baseline rule applies.</summary>
    internal sealed class KitLabel : Label
    {
        /// <summary>Prose that wraps inside the width. The first line sits on a row's baseline when the label is
        /// tall enough for that, otherwise as high as the text needs.</summary>
        public bool Wrap;
        /// <summary>Cut with "..." when the text is wider than the label.</summary>
        public bool Ellipsis;

        public KitLabel()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            AutoSize = false;
            UseMnemonic = false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            string s = Text ?? "";
            if (s.Length == 0) return;
            Font f = Font;
            Color c = Enabled ? ForeColor : Theme.P.Faint;
            if (Wrap)
            {
                const TextFormatFlags wrap = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
                int need = Kit.WrappedH(s, f, Width);
                int top = Math.Max(0, Math.Min(Kit.Baseline(0, Kit.RowH, f) - Kit.Ascent(f), Height - need));
                TextRenderer.DrawText(e.Graphics, s, f, new Rectangle(0, top, Width, Math.Max(1, Height - top)), c, wrap);
                return;
            }
            string shown = Ellipsis ? Kit.Fit(s, f, Width) : s;
            int x = 0;
            ContentAlignment a = TextAlign;
            if (a == ContentAlignment.TopCenter || a == ContentAlignment.MiddleCenter || a == ContentAlignment.BottomCenter)
                x = (Width - Kit.TextW(shown, f)) / 2;
            else if (a == ContentAlignment.TopRight || a == ContentAlignment.MiddleRight || a == ContentAlignment.BottomRight)
                x = Width - Kit.TextW(shown, f);
            Kit.DrawAt(e.Graphics, shown, f, c, x, Kit.Baseline(0, Height, f));
        }
    }

    /// <summary>Words and digits on one line. Words: Theme.FontBodyMedium, Dim. Digits: Theme.FontDigits, Ledger.
    /// 5 px from a word to its digits, 12 px from digits to the next word, all on one baseline.</summary>
    internal sealed class ReadoutView : Control
    {
        private string[] parts = new string[0];

        public const int WordToDigits = 5;
        public const int DigitsToWord = 12;
        /// <summary>A unit right after its digits ("2,2 с", "4 div", "1 мин") sits close, as in Mock.cs.</summary>
        public const int DigitsToUnit = 4;

        // The gap before part i. A short word with no space after digits is that number's unit.
        private int GapBefore(int i)
        {
            if (i % 2 == 1) return WordToDigits;
            string w = parts[i];
            return (w.Length <= 3 && w.IndexOf(' ') < 0) ? DigitsToUnit : DigitsToWord;
        }

        public ReadoutView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.SupportsTransparentBackColor | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        /// <summary>Even indexes are words, odd indexes are digits. Null or empty parts are skipped.
        /// The control resizes its width to the text.</summary>
        public void SetParts(params string[] p)
        {
            string[] next = p ?? new string[0];
            if (Same(parts, next)) return;
            parts = next;
            Width = Math.Max(1, Measure());
            Invalidate();
        }

        public string[] Parts { get { return (string[])parts.Clone(); } }

        private static bool Same(string[] a, string[] b)
        {
            if (a.Length != b.Length) return false;
            for (int i = 0; i < a.Length; i++) if (!string.Equals(a[i], b[i])) return false;
            return true;
        }

        private int Measure()
        {
            int w = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                Font f = i % 2 == 0 ? Theme.FontBodyMedium : Theme.FontDigits;
                if (w > 0) w += GapBefore(i);
                w += Kit.TextW(parts[i], f);
            }
            return w + 2;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            int baseline = Kit.Baseline(0, Height, Theme.FontBodyMedium);
            int x = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                bool digits = i % 2 == 1;
                Font f = digits ? Theme.FontDigits : Theme.FontBodyMedium;
                if (x > 0) x += GapBefore(i);
                x += Kit.DrawAt(e.Graphics, parts[i], f, digits ? Theme.P.Ledger : Theme.P.Dim, x, baseline);
            }
        }
    }

    /// <summary>A segmented switch (Mock.cs Segmented()): a Well track with a 1 px Line, each item its caption
    /// (FontBodyMedium) + 32 wide; the active item Raised + LineHi, SemiBold Ink; the others Medium Dim, Ink under
    /// the cursor.</summary>
    internal sealed class ShadSegmented : Control
    {
        private readonly string[] items;
        private int selected;
        private int hoverIndex = -1;

        public const int ItemPad = 32;

        public event EventHandler SelectedChanged;

        public ShadSegmented(params string[] items)
        {
            this.items = items ?? new string[0];
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Kit.RowH;
            int w = 4;
            foreach (string s in this.items) w += ItemW(s);
            Width = w;
            Cursor = Cursors.Hand;
        }

        private static int ItemW(string s) { return Kit.TextW(s, Theme.FontBodyMedium) + ItemPad; }

        public string[] Items { get { return (string[])items.Clone(); } }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= items.Length || value == selected) return;
                selected = value;
                Invalidate();
                EventHandler h = SelectedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        /// <summary>The item's rectangle in control coordinates.</summary>
        public Rectangle ItemRect(int index)
        {
            int x = 2;
            for (int i = 0; i < items.Length; i++)
            {
                int w = ItemW(items[i]);
                if (i == index) return new Rectangle(x, 2, w, Height - 4);
                x += w;
            }
            return Rectangle.Empty;
        }

        private int IndexAt(Point pt)
        {
            for (int i = 0; i < items.Length; i++)
                if (ItemRect(i).Contains(pt)) return i;
            return -1;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int i = IndexAt(e.Location);
            if (i >= 0) SelectedIndex = i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = IndexAt(e.Location);
            if (i != hoverIndex) { hoverIndex = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            var track = new Rectangle(0, 0, Width, Height);
            Kit.FillRound(g, track, Kit.Radius, p.Well);
            Kit.StrokeRound(g, track, Kit.Radius, p.Line);
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = ItemRect(i);
                bool on = i == selected;
                if (on)
                {
                    Kit.FillRound(g, r, Kit.Radius - 1, p.Raised);
                    Kit.StrokeRound(g, r, Kit.Radius - 1, p.LineHi);
                }
                Font f = on ? Theme.FontBodySemi : Theme.FontBodyMedium;
                Color c = on || i == hoverIndex ? p.Ink : p.Dim;
                Kit.DrawAt(g, items[i], f, c, r.X + (r.Width - Kit.TextW(items[i], f)) / 2, Kit.Baseline(0, Height, f));
            }
        }
    }

    /// <summary>The Settings section list (Mock.cs PageSettings()): one 28 px row per item; the active one SemiBold
    /// Ink with a 2 x 16 px Ink bar at its left edge, the rest Medium Dim (Ink under the cursor); text 12 px in.</summary>
    internal sealed class NavList : Control
    {
        private readonly string[] items;
        private int selected;
        private int hoverIndex = -1;

        public const int TextX = 12;

        public event EventHandler SelectedChanged;

        public NavList(params string[] items)
        {
            this.items = items ?? new string[0];
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
        }

        public string[] Items { get { return (string[])items.Clone(); } }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value < 0 || value >= items.Length || value == selected) return;
                selected = value;
                Invalidate();
                EventHandler h = SelectedChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
        }

        public Rectangle ItemRect(int index) { return new Rectangle(0, index * Kit.RowH, Width, Kit.RowH); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            int i = e.Y / Kit.RowH;
            if (i >= 0 && i < items.Length) SelectedIndex = i;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int i = e.Y / Kit.RowH;
            if (i < 0 || i >= items.Length) i = -1;
            if (i != hoverIndex) { hoverIndex = i; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
            base.OnMouseLeave(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = ItemRect(i);
                bool on = i == selected;
                if (on) Kit.FillRect(g, 0, r.Top + 6, 2, r.Height - 12, p.Ink);
                Font f = on ? Theme.FontBodySemi : Theme.FontBodyMedium;
                Kit.DrawAt(g, Kit.Fit(items[i], f, Math.Max(1, Width - TextX)), f, on || i == hoverIndex ? p.Ink : p.Dim,
                           TextX, Kit.Baseline(r.Top, r.Height, f));
            }
        }
    }
}
