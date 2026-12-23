// The two bands that sit outside the pages and look the same on every tab:
//   RailView      - the rail under the title row: Start/Stop, the state word, the party, the channel sweep.
//   StatusBarView - the one-line status bar at the bottom of the window.
// Contract: docs/REDESIGN.md sections 5.2 and 6. Reference pixels: tools/mock/Mock.cs, Rail() and StatusBar().
//
// The types and members of the foundation (RailRun, RailModel, RailView, StatusBarView) are frozen for the
// sprint; members were only ADDED. These controls only PAINT a model. They never read MainForm fields: the
// shell fills the model.
//
// Text is placed on a BASELINE the way Mock.cs places it (BandPaint.Base), not centred on the glyph box:
// the rail mixes four sizes on one row and they must share a baseline to read as one line.

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace PoeChatMacro
{
    /// <summary>What the sender is doing, as far as the rail needs to know. The shell decides it.</summary>
    internal enum RailRun
    {
        Idle,            // "Ожидание", Ink
        Manual,          // "По кнопке", Ink: idle with Manual mode on
        Running,         // "Работает", Live: the loop is really sending
        WaitingForGame,  // "Ждёт окно игры", Ink: running but blocked at the focus gate
        PartyFull,       // "Пати полная", Live
        Fault,           // Model.FaultText in Fault: a hotkey could not be registered, a send failed
        // The handover (design v5, 7.7). Three words of their own rather than a reuse of Running: the
        // channel band below lights off Running/WaitingForGame (PaintSweep), and none of these three is
        // the advert cycle going round.
        Handover,        // "Передаёт пати", Live: it is happening now
        Answering,       // "Отвечает", Ink: the spam is stopped and the sender still has lines to type
        NextRound        // "Следующий набор", Ink: the countdown to his next round is running
    }

    /// <summary>Everything the rail paints. A value type: the shell builds a fresh one and assigns it;
    /// the view repaints only when it differs from the last one.</summary>
    internal struct RailModel
    {
        public RailRun Run;
        public string Word;            // the state word, already in Russian; the view does not choose words
        public string FaultText;       // shown instead of Word when Run == Fault
        public int Questions;          // questions open on the phone right now; 0 hides "вопросы N"
        public int ChStart;            // Start at channel
        public int ChMax;              // Max trade channel
        public int ChNow;              // the channel pointer (tradeNum)
        public double NextSend;        // 0..1 towards the next send, or < 0 when unknown
        public int InParty;            // < 0 = not known: the party block is hidden
        public int Slots;
        public bool PartyFull;
        public string ClockWord;       // "идёт" / "остановлен" / "пати за"; null hides the clock
        public string ClockDigits;     // "4:12"
        public string StartKey;        // the real hotkey names, e.g. "F8"; "" = unbound
        public string StopKey;

        public static bool Same(RailModel a, RailModel b)
        {
            return a.Run == b.Run && a.Word == b.Word && a.FaultText == b.FaultText && a.Questions == b.Questions
                && a.ChStart == b.ChStart && a.ChMax == b.ChMax && a.ChNow == b.ChNow
                && Math.Abs(a.NextSend - b.NextSend) < 0.01
                && a.InParty == b.InParty && a.Slots == b.Slots && a.PartyFull == b.PartyFull
                && a.ClockWord == b.ClockWord && a.ClockDigits == b.ClockDigits
                && a.StartKey == b.StartKey && a.StopKey == b.StopKey;
        }

        /// <summary>True while something of ours is really happening: the only time any Live pixel may exist.
        /// A handover is one of them - it is typing, clicking and leaving the party right now.</summary>
        public bool IsLive
        {
            get
            {
                return Run == RailRun.Running || Run == RailRun.PartyFull || Run == RailRun.Handover;
            }
        }
    }

    /// <summary>The rail. Start and Stop are real ShadButtons (btnStart, btnStop) that the shell adds as CHILDREN of
    /// this control at StartRect / StopRect; the rail paints everything else around them.</summary>
    internal sealed class RailView : Control
    {
        public static readonly Rectangle StartRect = new Rectangle(16, 6, 92, 28);
        public static readonly Rectangle StopRect = new Rectangle(114, 6, 84, 28);
        public const int WordX = 214;                 // the state word starts here (row A)
        public const int RowATop = 6, RowBTop = 40, RowBHeight = 14;

        /// <summary>The sweep's right edge, FIXED (Mock.cs: W - PadX - 184) so the strip never jumps when the clock
        /// appears or the channel digits grow.</summary>
        public const int SweepRight = Kit.ClientW - Kit.PadX - 184;   // 360
        /// <summary>Up to this many channels the sweep is one tick per channel; above it, a continuous bar.</summary>
        public const int MaxTicks = 60;
        public const string QuestionsWord = "вопросы";
        public const string PartyWord = "пати";
        public const string ChannelWord = "канал";

        private const int PipD = 8, PipGap = 4, TickH = 6;

        private RailModel model;

        public RailView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw, true);
            Size = new Size(Kit.ClientW, Kit.RailH);
        }

        public RailModel Model
        {
            get { return model; }
            set
            {
                if (RailModel.Same(model, value)) return;
                model = value;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(Theme.P.Ground);
            int right = Width - Kit.PadX;
            PaintRowA(g, right);
            PaintRowB(g, right);
            BandPaint.Fill(g, 0, Height - 1, Width, 1, Theme.P.Line);
        }

        // ------------------------------------------------------------------ row A: state word, questions, party

        private void PaintRowA(Graphics g, int right)
        {
            Palette p = Theme.P;
            bool live = model.IsLive;
            int top = RowATop, h = Kit.RowH;
            int bl = BandPaint.Base(g, top, h, Theme.FontState);       // "вопросы N" shares the word's baseline

            // The party block is right-aligned and measured first: the left side yields to it.
            bool party = model.InParty >= 0 && model.Slots > 0;
            bool pips = party && model.Slots <= 8;
            Color pc = party && model.PartyFull && live ? p.Live : p.Ledger;
            string frac = party ? model.InParty + "/" + model.Slots : "";
            int fracW = party ? BandPaint.W(g, frac, Theme.FontParty) : 0;
            int pipsW = pips ? model.Slots * (PipD + PipGap) - PipGap : 0;
            int blockLeft = !party ? right + 14 : (pips ? right - fracW - 10 - pipsW : right - fracW);

            // Left side: the word, then "вопросы N" 14 px after it. A fault sentence that would run into the
            // party block is ellipsised; the question count is never the thing that gets cut.
            string word = model.Run == RailRun.Fault ? (model.FaultText ?? "") : (model.Word ?? "");
            Color wc = model.Run == RailRun.Fault ? p.Fault : (live ? p.Live : p.Ink);
            bool ask = model.Questions > 0;
            string count = ask ? model.Questions.ToString() : "";
            int askW = ask ? BandPaint.W(g, QuestionsWord, Theme.FontBodySemi) + 6 + BandPaint.W(g, count, Theme.FontDigitsBold) + 14 : 0;
            int wordRoom = blockLeft - 14 - askW - WordX;
            word = BandPaint.Fit(g, word, Theme.FontState, wordRoom);

            int x = WordX;
            int ww = BandPaint.T(g, word, Theme.FontState, wc, x, bl);
            x += ww + 14;
            int leftEnd = x;
            if (ask)
            {
                x += BandPaint.T(g, QuestionsWord, Theme.FontBodySemi, p.Await, x, bl) + 6;
                x += BandPaint.T(g, count, Theme.FontDigitsBold, p.Await, x, bl);
                leftEnd = x + 14;
            }

            if (!party) return;
            BandPaint.TR(g, frac, Theme.FontParty, pc, right, BandPaint.Base(g, top, h, Theme.FontParty));
            float my = top + h / 2f;
            int px = right - fracW - 10;
            if (pips)
            {
                for (int i = model.Slots - 1; i >= 0; i--)
                {
                    px -= PipD;
                    bool seated = i < model.InParty;
                    BandPaint.Dot(g, px + PipD / 2f, my, PipD, seated ? pc : p.LineHi, !seated);
                    px -= PipGap;
                }
                px -= 4;
            }
            // The word is the first thing to go when row A runs short of room.
            if (px - BandPaint.W(g, PartyWord, Theme.FontBodyMedium) >= leftEnd)
                BandPaint.TR(g, PartyWord, Theme.FontBodyMedium, p.Dim, px, BandPaint.Base(g, top, h, Theme.FontBodyMedium));
        }

        // ------------------------------------------------------------------ row B: the sweep, the clock, the channel

        private void PaintRowB(Graphics g, int right)
        {
            Palette p = Theme.P;
            Font lf = Theme.FontSmall, df = Theme.FontDigitsSmall;
            int by = RowBTop, bh = RowBHeight;
            int lbl = BandPaint.Base(g, by, bh, lf), dbl = BandPaint.Base(g, by, bh, df);

            int x = right;
            if (model.ChMax > 0)
            {
                string num = model.ChNow + "/" + model.ChMax;
                int nw = BandPaint.TR(g, num, df, p.Ledger, right, dbl);
                int lw = BandPaint.TR(g, ChannelWord, lf, p.Dim, right - nw - 6, lbl);
                x = right - nw - 6 - lw - 16;
            }
            if (model.ClockWord != null)
            {
                // Never written over the sweep: when "остановлен 12:40" is too long the gap to "канал" narrows
                // from 16 to 8; if even that is short, the word goes and the digits stay.
                string digits = model.ClockDigits ?? "";
                int cw = BandPaint.W(g, digits, df) + (digits.Length > 0 ? 6 : 0) + BandPaint.W(g, model.ClockWord, lf);
                if (model.ChMax > 0 && x - cw < SweepRight + 8) x += 8;
                if (digits.Length > 0) x -= BandPaint.TR(g, digits, df, p.Ledger, x, dbl) + 6;
                if (x - BandPaint.W(g, model.ClockWord, lf) >= SweepRight + 8)
                    BandPaint.TR(g, model.ClockWord, lf, p.Dim, x, lbl);
            }

            PaintSweep(g, by, bh);
        }

        private void PaintSweep(Graphics g, int by, int bh)
        {
            Palette p = Theme.P;
            int n = model.ChMax - model.ChStart + 1;
            if (model.ChStart < 1 || n < 1) return;                 // nothing known: no sweep at all

            // The loop is on (sending, or held at the focus gate): visited channels are LedgerLo. Stopped, or the
            // engine stopped it for a full party: a Line/LedgerLo mix. Only a really sending loop has a Live pointer.
            bool on = model.Run == RailRun.Running || model.Run == RailRun.WaitingForGame;
            bool lit = model.IsLive && model.Run == RailRun.Running;
            Color visited = on ? p.LedgerLo : BandPaint.Mix(p.Line, p.LedgerLo, 0.55);
            Color pointer = lit ? p.Live : p.Dim;
            double fill = lit && model.NextSend >= 0 && model.NextSend <= 1 ? model.NextSend : -1;
            Color unfilled = BandPaint.Mix(p.Line, p.Live, 0.4);    // the part of the lit pointer still to fill

            int areaW = SweepRight - Kit.PadX;
            int ty = by + (bh - TickH) / 2;
            if (n <= MaxTicks)
            {
                int pitch = areaW / n;
                int gap = pitch >= 8 ? 3 : (pitch >= 5 ? 2 : 1);
                int tick = Math.Max(1, pitch - gap);
                for (int i = 0; i < n; i++)
                {
                    int ch = model.ChStart + i;
                    int tx = Kit.PadX + i * pitch;
                    if (ch < model.ChNow) BandPaint.Round(g, tx, ty, tick, TickH, 1, visited);
                    else if (ch > model.ChNow) BandPaint.Round(g, tx, ty, tick, TickH, 1, p.Line);
                    else if (fill < 0) BandPaint.Round(g, tx, ty, tick, TickH, 1, pointer);
                    else
                    {
                        // Alive: the pointer tick fills from the left as the next send comes closer.
                        BandPaint.Round(g, tx, ty, tick, TickH, 1, unfilled);
                        int fw = (int)Math.Round(tick * fill);
                        if (fw > 0) BandPaint.RoundClipped(g, tx, ty, tick, TickH, 1, pointer, tx + fw);
                    }
                }
                return;
            }

            // More than MaxTicks channels: one continuous 4 px bar and a 3 px pointer.
            BandPaint.Round(g, Kit.PadX, ty + 1, areaW, 4, 2, p.Line);
            double done = (model.ChNow - model.ChStart) / (double)n;
            int fw2 = (int)Math.Round(areaW * Math.Max(0.0, Math.Min(1.0, done)));
            if (fw2 > 0) BandPaint.Round(g, Kit.PadX, ty + 1, fw2, 4, 2, visited);
            int pxp = Kit.PadX + fw2;
            if (fill >= 0)
            {
                int adv = (int)Math.Round(areaW / (double)n * fill);
                if (adv > 0) BandPaint.Round(g, pxp, ty + 1, adv, 4, 1, pointer);
                pxp += adv;
            }
            pxp = Math.Max(Kit.PadX, Math.Min(Kit.PadX + areaW - 3, pxp));
            BandPaint.Round(g, pxp, ty - 1, 3, 8, 1, pointer);
        }
    }

    /// <summary>The status bar. Two classes of message: routine ones replace each other; pinned ones (anything the
    /// screen buttons report, and their outcome) stay at least pinMs and routine chatter cannot displace them.</summary>
    internal sealed class StatusBarView : Control
    {
        private string routine = "";
        private string pinned = "";
        private DateTime pinnedUntil = DateTime.MinValue;
        private string health = "";
        private readonly Timer unpin = new Timer();

        public StatusBarView()
        {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                     | ControlStyles.ResizeRedraw, true);
            Size = new Size(Kit.ClientW, Kit.StatusH);
            unpin.Interval = 1000;
            unpin.Tick += delegate { if (DateTime.Now >= pinnedUntil && pinned.Length > 0) { pinned = ""; unpin.Stop(); Invalidate(); } };
        }

        /// <summary>A routine message (the last typed line, "Slot 1 selected", ...). Hidden while a pinned one is up.</summary>
        public void Say(string text)
        {
            text = text ?? "";
            if (text == routine) return;
            routine = text;
            Invalidate();
        }

        /// <summary>A message that must not be missed: shown for at least pinMs from now.</summary>
        public void SayPinned(string text, int pinMs)
        {
            pinned = text ?? "";
            pinnedUntil = DateTime.Now.AddMilliseconds(pinMs);
            unpin.Start();
            Invalidate();
        }

        /// <summary>The gateway health, right-aligned.</summary>
        public string Health
        {
            get { return health; }
            set { value = value ?? ""; if (value == health) return; health = value; Invalidate(); }
        }

        /// <summary>What the left side shows right now.</summary>
        public string Shown { get { return pinned.Length > 0 ? pinned : routine; } }

        protected override void Dispose(bool disposing)
        {
            if (disposing) unpin.Dispose();
            base.Dispose(disposing);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Palette p = Theme.P;
            Font f = Theme.FontSmall;
            g.Clear(p.Ground);
            BandPaint.Fill(g, 0, 0, Width, 1, p.Line);
            int bl = BandPaint.Base(g, 1, Height - 1, f);
            int right = Width - Kit.PadX;
            int rw = 0;
            if (health.Length > 0)
            {
                // Health never takes more than half the bar: the message is what he came to read.
                string hs = BandPaint.Fit(g, BandPaint.OneLine(health), f, (Width - 2 * Kit.PadX) / 2);
                rw = BandPaint.TR(g, hs, f, p.Faint, right, bl);
            }
            string left = BandPaint.Fit(g, BandPaint.OneLine(Shown), f, Width - 2 * Kit.PadX - rw - 24);
            BandPaint.T(g, left, f, p.Dim, Kit.PadX, bl);
        }
    }

    /// <summary>Paint primitives of the bands (rail, status bar, title bar, tabs), the same maths as tools/mock/Mock.cs:
    /// text on a baseline through TextRenderer (GDI, ClearType), shapes through GDI+ with half-pixel offset.</summary>
    internal static class BandPaint
    {
        public const TextFormatFlags Flags = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine;
        public const string Ellipsis = "...";

        /// <summary>The font's em in device pixels, rounded the way GDI rounds it.</summary>
        public static int Px(Graphics g, Font f)
        {
            float dpi = g == null ? 96f : g.DpiY;
            return (int)Math.Ceiling(f.SizeInPoints * dpi / 72.0 - 0.0001);
        }

        /// <summary>The cell ascent in pixels: the distance from the text's top-left to its baseline.</summary>
        public static int Asc(Graphics g, Font f)
        {
            FontFamily ff = f.FontFamily;
            FontStyle st = f.Style;
            try
            {
                if (!ff.IsStyleAvailable(st)) st = ff.IsStyleAvailable(FontStyle.Regular) ? FontStyle.Regular : FontStyle.Bold;
                int em = ff.GetEmHeight(st);
                if (em > 0) return (int)Math.Round((double)Px(g, f) * ff.GetCellAscent(st) / em);
            }
            catch (ArgumentException) { }
            return (int)Math.Round(Px(g, f) * 0.95);
        }

        /// <summary>The baseline that centres cap-height text of font f in the box top..top+h.</summary>
        public static int Base(Graphics g, int top, int h, Font f)
        {
            int cap = (int)Math.Round(Px(g, f) * 0.70);
            return top + (int)Math.Round((h + cap) / 2.0);
        }

        public static int W(Graphics g, string s, Font f)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            return TextRenderer.MeasureText(g, s, f, new Size(int.MaxValue, int.MaxValue), Flags).Width;
        }

        /// <summary>Draws s with its baseline at y; returns the advance.</summary>
        public static int T(Graphics g, string s, Font f, Color c, int x, int baseline)
        {
            if (string.IsNullOrEmpty(s)) return 0;
            TextRenderer.DrawText(g, s, f, new Point(x, baseline - Asc(g, f)), c, Flags);
            return W(g, s, f);
        }

        /// <summary>Draws s right-aligned at 'right' with its baseline at y; returns its width.</summary>
        public static int TR(Graphics g, string s, Font f, Color c, int right, int baseline)
        {
            int w = W(g, s, f);
            if (w > 0) T(g, s, f, c, right - w, baseline);
            return w;
        }

        /// <summary>s, or as much of it as fits in max with "..." after it; "" when not even that fits. A cut never
        /// ends on a space or a dangling dash: "no admin -..." reads as "no admin...".</summary>
        public static string Fit(Graphics g, string s, Font f, int max)
        {
            if (string.IsNullOrEmpty(s) || W(g, s, f) <= max) return s ?? "";
            if (max < W(g, "x" + Ellipsis, f)) return "";
            int n = s.Length;
            while (n > 1 && W(g, Cut(s, n) + Ellipsis, f) > max) n--;
            string head = Cut(s, n);
            return head.Length > 0 ? head + Ellipsis : "";
        }

        private static string Cut(string s, int n)
        {
            return s.Substring(0, n).TrimEnd(' ', '-', '\u2013', '\u2014', ',', ';', ':', '/');
        }

        /// <summary>Line breaks become spaces: a band is one line, and SingleLine would draw them as boxes.</summary>
        public static string OneLine(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Replace("\r\n", " ").Replace('\n', ' ').Replace('\r', ' ').Trim();
        }

        public static Color Mix(Color a, Color b, double t)
        {
            return Color.FromArgb((int)Math.Round(a.R + (b.R - a.R) * t), (int)Math.Round(a.G + (b.G - a.G) * t),
                                  (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static void Fill(Graphics g, int x, int y, int w, int h, Color c)
        {
            g.SmoothingMode = SmoothingMode.None;
            g.PixelOffsetMode = PixelOffsetMode.None;
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y, w, h);
        }

        private static GraphicsPath RR(float x, float y, float w, float h, float r)
        {
            var path = new GraphicsPath();
            if (r <= 0f || w < 2 * r || h < 2 * r) { path.AddRectangle(new RectangleF(x, y, w, h)); return path; }
            float d = r * 2f;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + w - d, y, d, d, 270, 90);
            path.AddArc(x + w - d, y + h - d, d, d, 0, 90);
            path.AddArc(x, y + h - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }

        /// <summary>A filled rounded box, anti-aliased, on whole pixels.</summary>
        public static void Round(Graphics g, int x, int y, int w, int h, int r, Color c)
        {
            if (w <= 0 || h <= 0) return;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (GraphicsPath path = RR(x, y, w, h, r))
            using (var b = new SolidBrush(c)) g.FillPath(b, path);
        }

        /// <summary>The same box, painted only left of clipRight: a box that fills up.</summary>
        public static void RoundClipped(Graphics g, int x, int y, int w, int h, int r, Color c, int clipRight)
        {
            GraphicsState st = g.Save();
            try
            {
                g.IntersectClip(new Rectangle(x, y - 1, Math.Max(0, clipRight - x), h + 2));
                Round(g, x, y, w, h, r, c);
            }
            finally { g.Restore(st); }
        }

        /// <summary>A round dot centred on cx, cy: filled, or a 1 px ring.</summary>
        public static void Dot(Graphics g, float cx, float cy, float d, Color c, bool hollow)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            if (hollow)
                using (var pen = new Pen(c, 1f)) g.DrawEllipse(pen, cx - d / 2f + 0.5f, cy - d / 2f + 0.5f, d - 1f, d - 1f);
            else
                using (var b = new SolidBrush(c)) g.FillEllipse(b, cx - d / 2f, cy - d / 2f, d, d);
        }

        /// <summary>A stroke with round caps: window glyphs and chevrons (the body face has no usable "x").</summary>
        public static void Stroke(Graphics g, float x1, float y1, float x2, float y2, Color c, float width)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.PixelOffsetMode = PixelOffsetMode.Half;
            using (var pen = new Pen(c, width))
            {
                pen.StartCap = LineCap.Round;
                pen.EndCap = LineCap.Round;
                g.DrawLine(pen, x1, y1, x2, y2);
            }
        }
    }
}
