// shadcn-flavoured WinForms controls: owner-drawn, no third-party dependency.
// Geometry follows the kit: 32px control height, 10px radius, 1px border,
// 14px/20px label text, 12px helper text.
//
// All text goes through Theme.DrawText, which centres on the measured glyph box -
// WinForms' own VerticalCenter centres the font line box and reads as too high.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PoeChatMacro
{
    internal enum ShadVariant { Primary, Secondary, Outline, Ghost, Destructive }

    // ------------------------------------------------------------------ card

    internal sealed class ShadCard : Panel
    {
        public int Radius = Theme.RadiusLg;
        public bool DrawBorder = true;

        public ShadCard()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            BackColor = Color.Transparent;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            var r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, r, Radius, Theme.P.Card);
            if (DrawBorder) Theme.DrawRound(e.Graphics, r, Radius, Theme.P.Border, Theme.BorderWidth);
            base.OnPaint(e);
        }
    }

    // ---------------------------------------------------------------- button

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
        public int Radius = Theme.RadiusLg;

        private bool hover;
        private bool pressed;

        public ShadButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Height = Theme.ControlHeight;
            Font = Theme.FontSmMedium;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        private void Colors(out Color back, out Color fore, out Color border)
        {
            Palette p = Theme.P;
            border = Color.Empty;
            switch (Variant)
            {
                case ShadVariant.Secondary:
                    back = hover ? p.SecondaryHover : p.Secondary;
                    fore = p.SecondaryForeground;
                    break;
                case ShadVariant.Outline:
                    back = hover ? p.Accent : p.Card;
                    fore = p.Foreground;
                    border = p.Border;
                    break;
                case ShadVariant.Ghost:
                    back = hover ? p.Accent : Color.Transparent;
                    fore = p.Foreground;
                    break;
                case ShadVariant.Destructive:
                    back = hover ? p.Destructive : p.DestructiveSubtle;
                    fore = hover ? Color.White : p.Destructive;
                    border = p.Destructive;
                    break;
                default:
                    back = hover ? p.PrimaryHover : p.Primary;
                    fore = p.PrimaryForeground;
                    break;
            }
            if (!Enabled)
            {
                back = p.Muted;
                fore = p.MutedForeground;
                if (border != Color.Empty) border = p.Border;
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Color back, fore, border;
            Colors(out back, out fore, out border);

            var r = new Rectangle(0, 0, Width, Height);
            if (pressed && Enabled) r.Offset(0, 1);

            if (back != Color.Transparent) Theme.FillRound(e.Graphics, r, Radius, back);
            if (border != Color.Empty) Theme.DrawRound(e.Graphics, r, Radius, border, Theme.BorderWidth);

            Theme.DrawText(e.Graphics, Text, Font, r, fore, true);
        }
    }

    // ----------------------------------------------------------------- input

    internal class ShadInput : Panel
    {
        public readonly TextBox Inner = new TextBox();
        private bool focused;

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
            Inner.Font = monospace ? Theme.FontMono : Theme.FontSm;
            Inner.BackColor = Theme.P.Input;
            Inner.ForeColor = Theme.P.Foreground;
            Inner.GotFocus += delegate { focused = true; Invalidate(); };
            Inner.LostFocus += delegate { focused = false; Invalidate(); };
            Controls.Add(Inner);

            if (!multiline) Height = Theme.ControlHeight;
        }

        public override string Text
        {
            get { return Inner.Text; }
            set { Inner.Text = value; }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        // EM_SETCUEBANNER - grey hint shown while the box is empty.
        public void SetPlaceholder(string hint)
        {
            try { SendMessage(Inner.Handle, 0x1501, (IntPtr)1, hint); }
            catch { /* cosmetic only */ }
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            if (Inner.Multiline)
            {
                Inner.SetBounds(12, 10, Math.Max(10, Width - 24), Math.Max(10, Height - 20));
            }
            else
            {
                int top = Math.Max(0, (Height - Inner.PreferredHeight) / 2);
                Inner.SetBounds(12, top, Math.Max(10, Width - 24), Inner.PreferredHeight);
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            var r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, r, Theme.RadiusMd, Theme.P.Input);
            Theme.DrawRound(e.Graphics, r, Theme.RadiusMd,
                focused ? Theme.P.Ring : Theme.P.Border, Theme.BorderWidth);
            base.OnPaint(e);
        }
    }

    // ------------------------------------------------------------ spin arrow

    // A drawn chevron, not a text glyph - arrow glyphs render at whatever weight
    // the font feels like and looked spindly next to the rest of the UI.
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
            Size = new Size(22, 14);
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            if (hover)
                Theme.FillRound(e.Graphics, new Rectangle(0, 0, Width, Height), 4, Theme.P.Accent);

            float cx = Width / 2f;
            float cy = Height / 2f;
            const float w = 4.0f;   // half-width of the chevron
            const float h = 2.4f;   // half-height

            PointF a, b, c;
            if (Up)
            {
                a = new PointF(cx - w, cy + h);
                b = new PointF(cx, cy - h);
                c = new PointF(cx + w, cy + h);
            }
            else
            {
                a = new PointF(cx - w, cy - h);
                b = new PointF(cx, cy + h);
                c = new PointF(cx + w, cy - h);
            }

            using (var pen = new Pen(hover ? Theme.P.Foreground : Theme.P.MutedForeground, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                e.Graphics.DrawLines(pen, new[] { a, b, c });
            }
        }
    }

    // --------------------------------------------------------------- numeric

    internal sealed class ShadNumeric : Panel
    {
        private readonly TextBox box = new TextBox();
        private readonly SpinArrow up = new SpinArrow(true);
        private readonly SpinArrow down = new SpinArrow(false);
        private bool focused;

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
            box.Font = Theme.FontSm;
            box.BackColor = Theme.P.Input;
            box.ForeColor = Theme.P.Foreground;
            box.GotFocus += delegate { focused = true; Invalidate(); };
            box.LostFocus += delegate { focused = false; Clamp(); Invalidate(); };
            box.KeyPress += OnKeyPress;
            box.TextChanged += delegate { if (ValueChanged != null) ValueChanged(this, EventArgs.Empty); };
            box.MouseWheel += OnWheel;
            Controls.Add(box);

            up.Click += delegate { Value = Value + Step; };
            down.Click += delegate { Value = Value - Step; };
            Controls.Add(up);
            Controls.Add(down);
        }

        private void OnWheel(object sender, MouseEventArgs e)
        {
            Value = Value + (e.Delta > 0 ? Step : -Step);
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
                if (!int.TryParse(box.Text.Trim(), out v)) return Minimum;
                return Math.Max(Minimum, Math.Min(Maximum, v));
            }
            set
            {
                int v = Math.Max(Minimum, Math.Min(Maximum, value));
                box.Text = v.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        private void Clamp() { Value = Value; }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            int top = Math.Max(0, (Height - box.PreferredHeight) / 2);
            box.SetBounds(12, top, Math.Max(10, Width - 44), box.PreferredHeight);
            up.Location = new Point(Width - 28, 2);
            down.Location = new Point(Width - 28, Height - 16);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            var r = new Rectangle(0, 0, Width, Height);
            Theme.FillRound(e.Graphics, r, Theme.RadiusMd, Theme.P.Input);
            Theme.DrawRound(e.Graphics, r, Theme.RadiusMd,
                focused ? Theme.P.Ring : Theme.P.Border, Theme.BorderWidth);
            base.OnPaint(e);
        }
    }

    // -------------------------------------------------------------- checkbox

    internal sealed class ShadCheck : Control
    {
        private bool hover;
        public bool Checked;
        public event EventHandler CheckedChanged;

        public ShadCheck()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.FontSm;
            Height = 22;
            Cursor = Cursors.Hand;
        }

        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnClick(EventArgs e)
        {
            Checked = !Checked;
            Invalidate();
            if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            base.OnClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Palette p = Theme.P;
            var box = new Rectangle(0, (Height - 16) / 2, 16, 16);

            if (Checked)
            {
                Theme.FillRound(e.Graphics, box, Theme.RadiusSm - 1, p.Primary);
                using (var pen = new Pen(p.PrimaryForeground, 1.9f))
                {
                    pen.StartCap = LineCap.Round;
                    pen.EndCap = LineCap.Round;
                    pen.LineJoin = LineJoin.Round;
                    e.Graphics.DrawLines(pen, new[]
                    {
                        new PointF(box.X + 3.8f, box.Y + 8.2f),
                        new PointF(box.X + 6.6f, box.Y + 11f),
                        new PointF(box.X + 12.2f, box.Y + 5.2f)
                    });
                }
            }
            else
            {
                Theme.FillRound(e.Graphics, box, Theme.RadiusSm - 1, p.Input);
                Theme.DrawRound(e.Graphics, box, Theme.RadiusSm - 1,
                    hover ? p.Ring : p.Border, Theme.BorderWidth);
            }

            var textRect = new Rectangle(box.Right + 10, 0, Width - box.Right - 10, Height);
            Theme.DrawText(e.Graphics, Text, Font, textRect, p.Foreground, false);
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Palette p = Theme.P;
            var r = new Rectangle(0, 0, Width, Height);

            Theme.FillRound(e.Graphics, r, Theme.RadiusMd, p.Input);
            Color border = capturing || Focused ? p.Ring : (hover ? p.Ring : p.Border);
            Theme.DrawRound(e.Graphics, r, Theme.RadiusMd, border, Theme.BorderWidth);

            string label = capturing
                ? (heldMods == Keys.None ? "Press a key..." : KeyName(heldMods) + "+...")
                : KeyName(key);
            Color fore = capturing ? p.MutedForeground : p.Foreground;
            Font font = capturing ? Theme.FontXs : Font;
            Theme.DrawText(e.Graphics, label, font, r, fore, true);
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
        private const int PadX = 12;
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
            Font = Theme.FontSm;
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

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Palette p = Theme.P;
            var r = new Rectangle(0, 0, Width, Height);

            Theme.FillRound(e.Graphics, r, Theme.RadiusMd, p.Input);
            bool open = popup != null;
            Color border = open || Focused || hover ? p.Ring : p.Border;
            Theme.DrawRound(e.Graphics, r, Theme.RadiusMd, border, Theme.BorderWidth);

            bool has = selected >= 0 && selected < items.Length;
            string label = has ? items[selected] : placeholder;
            Color fore = has ? p.Foreground : p.MutedForeground;
            var textRect = new Rectangle(PadX, 0, Math.Max(10, Width - PadX - ChevronW), Height);
            Theme.DrawText(e.Graphics, label, Font, textRect, fore, false);

            Chevron(e.Graphics, new Rectangle(Width - ChevronW, 0, ChevronW - 6, Height),
                    open || hover ? p.Foreground : p.MutedForeground);
        }

        // Drawn, not a text glyph - same reasoning as SpinArrow.
        private static void Chevron(Graphics g, Rectangle box, Color color)
        {
            float cx = box.X + box.Width / 2f;
            float cy = box.Y + box.Height / 2f;
            const float w = 4.0f;
            const float h = 2.4f;

            using (var pen = new Pen(color, 1.6f))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                pen.LineJoin = LineJoin.Round;
                g.DrawLines(pen, new[]
                {
                    new PointF(cx - w, cy - h),
                    new PointF(cx, cy + h),
                    new PointF(cx + w, cy - h)
                });
            }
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
                BackColor = Theme.P.Card;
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
                using (var path = Theme.RoundRect(new Rectangle(0, 0, Width, Height), Theme.RadiusMd))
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

            protected override void OnPaint(PaintEventArgs e)
            {
                Theme.Smooth(e.Graphics);
                Palette p = Theme.P;
                var full = new Rectangle(0, 0, Width, Height);
                Theme.FillRound(e.Graphics, full, Theme.RadiusMd, p.Card);
                Theme.DrawRound(e.Graphics, full, Theme.RadiusMd, p.Border, Theme.BorderWidth);

                int visible = VisibleRows;
                for (int slot = 0; slot < visible; slot++)
                {
                    int index = scroll + slot;
                    if (index >= rows.Length) break;

                    Rectangle r = RowRect(slot);
                    Color fore = p.Foreground;
                    if (index == selected)
                    {
                        Theme.FillRound(e.Graphics, r, Theme.RadiusSm, p.Primary);
                        fore = p.PrimaryForeground;
                    }
                    else if (index == hoverIndex)
                    {
                        Theme.FillRound(e.Graphics, r, Theme.RadiusSm, p.Accent);
                    }

                    var textRect = new Rectangle(r.X + 8, r.Y, Math.Max(10, r.Width - 16), r.Height);
                    Theme.DrawText(e.Graphics, rows[index], Font, textRect, fore, false);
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
    internal sealed class HelpBadge : Control
    {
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
                BackColor = Theme.P.Card;
                SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                         | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

                Size measured = TextRenderer.MeasureText(
                    body, Theme.FontXs, new Size(maxWidth - 24, int.MaxValue),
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

            protected override void OnPaint(PaintEventArgs e)
            {
                Theme.Smooth(e.Graphics);
                var r = new Rectangle(0, 0, Width, Height);
                Theme.FillRound(e.Graphics, r, Theme.RadiusMd, Theme.P.Card);
                Theme.DrawRound(e.Graphics, r, Theme.RadiusMd, Theme.P.Border, Theme.BorderWidth);
                TextRenderer.DrawText(e.Graphics, text, Theme.FontXs,
                    new Rectangle(12, 10, Width - 24, Height - 20), Theme.P.Foreground,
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
            Size = new Size(18, 18);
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
            Theme.Smooth(e.Graphics);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var b = new SolidBrush(hover ? Theme.P.Primary : Theme.P.Secondary))
                e.Graphics.FillEllipse(b, r);
            using (var pen = new Pen(hover ? Theme.P.Primary : Theme.P.Ring, 1))
                e.Graphics.DrawEllipse(pen, r);
            Theme.DrawText(e.Graphics, "?", Theme.FontXs, new Rectangle(0, 0, Width, Height),
                hover ? Theme.P.PrimaryForeground : Theme.P.Foreground, true);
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
        public const int ThumbW = 6;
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

        protected override void OnPaint(PaintEventArgs e)
        {
            int trackH = TrackHeight(Height);
            int thumb = ThumbHeight(trackH, contentHeight, ViewHeight);
            if (thumb <= 0) return;

            Theme.Smooth(e.Graphics);
            int x = (Width - ThumbW) / 2;
            int radius = ThumbW / 2;

            Theme.FillRound(e.Graphics, new Rectangle(x, TrackPad, ThumbW, trackH),
                            radius, Theme.P.Muted);

            // Three steps, all tokens: quiet at rest, obvious under the cursor.
            Color fill = dragging ? Theme.P.MutedForeground
                       : (hover ? Theme.P.Ring : Theme.P.SecondaryHover);
            int top = TrackPad + ThumbTop(trackH, contentHeight, ViewHeight, offset);
            Theme.FillRound(e.Graphics, new Rectangle(x, top, ThumbW, thumb), radius, fill);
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
