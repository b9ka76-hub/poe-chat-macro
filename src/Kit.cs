// The redesign's layout kit: the ONLY way page builders place controls.
// Contract: docs/REDESIGN.md section 4 (tokens, metrics) and docs/redesign/KIT.md (this API).
//
// Every coordinate a page passes in is relative to the panel it builds into. A row is RowH (28) tall
// and its top is the y you pass; a helper centres whatever it draws inside that row. Labels sit LEFT
// of their control on the same row. Nothing here stretches to fill leftover space.
//
// FOUNDATION STUB: the signatures below are frozen for the sprint; the bodies are deliberately plain
// and the kit agent refines how things look. Do not change a signature without the coordinator.

using System;
using System.Collections.Generic;
using System.Drawing;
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

        private const TextFormatFlags Measure =
            TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;

        public static int TextW(string s, Font f)
        {
            return TextRenderer.MeasureText(s ?? "", f, new Size(int.MaxValue, int.MaxValue), Measure).Width;
        }

        public static int Right(Control c) { return c.Left + c.Width; }
        public static int Bottom(Control c) { return c.Top + c.Height; }

        // ------------------------------------------------------------------ text

        private static Label MakeLabel(Control parent, string text, Font f, Color c, int x, int y, int w, int h,
                                       ContentAlignment align)
        {
            var l = new Label
            {
                Text = text ?? "",
                Font = f,
                ForeColor = c,
                BackColor = Color.Transparent,
                AutoSize = false,
                UseMnemonic = false,
                TextAlign = align,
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
            return MakeLabel(parent, text, Theme.FontHead, Theme.P.Ink, x, y, 0, HeadH, ContentAlignment.MiddleLeft);
        }

        /// <summary>The label of a control on the same row: 9 pt Medium Dim, centred in the 28 px row whose top is y.</summary>
        public static Label Caption(Control parent, string text, int x, int y)
        {
            return MakeLabel(parent, text, Theme.FontBodyMedium, Theme.P.Dim, x, y, 0, RowH, ContentAlignment.MiddleLeft);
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
            return MakeLabel(parent, text, Theme.FontBody, Theme.P.Ink, x, y, w, RowH, ContentAlignment.MiddleLeft);
        }

        /// <summary>Prose the program writes (a status note that can grow to several lines): 9 pt Medium Dim,
        /// wraps inside w; h is its height now - the caller may grow it.</summary>
        public static Label Note(Control parent, string text, int x, int y, int w, int h)
        {
            return MakeLabel(parent, text, Theme.FontBodyMedium, Theme.P.Dim, x, y, w, h, ContentAlignment.TopLeft);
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
            c.Size = new Size(CheckGlyphW + TextW(caption, Theme.FontBody) + 2, CheckH);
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

        public static int ButtonW(string caption, KitButton kind)
        {
            return TextW(caption, Theme.FontBodyMedium) + (kind == KitButton.Text ? 16 : 24);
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

        /// <summary>A "?" badge 6 px to the right of 'after' (a check box, a caption, a head), vertically centred on it.
        /// The help text is shown in a bubble on hover - existing help texts are kept verbatim.</summary>
        public static HelpBadge Help(Control parent, Control after, string help, int bubbleW)
        {
            var b = new HelpBadge { Help = help ?? "", BubbleWidth = bubbleW };
            b.Location = new Point(Right(after) + 6, after.Top + (after.Height - b.Height) / 2);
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
    }

    /// <summary>Words and digits on one line. Words: Theme.FontBodyMedium, Dim. Digits: Theme.FontDigits, Ledger.</summary>
    internal sealed class ReadoutView : Control
    {
        private string[] parts = new string[0];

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
                if (w > 0) w += i % 2 == 0 ? 12 : 5;
                w += Kit.TextW(parts[i], f);
            }
            return w + 2;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the kit agent sets the baseline and spacing.
            int x = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                if (string.IsNullOrEmpty(parts[i])) continue;
                bool digits = i % 2 == 1;
                Font f = digits ? Theme.FontDigits : Theme.FontBodyMedium;
                if (x > 0) x += digits ? 5 : 12;
                Theme.DrawText(e.Graphics, parts[i], f, new Rectangle(x, 0, Width - x, Height),
                               digits ? Theme.P.Ledger : Theme.P.Dim, false);
                x += Kit.TextW(parts[i], f);
            }
        }
    }

    /// <summary>A segmented switch: a Well track, the active item Raised + LineHi, SemiBold.</summary>
    internal sealed class ShadSegmented : Control
    {
        private readonly string[] items;
        private int selected;

        public event EventHandler SelectedChanged;

        public ShadSegmented(params string[] items)
        {
            this.items = items ?? new string[0];
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            Height = Kit.RowH;
            int w = 4;
            foreach (string s in this.items) w += Kit.TextW(s, Theme.FontBodySemi) + 32;
            Width = w;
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

        /// <summary>The item's rectangle in control coordinates.</summary>
        public Rectangle ItemRect(int index)
        {
            int x = 2;
            for (int i = 0; i < items.Length; i++)
            {
                int w = Kit.TextW(items[i], Theme.FontBodySemi) + 32;
                if (i == index) return new Rectangle(x, 2, w, Height - 4);
                x += w;
            }
            return Rectangle.Empty;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            for (int i = 0; i < items.Length; i++)
                if (ItemRect(i).Contains(e.Location)) { SelectedIndex = i; return; }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the kit agent owns the look.
            Graphics g = e.Graphics;
            Theme.Smooth(g);
            Theme.FillRound(g, ClientRectangle, Kit.Radius, Theme.P.Well);
            Theme.DrawRound(g, ClientRectangle, Kit.Radius, Theme.P.Line, 1);
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = ItemRect(i);
                bool on = i == selected;
                if (on)
                {
                    Theme.FillRound(g, r, Kit.Radius - 1, Theme.P.Raised);
                    Theme.DrawRound(g, r, Kit.Radius - 1, Theme.P.LineHi, 1);
                }
                Theme.DrawText(g, items[i], on ? Theme.FontBodySemi : Theme.FontBodyMedium, r,
                               on ? Theme.P.Ink : Theme.P.Dim, true);
            }
        }
    }

    /// <summary>The Settings section list: one 28 px row per item; the active one SemiBold Ink with a 2 px Ink bar
    /// at its left edge, the rest Medium Dim.</summary>
    internal sealed class NavList : Control
    {
        private readonly string[] items;
        private int selected;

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

        protected override void OnPaint(PaintEventArgs e)
        {
            // STUB paint: the kit agent owns the look.
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = ItemRect(i);
                bool on = i == selected;
                if (on)
                    using (var b = new SolidBrush(Theme.P.Ink)) e.Graphics.FillRectangle(b, 0, r.Top + 6, 2, r.Height - 12);
                Theme.DrawText(e.Graphics, items[i], on ? Theme.FontBodySemi : Theme.FontBodyMedium,
                               new Rectangle(12, r.Top, r.Width - 12, r.Height), on ? Theme.P.Ink : Theme.P.Dim, false);
            }
        }
    }
}
