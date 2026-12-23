// The controls kit, owner-drawn, no third-party dependency. Contract: docs/REDESIGN.md sections 4 and 9;
// pixels: tools/mock/Mock.cs; the page authors' manual: docs/redesign/KIT.md.
//
// Every shape and glyph goes through the Kit drawing primitives (Kit.cs), which are the mock's own: strokes
// on half-pixel centres so a 1 px line is one crisp row of pixels, text placed by its BASELINE (cap height
// centred in the box) through TextRenderer - WinForms' own VerticalCenter centres the line box and reads high.
// Colours come only from Theme.P's redesign tokens, faces only from the Theme.Font* roles.
// Hover and focus are a step, never a hue: a stroke goes Line -> LineHi, a text button's caption Dim -> Ink.
// Raised is never a hover colour. The class names (Shad*) stay: the tests compile against them.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal enum ShadVariant { Primary, Secondary, Outline, Ghost, Destructive }

    // ------------------------------------------------------------------ card

    // A recessed area: Well, no stroke (REDESIGN.md section 9, "Pane"). DrawBorder adds a 1 px Line.
    internal sealed class ShadCard : Panel
    {
        /// <summary>Capped at Kit.Radius (3).</summary>
        public int Radius = Kit.Radius;
        public bool DrawBorder = false;

        public ShadCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width, Height);
            int rad = Kit.ClampRadius(Radius);
            Kit.FillRound(e.Graphics, r, rad, Theme.P.Well);
            if (DrawBorder) Kit.StrokeRound(e.Graphics, r, rad, Theme.P.Line);
            base.OnPaint(e);
        }
    }

    // ---------------------------------------------------------------- button

    // One control, five looks (REDESIGN.md section 9 and the sprint's decisions):
    //   Outline      quiet: no fill, 1 px LineHi, Ink Medium - the default action
    //   Ghost        text: no box, Dim Medium, Ink under the cursor; TextColor replaces Dim (Faint / Ink chips)
    //   Secondary    the lever: Raised fill + 1 px LineHi, Ink SemiBold
    //   Primary      the LIT lever: Live fill, OnLive Medium - dark text on Live gets fatter under ClearType, so
    //                it drops one weight. It stays lit while disabled: Start is disabled exactly while it runs.
    //   Destructive  quiet: there is no red.
    // Disabled (all but Primary): 1 px Line (no box for Ghost), Faint. A quiet box already rests on LineHi, so
    // it has no hover step (Raised is never a hover colour); a press moves the content down 1 px.
    // Content, centred as one group: Glyph (8 px) + 8 + caption + 8 + Hint (FontSmall). A transport glyph
    // (Play / Stop) makes the caption SemiBold like the lever beside it (Mock.cs Rail()).
    internal sealed class ShadButton : Control
    {
        public ShadVariant Variant = ShadVariant.Primary;
        // ---- redesign (docs/REDESIGN.md section 9). Variant meaning from here on:
        //   Outline = quiet, Ghost = text, Secondary = the lever, Primary = the LIT lever (Live), Destructive = quiet.
        /// <summary>Drawn before the caption: Play / Stop on the rail, a chevron on the collapse button.</summary>
        public ButtonGlyph Glyph = ButtonGlyph.None;
        /// <summary>A hotkey hint drawn after the caption in a smaller face ("F8"); "" = none.</summary>
        public string Hint = "";
        /// <summary>Caption colour override; Color.Empty = the variant's own colour.</summary>
        public Color TextColor = Color.Empty;
        /// <summary>Hint colour override (Fault while the hotkey could not be registered); Color.Empty = the
        /// variant's own (Dim; Faint when disabled; an OnLive/Live mix on the lit lever).</summary>
        public Color HintColor = Color.Empty;
        /// <summary>Corner radius, capped at Kit.Radius (3): the contract has no rounder box.</summary>
        public int Radius = Kit.Radius;

        public const int GlyphGap = 8;     // glyph -> caption -> hint

        private bool hover;
        private bool pressed;

        public ShadButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Theme.ControlHeight;
            Font = Theme.FontBodyMedium;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        private bool Transport { get { return Glyph == ButtonGlyph.Play || Glyph == ButtonGlyph.Stop; } }

        /// <summary>The face the caption is drawn in.</summary>
        public Font CaptionFont
        {
            get
            {
                if (Variant == ShadVariant.Primary) return Theme.FontBodyMedium;
                if (Variant == ShadVariant.Secondary || Transport) return Theme.FontBodySemi;
                return Font ?? Theme.FontBodyMedium;
            }
        }

        private void Look(out Color fill, out Color stroke, out Color fore, out Color hint)
        {
            Palette p = Theme.P;
            fill = Color.Empty;
            stroke = Color.Empty;
            if (Variant == ShadVariant.Primary)
            {
                fill = p.Live;
                fore = p.OnLive;
                hint = Kit.Mix(p.OnLive, p.Live, 0.45);
            }
            else if (!Enabled)
            {
                if (Variant != ShadVariant.Ghost) stroke = p.Line;
                fore = p.Faint;
                hint = p.Faint;
            }
            else if (Variant == ShadVariant.Secondary)
            {
                fill = p.Raised;
                stroke = p.LineHi;
                fore = TextColor.IsEmpty ? p.Ink : TextColor;
                hint = p.Dim;
            }
            else if (Variant == ShadVariant.Ghost)
            {
                Color rest = TextColor.IsEmpty ? p.Dim : TextColor;
                bool quiet = rest.ToArgb() == p.Dim.ToArgb() || rest.ToArgb() == p.Faint.ToArgb();
                fore = hover && quiet ? p.Ink : rest;
                hint = p.Dim;
            }
            else
            {
                stroke = p.LineHi;
                fore = TextColor.IsEmpty ? p.Ink : TextColor;
                hint = p.Dim;
            }
            if (!HintColor.IsEmpty) hint = HintColor;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Color fill, stroke, fore, hint;
            Look(out fill, out stroke, out fore, out hint);

            var box = new Rectangle(0, 0, Width, Height);
            int rad = Kit.ClampRadius(Radius);
            if (!fill.IsEmpty) Kit.FillRound(g, box, rad, fill);
            if (!stroke.IsEmpty) Kit.StrokeRound(g, box, rad, stroke);

            Font cf = CaptionFont;
            Font hf = Theme.FontSmall;
            string cap = Text ?? "";
            string hk = Hint ?? "";
            bool glyph = Glyph != ButtonGlyph.None;
            int capW = cap.Length > 0 ? Kit.TextW(cap, cf) : 0;
            int hintW = hk.Length > 0 ? Kit.TextW(hk, hf) : 0;

            int w = glyph ? Kit.GlyphW : 0;
            if (capW > 0) w += (w > 0 ? GlyphGap : 0) + capW;
            if (hintW > 0) w += (w > 0 ? GlyphGap : 0) + hintW;

            int dy = pressed && Enabled ? 1 : 0;       // the press moves the content, never the box
            int x = (Width - w) / 2;
            if (glyph)
            {
                Kit.DrawGlyph(g, Glyph, x, Height / 2f + dy, fore);
                x += Kit.GlyphW + GlyphGap;
            }
            if (capW > 0)
            {
                Kit.DrawAt(g, cap, cf, fore, x, Kit.Baseline(dy, Height, cf));
                x += capW + GlyphGap;
            }
            if (hintW > 0) Kit.DrawAt(g, hk, hf, hint, x, Kit.Baseline(dy, Height, hf));
        }
    }

    // ----------------------------------------------------------------- input

    // A field: Well, 1 px Line, radius 3; hover and focus step the stroke to LineHi. A read-only pane has no
    // stroke. Text: FontBody Ink, or FontStamp for a mono box (templates, step lists, the decision log).
    // A single-line box puts its text on the row's baseline 8 px in; a pane starts its text 10 px in and 6 px
    // down (8 for a 9.5 pt face), so the first line lands where the mock's panes put it.
    // The placeholder is drawn by the kit - Faint, FontBodyMedium - on single-line AND multi-line boxes: the
    // native cue banner is grey, in the box's own face, and does nothing at all on a multi-line box.
    internal class ShadInput : Panel
    {
        public readonly TextBox Inner = new CueBox();
        private bool focused;
        private bool hover;

        // Whether the content is code is NOT the same question as whether the box is
        // multiline. The multiline flag used to decide both, so the message pool - a
        // paragraph of Russian sales copy - rendered in a monospace face and read
        // badly. Monospace is now opt-in, for the fields that are genuinely columnar
        // or command-shaped (step/delay editor, the decision log).
        public readonly bool Monospace;

        public ShadInput(bool multiline) : this(multiline, false) { }

        public ShadInput(bool multiline, bool monospace)
        {
            Monospace = monospace;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;

            Inner.BorderStyle = BorderStyle.None;
            Inner.Multiline = multiline;
            Inner.ScrollBars = ScrollBars.None;   // native scrollbar renders light on a dark card
            Inner.WordWrap = multiline;
            Inner.Font = monospace ? Theme.FontStamp : Theme.FontBody;
            Inner.BackColor = Theme.P.Well;
            Inner.ForeColor = Theme.P.Ink;
            Inner.GotFocus += delegate { focused = true; Invalidate(); };
            Inner.LostFocus += delegate { focused = false; Invalidate(); };
            Inner.MouseEnter += delegate { TrackHover(); };
            Inner.MouseLeave += delegate { TrackHover(); };
            Inner.FontChanged += delegate { PerformLayout(); Invalidate(); };
            Inner.ReadOnlyChanged += delegate { Invalidate(); };
            Controls.Add(Inner);

            if (!multiline) Height = Theme.ControlHeight;
        }

        public override string Text
        {
            get { return Inner.Text; }
            set { Inner.Text = value; }
        }

        /// <summary>A hint shown while the box is empty, Faint in FontBodyMedium, where the first character goes.
        /// Works on a pane too, so an empty pane can say what will appear in it.</summary>
        public void SetPlaceholder(string hint)
        {
            var cue = Inner as CueBox;
            if (cue != null) cue.Cue = hint;
        }

        /// <summary>The placeholder, "" for none.</summary>
        public string Placeholder
        {
            get { var cue = Inner as CueBox; return cue != null ? cue.Cue : ""; }
        }

        private void TrackHover()
        {
            bool h = IsHandleCreated && ClientRectangle.Contains(PointToClient(Control.MousePosition));
            if (h == hover) return;
            hover = h;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { TrackHover(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { TrackHover(); base.OnMouseLeave(e); }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Inner.Multiline)
            {
                int top = Inner.Font.SizeInPoints >= 9.5f ? 8 : 6;
                Inner.SetBounds(10, top, Math.Max(10, Width - 20), Math.Max(10, Height - top - 6));
            }
            else
            {
                int top = Kit.Baseline(0, Height, Inner.Font) - Kit.Ascent(Inner.Font);
                Inner.SetBounds(8, Math.Max(0, top), Math.Max(10, Width - 16), Inner.PreferredHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width, Height);
            Kit.FillRound(e.Graphics, r, Kit.Radius, Theme.P.Well);
            if (!Inner.ReadOnly)
                Kit.StrokeRound(e.Graphics, r, Kit.Radius, focused || hover ? Theme.P.LineHi : Theme.P.Line);
            base.OnPaint(e);
        }
    }

    // The TextBox inside a ShadInput: it paints its own placeholder after the native paint, on the screen
    // (WM_PAINT) and into a print (WM_PRINTCLIENT, which PrintWindow and DrawToBitmap use).
    internal sealed class CueBox : TextBox
    {
        private const int WM_PAINT = 0x000F;
        private const int WM_PRINTCLIENT = 0x0318;
        private const int EM_GETRECT = 0x00B2;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT { public int Left, Top, Right, Bottom; }

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, ref RECT lParam);

        private string cue = "";

        public string Cue
        {
            get { return cue; }
            set
            {
                cue = value ?? "";
                if (IsHandleCreated) Invalidate();
            }
        }

        protected override void OnTextChanged(EventArgs e)
        {
            base.OnTextChanged(e);
            if (cue.Length > 0) Invalidate();   // the native paint after a keystroke only covers the new glyph
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            // The message test comes first: TextLength itself sends WM_GETTEXTLENGTH through this procedure.
            if (m.Msg != WM_PAINT && m.Msg != WM_PRINTCLIENT) return;
            if (cue.Length == 0 || TextLength > 0) return;
            try
            {
                if (m.Msg == WM_PAINT)
                    using (Graphics g = Graphics.FromHwnd(Handle)) DrawCue(g);
                else if (m.WParam != IntPtr.Zero)
                    using (Graphics g = Graphics.FromHdc(m.WParam)) DrawCue(g);
            }
            catch { /* cosmetic only */ }
        }

        private void DrawCue(Graphics g)
        {
            var rc = new RECT();
            SendMessage(Handle, EM_GETRECT, IntPtr.Zero, ref rc);
            Font f = Theme.FontBodyMedium;
            int room = Math.Max(1, (rc.Right > rc.Left ? rc.Right : ClientSize.Width) - rc.Left);
            Kit.DrawAt(g, Kit.Fit(cue, f, room), f, Theme.P.Faint, rc.Left, rc.Top + Kit.Ascent(Font));
        }
    }

    // ------------------------------------------------------------ spin arrow

    // One half of a numeric's spinner: a small filled triangle, Faint, one step brighter (Dim) under the cursor.
    // The control is the hit area (the numeric's right 20 px, top or bottom half); the triangle is where the mock
    // puts it: 6 px wide, 4 px tall, its flat side 3 px from the field's middle.
    internal sealed class SpinArrow : Control
    {
        public bool Up;
        private bool hover;

        public SpinArrow(bool up)
        {
            Up = up;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(ShadNumeric.SpinW, 14);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            float cx = Width / 2f;
            Color c = hover && Enabled ? Theme.P.Dim : Theme.P.Faint;
            if (Up)
            {
                float flat = Height - 3f;
                Kit.Poly(e.Graphics, c, cx - 3, flat, cx + 3, flat, cx, flat - 4);
            }
            else
            {
                Kit.Poly(e.Graphics, c, cx - 3, 3f, cx + 3, 3f, cx, 7f);
            }
        }
    }

    // --------------------------------------------------------------- numeric

    // A numeric field: Well, 1 px Line (LineHi on hover or focus), digits right-aligned in FontDigits Ledger
    // ending 20 px from the right edge, two small Faint spinner triangles in that last 20 px (Mock.cs Numeric()).
    // Disabled: the resting stroke and Faint digits, like every other control in the kit.
    internal sealed class ShadNumeric : Panel
    {
        private readonly TextBox box = new TextBox();
        private readonly SpinArrow up = new SpinArrow(true);
        private readonly SpinArrow down = new SpinArrow(false);
        private bool focused;
        private bool hover;

        // The last text that READ as a number, clamped. An empty box is not a number and not a value: while
        // the box holds anything that does not parse, this is what the field is worth and what it reports.
        // Zero until the first commit, which every field in the program gets at build time (Kit.Numeric is
        // always followed by `.Value = `), and which the clamp in the getter turns into Minimum anyway.
        private int committed;

        public const int SpinW = 20;   // the spinner column at the right edge

        public event EventHandler ValueChanged;

        public int Minimum = 0;
        public int Maximum = 999999;
        public int Step = 1;

        public ShadNumeric()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
            Height = Theme.ControlHeight;
            Width = 110;

            box.BorderStyle = BorderStyle.None;
            box.Font = Theme.FontDigits;
            box.TextAlign = HorizontalAlignment.Right;
            box.BackColor = Theme.P.Well;
            box.ForeColor = Theme.P.Ledger;
            box.GotFocus += delegate { focused = true; Invalidate(); };
            box.LostFocus += delegate { focused = false; Clamp(); Invalidate(); };
            box.KeyPress += OnKeyPress;
            box.TextChanged += OnTyped;
            box.MouseWheel += OnWheel;
            box.MouseEnter += delegate { TrackHover(); };
            box.MouseLeave += delegate { TrackHover(); };
            Controls.Add(box);

            up.Click += delegate { Value = Value + Step; };
            down.Click += delegate { Value = Value - Step; };
            up.MouseEnter += delegate { TrackHover(); };
            up.MouseLeave += delegate { TrackHover(); };
            down.MouseEnter += delegate { TrackHover(); };
            down.MouseLeave += delegate { TrackHover(); };
            Controls.Add(up);
            Controls.Add(down);
        }

        private void OnWheel(object sender, MouseEventArgs e)
        {
            Value = Value + (e.Delta > 0 ? Step : -Step);
        }

        // A keystroke becomes a VALUE only once the box reads as one. Select-all and Delete - which is how a
        // number is RETYPED - used to commit Minimum at once: clearing "Party slots" told the engine Slots=1
        // while the caret was still in the box, and one screen read in that gap took the party for full for
        // the rest of the round (window review, finding 9). An empty box is not 1 and not 0: it is nothing
        // yet, so the field keeps the last number it committed and says nothing until a digit is there. What
        // puts that number back on screen is LostFocus -> Clamp, which is unchanged.
        private void OnTyped(object sender, EventArgs e)
        {
            int v;
            if (!int.TryParse(box.Text.Trim(), out v)) return;
            v = Clamped(v);
            if (v == committed) return;
            committed = v;
            if (ValueChanged != null) ValueChanged(this, EventArgs.Empty);
        }

        private static void OnKeyPress(object sender, KeyPressEventArgs e)
        {
            if (!char.IsControl(e.KeyChar) && !char.IsDigit(e.KeyChar) && e.KeyChar != '-')
                e.Handled = true;
        }

        public int Value
        {
            get
            {
                int v;
                if (!int.TryParse(box.Text.Trim(), out v)) return Clamped(committed);
                return Clamped(v);
            }
            set
            {
                // The text is what commits: writing it raises TextChanged, OnTyped reads the number back out
                // of it, and only then does the field say it changed. Setting `committed` here as well would
                // silence the spinner and the wheel, whose only road to ValueChanged is this setter.
                box.Text = Clamped(value).ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private int Clamped(int v) { return Math.Max(Minimum, Math.Min(Maximum, v)); }

        /// <summary>What LostFocus does: the number the field is worth, written back into the box - so a box
        /// he emptied and left shows the value the program is really using, not an empty field.</summary>
        internal void Clamp() { Value = Value; }

        private void TrackHover()
        {
            bool h = IsHandleCreated && ClientRectangle.Contains(PointToClient(Control.MousePosition));
            if (h == hover) return;
            hover = h;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { TrackHover(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { TrackHover(); base.OnMouseLeave(e); }

        // The digits are this field's only text, so they are what says it is off - every other control in the
        // kit dims explicitly (ShadButton.Look, ShadCheck.OnPaint, HotkeyBox.OnPaint), and without this the
        // minutes box of a clear "Start the next round after leaving" painted EXACTLY like a field he could
        // type in, down to the colour of the digits: he clicked, no caret came up, and nothing said why
        // (window review, finding 40).
        protected override void OnEnabledChanged(EventArgs e)
        {
            box.ForeColor = Enabled ? Theme.P.Ledger : Theme.P.Faint;
            Invalidate();
            base.OnEnabledChanged(e);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int top = Kit.Baseline(0, Height, box.Font) - Kit.Ascent(box.Font);
            box.SetBounds(8, Math.Max(0, top), Math.Max(10, Width - 8 - SpinW), box.PreferredHeight);
            int half = Height / 2;
            up.SetBounds(Width - SpinW, 0, SpinW, half);
            down.SetBounds(Width - SpinW, half, SpinW, Height - half);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var r = new Rectangle(0, 0, Width, Height);
            Kit.FillRound(e.Graphics, r, Kit.Radius, Theme.P.Well);
            // "Pressable" is the only thing LineHi ever says. A field disabled while the cursor was over it
            // keeps hover == true (nothing sends a leave to a control that has just gone deaf), so the test
            // is Enabled first.
            Kit.StrokeRound(e.Graphics, r, Kit.Radius,
                Enabled && (focused || hover) ? Theme.P.LineHi : Theme.P.Line);
            base.OnPaint(e);
        }
    }

    // -------------------------------------------------------------- checkbox

    // A 14 px box, radius 2: off = Well + Line, on = Raised + LineHi with an Ink tick; the caption 8 px after the
    // box in the control's Font (FontBody) Ink, on the row's baseline (Mock.cs Check()). Hover steps an off box's
    // stroke to LineHi. Disabled: Line stroke, a Faint tick and a Faint caption in FontBodyMedium.
    internal sealed class ShadCheck : Control
    {
        public const int Box = 14;
        public const int TextX = Box + 8;      // = Kit.CheckGlyphW

        private bool hover;
        private bool isChecked;

        // A real property, not a field: `box.Checked = false` from code has to reach the handler behind the
        // box, or a box the program itself clears is drawn, changed and heard by nobody (the automatic
        // handover went on reading the screen after the box was cleared, because nothing downstream ran).
        // Only a CHANGE raises it, so putting a value back that is already there fires nothing - which is
        // what every "put the controls back in step" pass in the program relies on.
        public bool Checked
        {
            get { return isChecked; }
            set
            {
                if (isChecked == value) return;
                isChecked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        // The ONE way to set the box without its handler, for the single place that needs a box which only
        // SHOWS ticked: tests\OverlayFeedTests.cs Untick, where a real log-reading thread runs underneath
        // and the auto-invite must never actually come on. Nothing in src\ uses this - a quiet set is how
        // the bug above got in, so it stays a named exception rather than the default.
        internal void SetCheckedQuietly(bool value)
        {
            if (isChecked == value) return;
            isChecked = value;
            Invalidate();
        }

        public event EventHandler CheckedChanged;

        public ShadCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.FontBody;
            Height = 22;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnTextChanged(EventArgs e) { Invalidate(); base.OnTextChanged(e); }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;   // the property raises CheckedChanged and repaints
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            int by = (Height - Box) / 2;
            var box = new Rectangle(0, by, Box, Box);

            Kit.FillRound(g, box, 2, Checked ? p.Raised : p.Well);
            Color stroke = !Enabled ? p.Line : (Checked || hover ? p.LineHi : p.Line);
            Kit.StrokeRound(g, box, 2, stroke);
            if (Checked)
            {
                Color tick = Enabled ? p.Ink : p.Faint;
                Kit.Seg(g, 3.5f, by + 7.2f, 6f, by + 9.8f, tick, 1.5f);
                Kit.Seg(g, 6f, by + 9.8f, 10.5f, by + 4.4f, tick, 1.5f);
            }

            string s = Text ?? "";
            if (s.Length == 0) return;
            Font f = Enabled ? (Font ?? Theme.FontBody) : Theme.FontBodyMedium;
            Kit.DrawAt(g, s, f, Enabled ? p.Ink : p.Faint, TextX, Kit.Baseline(0, Height, f));
        }
    }

    // -------------------------------------------------------------- hotkey

    // Captures a key combination for a global hotkey - modifiers plus one key,
    // e.g. Keys.Control | Keys.Shift | Keys.NumPad5. It only READS what the user
    // presses - RegisterHotKey lives in Program.cs, which takes the two parts
    // from ModifiersOf/VirtualKeyOf. Draws like ShadInput so a row of these sits
    // level with the rest of the form.
    internal sealed class HotkeyBox : Control
    {
        // Keys has no flag for the Windows key, so we park one in the unused bit
        // right above Keys.Alt (0x40000). It stays inside the Keys.Modifiers mask,
        // so Keys.KeyCode / Keys.Modifiers keep splitting a value correctly.
        public const Keys WinModifier = (Keys)0x00080000;

        // RegisterHotKey's fsModifiers bits.
        private const uint ModAlt = 0x1;
        private const uint ModControl = 0x2;
        private const uint ModShift = 0x4;
        private const uint ModWin = 0x8;

        private const Keys AllModifiers = Keys.Control | Keys.Alt | Keys.Shift | WinModifier;

        private Keys key;
        private bool capturing;
        private bool hover;
        private Keys heldMods;      // modifiers held down during the current capture
        private bool winHeld;       // Keys gives no Win state, so track it by hand

        public event EventHandler KeyChanged;

        public HotkeyBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Font = Theme.FontSmMedium;
            Height = Theme.ControlHeight;
            Width = 92;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        // Modifier flags OR-ed with the key code, as WinForms encodes a shortcut.
        public Keys Key
        {
            get { return key; }
            set
            {
                if (value == key) return;
                key = value;
                Invalidate();
                if (KeyChanged != null) KeyChanged(this, EventArgs.Empty);
            }
        }

        public bool Capturing { get { return capturing; } }

        // Short display string for a whole combination, modifiers first in a
        // stable order: "F8", "Num 3", "Ctrl+Shift+F8", "Alt+Num 5", "Win+1".
        public static string KeyName(Keys k)
        {
            Keys code = k & Keys.KeyCode;
            Keys mods = k & AllModifiers;
            if (code == Keys.None && mods == Keys.None) return "None";

            string s = "";
            if ((mods & Keys.Control) == Keys.Control) s += "Ctrl+";
            if ((mods & Keys.Alt) == Keys.Alt) s += "Alt+";
            if ((mods & Keys.Shift) == Keys.Shift) s += "Shift+";
            if ((mods & WinModifier) == WinModifier) s += "Win+";
            if (code == Keys.None) return s.Substring(0, s.Length - 1);
            return s + BaseKeyName(code);
        }

        // RegisterHotKey's fsModifiers for a combination: MOD_ALT 1, MOD_CONTROL 2,
        // MOD_SHIFT 4, MOD_WIN 8, OR-ed together.
        public static uint ModifiersOf(Keys k)
        {
            uint m = 0;
            if ((k & Keys.Alt) == Keys.Alt) m |= ModAlt;
            if ((k & Keys.Control) == Keys.Control) m |= ModControl;
            if ((k & Keys.Shift) == Keys.Shift) m |= ModShift;
            if ((k & WinModifier) == WinModifier) m |= ModWin;
            return m;
        }

        // RegisterHotKey's vk: the key code on its own, modifiers stripped.
        public static uint VirtualKeyOf(Keys k)
        {
            return (uint)(k & Keys.KeyCode);
        }

        // Short display string for the key code alone: "F8", "A", "7", "Num 3".
        private static string BaseKeyName(Keys k)
        {
            k &= Keys.KeyCode;
            if (k == Keys.None) return "None";
            if (k >= Keys.F1 && k <= Keys.F24) return "F" + (k - Keys.F1 + 1);
            if (k >= Keys.D0 && k <= Keys.D9) return ((char)('0' + (k - Keys.D0))).ToString();
            if (k >= Keys.A && k <= Keys.Z) return ((char)('A' + (k - Keys.A))).ToString();
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return "Num " + (k - Keys.NumPad0);
            switch (k)
            {
                case Keys.Multiply: return "Num *";
                case Keys.Add: return "Num +";
                case Keys.Subtract: return "Num -";
                case Keys.Divide: return "Num /";
                case Keys.Decimal: return "Num .";
                case Keys.PageUp: return "PgUp";       // ToString() says "Prior"
                case Keys.PageDown: return "PgDn";     // ToString() says "Next"
                default: return k.ToString();
            }
        }

        // A pure modifier press never ends the capture - it only updates what the
        // box shows, so the user sees "Ctrl+Alt+..." build up before the real key.
        private static bool IsModifierOnly(Keys k)
        {
            switch (k)
            {
                case Keys.ShiftKey:
                case Keys.LShiftKey:
                case Keys.RShiftKey:
                case Keys.ControlKey:
                case Keys.LControlKey:
                case Keys.RControlKey:
                case Keys.Menu:
                case Keys.LMenu:
                case Keys.RMenu:
                case Keys.LWin:
                case Keys.RWin:
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsWinKey(Keys k)
        {
            return k == Keys.LWin || k == Keys.RWin;
        }

        private static bool IsBindable(Keys k)
        {
            if (k >= Keys.F1 && k <= Keys.F24) return true;
            if (k >= Keys.D0 && k <= Keys.D9) return true;
            if (k >= Keys.A && k <= Keys.Z) return true;
            if (k >= Keys.NumPad0 && k <= Keys.NumPad9) return true;
            switch (k)
            {
                case Keys.Multiply:
                case Keys.Add:
                case Keys.Subtract:
                case Keys.Divide:
                case Keys.Decimal:
                case Keys.Insert:
                case Keys.Delete:
                case Keys.Home:
                case Keys.End:
                case Keys.PageUp:
                case Keys.PageDown:
                case Keys.Left:
                case Keys.Right:
                case Keys.Up:
                case Keys.Down:
                    return true;
                default:
                    return false;
            }
        }

        public void BeginCapture()
        {
            if (capturing) return;
            capturing = true;
            winHeld = false;
            heldMods = ModifierKeys & AllModifiers;   // modifiers already down when asked
            Focus();
            Invalidate();
        }

        public void CancelCapture()
        {
            if (!capturing) return;
            capturing = false;
            winHeld = false;
            heldMods = Keys.None;
            Invalidate();
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { CancelCapture(); base.OnLostFocus(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left) BeginCapture();
            base.OnMouseDown(e);
        }

        // Without this the form swallows arrows and F-keys before OnKeyDown.
        protected override bool IsInputKey(Keys keyData) { return true; }

        // IsInputKey does not cover Tab, Alt combinations or F10, which the
        // dialog/menu machinery claims first - intercept them while capturing.
        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            if (capturing && Consume(keyData)) return true;
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (capturing && Consume(e.KeyData))
            {
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        // Releasing a modifier mid-capture takes it back off the display.
        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (capturing && IsModifierOnly(e.KeyCode))
            {
                if (IsWinKey(e.KeyCode)) winHeld = false;
                SetHeldMods(ModifierKeys);
                e.Handled = true;
                e.SuppressKeyPress = true;
            }
            base.OnKeyUp(e);
        }

        // Keys carries no Win flag, so the tracked Win state is folded in here.
        private void SetHeldMods(Keys mods)
        {
            Keys next = mods & (Keys.Control | Keys.Alt | Keys.Shift);
            if (winHeld) next |= WinModifier;
            if (next == heldMods) return;
            heldMods = next;
            Invalidate();
        }

        // Returns true when the press was dealt with by the capture. keyData is the
        // full value - key code plus the Ctrl/Alt/Shift flags WinForms put on it.
        private bool Consume(Keys keyData)
        {
            Keys code = keyData & Keys.KeyCode;
            if (IsWinKey(code)) winHeld = true;
            SetHeldMods(keyData);

            // Escape only cancels on its own; with a modifier down it is ignored.
            if (code == Keys.Escape && heldMods == Keys.None) { CancelCapture(); return true; }
            if (IsModifierOnly(code)) return true;          // stay in capture, display updated
            if (!IsBindable(code)) return true;             // ignore, stay in capture

            Keys combo = heldMods | code;
            capturing = false;
            winHeld = false;
            heldMods = Keys.None;
            Key = combo;
            Invalidate();                                   // Key setter skips a no-op change
            return true;
        }

        // A field like ShadInput: Well, 1 px Line, LineHi on hover, focus and while capturing. The combination
        // in FontBody Ink at the field's text inset; "None" (unbound) Faint and the capture prompt Dim, both in
        // FontBodyMedium.
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            var r = new Rectangle(0, 0, Width, Height);
            Kit.FillRound(g, r, Kit.Radius, p.Well);
            Kit.StrokeRound(g, r, Kit.Radius, capturing || Focused || hover ? p.LineHi : p.Line);

            string label;
            Font f;
            Color fore;
            if (capturing)
            {
                label = heldMods == Keys.None ? "Press a key..." : KeyName(heldMods) + "+...";
                f = Theme.FontBodyMedium;
                fore = p.Dim;
            }
            else if (key == Keys.None)
            {
                label = KeyName(key);
                f = Theme.FontBodyMedium;
                fore = p.Faint;
            }
            else
            {
                label = KeyName(key);
                f = Enabled ? Theme.FontBody : Theme.FontBodyMedium;
                fore = Enabled ? p.Ink : p.Faint;
            }
            Kit.DrawAt(g, Kit.Fit(label, f, Math.Max(1, Width - 16)), f, fore, 8, Kit.Baseline(0, Height, f));
        }
    }

    // ------------------------------------------------------------------ tabs

    // Text tabs in the chrome row (docs/REDESIGN.md section 5.1, Mock.cs Chrome()): the active one SemiBold Ink with a
    // 2 px Ink underline on the bottom edge, the rest Medium Dim, hover Ink. No box, no fill: the strip sits on the
    // title bar. Each tab is as wide as its caption in the ACTIVE face, so switching never moves a neighbour.
    // The screenshot harness and the tests reach the private field `items` and TabRect(int) by name: keep both.
    internal sealed class ShadTabs : Control
    {
        /// <summary>Space between two captions.</summary>
        public const int Gap = 22;

        private readonly string[] items;
        private int selected;
        private int hoverIndex = -1;

        public event EventHandler SelectedChanged;

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                if (value == selected || value < 0 || value >= items.Length) return;
                selected = value;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        public ShadTabs(params string[] tabs)
        {
            items = tabs ?? new string[0];
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.FontHead;
            Height = Kit.ChromeH;
        }

        /// <summary>The strip's natural width: every caption measured in the active face, Gap apart.</summary>
        public int PreferredWidth
        {
            get
            {
                int w = 0;
                for (int i = 0; i < items.Length; i++) w += (i > 0 ? Gap : 0) + CaptionW(items[i]);
                return w;
            }
        }

        private static int CaptionW(string caption) { return Kit.TextW(caption, Theme.FontHead); }

        /// <summary>Tab index's caption box, full height: what a click hits and what the underline spans.</summary>
        private Rectangle TabRect(int index)
        {
            int x = 0;
            for (int i = 0; i < items.Length; i++)
            {
                int w = CaptionW(items[i]);
                if (i == index) return new Rectangle(x, 0, w, Height);
                x += w + Gap;
            }
            return Rectangle.Empty;
        }

        private int HitTest(Point at)
        {
            for (int i = 0; i < items.Length; i++)
                if (TabRect(i).Contains(at)) return i;
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = HitTest(e.Location);
            Cursor = idx >= 0 ? Cursors.Hand : Cursors.Default;
            if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        // Between and beside the captions the strip is still the title row, and the title row drags the window.
        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left || HitTest(e.Location) >= 0) return;
            Form f = FindForm();
            if (f != null && f.IsHandleCreated) NativeDrag.Begin(f.Handle);
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            int idx = HitTest(e.Location);
            if (idx >= 0) SelectedIndex = idx;
            base.OnMouseClick(e);
        }

        // WinForms transparency shows the PARENT, never a sibling. The strip is a direct child of the form drawn
        // over the title bar (another child of the form), so where it overlaps the bar it paints what the bar
        // paints there: Ground. Anywhere else it stays transparent to its parent.
        protected override void OnPaintBackground(PaintEventArgs e)
        {
            if (OverTitleBar()) e.Graphics.Clear(Theme.P.Ground);
            else base.OnPaintBackground(e);
        }

        private bool OverTitleBar()
        {
            if (Parent == null) return false;
            foreach (Control c in Parent.Controls)
                if (c is ShadTitleBar && c.Visible && c.Bounds.Contains(Bounds)) return true;
            return false;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            int bl = BandPaint.Base(g, 0, Height, Theme.FontHead);   // the title's baseline (both 9.5 pt)
            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = TabRect(i);
                bool on = i == selected;
                BandPaint.T(g, items[i], on ? Theme.FontHead : Theme.FontTab, on || i == hoverIndex ? p.Ink : p.Dim, r.X, bl);
                if (on) BandPaint.Fill(g, r.X, Height - 2, r.Width, 2, p.Ink);
            }
        }
    }

    // ---------------------------------------------------------------- select

    // A combo box drawn like ShadInput. The drop-down lives in its own
    // borderless, owned Form - a child control added to the parent panel is
    // clipped by that panel and paints under its siblings, which is exactly
    // what a drop-down must not do.
    internal sealed class ShadSelect : Control
    {
        private const int RowHeight = 28;
        private const int MaxRows = 10;      // taller lists scroll on the wheel
        private const int PadX = 8;
        private const int ChevronW = 28;
        private const int Gap = 4;           // between the closed box and the popup

        private string[] items = new string[0];
        private int selected = -1;
        private string placeholder = "";
        private bool hover;
        private SelectPopup popup;
        private bool suppressReopen;         // see OnPopupDeactivated

        public event EventHandler SelectedChanged;

        public ShadSelect()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Font = Theme.FontBody;
            Height = Theme.ControlHeight;
            Width = 180;
            TabStop = true;
            Cursor = Cursors.Hand;
        }

        // ------------------------------------------------------------ items

        // Replaces the list. The popup is closed first - repainting a popup
        // against a list that moved under it is how this kind of control
        // throws. The selection survives only if the same text is still there.
        public void SetItems(string[] items)
        {
            ClosePopup();
            string keep = SelectedItem;
            this.items = items == null ? new string[0] : (string[])items.Clone();
            selected = IndexOf(keep);
            Invalidate();
            if (selected < 0 && keep.Length > 0 && SelectedChanged != null)
                SelectedChanged(this, EventArgs.Empty);
        }

        public string[] GetItems()
        {
            return (string[])items.Clone();
        }

        private int IndexOf(string text)
        {
            if (text == null || text.Length == 0) return -1;
            for (int i = 0; i < items.Length; i++)
                if (string.Equals(items[i], text, StringComparison.Ordinal)) return i;
            return -1;
        }

        // -------------------------------------------------------- selection

        public string SelectedItem
        {
            get { return selected >= 0 && selected < items.Length ? items[selected] : ""; }
            set
            {
                int i = IndexOf(value);
                if (i >= 0) SelectedIndex = i;     // absent text is ignored on purpose
            }
        }

        public int SelectedIndex
        {
            get { return selected; }
            set
            {
                int i = value < 0 || value >= items.Length ? -1 : value;
                if (i == selected) return;
                selected = i;
                Invalidate();
                if (SelectedChanged != null) SelectedChanged(this, EventArgs.Empty);
            }
        }

        public string Placeholder
        {
            get { return placeholder; }
            set
            {
                string v = value ?? "";
                if (v == placeholder) return;
                placeholder = v;
                Invalidate();
            }
        }

        // ------------------------------------------------------------ popup

        private void OpenPopup()
        {
            if (items.Length == 0 || popup != null) return;

            var p = new SelectPopup(this, items, selected, Font);
            int visible = Math.Min(items.Length, MaxRows);
            int h = visible * RowHeight + 8;

            Point below = PointToScreen(new Point(0, Height + Gap));
            Rectangle work = Screen.FromPoint(below).WorkingArea;
            int x = Math.Max(work.Left, Math.Min(below.X, work.Right - Width));
            int y = below.Y;
            if (y + h > work.Bottom)
            {
                int above = PointToScreen(Point.Empty).Y - Gap - h;
                y = above >= work.Top ? above : Math.Max(work.Top, work.Bottom - h);
            }
            p.Bounds = new Rectangle(x, y, Width, h);

            popup = p;
            Form host = FindForm();
            if (host != null) p.Show(host); else p.Show();
            Invalidate();
        }

        private void ClosePopup()
        {
            SelectPopup p = popup;
            popup = null;
            if (p != null)
            {
                p.Close();
                p.Dispose();
            }
            Invalidate();
        }

        // Disposing the popup from inside its own window procedure is asking for
        // ObjectDisposedException, so every callback from it hops onto this
        // control's message loop first.
        private void Post(MethodInvoker work)
        {
            if (IsHandleCreated) BeginInvoke(work); else work();
        }

        private void PickRow(int index)
        {
            ClosePopup();
            SelectedIndex = index;
        }

        private void OnPopupDeactivated()
        {
            // The click that deactivates the popup is the same click that would
            // reopen it, so the box would never appear to close. Mark it here -
            // Deactivate is delivered before the button press reaches us - and
            // let OnMouseDown swallow that one press.
            suppressReopen = Control.MouseButtons == MouseButtons.Left
                             && ClientRectangle.Contains(PointToClient(Control.MousePosition));
            Post(ClosePopup);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) ClosePopup();
            base.Dispose(disposing);
        }

        // ------------------------------------------------------------ input

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            suppressReopen = false;     // a stale flag must not eat a later click
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Left)
            {
                Focus();
                if (suppressReopen) suppressReopen = false;
                else if (popup != null) ClosePopup();
                else OpenPopup();
            }
            base.OnMouseDown(e);
        }

        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        // ------------------------------------------------------------ paint

        // A field (Mock.cs Select()): Well, 1 px Line (LineHi on hover, focus or while open); the value 8 px in, in
        // the control's Font (FontBody) Ink, the placeholder in FontBodyMedium Faint, both cut to leave the chevron
        // its room; a 1.3 px Dim chevron centred 13 px from the right edge.
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            var r = new Rectangle(0, 0, Width, Height);
            bool open = popup != null;
            Kit.FillRound(g, r, Kit.Radius, p.Well);
            Kit.StrokeRound(g, r, Kit.Radius, open || Focused || hover ? p.LineHi : p.Line);

            bool has = selected >= 0 && selected < items.Length;
            string label = has ? items[selected] : placeholder;
            Font f = has && Enabled ? (Font ?? Theme.FontBody) : Theme.FontBodyMedium;
            Color fore = has && Enabled ? p.Ink : p.Faint;
            if (label.Length > 0)
                Kit.DrawAt(g, Kit.Fit(label, f, Math.Max(1, Width - 30)), f, fore, PadX, Kit.Baseline(0, Height, f));

            Chevron(g, Width - 13, Height / 2f, p.Dim);
        }

        // Drawn, not a text glyph: 7 x 3.5 px in 1.3 px strokes.
        private static void Chevron(Graphics g, float cx, float cy, Color color)
        {
            Kit.Seg(g, cx - 3.5f, cy - 1.5f, cx, cy + 2f, color, 1.3f);
            Kit.Seg(g, cx, cy + 2f, cx + 3.5f, cy - 1.5f, color, 1.3f);
        }

        // ------------------------------------------------------- popup form

        private sealed class SelectPopup : Form
        {
            private readonly ShadSelect box;
            private readonly string[] rows;
            private readonly int selected;
            private int hoverIndex = -1;
            private int scroll;

            public SelectPopup(ShadSelect parent, string[] list, int selectedIndex, Font font)
            {
                box = parent;
                rows = list;
                selected = selectedIndex;

                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
                FormBorderStyle = FormBorderStyle.None;
                StartPosition = FormStartPosition.Manual;
                ShowInTaskbar = false;
                ControlBox = false;
                MinimizeBox = false;
                MaximizeBox = false;
                BackColor = Theme.P.Well;
                Font = font;
                Cursor = Cursors.Hand;
            }

            private int VisibleRows { get { return Math.Max(1, (Height - 8) / RowHeight); } }

            private Rectangle RowRect(int slot)
            {
                return new Rectangle(4, 4 + slot * RowHeight, Math.Max(10, Width - 8), RowHeight);
            }

            private int IndexAt(Point pt)
            {
                int visible = VisibleRows;
                for (int slot = 0; slot < visible; slot++)
                {
                    int index = scroll + slot;
                    if (index >= rows.Length) break;
                    if (RowRect(slot).Contains(pt)) return index;
                }
                return -1;
            }

            // Rounded corners need a region - a borderless form is a rectangle
            // and would show BackColor outside the painted radius.
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                using (var path = Theme.RoundRect(new Rectangle(0, 0, Width, Height), Kit.Radius))
                    Region = new Region(path);
            }

            protected override void OnDeactivate(EventArgs e)
            {
                base.OnDeactivate(e);
                box.OnPopupDeactivated();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if ((keyData & Keys.KeyCode) == Keys.Escape)
                {
                    box.Post(box.ClosePopup);
                    return true;
                }
                return base.ProcessCmdKey(ref msg, keyData);
            }

            protected override void OnMouseMove(MouseEventArgs e)
            {
                int idx = IndexAt(e.Location);
                if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
                base.OnMouseMove(e);
            }

            protected override void OnMouseLeave(EventArgs e)
            {
                if (hoverIndex != -1) { hoverIndex = -1; Invalidate(); }
                base.OnMouseLeave(e);
            }

            protected override void OnMouseUp(MouseEventArgs e)
            {
                base.OnMouseUp(e);
                if (e.Button != MouseButtons.Left) return;
                int picked = IndexAt(e.Location);
                if (picked < 0) return;
                box.Post(delegate { box.PickRow(picked); });
            }

            protected override void OnMouseWheel(MouseEventArgs e)
            {
                base.OnMouseWheel(e);
                int max = Math.Max(0, rows.Length - VisibleRows);
                int next = Math.Max(0, Math.Min(max, scroll - Math.Sign(e.Delta)));
                if (next == scroll) return;
                scroll = next;
                hoverIndex = IndexAt(PointToClient(Control.MousePosition));
                Invalidate();
            }

            // The list in the field's palette: Well, 1 px LineHi, radius 3. The chosen row is Raised + LineHi in
            // SemiBold (the active chip's look); a row under the cursor gets a LineHi stroke - Raised is never a
            // hover colour. Every row's text is Ink, 8 px in, level with the field's own value above it.
            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                Palette p = Theme.P;
                var full = new Rectangle(0, 0, Width, Height);
                Kit.FillRound(g, full, Kit.Radius, p.Well);
                Kit.StrokeRound(g, full, Kit.Radius, p.LineHi);

                int visible = VisibleRows;
                for (int slot = 0; slot < visible; slot++)
                {
                    int index = scroll + slot;
                    if (index >= rows.Length) break;

                    Rectangle r = RowRect(slot);
                    bool chosen = index == selected;
                    if (chosen)
                    {
                        Kit.FillRound(g, r, 2, p.Raised);
                        Kit.StrokeRound(g, r, 2, p.LineHi);
                    }
                    else if (index == hoverIndex)
                    {
                        Kit.StrokeRound(g, r, 2, p.LineHi);
                    }

                    Font f = chosen ? Theme.FontBodySemi : Font;
                    Kit.DrawAt(g, Kit.Fit(rows[index], f, Math.Max(1, r.Width - 8)), f, p.Ink, r.X + 4,
                               Kit.Baseline(r.Y, r.Height, f));
                }
            }
        }
    }

    // ----------------------------------------------------------- title bar

    // The chrome row (docs/REDESIGN.md section 5.1, Mock.cs Chrome()): 36 px, the app name at x 16 in 9.5 pt
    // SemiBold Dim, no accent dot. Right: three 28 px cells - a FREE one (CollapseCell: the shell puts btnLock
    // there), minimise, close - whose glyphs are 1.3 px Dim strokes, Ink on hover. The tabs are a separate
    // control (a direct child of the form) drawn over this bar. Dragging the bar moves the window.
    internal sealed class ShadTitleBar : Control
    {
        /// <summary>One window-button cell: 28 x 28, the glyph drawn as strokes - the body face has no usable "x".</summary>
        private sealed class WindowButton : Control
        {
            private readonly bool isClose;
            private bool hover;

            public WindowButton(bool close)
            {
                isClose = close;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                         | ControlStyles.SupportsTransparentBackColor, true);
                SetStyle(ControlStyles.Selectable, false);
                BackColor = Color.Transparent;
                Size = new Size(Cell, Cell);
                TabStop = false;
            }

            protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
            protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

            protected override void OnPaint(PaintEventArgs e)
            {
                Graphics g = e.Graphics;
                Color c = hover ? Theme.P.Ink : Theme.P.Dim;
                float cx = Width / 2f, cy = Height / 2f;
                if (isClose)
                {
                    BandPaint.Stroke(g, cx - 4, cy - 4, cx + 4, cy + 4, c, 1.3f);
                    BandPaint.Stroke(g, cx - 4, cy + 4, cx + 4, cy - 4, c, 1.3f);
                }
                else
                {
                    BandPaint.Stroke(g, cx - 4.5f, cy + 0.5f, cx + 4.5f, cy + 0.5f, c, 1.3f);
                }
            }
        }

        /// <summary>A window-button cell's side.</summary>
        public const int Cell = 28;
        /// <summary>From the last cell to the window's right edge.</summary>
        public const int EdgeR = 8;

        private readonly WindowButton close = new WindowButton(true);
        private readonly WindowButton min = new WindowButton(false);
        private readonly Form owner;
        private string note = "";

        /// <summary>Right-aligned just left of the window buttons in 8 pt Fault; "" shows nothing. The shell sets
        /// "" when elevated and the no-admin warning otherwise. A field: the screenshot harness writes it.</summary>
        public string Subtitle = "";

        public ShadTitleBar(Form form)
        {
            owner = form;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = Kit.ChromeH;
            Font = Theme.FontHead;

            min.Click += delegate { if (owner != null) owner.WindowState = FormWindowState.Minimized; };
            Controls.Add(min);
            close.Click += delegate { if (owner != null) owner.Close(); };
            Controls.Add(close);

            MouseDown += OnDragStart;
        }

        /// <summary>The free cell left of minimise, in this bar's coordinates: where the shell puts the collapse
        /// button (btnLock). Its chevron centre is x Width - 78.</summary>
        public Rectangle CollapseCell
        {
            get { return new Rectangle(Width - EdgeR - 3 * Cell, (Height - Cell) / 2, Cell, Cell); }
        }

        /// <summary>Where the tab strip starts, in this bar's coordinates: 24 px after the app name (section 5.1).
        /// The shell places the ShadTabs here, sized to its PreferredWidth.</summary>
        public int TabsLeft
        {
            get { return Kit.PadX + Kit.TextW(Text, Theme.FontHead) + 24; }
        }

        /// <summary>The collapsed window's line where the tabs were (section 7: the last typed line, 8 pt mono Faint).
        /// The shell sets it while collapsed - the tabs are hidden then - and clears it on expand.</summary>
        public string Note
        {
            get { return note; }
            set { value = value ?? ""; if (value == note) return; note = value; Invalidate(); }
        }

        private void OnDragStart(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left || owner == null) return;
            NativeDrag.Begin(owner.Handle);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int top = (Height - Cell) / 2;
            close.Location = new Point(Width - EdgeR - Cell, top);
            min.Location = new Point(Width - EdgeR - 2 * Cell, top);
        }

        // The right edge of a visible tab strip lying on this bar, in bar coordinates; 0 when there is none.
        private int TabsRight()
        {
            if (Parent == null) return 0;
            int r = 0;
            foreach (Control c in Parent.Controls)
                if (c is ShadTabs && c.Visible && c.Bounds.IntersectsWith(Bounds)) r = Math.Max(r, c.Right - Left);
            return r;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            g.Clear(p.Ground);

            int x = Kit.PadX;
            BandPaint.T(g, Text, Theme.FontHead, p.Dim, x, BandPaint.Base(g, 0, Height, Theme.FontHead));
            int after = TabsLeft;                          // where the tabs (or the collapsed note) start
            int limit = CollapseCell.Left - 8;             // nothing runs into the window buttons

            int subLeft = limit;
            if (Subtitle != null && Subtitle.Length > 0)
            {
                int from = Math.Max(after, TabsRight() + 16);   // never under the tab strip
                string s = BandPaint.Fit(g, BandPaint.OneLine(Subtitle), Theme.FontSmall, limit - from);
                int sw = BandPaint.TR(g, s, Theme.FontSmall, p.Fault, limit, BandPaint.Base(g, 0, Height, Theme.FontSmall));
                if (sw > 0) subLeft = limit - sw - 16;
            }
            if (note.Length > 0)
            {
                string s = BandPaint.Fit(g, BandPaint.OneLine(note), Theme.FontStamp, subLeft - after);
                BandPaint.T(g, s, Theme.FontStamp, p.Faint, after, BandPaint.Base(g, 0, Height, Theme.FontStamp));
            }
        }
    }

    internal static class NativeDrag
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        /// <summary>Hands the press to Windows as a press on the caption: the window follows the mouse.</summary>
        public static void Begin(IntPtr handle)
        {
            if (handle == IntPtr.Zero) return;
            ReleaseCapture();
            SendMessage(handle, 0xA1 /* WM_NCLBUTTONDOWN */, 2 /* HTCAPTION */, 0);
        }
    }

    // ------------------------------------------------------------- helpers

    // ---- help badge ----

    // A small "?" you hover for an explanation. The bubble is its own borderless
    // form so it can paint outside the parent panel, and it is drawn from the
    // theme - a native ToolTip would come in with the system's own colours.
    // Look (REDESIGN.md section 9, Mock.cs Help()): a 14 px circle, 1 px LineHi, a Dim "?" that steps to Ink under
    // the cursor, centred in a 24 px hit target. The bubble: Well, 1 px LineHi, radius 3, the text FontBody Ink.
    internal sealed class HelpBadge : Control
    {
        public const int Circle = 14;
        public const int HitSize = 24;

        private sealed class Bubble : Form
        {
            private readonly string text;

            public Bubble(string body, int maxWidth)
            {
                text = body;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                ControlBox = false;
                BackColor = Theme.P.Well;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

                Size measured = TextRenderer.MeasureText(
                    body, Theme.FontBody, new Size(maxWidth - 24, int.MaxValue),
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                Size = new Size(Math.Min(maxWidth, measured.Width + 24), measured.Height + 20);
            }

            protected override bool ShowWithoutActivation { get { return true; } }

            protected override CreateParams CreateParams
            {
                get
                {
                    CreateParams cp = base.CreateParams;
                    cp.ExStyle |= 0x08000000;   // WS_EX_NOACTIVATE - must not steal focus
                    return cp;
                }
            }

            // A borderless form is a rectangle; the region keeps the corners off the screen.
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                using (var path = Theme.RoundRect(new Rectangle(0, 0, Width, Height), Kit.Radius))
                    Region = new Region(path);
            }

            protected override void OnPaint(PaintEventArgs e)
            {
                var r = new Rectangle(0, 0, Width, Height);
                Kit.FillRound(e.Graphics, r, Kit.Radius, Theme.P.Well);
                Kit.StrokeRound(e.Graphics, r, Kit.Radius, Theme.P.LineHi);
                TextRenderer.DrawText(e.Graphics, text, Theme.FontBody,
                    new Rectangle(12, 10, Width - 24, Height - 20), Theme.P.Ink,
                    TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            }
        }

        private Bubble bubble;
        private bool hover;

        public string Help = "";
        public int BubbleWidth = 420;

        public HelpBadge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Size = new Size(HitSize, HitSize);
            Cursor = Cursors.Help;
        }

        protected override void OnMouseEnter(EventArgs e)
        {
            hover = true;
            Invalidate();
            ShowBubble();
            base.OnMouseEnter(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            hover = false;
            Invalidate();
            HideBubble();
            base.OnMouseLeave(e);
        }

        private void ShowBubble()
        {
            if (Help.Length == 0 || bubble != null) return;
            try
            {
                bubble = new Bubble(Help, BubbleWidth);
                Point at = PointToScreen(new Point(0, Height + 6));

                Rectangle work = Screen.FromPoint(at).WorkingArea;
                if (at.X + bubble.Width > work.Right) at.X = work.Right - bubble.Width - 8;
                if (at.Y + bubble.Height > work.Bottom) at.Y = PointToScreen(Point.Empty).Y - bubble.Height - 6;
                bubble.Location = at;

                Form owner = FindForm();
                if (owner != null) bubble.Show(owner); else bubble.Show();
            }
            catch { bubble = null; }
        }

        private void HideBubble()
        {
            if (bubble == null) return;
            try { bubble.Close(); bubble.Dispose(); }
            catch { }
            bubble = null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) HideBubble();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            int cx = Width / 2, cy = Height / 2;
            Kit.Ring(g, cx, cy, Circle, Theme.P.LineHi);
            Font f = Theme.FontSmall;
            Kit.DrawAt(g, "?", f, hover ? Theme.P.Ink : Theme.P.Dim, cx - Kit.TextW("?", f) / 2, cy + 4);
        }
    }

    // ------------------------------------------------------------- scrollbar

    // A hand-drawn vertical scrollbar for a page that does NOT use AutoScroll.
    //
    // Why it exists: a Panel with AutoScroll = true gets the native Win32 bars,
    // which are light grey on a #0a0a0a page and read as a scar down the side of
    // the window (plus a second one along the bottom as soon as the content is a
    // pixel wider than the client area). There is no way to theme them, so the
    // page keeps AutoScroll = false and this control moves the content instead.
    //
    // Scrolling is applied as a DELTA to every child's Top, not by rewriting
    // absolute coordinates - the page's own layout code keeps setting absolute,
    // unscrolled y values, and `applied` is what reconciles the two:
    //   offset  - where the owner wants to be, in content pixels;
    //   applied - how much of that is already baked into the children's Top.
    // Recompute keeps a scroll position across a content-height change;
    // AfterLayout is what a page calls when it has just re-laid its children out
    // at their unscrolled coordinates, which resets `applied` to zero.
    internal sealed class ShadScroll : Control
    {
        // The column the bar owns. ContentW on a scrolling page loses exactly
        // this much, which is the only reason a horizontal bar can never appear:
        // the content is never wider than the client area and no native bar is
        // ever created in the first place.
        public const int ColumnW = 20;
        public const int ThumbW = 4;
        public const int ThumbMinH = 24;
        public const int TrackPad = 4;        // dead space above and below the track
        public const int WheelStep = 48;      // one notch = three 16 px steps

        // ---- arithmetic, pure and static so it is testable without a desktop ----

        public static int MaxOffset(int contentH, int viewH)
        {
            int m = contentH - viewH;
            return m > 0 ? m : 0;
        }

        public static bool Needed(int contentH, int viewH)
        {
            return viewH > 0 && contentH > viewH;
        }

        public static int ClampOffset(int offset, int contentH, int viewH)
        {
            int max = MaxOffset(contentH, viewH);
            if (offset < 0) return 0;
            return offset > max ? max : offset;
        }

        public static int TrackHeight(int barH)
        {
            int t = barH - 2 * TrackPad;
            return t > 0 ? t : 0;
        }

        public static int ThumbHeight(int trackH, int contentH, int viewH)
        {
            if (trackH <= 0 || !Needed(contentH, viewH)) return 0;
            long h = (long)trackH * viewH / contentH;
            if (h < ThumbMinH) h = ThumbMinH;
            if (h > trackH) h = trackH;
            return (int)h;
        }

        public static int ThumbTop(int trackH, int contentH, int viewH, int offset)
        {
            int thumb = ThumbHeight(trackH, contentH, viewH);
            int max = MaxOffset(contentH, viewH);
            int travel = trackH - thumb;
            if (thumb <= 0 || travel <= 0 || max <= 0) return 0;
            return (int)((long)travel * ClampOffset(offset, contentH, viewH) / max);
        }

        public static int OffsetFromThumbTop(int trackH, int contentH, int viewH, int thumbTop)
        {
            int thumb = ThumbHeight(trackH, contentH, viewH);
            int travel = trackH - thumb;
            int max = MaxOffset(contentH, viewH);
            if (thumb <= 0 || travel <= 0 || max <= 0) return 0;
            if (thumbTop < 0) thumbTop = 0;
            if (thumbTop > travel) thumbTop = travel;
            return ClampOffset((int)((long)max * thumbTop / travel), contentH, viewH);
        }

        // A page jump keeps one control of overlap so the eye has an anchor.
        public static int PageStep(int viewH)
        {
            int s = viewH - Theme.ControlHeight;
            return s > WheelStep ? s : WheelStep;
        }

        // WinForms hands out e.Delta in multiples of 120, and it is positive
        // when the wheel goes away from the user, i.e. the content goes UP.
        public static int WheelOffset(int offset, int wheelDelta, int contentH, int viewH)
        {
            int notches = wheelDelta / 120;
            if (notches == 0 && wheelDelta != 0) notches = wheelDelta > 0 ? 1 : -1;
            return ClampOffset(offset - notches * WheelStep, contentH, viewH);
        }

        // ---- instance ----

        private readonly Panel page;
        private int contentHeight;
        private int offset;
        private int applied;
        private bool hover;
        private bool dragging;
        private int dragGrab;              // cursor y inside the thumb when the drag started
        private WheelFilter filter;

        public ShadScroll(Panel owner)
        {
            if (owner == null) throw new ArgumentNullException("owner");
            page = owner;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor | ControlStyles.Selectable, true);
            BackColor = Color.Transparent;
            Width = ColumnW;
            Cursor = Cursors.Default;
            Visible = false;
        }

        public int Offset { get { return offset; } }
        public int ContentHeight { get { return contentHeight; } }
        public int ViewHeight { get { return page.Height; } }

        /// The page's content height changed; keep the owner where he was reading.
        public void Recompute(int newContentHeight)
        {
            contentHeight = newContentHeight > 0 ? newContentHeight : 0;
            Place();
            Apply(ClampOffset(offset, contentHeight, ViewHeight));
            Invalidate();
        }

        public void Recompute() { Recompute(contentHeight); }

        /// The page has just re-laid its children out at unscrolled coordinates,
        /// so nothing of the current offset is baked in any more.
        public void AfterLayout(int newContentHeight)
        {
            applied = 0;
            Recompute(newContentHeight);
        }

        /// How tall the page's content actually is: the lowest child's bottom
        /// plus the page's bottom gutter. A constant was used here instead, and
        /// nobody bumped it when a row was added, so the bar clamped the offset
        /// short of the page and the last two sections could not be reached at
        /// all. Children carry whatever scroll is already baked into their Top,
        /// so `applied` is added back to get unscrolled content coordinates.
        /// Visibility is deliberately not consulted: Control.Visible is false
        /// for every child of a hidden page, and a page off the screen is
        /// exactly when the owner switches to it.
        public int MeasureContentHeight(int gutter)
        {
            int lowest = 0;
            for (int i = 0; i < page.Controls.Count; i++)
            {
                Control c = page.Controls[i];
                if (c == this || c.IsDisposed) continue;
                int bottom = c.Bottom + applied;
                if (bottom > lowest) lowest = bottom;
            }
            return lowest > 0 ? lowest + gutter : 0;
        }

        /// AfterLayout against the page's own children rather than a constant.
        /// `applied` is deliberately NOT reset: the pages that scroll re-lay
        /// only their WIDTHS, so their children still carry the current offset
        /// in their Top. Zeroing it here would apply the same offset a second
        /// time and the page would jump every time the window was resized.
        public void AfterLayoutMeasured(int gutter)
        {
            Recompute(MeasureContentHeight(gutter));
        }

        public void ScrollTo(int newOffset)
        {
            Apply(ClampOffset(newOffset, contentHeight, ViewHeight));
            Invalidate();
        }

        public void ScrollBy(int dy) { ScrollTo(offset + dy); }
        public void ScrollToTop() { ScrollTo(0); }

        public void HandleWheel(int wheelDelta)
        {
            ScrollTo(WheelOffset(offset, wheelDelta, contentHeight, ViewHeight));
        }

        public bool HandleKey(Keys key)
        {
            if (!Needed(contentHeight, ViewHeight)) return false;
            switch (key)
            {
                case Keys.PageDown: ScrollBy(PageStep(ViewHeight)); return true;
                case Keys.PageUp: ScrollBy(-PageStep(ViewHeight)); return true;
                case Keys.Home: ScrollTo(0); return true;
                case Keys.End: ScrollTo(MaxOffset(contentHeight, ViewHeight)); return true;
                case Keys.Down: ScrollBy(WheelStep / 3); return true;
                case Keys.Up: ScrollBy(-WheelStep / 3); return true;
            }
            return false;
        }

        // Sits in the reserved column at the right edge, full page height.
        private void Place()
        {
            bool need = Needed(contentHeight, ViewHeight);
            int x = page.Width - Ui.PageX - ColumnW;
            if (Left != x || Top != 0 || Height != page.Height)
            {
                Location = new Point(x, 0);
                Size = new Size(ColumnW, page.Height);
            }
            if (Visible != need) Visible = need;
            if (need) BringToFront();
        }

        // The one place children move. Everything else goes through here.
        private void Apply(int wanted)
        {
            offset = wanted;
            int delta = offset - applied;
            if (delta == 0) return;
            page.SuspendLayout();
            for (int i = 0; i < page.Controls.Count; i++)
            {
                Control c = page.Controls[i];
                if (c == this) continue;
                c.Top -= delta;
            }
            page.ResumeLayout(false);
            applied = offset;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (filter == null)
            {
                filter = new WheelFilter(this);
                Application.AddMessageFilter(filter);
            }
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            if (filter != null) { Application.RemoveMessageFilter(filter); filter = null; }
            base.OnHandleDestroyed(e);
        }

        protected override void Dispose(bool disposing)
        {
            if (filter != null) { Application.RemoveMessageFilter(filter); filter = null; }
            base.Dispose(disposing);
        }

        protected override bool IsInputKey(Keys keyData)
        {
            switch (keyData)
            {
                case Keys.PageUp: case Keys.PageDown: case Keys.Home:
                case Keys.End: case Keys.Up: case Keys.Down: return true;
            }
            return base.IsInputKey(keyData);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (HandleKey(e.KeyCode)) e.Handled = true;
            base.OnKeyDown(e);
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            int trackH = TrackHeight(Height);
            int thumb = ThumbHeight(trackH, contentHeight, ViewHeight);
            int top = TrackPad + ThumbTop(trackH, contentHeight, ViewHeight, offset);
            if (thumb <= 0) { base.OnMouseDown(e); return; }

            if (e.Y >= top && e.Y < top + thumb)
            {
                dragging = true;
                dragGrab = e.Y - top;
                Capture = true;
            }
            else
            {
                // Clicking the empty track pages towards the click.
                ScrollBy(e.Y < top ? -PageStep(ViewHeight) : PageStep(ViewHeight));
            }
            base.OnMouseDown(e);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (dragging)
            {
                int trackH = TrackHeight(Height);
                ScrollTo(OffsetFromThumbTop(trackH, contentHeight, ViewHeight,
                                            e.Y - TrackPad - dragGrab));
            }
            base.OnMouseMove(e);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (dragging) { dragging = false; Capture = false; Invalidate(); }
            base.OnMouseUp(e);
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            HandleWheel(e.Delta);
            base.OnMouseWheel(e);
        }

        // Thin: a ThumbW px thumb in Line, LineHi under the cursor or while it is dragged; no track.
        protected override void OnPaint(PaintEventArgs e)
        {
            int trackH = TrackHeight(Height);
            int thumb = ThumbHeight(trackH, contentHeight, ViewHeight);
            if (thumb <= 0) return;

            int x = (Width - ThumbW) / 2;
            int top = TrackPad + ThumbTop(trackH, contentHeight, ViewHeight, offset);
            Kit.FillRound(e.Graphics, new Rectangle(x, top, ThumbW, thumb), ThumbW / 2,
                          dragging || hover ? Theme.P.LineHi : Theme.P.Line);
        }

        // WinForms sends the wheel to the focused control, so a text box half-way
        // down the page would eat it. Route every notch that happens over the page
        // to the bar instead, and only while the page is actually on screen.
        private sealed class WheelFilter : IMessageFilter
        {
            private const int WM_MOUSEWHEEL = 0x020A;
            private readonly ShadScroll bar;

            public WheelFilter(ShadScroll owner) { bar = owner; }

            public bool PreFilterMessage(ref Message m)
            {
                if (m.Msg != WM_MOUSEWHEEL) return false;
                if (bar.IsDisposed || !bar.Visible) return false;
                Panel p = bar.page;
                if (p == null || p.IsDisposed || !p.Visible || !p.IsHandleCreated) return false;
                if (!p.RectangleToScreen(p.ClientRectangle).Contains(Control.MousePosition)) return false;
                bar.HandleWheel((short)((m.WParam.ToInt64() >> 16) & 0xffff));
                return true;
            }
        }
    }

    internal static class Ui
    {
        // The one left edge (docs/FRONTEND.md §1). Named here so a control can
        // place itself against the page gutter without Program.cs passing it in.
        public const int PageX = 16;

        // Give a page a themed scrollbar and take the native ones away. Call it
        // once, after the page exists; call AfterLayout on the returned control
        // every time the page re-lays its children out.
        public static ShadScroll Scroll(Panel page)
        {
            page.AutoScroll = false;
            page.HorizontalScroll.Enabled = false;
            page.HorizontalScroll.Visible = false;
            page.VerticalScroll.Enabled = false;
            page.VerticalScroll.Visible = false;
            var bar = new ShadScroll(page);
            page.Controls.Add(bar);
            page.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (bar.HandleKey(e.KeyCode)) e.Handled = true;
            };
            return bar;
        }

        public static Label Text(string s, int x, int y, int w, bool muted)
        {
            return new Label
            {
                Text = s,
                Location = new Point(x, y),
                Size = new Size(w, 20),
                Font = Theme.FontSm,
                ForeColor = muted ? Theme.P.MutedForeground : Theme.P.Foreground,
                BackColor = Color.Transparent
            };
        }

        // A section heading: a muted caption with a hairline under it.
        // Returns the y the first row of the section starts at, so the caller
        // never counts pixels for the gap by hand.
        public static int Section(Control parent, string text, int x, int y, int w)
        {
            parent.Controls.Add(Small(text, x, y, w, 16));
            parent.Controls.Add(new Panel
            {
                Location = new Point(x, y + 19),
                Size = new Size(w, 1),
                BackColor = Theme.P.Border
            });
            return y + 30;
        }

        // A checkbox drawn exactly as wide as its own caption. Pinned to the
        // panel width it told you nothing about where the text ended, and the
        // "?" that belongs to it had nowhere to sit.
        public static void FitCheck(ShadCheck c)
        {
            c.Size = new Size(CheckTextStart + TextRenderer.MeasureText(c.Text, c.Font).Width + 6, 22);
        }

        // ShadCheck draws its caption after the 16 px box plus 10 px of air.
        public const int CheckTextStart = 26;

        // The "?" that belongs to one row sits right after that row's own
        // caption. Pinned to the right edge of the panel it lined up with
        // nothing, and the owner could not tell which row it explained.
        public static HelpBadge HelpAfter(Control parent, Control row, int textStart,
                                          int bubbleWidth, string help)
        {
            int tw = TextRenderer.MeasureText(row.Text, row.Font).Width;
            var b = new HelpBadge
            {
                Location = new Point(row.Left + textStart + tw + 8, row.Top + (row.Height - 18) / 2),
                BubbleWidth = bubbleWidth,
                Help = help
            };
            parent.Controls.Add(b);
            return b;
        }

        public static Label Small(string s, int x, int y, int w, int h)
        {
            return new Label
            {
                Text = s,
                Location = new Point(x, y),
                Size = new Size(w, h),
                Font = Theme.FontXs,
                ForeColor = Theme.P.MutedForeground,
                BackColor = Color.Transparent
            };
        }

        // ================= the layout scale (docs/FRONTEND.md §1) ============
        // Placement, not palette, so it lives here rather than in Theme.cs.
        // Every vertical advance and every horizontal gap on a rebuilt page is
        // one of these values or a formula over them. A page that types a
        // number instead is how we ended up with nine left edges and eleven
        // different row steps.

        public const int Gap4 = 4;
        public const int Gap8 = 8;
        public const int Gap12 = 12;
        public const int Gap16 = 16;
        public const int Gap32 = 32;

        public const int IndentX = PageX + 24;
        public const int ScrollbarW = ShadScroll.ColumnW;

        // One line box for every font size: 10.5pt Inter has a ~19 px line and
        // Cyrillic descenders clip at 18.
        public const int LineH = 20;
        public const int CheckH = 24;          // minimum hit target anywhere

        public const int SectionHeadStep = LineH + Gap4 + Gap16;                  // 40
        public const int RowStep = LineH + Gap8 + Theme.ControlHeight + Gap16;    // 76
        public const int ControlStep = Theme.ControlHeight + Gap16;               // 48
        public const int CheckStep = CheckH + Gap16;                              // 40
        public const int SettingStep = CheckH + Gap4 + LineH + Gap16;             // 64
        public const int ButtonRowStep = Theme.ControlHeightLg + Gap16;           // 52
        public const int SectionBreak = Gap16;   // on top of the row's own Gap16

        public const int PaneSm = 96;
        public const int PaneMd = 160;
        public const int PaneLg = 240;

        public const int CardPad = Gap12;
        public const int StatusCardH = CardPad + LineH + Gap4 + LineH + CardPad;  // 68
        public const int ChipH = Theme.ControlHeight;
        public const int ButtonMinW = 96;

        // The title bar and the tab strip own this band; a page panel starts
        // under it, and every y inside a Build* method is relative to the page.
        public const int TabBand = 104;
        // The shipped window is 681 x 1012 - which is the window's MINIMUM, not
        // its size. docs/FRONTEND.md §0 always defined the budget as
        // ClientSize.Height - 104; the constant was the thing that disagreed,
        // and every page was laid out against a number the window did not have.
        // So the budget is a function of the RUNNING client height, and the
        // literal survives only as the floor the window is never shorter than.
        public const int DesignClientH = 1012;
        public const int MinContentBudget = DesignClientH - TabBand;              // 908

        public static int ContentBudget(int clientHeight)
        {
            int b = clientHeight - TabBand;
            return b > 0 ? b : 0;
        }

        // ---- the chrome row, which is what really sets the window's floor ----
        // The tab strip is a fixed width and the two chrome buttons are packed
        // to the right edge, so below this width they collide. MinimumSize used
        // to be a literal picked by eye - and an OUTER size at that - which is
        // how the window got narrow enough to eat the Lock caption.
        public const int TabStripW = 440;
        public const int ChromeLockW = 80;
        public const int ChromeThemeW = 94;

        public static int MinClientWidth()
        {
            return PageX + TabStripW + Gap12 + ChromeLockW + Gap8 + ChromeThemeW + PageX;
        }

        public static int Round4Up(int v) { return (v + 3) / 4 * 4; }

        public static int ContentW(int clientWidth, bool scrolling)
        {
            return clientWidth - 2 * PageX - (scrolling ? ScrollbarW : 0);
        }

        // Integer maths on purpose: half a pixel of column is a defect, and the
        // left column rounds DOWN so the right one absorbs the remainder.
        public static int ColW(int contentW) { return ((contentW - Gap16) / 2) / 4 * 4; }
        public static int ColRightX(int contentW) { return PageX + ColW(contentW) + Gap16; }
        public static int ColRightW(int contentW) { return contentW - Gap16 - ColW(contentW); }

        public static int ButtonW(string text)
        {
            int t = TextRenderer.MeasureText(text, Theme.FontSmMedium).Width + 32;
            return Round4Up(t < ButtonMinW ? ButtonMinW : t);
        }

        public static int ChipW(string text)
        {
            return Round4Up(TextRenderer.MeasureText(text, Theme.FontSmMedium).Width + 24);
        }

        // The one pane per page that soaks up the slack, so the page ends
        // exactly on the budget instead of overflowing it. The budget is always
        // passed in: there is no such thing as "the" budget any more, only the
        // one the running window has.

        public static int FillPaneHeight(int y, int budget)
        {
            int h = budget - Gap16 - y;
            if (h < 0) h = 0;
            return h / 4 * 4;
        }

        // A section head: caption, hairline, and the y the first row starts at.
        // There is no closing hairline - the break is air, not a second rule.
        public static int SectionHead(Control parent, string text, int x, int y, int w)
        {
            parent.Controls.Add(Small(text, x, y, w, LineH));
            parent.Controls.Add(new Panel
            {
                Location = new Point(x, y + LineH + Gap4),
                Size = new Size(w, 1),
                BackColor = Theme.P.Border
            });
            return y + SectionHeadStep;
        }

        // A label that names the control under it. Never beside it: a left
        // label makes the control's x depend on the length of a Russian string.
        public static Label RowLabel(string text, int x, int y, int w)
        {
            return Text(text, x, y, w, false);
        }

        public static void Row(Control parent, string label, Control control,
                               int x, int w, ref int y)
        {
            parent.Controls.Add(RowLabel(label, x, y, w));
            control.SetBounds(x, y + LineH + Gap8, w, Theme.ControlHeight);
            parent.Controls.Add(control);
            y += RowStep;
        }

        public static void CheckRow(Control parent, ShadCheck c, ref int y)
        {
            PlaceCheck(parent, c, y);
            y += CheckStep;
        }

        // A setting with the one line that says what it does to him. The line
        // sits at the CAPTION's x, not the glyph's - under the glyph it reads
        // as a second setting.
        public static void SettingRow(Control parent, ShadCheck c, string description,
                                      int contentW, ref int y)
        {
            PlaceCheck(parent, c, y);
            parent.Controls.Add(Small(description, PageX + CheckTextStart,
                y + CheckH + Gap4, contentW - CheckTextStart, LineH));
            y += SettingStep;
        }

        private static void PlaceCheck(Control parent, ShadCheck c, int y)
        {
            FitCheck(c);
            c.SetBounds(PageX, y, c.Width, CheckH);
            parent.Controls.Add(c);
        }

        // One row of buttons sharing a vertical centre. Each button is already
        // sized from its own text; the primary, when it is last, is packed to
        // the right edge instead of following its neighbour.
        public static void ButtonRow(Control parent, int contentW, ref int y,
                                     params ShadButton[] buttons)
        {
            int tallest = 0;
            for (int i = 0; i < buttons.Length; i++)
                if (buttons[i].Height > tallest) tallest = buttons[i].Height;

            int left = PageX;
            for (int i = 0; i < buttons.Length; i++)
            {
                ShadButton b = buttons[i];
                bool packRight = i == buttons.Length - 1 && b.Variant == ShadVariant.Primary;
                int bx = packRight ? PageX + contentW - b.Width : left;
                b.Location = new Point(bx, y + (tallest - b.Height) / 2);
                parent.Controls.Add(b);
                left = bx + b.Width + Gap12;
            }
            y += tallest + Gap16;
        }

        // What a sized pane says while it is empty. EM_SETCUEBANNER does
        // nothing on a multiline box, so this is a real label laid over the
        // pane and taken away the moment there is anything to read.
        public static Label Empty(ShadInput pane, string text)
        {
            var lbl = new Label
            {
                Text = text,
                Font = Theme.FontXs,
                ForeColor = Theme.P.MutedForeground,
                BackColor = Theme.P.Input,
                TextAlign = ContentAlignment.MiddleCenter,
                Cursor = Cursors.IBeam
            };
            EventHandler fit = delegate
            {
                lbl.SetBounds(Gap12, Gap8,
                    Math.Max(10, pane.Width - 2 * Gap12),
                    Math.Max(10, pane.Height - 2 * Gap8));
            };
            lbl.Click += delegate { try { pane.Inner.Focus(); } catch { /* cosmetic */ } };
            pane.Controls.Add(lbl);
            lbl.BringToFront();
            fit(null, EventArgs.Empty);
            pane.Resize += fit;
            pane.Inner.TextChanged += delegate { lbl.Visible = pane.Inner.TextLength == 0; };
            lbl.Visible = pane.Inner.TextLength == 0;
            return lbl;
        }
    }
}
