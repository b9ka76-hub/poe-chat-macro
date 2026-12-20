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

    internal sealed class ShadTabs : Control
    {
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
            items = tabs;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw
                     | ControlStyles.SupportsTransparentBackColor, true);
            BackColor = Color.Transparent;
            Font = Theme.FontSmMedium;
            Height = Theme.ControlHeight + 4;
            Cursor = Cursors.Hand;
        }

        private Rectangle TabRect(int i)
        {
            int inner = Width - 8;
            int w = inner / items.Length;
            return new Rectangle(4 + i * w, 4, w, Height - 8);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = -1;
            for (int i = 0; i < items.Length; i++)
                if (TabRect(i).Contains(e.Location)) idx = i;
            if (idx != hoverIndex) { hoverIndex = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e) { hoverIndex = -1; Invalidate(); base.OnMouseLeave(e); }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            for (int i = 0; i < items.Length; i++)
                if (TabRect(i).Contains(e.Location)) SelectedIndex = i;
            base.OnMouseClick(e);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Palette p = Theme.P;
            Theme.FillRound(e.Graphics, new Rectangle(0, 0, Width, Height), Theme.RadiusLg, p.Muted);

            for (int i = 0; i < items.Length; i++)
            {
                Rectangle r = TabRect(i);
                Color fore;
                if (i == selected)
                {
                    Theme.FillRound(e.Graphics, r, Theme.RadiusMd, p.Card);
                    Theme.DrawRound(e.Graphics, r, Theme.RadiusMd, p.Border, Theme.BorderWidth);
                    fore = p.Foreground;
                }
                else
                {
                    fore = i == hoverIndex ? p.Foreground : p.MutedForeground;
                }
                Theme.DrawText(e.Graphics, items[i], Font, r, fore, true);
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

    internal sealed class ShadTitleBar : Control
    {
        private readonly ShadButton close = new ShadButton();
        private readonly ShadButton min = new ShadButton();
        private readonly Form owner;
        public string Subtitle = "";

        public ShadTitleBar(Form form)
        {
            owner = form;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);
            Height = 44;
            Font = Theme.FontTitle;

            min.Variant = ShadVariant.Ghost;
            min.Text = "–";
            min.Size = new Size(32, 28);
            min.Radius = Theme.RadiusSm;
            min.Click += delegate { owner.WindowState = FormWindowState.Minimized; };
            Controls.Add(min);

            close.Variant = ShadVariant.Ghost;
            close.Text = "✕";
            close.Size = new Size(32, 28);
            close.Radius = Theme.RadiusSm;
            close.Click += delegate { owner.Close(); };
            Controls.Add(close);

            MouseDown += OnDragStart;
        }

        private void OnDragStart(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            NativeDrag.Begin(owner.Handle);
        }

        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e);
            close.Location = new Point(Width - 42, (Height - close.Height) / 2);
            min.Location = new Point(Width - 80, (Height - min.Height) / 2);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Theme.Smooth(e.Graphics);
            Palette p = Theme.P;
            e.Graphics.Clear(p.Background);

            var dot = new Rectangle(16, (Height - 8) / 2, 8, 8);
            using (var b = new SolidBrush(p.Primary)) e.Graphics.FillEllipse(b, dot);

            var titleRect = new Rectangle(34, 0, Width - 140, Height);
            Theme.DrawText(e.Graphics, Text, Font, titleRect, p.Foreground, false);

            if (Subtitle.Length > 0)
            {
                int offset = 34 + TextRenderer.MeasureText(Text, Font).Width + 10;
                var sub = new Rectangle(offset, 0, Math.Max(10, Width - offset - 92), Height);
                Theme.DrawText(e.Graphics, Subtitle, Theme.FontXs, sub, p.MutedForeground, false);
            }

            using (var pen = new Pen(p.Border, 1))
                e.Graphics.DrawLine(pen, 0, Height - 1, Width, Height - 1);
        }
    }

    internal static class NativeDrag
    {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

        public static void Begin(IntPtr handle)
        {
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

    internal static class Ui
    {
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
    }
}
